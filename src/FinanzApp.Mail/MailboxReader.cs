using MailKit;
using MailKit.Net.Imap;
using MailKit.Security;
using MimeKit;

namespace FinanzApp.Mail;

/// <summary>Was ein Postfach zum Verbinden braucht.</summary>
/// <remarks>
/// Das Kennwort steht hier im Klartext, weil es für genau einen Aufruf gebraucht wird. Es
/// kommt aus dem Schutz und geht an den Server; aufgehoben wird es nirgends. Darum auch kein
/// Feld in einem langlebigen Objekt.
/// </remarks>
/// <param name="Folder">Der Ordner, der gelesen wird. Leer heißt Posteingang.</param>
public sealed record MailboxAccess(
    string Host, int Port, bool UseSsl, string User, string Secret, string Folder);

/// <summary>Eine Mail in der Liste: genug zum Entscheiden, nicht mehr.</summary>
/// <param name="Uid">
/// Die IMAP-UID. Nur im angesehenen Ordner gültig — wer sie wiederverwendet, nachdem die Mail
/// verschoben wurde, greift ins Leere oder auf eine andere Nachricht.
/// </param>
public sealed record MailHeadline(
    uint Uid,
    string? MessageId,
    string Subject,
    string From,
    DateTimeOffset Date,
    bool Seen,
    int Attachments);

/// <summary>Eine geöffnete Mail.</summary>
public sealed record MailBodyText(MailHeadline Head, string Text, bool FromHtml);

/// <summary>Ein Ausschnitt des Ordners: was seit einer Nummer kam.</summary>
/// <param name="UidValidity">
/// Die Kennung des Ordners. Ändert sie sich, gelten alle alten Nummern nicht mehr.
/// </param>
/// <param name="Newest">Die höchste Nummer, die der Ordner derzeit kennt.</param>
/// <param name="ScannedThrough">
/// Bis hierher ist durchgesehen — auch über Lücken hinweg. Eine gelöschte Nachricht
/// hinterlässt ihre Nummer als Loch; wer nur bis zur letzten gefundenen zählt, bleibt davor
/// stehen und sieht den Ordner nie wieder zu Ende.
/// </param>
public sealed record MailboxWindow(
    uint UidValidity, uint Newest, uint ScannedThrough, IReadOnlyList<MailHeadline> Items);

/// <summary>
/// Liest ein Postfach — die Liste und die einzelne Mail.
/// </summary>
/// <remarks>
/// <para><b>Jeder Aufruf baut seine eigene Verbindung auf und wieder ab.</b> Das kostet
/// ungefähr eine Sekunde und ist trotzdem richtig: Eine offene IMAP-Verbindung je Benutzer
/// über Stunden zu halten hieße, einen Zustand zu pflegen, der bei jedem Neustart, jedem
/// Zeitablauf und jedem Netzwackler anders kaputtgeht. Fällt das je ins Gewicht, ist ein Bund
/// gepoolter Verbindungen die Antwort — nicht eine, die irgendwo liegen bleibt.</para>
/// <para><b>Nur lesen.</b> Nichts hier markiert, verschiebt oder löscht. Auch das Öffnen
/// setzt kein Gelesen-Zeichen: Wer in dieser Anwendung in eine Mail hineinsieht, hat sie
/// damit noch nicht in seinem Mailprogramm gelesen, und ein Zeichen, das jemand anders
/// gesetzt hat als der Mensch selbst, verwirrt mehr, als es nützt.</para>
/// </remarks>
public static class MailboxReader
{
    /// <summary>Die neuesten Nachrichten des Ordners, neueste zuerst.</summary>
    public static async Task<IReadOnlyList<MailHeadline>> ListAsync(
        MailboxAccess zugang, int wieviele, CancellationToken ct = default)
    {
        using var client = new ImapClient();
        var ordner = await OeffnenAsync(client, zugang, ct);

        // Nur das Ende des Ordners holen. Ein Posteingang hat leicht Zehntausende
        // Nachrichten; sie alle anzufragen hieße, minutenlang auf eine Liste zu warten,
        // von der man die ersten zwanzig Zeilen ansieht.
        var gesamt = ordner.Count;
        if (gesamt == 0)
        {
            await client.DisconnectAsync(true, ct);
            return [];
        }

        var ab = Math.Max(0, gesamt - wieviele);
        var koepfe = await ordner.FetchAsync(
            ab,
            gesamt - 1,
            MessageSummaryItems.UniqueId
            | MessageSummaryItems.Envelope
            | MessageSummaryItems.Flags
            | MessageSummaryItems.BodyStructure,
            ct);

        await client.DisconnectAsync(true, ct);

        return [.. koepfe.Select(Kopf).Reverse()];
    }

    /// <summary>
    /// Die Nachrichten ab einer Nummer, älteste zuerst, höchstens so viele.
    /// </summary>
    /// <remarks>
    /// <para>Der Gegenentwurf zu <see cref="ListAsync"/>: Der Bildschirm will das Ende des
    /// Ordners sehen, ein Zeitplan will den Anfang dessen, was er noch nicht kennt. Beides
    /// aus derselben Abfrage zu bedienen hieße, dem Zeitplan die neuesten fünfzig zu geben
    /// und die hundert davor zu verschlucken.</para>
    /// <para>Der Ausschnitt ist auch nach oben begrenzt. Sonst zöge ein Zeitplan, der zwei
    /// Wochen stand, den ganzen Rückstand in einem Zug herein.</para>
    /// </remarks>
    public static async Task<MailboxWindow> SinceAsync(
        MailboxAccess zugang, uint ab, int hoechstens, CancellationToken ct = default)
    {
        using var client = new ImapClient();
        var ordner = await OeffnenAsync(client, zugang, ct);

        var gueltigkeit = ordner.UidValidity;
        var neueste = ordner.UidNext is { Id: > 0 } naechste ? naechste.Id - 1 : 0u;

        if (ordner.Count == 0 || ab > neueste)
        {
            await client.DisconnectAsync(true, ct);
            return new MailboxWindow(gueltigkeit, neueste, neueste, []);
        }

        var bis = (uint)Math.Min(neueste, (long)ab + Math.Max(1, hoechstens) - 1);

        var koepfe = await ordner.FetchAsync(
            new UniqueIdRange(new UniqueId(ab), new UniqueId(bis)),
            MessageSummaryItems.UniqueId
            | MessageSummaryItems.Envelope
            | MessageSummaryItems.Flags
            | MessageSummaryItems.BodyStructure,
            ct);

        await client.DisconnectAsync(true, ct);

        return new MailboxWindow(
            gueltigkeit, neueste, bis, [.. koepfe.OrderBy(k => k.UniqueId.Id).Select(Kopf)]);
    }

    /// <summary>Eine einzelne Mail, mit ihrem Text.</summary>
    /// <returns><c>null</c>, wenn es die Nummer im Ordner nicht (mehr) gibt.</returns>
    public static async Task<MailBodyText?> ReadAsync(
        MailboxAccess zugang, uint uid, CancellationToken ct = default)
    {
        using var client = new ImapClient();
        var ordner = await OeffnenAsync(client, zugang, ct);

        var kennung = new UniqueId(uid);
        var koepfe = await ordner.FetchAsync(
            [kennung],
            MessageSummaryItems.UniqueId
            | MessageSummaryItems.Envelope
            | MessageSummaryItems.Flags
            | MessageSummaryItems.BodyStructure,
            ct);

        if (koepfe.Count == 0)
        {
            await client.DisconnectAsync(true, ct);
            return null;
        }

        var nachricht = await ordner.GetMessageAsync(kennung, ct);
        await client.DisconnectAsync(true, ct);

        var (text, ausHtml) = MailText.Read(nachricht);

        return new MailBodyText(Kopf(koepfe[0]), text, ausHtml);
    }

    /// <summary>Die Mail samt Anhängen — für das Übernehmen als Vorgang.</summary>
    /// <returns><c>null</c>, wenn es die Nummer im Ordner nicht (mehr) gibt.</returns>
    public static async Task<MimeMessage?> FetchAsync(
        MailboxAccess zugang, uint uid, CancellationToken ct = default)
    {
        using var client = new ImapClient();
        var ordner = await OeffnenAsync(client, zugang, ct);

        MimeMessage? nachricht = null;
        try
        {
            nachricht = await ordner.GetMessageAsync(new UniqueId(uid), ct);
        }
        catch (MessageNotFoundException)
        {
            // Zwischen Liste und Zugriff kann jemand am Mailprogramm gesessen und die
            // Nachricht verschoben haben. Das ist kein Fehler des Aufrufers.
        }

        await client.DisconnectAsync(true, ct);
        return nachricht;
    }

    /// <summary>Nur nachsehen, ob Verbindung und Anmeldung stehen.</summary>
    /// <remarks>
    /// Eigener Aufruf, weil ein frisch eingetragenes Konto sonst erst beim ersten Lesen
    /// auffällt — und dann sieht es aus, als sei der Eingang leer.
    /// </remarks>
    public static async Task<int> ProbeAsync(MailboxAccess zugang, CancellationToken ct = default)
    {
        using var client = new ImapClient();
        var ordner = await OeffnenAsync(client, zugang, ct);
        var anzahl = ordner.Count;

        await client.DisconnectAsync(true, ct);
        return anzahl;
    }

    // ── Innen ──────────────────────────────────────────────────────────────────────────────

    private static async Task<IMailFolder> OeffnenAsync(
        ImapClient client, MailboxAccess zugang, CancellationToken ct)
    {
        await client.ConnectAsync(
            zugang.Host,
            zugang.Port,
            zugang.UseSsl ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls,
            ct);

        await client.AuthenticateAsync(zugang.User, zugang.Secret, ct);

        var name = zugang.Folder.Trim();
        var ordner = string.IsNullOrEmpty(name) || name.Equals("INBOX", StringComparison.OrdinalIgnoreCase)
            ? client.Inbox
            : await client.GetFolderAsync(name, ct);

        // ReadOnly, und das ist die Zusage dieser Klasse. Mit ReadWrite setzte allein das
        // Öffnen schon Zeichen, die niemand verlangt hat.
        await ordner.OpenAsync(FolderAccess.ReadOnly, ct);
        return ordner;
    }

    private static MailHeadline Kopf(IMessageSummary k) => new(
        k.UniqueId.Id,
        k.Envelope?.MessageId?.Trim() is { Length: > 0 } m ? m : null,
        string.IsNullOrWhiteSpace(k.Envelope?.Subject)
            ? MailText.OhneBetreff
            : k.Envelope.Subject,
        Absender(k.Envelope),
        k.Envelope?.Date ?? k.InternalDate ?? DateTimeOffset.MinValue,
        k.Flags?.HasFlag(MessageFlags.Seen) ?? false,
        k.Attachments?.Count() ?? 0);

    /// <summary>Der Absender als Text — Name und Adresse, wenn beides dasteht.</summary>
    /// <remarks>
    /// Nur die Adresse wäre bei manchen Anbietern eine Nummer; nur der Name ließe nicht
    /// erkennen, ob die Mail wirklich von dort kommt, wo sie zu sein vorgibt.
    /// </remarks>
    private static string Absender(Envelope? umschlag)
    {
        if (umschlag?.From.Mailboxes.FirstOrDefault() is not { } von)
        {
            return "(ohne Absender)";
        }

        return string.IsNullOrWhiteSpace(von.Name)
            ? von.Address
            : $"{von.Name} <{von.Address}>";
    }
}
