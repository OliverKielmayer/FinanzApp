using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Infrastructure;

/// <summary>
/// Liest wartende Belege im Posteingang vorab mit dem Sprachmodell.
/// </summary>
/// <remarks>
/// <para><b>Warum vorab und nicht auf Knopfdruck.</b> Wer vor dem Beleg steht, soll die Art
/// schon dastehen sehen und sie nur bestaetigen. Ein Knopf, der danach eine Minute laeuft,
/// macht aus einem Klick vier Schritte und eine Wartezeit — und bis dahin steht ein Vorschlag
/// da, der aus den Leseregeln stammt und meistens daneben liegt.</para>
/// <para><b>Warum ueberhaupt das Modell.</b> Die Leseregeln sind von Hand geschrieben und
/// kennen eine Handvoll Arten. Der Haushalt fuehrt ein Vielfaches davon, und die grosse
/// Mehrheit der abgelegten Belege traegt eine Art, die keine Regel je vorschlagen koennte.
/// Nachziehen hilft nicht: Fuer jede Art eine Regel zu schreiben ist dieselbe Arbeit wie
/// das Einordnen selbst, nur einmal mehr.</para>
/// <para><b>Was hier geschrieben wird, und was nicht.</b> Nur der Vorschlag, den ohnehin ein
/// Mensch bestaetigt. Abgelegt wird nichts, gelernt wird nichts — wer aus einer Vermutung
/// eine Regel macht, befestigt den ersten Irrtum. Dieselbe Schranke wie beim unbeaufsichtigten
/// Datumslauf: Was ohne Aufsicht schreibt, haelt sich an das engere Mass.</para>
/// <para><b>Einer nach dem anderen.</b> Das oertliche Modell hat eine Karte und beantwortet
/// eine Frage zur Zeit; parallele Fragen machen beide langsamer und keine frueher fertig.
/// Dazwischen eine Pause, damit ein Haushalt, der dreissig Blatt auf einmal einwirft, nicht
/// den Rechner belegt, den der Nutzer gerade benutzt.</para>
/// </remarks>
public sealed class InboxReadWorker(
    IServiceScopeFactory scopes,
    IClock clock,
    ILogger<InboxReadWorker> log) : BackgroundService
{
    /// <summary>Wie oft nachgesehen wird, ob etwas Ungelesenes wartet.</summary>
    private static readonly TimeSpan Runde = TimeSpan.FromSeconds(90);

    /// <summary>Die Pause zwischen zwei Belegen derselben Runde.</summary>
    private static readonly TimeSpan Atempause = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Wie viele Belege eine Runde hoechstens liest.
    /// </summary>
    /// <remarks>
    /// Nicht als Sparmassnahme, sondern damit ein grosser Stapel den Dienst nicht fuer eine
    /// Stunde in einer einzigen Runde festhaelt: Was liegen bleibt, ist in anderthalb Minuten
    /// wieder dran, und der erste Beleg steht schon bereit, waehrend der letzte noch wartet.
    /// </remarks>
    private const int ProRunde = 5;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        log.LogInformation("Vorablesen im Posteingang alle {Sekunden} s.", Runde.TotalSeconds);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Runde, stoppingToken);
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
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<FinanzAppDbContext>();

            // Ohne gesetzten Haushalt saehe der Mandantenfilter nichts. Einer nach dem
            // anderen, jeder mit eigenem Kontext — dasselbe Muster wie beim Kursabruf.
            var haushalte = await db.Households.IgnoreQueryFilters()
                .Select(h => h.Id)
                .ToListAsync(ct);

            foreach (var haushalt in haushalte)
            {
                await HaushaltAsync(haushalt, ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Beim Herunterfahren ist das kein Fehler.
        }
        catch (Exception ex)
        {
            // Eine gescheiterte Runde darf den Dienst nicht beenden. Der Beleg bleibt
            // ungelesen liegen und ist in der naechsten Runde wieder dran.
            log.LogWarning(ex, "Das Vorablesen im Posteingang ist gescheitert.");
        }
    }

    private async Task HaushaltAsync(int haushalt, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinanzAppDbContext>();
        db.CurrentHouseholdId = haushalt;

        var wartend = await db.ScanInbox
            .Where(x => x.FiledAt == null && x.ReadAt == null)
            .OrderBy(x => x.Id)
            .Take(ProRunde)
            .Select(x => x.Id)
            .ToListAsync(ct);

        var dienst = scope.ServiceProvider.GetRequiredService<InboxReadService>();

        foreach (var id in wartend)
        {
            if (ct.IsCancellationRequested)
            {
                return;
            }

            var gelesen = await dienst.VorablesenAsync(id, ct);

            log.LogInformation(
                "Vorablesen Haushalt {Haushalt}, Eingang {Eingang}: {Befund}",
                haushalt, id, gelesen ?? "keine gefuehrte Art");

            try
            {
                await Task.Delay(Atempause, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }

        await ZieleNachtragenAsync(db, dienst, haushalt, ct);
    }

    /// <summary>
    /// Sucht die Objekte zu Absendern nach, die schon dastehen.
    /// </summary>
    /// <remarks>
    /// <para><b>Ein zweiter Durchgang und nicht derselbe.</b> Der erste greift Belege, die
    /// noch niemand gelesen hat; dieser greift Belege, deren Absender längst dasteht und zu
    /// denen nie jemand ein Objekt gesucht hat — weil es den Weg dorthin noch nicht gab.
    /// Ohne ihn würde die Suche nur neuen Belegen helfen, und die liegengebliebenen, um die
    /// es eigentlich geht, blieben liegen.</para>
    /// <para><b>Das Modell wird dabei nicht gefragt</b>, der Name steht schon da. Deshalb
    /// auch keine Atempause zwischen den Belegen: Die gilt dem fremden Dienst auf dem
    /// anderen Rechner, und der ist hier nicht beteiligt.</para>
    /// <para><b>Er läuft sich leer.</b> Jeder angesehene Beleg bekommt ein Datum, auch wo
    /// nichts Eindeutiges herauskam. Sonst liefe diese Runde für immer über dieselben
    /// Belege.</para>
    /// </remarks>
    private async Task ZieleNachtragenAsync(
        FinanzAppDbContext db, InboxReadService dienst, int haushalt, CancellationToken ct)
    {
        var ohneZiel = await db.ScanInbox
            .Where(x => x.FiledAt == null && x.ReadTargetAt == null && x.Sender != null)
            .OrderBy(x => x.Id)
            .Take(ProRunde)
            .Select(x => x.Id)
            .ToListAsync(ct);

        foreach (var id in ohneZiel)
        {
            if (ct.IsCancellationRequested)
            {
                return;
            }

            var gefunden = await dienst.ZielNachtragenAsync(id, ct);

            log.LogInformation(
                "Objektsuche Haushalt {Haushalt}, Eingang {Eingang}: {Befund}",
                haushalt, id, gefunden ? "ein Objekt" : "nichts Eindeutiges");
        }
    }
}
