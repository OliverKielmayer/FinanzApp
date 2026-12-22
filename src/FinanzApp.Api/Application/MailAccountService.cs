using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Mail;
using FinanzApp.Shared.Contracts;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Application;

/// <summary>
/// Die Mailkonten eines Benutzers — eintragen, prüfen, lesen.
/// </summary>
/// <remarks>
/// <para><b>Das Kennwort verlässt den Server nicht.</b> Es kommt einmal herein, wird
/// verschlüsselt abgelegt und danach nur noch entschlüsselt, um damit eine Verbindung
/// aufzubauen. Kein Vertrag dieser Anwendung trägt ein Feld, in dem es zurückkäme — auch
/// nicht beim Bearbeiten. Wer es ändern will, tippt es neu; wer das Feld leer lässt, behält
/// das alte. Das ist unbequemer als ein vorausgefülltes Feld und der einzige Weg, bei dem
/// ein Kennwort nicht in einem Browser-Zwischenspeicher, einem Protokoll oder einem
/// Fehlerbericht landen kann.</para>
/// <para><b>Der Schlüssel liegt neben der Datenbank</b> (<c>Betrieb__DataProtectionRoot</c>).
/// Wer beides sichert, kann beides zurückspielen. Wer nur die Datenbank sichert, bekommt
/// Konten ohne Kennwort zurück — die Einträge bleiben, das Kennwort ist neu zu tippen.</para>
/// </remarks>
public sealed class MailAccountService(
    FinanzAppDbContext db,
    CurrentUser current,
    IClock clock,
    IDataProtectionProvider schutz,
    ILogger<MailAccountService> log)
{
    /// <summary>
    /// Wie viele Nachrichten der Eingang höchstens zeigt.
    /// </summary>
    /// <remarks>
    /// Ein Posteingang hat leicht Zehntausende Nachrichten. Diese Grenze ist kein
    /// Geschmacksurteil, sondern die Wartezeit: Der Abruf holt nur das Ende des Ordners,
    /// und das Ende muss in einen Bildschirm passen, nicht in ein Archiv.
    /// </remarks>
    private const int Sichtbar = 50;

    private IDataProtector Schutz => schutz.CreateProtector("FinanzApp.Postfach.Kennwort");

    // ── Die Konten ─────────────────────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<MailAccountDto>> GetListAsync(CancellationToken ct = default)
        => await db.MailAccounts.AsNoTracking()
            .OrderBy(k => k.Label)
            .ThenBy(k => k.Id)
            .Select(k => new MailAccountDto
            {
                Id = k.Id,
                Label = k.Label,
                Host = k.Host,
                Port = k.Port,
                UseSsl = k.UseSsl,
                Username = k.Username,
                Folder = k.Folder,
                LastSeenAt = k.LastSeenAt,
                LastError = k.LastError,
            })
            .ToListAsync(ct);

    /// <summary>Ein Konto eintragen.</summary>
    public async Task<MailAccountDto> CreateAsync(
        SaveMailAccountRequest request, CancellationToken ct = default)
    {
        Pruefen(request, kennwortNoetig: true);

        var konto = new MailAccount
        {
            OwnerUserId = current.UserId ?? throw new InvalidOperationException(
                "Ein Postfach ohne Eigentümer gäbe es nicht — der Filter zeigte es danach niemandem."),
            Label = request.Label.Trim(),
            Host = request.Host.Trim(),
            Port = request.Port,
            UseSsl = request.UseSsl,
            Username = request.Username.Trim(),
            SecretCipher = Schutz.Protect(request.Secret!),
            Folder = Ordner(request.Folder),
            CreatedAt = clock.Now,
        };

        db.MailAccounts.Add(konto);
        await db.SaveChangesAsync(ct);

        return Zeile(konto);
    }

    /// <summary>Ein Konto ändern. Leeres Kennwort heißt: das alte behalten.</summary>
    public async Task<MailAccountDto?> UpdateAsync(
        int id, SaveMailAccountRequest request, CancellationToken ct = default)
    {
        var konto = await db.MailAccounts.FirstOrDefaultAsync(k => k.Id == id, ct);
        if (konto is null)
        {
            return null;
        }

        Pruefen(request, kennwortNoetig: false);

        konto.Label = request.Label.Trim();
        konto.Host = request.Host.Trim();
        konto.Port = request.Port;
        konto.UseSsl = request.UseSsl;
        konto.Username = request.Username.Trim();
        konto.Folder = Ordner(request.Folder);

        if (request.Secret is { Length: > 0 } neu)
        {
            konto.SecretCipher = Schutz.Protect(neu);
        }

        // Der alte Befund gilt nicht mehr für die neuen Angaben. Stehen zu lassen hieße,
        // einen Fehler anzuzeigen, der sich auf einen Server bezieht, der nicht mehr
        // eingetragen ist.
        konto.LastError = null;

        // Und der Riegel fällt. Genau dafür ist er da: Er hält, bis jemand die Daten
        // ansieht — und das ist eben geschehen.
        konto.AuthRejectedAt = null;

        await db.SaveChangesAsync(ct);
        return Zeile(konto);
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken ct = default)
    {
        var konto = await db.MailAccounts.FirstOrDefaultAsync(k => k.Id == id, ct);
        if (konto is null)
        {
            return false;
        }

        db.MailAccounts.Remove(konto);
        await db.SaveChangesAsync(ct);
        return true;
    }

    // ── Der Eingang ────────────────────────────────────────────────────────────────────────

    /// <summary>Die neuesten Nachrichten eines Kontos.</summary>
    public async Task<MailInboxDto?> GetInboxAsync(int id, CancellationToken ct = default)
    {
        var konto = await db.MailAccounts.FirstOrDefaultAsync(k => k.Id == id, ct);
        if (konto is null)
        {
            return null;
        }

        Riegel(konto);

        try
        {
            var köpfe = await MailboxReader.ListAsync(Zugang(konto), Sichtbar, ct);
            await MerkenAsync(konto, null, ct);

            return new MailInboxDto
            {
                AccountId = konto.Id,
                Label = konto.Label,
                Items = [.. köpfe.Select(k => new MailHeadlineDto
                {
                    Uid = k.Uid,
                    Subject = k.Subject,
                    From = k.From,
                    SentAt = k.Date,
                    Seen = k.Seen,
                    Attachments = k.Attachments,
                })],
            };
        }
        catch (Exception ex)
        {
            await GescheitertAsync(konto, ex, ct);
            throw;
        }
    }

    /// <summary>Eine Nachricht öffnen.</summary>
    public async Task<MailMessageDto?> GetMessageAsync(
        int id, uint uid, CancellationToken ct = default)
    {
        var konto = await db.MailAccounts.FirstOrDefaultAsync(k => k.Id == id, ct);
        if (konto is null)
        {
            return null;
        }

        Riegel(konto);

        try
        {
            var mail = await MailboxReader.ReadAsync(Zugang(konto), uid, ct);
            await MerkenAsync(konto, null, ct);

            return mail is null
                ? null
                : new MailMessageDto
                {
                    Uid = mail.Head.Uid,
                    Subject = mail.Head.Subject,
                    From = mail.Head.From,
                    SentAt = mail.Head.Date,
                    Attachments = mail.Head.Attachments,
                    Body = mail.Text,
                    FromHtml = mail.FromHtml,
                };
        }
        catch (Exception ex)
        {
            await GescheitertAsync(konto, ex, ct);
            throw;
        }
    }

    // ── Verschieben und wegwerfen ──────────────────────────────────────────────────────────

    /// <summary>Die Ordner, in die sich etwas legen lässt — ohne den, in dem es liegt.</summary>
    /// <remarks>
    /// Der eigene Ordner fällt hier heraus und nicht erst in der Maske: Ihn anzubieten hieße,
    /// „verschieben nach da, wo es schon ist“ zur Wahl zu stellen. Eine Auswahl, die eine
    /// wirkungslose Möglichkeit enthält, lässt den Benutzer raten, ob sie etwas anderes tut.
    /// </remarks>
    public async Task<IReadOnlyList<MailFolderDto>?> GetFoldersAsync(
        int id, CancellationToken ct = default)
    {
        var konto = await db.MailAccounts.FirstOrDefaultAsync(k => k.Id == id, ct);
        if (konto is null)
        {
            return null;
        }

        Riegel(konto);

        try
        {
            var ordner = await MailboxWriter.FoldersAsync(Zugang(konto), ct);
            await MerkenAsync(konto, null, ct);

            return
            [
                .. ordner
                    .Where(o => !o.Path.Equals(konto.Folder, StringComparison.OrdinalIgnoreCase))
                    .Select(o => new MailFolderDto
                    {
                        Path = o.Path,
                        Name = o.Name,
                        Depth = o.Depth,
                    }),
            ];
        }
        catch (Exception ex)
        {
            await GescheitertAsync(konto, ex, ct);
            throw;
        }
    }

    /// <summary>Eine Nachricht in einen anderen Ordner legen.</summary>
    /// <returns>
    /// <c>true</c>, wenn sie dort liegt; <c>false</c>, wenn es sie nicht mehr gab;
    /// <c>null</c>, wenn es das Konto nicht gibt.
    /// </returns>
    public async Task<bool?> MoveAsync(
        int id, uint uid, string zielpfad, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(zielpfad))
        {
            throw new ArgumentException("Ohne Ziel lässt sich nichts verschieben.");
        }

        var konto = await db.MailAccounts.FirstOrDefaultAsync(k => k.Id == id, ct);
        if (konto is null)
        {
            return null;
        }

        Riegel(konto);

        try
        {
            var ergebnis = await MailboxWriter.MoveAsync(Zugang(konto), uid, zielpfad.Trim(), ct);
            await MerkenAsync(konto, null, ct);

            return ergebnis;
        }
        catch (Exception ex)
        {
            await GescheitertAsync(konto, ex, ct);
            throw;
        }
    }

    /// <summary>
    /// Eine Nachricht in den Papierkorb legen.
    /// </summary>
    /// <remarks>
    /// Nicht endgültig löschen. Was jedes Mailprogramm unter „Löschen“ anbietet, ist genau
    /// das hier; das Endgültige kennt IMAP auch, und danach gibt es keinen Weg zurück.
    /// </remarks>
    public async Task<bool?> TrashAsync(int id, uint uid, CancellationToken ct = default)
    {
        var konto = await db.MailAccounts.FirstOrDefaultAsync(k => k.Id == id, ct);
        if (konto is null)
        {
            return null;
        }

        Riegel(konto);

        try
        {
            var ergebnis = await MailboxWriter.TrashAsync(Zugang(konto), uid, ct);
            await MerkenAsync(konto, null, ct);

            return ergebnis;
        }
        catch (Exception ex)
        {
            await GescheitertAsync(konto, ex, ct);
            throw;
        }
    }

    /// <summary>Nachsehen, ob Verbindung und Anmeldung stehen.</summary>
    /// <returns>Die Zahl der Nachrichten im Ordner, oder der Fehlertext.</returns>
    public async Task<MailProbeDto?> ProbeAsync(int id, CancellationToken ct = default)
    {
        var konto = await db.MailAccounts.FirstOrDefaultAsync(k => k.Id == id, ct);
        if (konto is null)
        {
            return null;
        }

        try
        {
            var anzahl = await MailboxReader.ProbeAsync(Zugang(konto), ct);
            await MerkenAsync(konto, null, ct);

            return new MailProbeDto { Ok = true, Count = anzahl, Problem = null };
        }
        catch (Exception ex)
        {
            // Kein Weiterwerfen: Die Antwort auf „geht es?“ ist „nein, weil …“ und kein
            // Fehlerbildschirm. Der Grund steht danach auch in der Kontenliste.
            var grund = MailProblem.Beschreiben(ex, konto.Host, konto.Folder);
            log.LogWarning(ex, "Postfach {Konto} nicht erreichbar.", konto.Label);
            await GescheitertAsync(konto, ex, ct);

            return new MailProbeDto { Ok = false, Count = 0, Problem = grund };
        }
    }

    /// <summary>Was seit einer Nummer in den Ordner kam — für den Zeitplan.</summary>
    /// <remarks>
    /// <para>Dieselbe Buchführung wie bei jedem anderen Weg nach draußen: Der Riegel hält
    /// davor an, ein geglückter Durchgang löscht den Fehler, ein gescheiterter schreibt ihn
    /// hin — und eine abgelehnte Anmeldung verriegelt. Stünde das im Zeitplan statt hier,
    /// gäbe es zwei Fassungen davon, und die eine liefe weiter, wenn die andere längst
    /// aufgegeben hat.</para>
    /// </remarks>
    public async Task<MailboxWindow?> SweepAsync(
        int id, uint ab, int hoechstens, CancellationToken ct = default)
    {
        var konto = await db.MailAccounts.FirstOrDefaultAsync(k => k.Id == id, ct);
        if (konto is null)
        {
            return null;
        }

        Riegel(konto);

        try
        {
            var fenster = await MailboxReader.SinceAsync(Zugang(konto), ab, hoechstens, ct);
            await MerkenAsync(konto, null, ct);

            return fenster;
        }
        catch (Exception ex)
        {
            await GescheitertAsync(konto, ex, ct);
            throw;
        }
    }

    /// <summary>Den Zugang eines Kontos — zum Übernehmen in einen Vorgang.</summary>
    /// <remarks>
    /// Gibt das entschlüsselte Kennwort heraus und darf darum nur innerhalb des Servers
    /// gerufen werden. Kein Endpunkt reicht das Ergebnis weiter.
    /// </remarks>
    public async Task<MailboxAccess?> GetAccessAsync(int id, CancellationToken ct = default)
    {
        var konto = await db.MailAccounts.AsNoTracking()
            .FirstOrDefaultAsync(k => k.Id == id, ct);

        if (konto is null)
        {
            return null;
        }

        Riegel(konto);
        return Zugang(konto);
    }

    // ── Innen ──────────────────────────────────────────────────────────────────────────────

    /// <summary>Wirft, solange der Server die Anmeldung abgelehnt hat.</summary>
    /// <remarks>
    /// Vor jedem Weg außer „Prüfen“. Der Sinn ist nicht, dem Benutzer etwas zu verbieten —
    /// es scheiterte ohnehin —, sondern <em>keine weitere Fehlanmeldung</em> abzusetzen.
    /// Davon sperren Anbieter die Herkunft, und dann ist auch der Weg zu, der vorher lief.
    /// </remarks>
    private static void Riegel(MailAccount k)
    {
        if (k.AuthRejectedAt is null)
        {
            return;
        }

        throw new RuleViolationException(
            "Dieses Konto wartet: Der Server hat die Anmeldung abgelehnt. Bis die "
            + "Zugangsdaten berichtigt sind, wird nicht von selbst wieder angefragt — "
            + "wiederholte Fehlanmeldungen bringen den Anbieter dazu, den Zugang ganz zu "
            + "sperren. Mit „Prüfen“ lässt sich ein Versuch erzwingen.");
    }

    /// <summary>Was schiefging festhalten — und bei abgelehnter Anmeldung den Riegel setzen.</summary>
    private async Task GescheitertAsync(MailAccount konto, Exception ex, CancellationToken ct)
    {
        if (MailProblem.IstAnmeldungAbgelehnt(ex))
        {
            konto.AuthRejectedAt = clock.Now;
        }

        await MerkenAsync(konto, MailProblem.Beschreiben(ex, konto.Host, konto.Folder), ct);
    }

    private MailboxAccess Zugang(MailAccount k) => new(
        k.Host, k.Port, k.UseSsl, k.Username, Schutz.Unprotect(k.SecretCipher), k.Folder);

    private static MailAccountDto Zeile(MailAccount k) => new()
    {
        Id = k.Id,
        Label = k.Label,
        Host = k.Host,
        Port = k.Port,
        UseSsl = k.UseSsl,
        Username = k.Username,
        Folder = k.Folder,
        LastSeenAt = k.LastSeenAt,
        LastError = k.LastError,
        AuthRejectedAt = k.AuthRejectedAt,
    };

    private static string Ordner(string? wert)
        => string.IsNullOrWhiteSpace(wert) ? "INBOX" : wert.Trim();

    /// <summary>Hält fest, wann es zuletzt ging und woran es zuletzt lag.</summary>
    private async Task MerkenAsync(MailAccount konto, string? problem, CancellationToken ct)
    {
        if (problem is null)
        {
            konto.LastSeenAt = clock.Now;
        }

        konto.LastError = problem;

        // CancellationToken.None, wenn es schiefging: Der häufigste Grund für einen
        // Abbruch ist ein abgebrochener Aufruf — und dann stürbe genau das Speichern,
        // das festhalten soll, woran es lag.
        await db.SaveChangesAsync(problem is null ? ct : CancellationToken.None);
    }

    private static void Pruefen(SaveMailAccountRequest request, bool kennwortNoetig)
    {
        if (string.IsNullOrWhiteSpace(request.Label))
        {
            throw new ArgumentException("Das Konto braucht einen Namen.");
        }

        if (string.IsNullOrWhiteSpace(request.Host))
        {
            throw new ArgumentException("Ohne Server lässt sich nichts abrufen.");
        }

        if (request.Port is < 1 or > 65535)
        {
            throw new ArgumentException("Der Port liegt außerhalb des Möglichen.");
        }

        if (string.IsNullOrWhiteSpace(request.Username))
        {
            throw new ArgumentException("Ohne Benutzernamen lässt sich nichts abrufen.");
        }

        if (kennwortNoetig && string.IsNullOrEmpty(request.Secret))
        {
            throw new ArgumentException("Ohne Kennwort lässt sich nichts abrufen.");
        }
    }
}
