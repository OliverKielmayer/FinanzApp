using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Mail;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Infrastructure;

/// <summary>Was der Postfachabruf darf und wie oft.</summary>
public sealed class MailFetchOptions
{
    public const string SectionName = "Postfachabruf";

    /// <summary>
    /// Ob der Zeitplan überhaupt läuft.
    /// </summary>
    /// <remarks>
    /// <b>Aus, solange niemand es einschaltet.</b> Wer ein Mailkonto einträgt, hat damit
    /// einen Bildschirm bestellt, auf dem er je Nachricht entscheidet — nicht einen Dienst,
    /// der ihm seinen Posteingang in die Ablage räumt. Das ist ein Unterschied, den jemand
    /// treffen soll, statt ihn beim nächsten Aufspielen vorzufinden.
    /// </remarks>
    public bool Enabled { get; set; }

    /// <summary>Abstand zwischen zwei Durchgängen, in Minuten.</summary>
    public int IntervalMinutes { get; set; } = 15;

    /// <summary>
    /// Wie viele Nachrichten ein Durchgang höchstens durchsieht.
    /// </summary>
    /// <remarks>
    /// Die Grenze ist nicht die Rechenzeit, sondern der Eingang: Ein Rückstand, der in einem
    /// Zug hereinkommt, steht als Wand da. In Portionen steht er als Liste da, die kürzer
    /// wird.
    /// </remarks>
    public int BatchSize { get; set; } = 25;

    public TimeSpan Interval => TimeSpan.FromMinutes(Math.Clamp(IntervalMinutes, 1, 24 * 60));
}

/// <summary>
/// Die Entscheidungen des Postfachabrufs, ohne Postfach.
/// </summary>
/// <remarks>
/// Hier steht, was sich ohne Server beantworten lässt — und das ist genau das, woran etwas
/// kaputtgehen kann: wo ein Durchgang ansetzt, ob er überhaupt arbeitet und ob eine Nachricht
/// schon einmal hereinkam. Im Zeitplan selbst bliebe das ungeprüft, weil dort ein IMAP-Server
/// davorsteht; und eine Prüfung, die ins Netz geht, prüft auch das Netz.
/// </remarks>
public static class MailFetchPlan
{
    /// <summary>Bei welcher Nummer der nächste Durchgang ansetzt.</summary>
    public static uint Ab(long? marke) => (uint)Math.Clamp((marke ?? 0) + 1, 1, uint.MaxValue);

    /// <summary>
    /// Ob dieser Durchgang nur die Marke setzt und nichts übernimmt.
    /// </summary>
    /// <remarks>
    /// <para>Zwei Fälle, und beide enden gleich. <b>Ohne Marke</b> ist es der erste Durchgang:
    /// Alles zu holen hieße, einen gewachsenen Posteingang in die Ablage zu räumen — Vorgänge
    /// zu Mails aus dem vorletzten Jahr. <b>Bei fremder Ordnerkennung</b> hat der Anbieter neu
    /// nummeriert; die alte Marke zeigt dann ins Nichts und wäre mal zu hoch, mal zu niedrig.
    /// </para>
    /// <para>Beides heißt: ab jetzt, und davor nichts.</para>
    /// </remarks>
    public static bool NurMarke(long? marke, long? gueltigkeit, uint jetzt)
        => marke is null || gueltigkeit != jetzt;

    /// <summary>
    /// Ob diese Nachricht schon einmal hereingekommen ist.
    /// </summary>
    /// <remarks>
    /// <para>Das Netz unter der Marke. Die Marke allein genügt im Alltag; sie hilft aber nicht,
    /// wenn jemand dieselbe Mail von Hand übernommen hat, bevor der Zeitplan an ihr vorbeikam —
    /// und auch nicht, wenn der Ordner neu nummeriert wurde.</para>
    /// <para>Gesucht wird an beiden Orten, an denen eine Mail ankommen kann: am Beleg, wenn sie
    /// Anhänge hatte, und am Vorgang, wenn nicht. Nur an einem zu suchen ließe die halbe
    /// Erinnerung ungenutzt.</para>
    /// <para>Eine Nachricht <em>ohne</em> Kennung gilt als neu. Einer zu viel ist besser als
    /// ein verschluckter — dieselbe Entscheidung wie beim Riegel gegen doppelte Vorgänge.</para>
    /// </remarks>
    public static async Task<bool> SchonDaAsync(
        FinanzAppDbContext db, string? kennung, CancellationToken ct = default)
    {
        if (kennung is not { Length: > 0 })
        {
            return false;
        }

        return await db.DocumentMails.AsNoTracking().AnyAsync(m => m.MessageId == kennung, ct)
            || await db.TaskMails.AsNoTracking().AnyAsync(m => m.MessageId == kennung, ct);
    }

}

/// <summary>
/// Holt die Mails der hinterlegten Konten im Takt und legt sie in den Eingang.
/// </summary>
/// <remarks>
/// <para><b>Derselbe Weg wie der Knopf am Postfach</b> — beide rufen
/// <see cref="MailIntakeService"/>. Die Anhänge gehen durch den Beleg-Eingang, und ein
/// Vorgang entsteht nur bei einer Mail ohne Anhang. Was der Zeitplan tut, lässt sich damit
/// an einer einzelnen Nachricht von Hand nachspielen.</para>
/// <para><b>Nichts wird am Postfach verändert.</b> Keine Nachricht wird verschoben, keine
/// als gelesen markiert, keine gelöscht. Woran der Zeitplan sich erinnert, steht in der
/// eigenen Datenbank: die Marke am Konto, und die Kennung jeder Mail am Beleg oder am
/// Vorgang.</para>
/// <para><b>Je Konto ein eigener Kontext.</b> Ein Postfach gehört einem Menschen, nicht dem
/// Haushalt. Ohne gesetzten Benutzer sähe der Mandantenfilter das Konto gar nicht, und der
/// Durchgang liefe ins Leere — ohne Fehler, ohne Spur.</para>
/// </remarks>
public sealed class MailFetchWorker(
    IServiceScopeFactory scopes,
    MailFetchOptions options,
    ILogger<MailFetchWorker> log) : BackgroundService
{
    private sealed record Postfachkonto(int Id, int Haushalt, int Benutzer);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Enabled)
        {
            log.LogInformation("Der Postfachabruf ist abgeschaltet — es läuft kein Zeitplan.");
            return;
        }

        log.LogInformation(
            "Postfachabruf alle {Minuten} Minuten, höchstens {Menge} Nachrichten je Durchgang.",
            options.Interval.TotalMinutes, options.BatchSize);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // Erst warten, dann arbeiten. Andersherum klopfte jeder Neustart sofort beim
                // Anbieter an — und beim Aufspielen sind das mehrere kurz hintereinander.
                await Task.Delay(options.Interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            await RunAsync(stoppingToken);
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        try
        {
            List<Postfachkonto> konten;

            using (var scope = scopes.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<FinanzAppDbContext>();

                // Ohne Filter gelesen, weil hier kein Benutzer angemeldet ist: Der Filter
                // sähe sonst keines der Konten. Weiter geht es dann je Konto mit gesetztem
                // Benutzer — die Ausnahme endet in dieser Zeile.
                konten = await db.MailAccounts.IgnoreQueryFilters().AsNoTracking()
                    .Where(k => k.AuthRejectedAt == null)
                    .OrderBy(k => k.Id)
                    .Select(k => new Postfachkonto(k.Id, k.HouseholdId, k.OwnerUserId))
                    .ToListAsync(ct);
            }

            foreach (var konto in konten)
            {
                if (ct.IsCancellationRequested)
                {
                    return;
                }

                await KontoAsync(konto, ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Beim Herunterfahren ist das kein Fehler.
        }
        catch (Exception ex)
        {
            // Ein gescheiterter Durchgang darf den Zeitplan nicht beenden.
            log.LogWarning(ex, "Der Postfachabruf ist gescheitert.");
        }
    }

    private async Task KontoAsync(Postfachkonto konto, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();

        var db = scope.ServiceProvider.GetRequiredService<FinanzAppDbContext>();
        db.CurrentHouseholdId = konto.Haushalt;
        db.CurrentUserId = konto.Benutzer;

        var eintrag = await db.MailAccounts.FirstOrDefaultAsync(k => k.Id == konto.Id, ct);
        if (eintrag is null)
        {
            return;
        }

        var konten = scope.ServiceProvider.GetRequiredService<MailAccountService>();
        var ab = MailFetchPlan.Ab(eintrag.FetchedUid);

        MailboxWindow? fenster;
        try
        {
            fenster = await konten.SweepAsync(konto.Id, ab, options.BatchSize, ct);
        }
        catch (Exception ex)
        {
            // Der Grund steht jetzt am Konto und in der Kontenliste. Hier bleibt es bei
            // einer Warnung: Ein Postfach, das gerade nicht antwortet, ist kein Fehler
            // dieser Anwendung.
            log.LogWarning(ex, "Postfach {Konto} nicht erreichbar.", eintrag.Label);
            return;
        }

        if (fenster is null)
        {
            return;
        }

        // Erster Durchgang, oder der Anbieter hat den Ordner neu nummeriert: nur die Marke
        // setzen. Ohne das zöge das Einschalten einen gewachsenen Posteingang herein.
        if (MailFetchPlan.NurMarke(
                eintrag.FetchedUid, eintrag.FetchedUidValidity, fenster.UidValidity))
        {
            eintrag.FetchedUid = fenster.Newest;
            eintrag.FetchedUidValidity = fenster.UidValidity;
            await db.SaveChangesAsync(ct);

            log.LogInformation(
                "Postfach {Konto}: Marke gesetzt. Geholt wird, was ab jetzt ankommt.",
                eintrag.Label);
            return;
        }

        // Einmal geholt und in der Schleife verwendet. Je Nachricht neu zu entschlüsseln
        // hieße, das Kennwort für jede einzelne noch einmal durch den Schutz zu ziehen.
        MailboxAccess? zugang;
        try
        {
            zugang = await konten.GetAccessAsync(konto.Id, ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Postfach {Konto}: kein Zugang.", eintrag.Label);
            return;
        }

        if (zugang is null)
        {
            return;
        }

        var eingang = scope.ServiceProvider.GetRequiredService<MailIntakeService>();
        var geholt = 0;

        foreach (var kopf in fenster.Items)
        {
            if (ct.IsCancellationRequested)
            {
                return;
            }

            try
            {
                if (!await MailFetchPlan.SchonDaAsync(db, kopf.MessageId, ct)
                    && await MailboxReader.FetchAsync(zugang, kopf.Uid, ct) is { } nachricht)
                {
                    await eingang.UebernehmenAsync(nachricht, ct);
                    geholt++;
                }

                eintrag.FetchedUid = kopf.Uid;
                await db.SaveChangesAsync(ct);
            }
            catch (Exception ex)
            {
                // Die Marke bleibt vor dieser Nachricht stehen: Der nächste Durchgang nimmt
                // genau sie noch einmal. Weiterzugehen hieße, sie stillschweigend zu
                // überspringen — und niemand erführe je, dass eine fehlt.
                log.LogWarning(
                    ex, "Postfach {Konto}: Nachricht {Nummer} nicht übernommen.",
                    eintrag.Label, kopf.Uid);
                return;
            }
        }

        // Über das Ende des Ausschnitts hinweg, auch wenn er Löcher hatte: Eine gelöschte
        // Nachricht hinterlässt ihre Nummer als Lücke, und wer davor stehen bleibt, sieht
        // den Ordner nie wieder zu Ende.
        eintrag.FetchedUid = fenster.ScannedThrough;
        await db.SaveChangesAsync(ct);

        if (geholt > 0)
        {
            log.LogInformation(
                "Postfach {Konto}: {Anzahl} Nachrichten übernommen.", eintrag.Label, geholt);
        }
    }
}
