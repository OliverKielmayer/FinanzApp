using MailKit;
using MailKit.Net.Imap;
using MailKit.Security;

namespace FinanzApp.Mail;

/// <summary>Ein Ordner des Postfachs, wie er in einer Auswahl steht.</summary>
/// <param name="Path">
/// Der volle Pfad, mit dem der Server ihn kennt — etwa <c>INBOX.Rechnungen</c>. Das ist der
/// Wert, der zurückkommen muss; der Name allein ist bei verschachtelten Ordnern mehrdeutig.
/// </param>
/// <param name="Name">Der Name zum Anzeigen, ohne den Pfad davor.</param>
/// <param name="Depth">Wie tief er hängt — für die Einrückung in der Auswahl.</param>
public sealed record MailFolder(string Path, string Name, int Depth);

/// <summary>
/// Was das Postfach verändert: verschieben und wegwerfen.
/// </summary>
/// <remarks>
/// <para><b>Getrennt von <see cref="MailboxReader"/>, und das ist der Punkt.</b> Der Leser
/// öffnet jeden Ordner schreibgeschützt und sagt das auch zu. Stünden beide Fähigkeiten in
/// einer Klasse, hinge diese Zusage daran, dass niemand beim nächsten Umbau das falsche
/// Öffnen erwischt. So hängt sie an der Klasse selbst.</para>
/// <para><b>Wegwerfen heißt hier: in den Papierkorb legen.</b> Nicht löschen. IMAP kennt
/// ein endgültiges Löschen — Merkzeichen setzen und den Ordner aufräumen —, und es ist
/// endgültig: Danach gibt es keinen Weg zurück, auch nicht über das Mailprogramm. Was jedes
/// Mailprogramm unter „Löschen“ anbietet, ist das Verschieben in den Papierkorb, und wer dort
/// gelöscht hat, sucht die Mail erfahrungsgemäß am selben Tag noch einmal. Gibt es keinen
/// Papierkorb, wird nichts weggeworfen und das gesagt — statt still auf das Endgültige
/// auszuweichen.</para>
/// </remarks>
public static class MailboxWriter
{
    /// <summary>Wie ein Papierkorb heißen kann, wenn der Server ihn nicht selbst ausweist.</summary>
    /// <remarks>
    /// Die Reihenfolge ist die der Wahrscheinlichkeit. Gesucht wird nur, wenn der Server die
    /// Auskunft (<c>SPECIAL-USE</c>) nicht gibt — manche ältere geben sie nicht.
    /// </remarks>
    private static readonly string[] Papierkoerbe =
        ["Trash", "Papierkorb", "Deleted Items", "Gelöschte Elemente", "Deleted Messages"];

    /// <summary>Alle Ordner, in die sich etwas legen lässt.</summary>
    public static async Task<IReadOnlyList<MailFolder>> FoldersAsync(
        MailboxAccess zugang, CancellationToken ct = default)
    {
        using var client = new ImapClient();
        await AnmeldenAsync(client, zugang, ct);

        var alle = new List<MailFolder>();
        foreach (var raum in client.PersonalNamespaces)
        {
            foreach (var ordner in await client.GetFoldersAsync(raum, false, ct))
            {
                // \NoSelect: ein Ordner, der nur andere trägt. Dort etwas abzulegen weist
                // der Server ab — ihn anzubieten wäre ein Versprechen, das bricht.
                if (ordner.Attributes.HasFlag(FolderAttributes.NonExistent)
                    || ordner.Attributes.HasFlag(FolderAttributes.NoSelect))
                {
                    continue;
                }

                var tiefe = ordner.FullName.Count(z => z == ordner.DirectorySeparator);
                alle.Add(new MailFolder(ordner.FullName, ordner.Name, tiefe));
            }
        }

        await client.DisconnectAsync(true, ct);

        return [.. alle.OrderBy(o => o.Path, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Eine Nachricht in einen anderen Ordner legen.</summary>
    /// <returns><c>false</c>, wenn die Nachricht nicht mehr dort liegt, wo sie lag.</returns>
    public static async Task<bool> MoveAsync(
        MailboxAccess zugang, uint uid, string zielpfad, CancellationToken ct = default)
    {
        using var client = new ImapClient();
        await AnmeldenAsync(client, zugang, ct);

        var ziel = await client.GetFolderAsync(zielpfad, ct);
        var ergebnis = await VerschiebenAsync(client, zugang, uid, ziel, ct);

        await client.DisconnectAsync(true, ct);
        return ergebnis;
    }

    /// <summary>Eine Nachricht in den Papierkorb legen.</summary>
    /// <returns>
    /// <c>true</c>, wenn sie dort liegt. <c>false</c>, wenn es sie nicht mehr gab.
    /// </returns>
    /// <exception cref="InvalidOperationException">
    /// Wenn das Postfach keinen Papierkorb hat. Dann bleibt die Nachricht liegen — endgültig
    /// zu löschen wäre eine andere Handlung als die, um die gebeten wurde.
    /// </exception>
    public static async Task<bool> TrashAsync(
        MailboxAccess zugang, uint uid, CancellationToken ct = default)
    {
        using var client = new ImapClient();
        await AnmeldenAsync(client, zugang, ct);

        var korb = await PapierkorbAsync(client, ct)
            ?? throw new InvalidOperationException(
                "Dieses Postfach hat keinen Papierkorb. Die Nachricht bleibt liegen — "
                + "endgültig zu löschen wäre etwas anderes als das, worum gebeten wurde.");

        var ergebnis = await VerschiebenAsync(client, zugang, uid, korb, ct);

        await client.DisconnectAsync(true, ct);
        return ergebnis;
    }

    // ── Innen ──────────────────────────────────────────────────────────────────────────────

    private static async Task AnmeldenAsync(
        ImapClient client, MailboxAccess zugang, CancellationToken ct)
    {
        await client.ConnectAsync(
            zugang.Host,
            zugang.Port,
            zugang.UseSsl ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls,
            ct);

        await client.AuthenticateAsync(zugang.User, zugang.Secret, ct);
    }

    private static async Task<bool> VerschiebenAsync(
        ImapClient client, MailboxAccess zugang, uint uid, IMailFolder ziel,
        CancellationToken ct)
    {
        var quelle = await QuelleAsync(client, zugang, ct);

        // ReadWrite, und nur hier. Der Leser öffnet schreibgeschützt.
        await quelle.OpenAsync(FolderAccess.ReadWrite, ct);

        // Nachsehen, ob es sie noch gibt. Ohne das meldete ein Verschieben ins Leere je nach
        // Server entweder einen Fehler oder gar nichts — und „gar nichts“ sähe aus wie Erfolg.
        var kennung = new UniqueId(uid);
        var da = await quelle.FetchAsync([kennung], MessageSummaryItems.UniqueId, ct);
        if (da.Count == 0)
        {
            return false;
        }

        await quelle.MoveToAsync(kennung, ziel, ct);
        return true;
    }

    private static async Task<IMailFolder> QuelleAsync(
        ImapClient client, MailboxAccess zugang, CancellationToken ct)
    {
        var name = zugang.Folder.Trim();

        return string.IsNullOrEmpty(name)
               || name.Equals("INBOX", StringComparison.OrdinalIgnoreCase)
            ? client.Inbox
            : await client.GetFolderAsync(name, ct);
    }

    /// <summary>Den Papierkorb finden — erst fragen, dann suchen.</summary>
    private static async Task<IMailFolder?> PapierkorbAsync(
        ImapClient client, CancellationToken ct)
    {
        // Die Auskunft des Servers geht vor: Sie trifft auch dann, wenn der Ordner in einer
        // Sprache heißt, die hier niemand aufgezählt hat.
        if (client.Capabilities.HasFlag(ImapCapabilities.SpecialUse)
            || client.Capabilities.HasFlag(ImapCapabilities.XList))
        {
            if (client.GetFolder(SpecialFolder.Trash) is { } ausgewiesen)
            {
                return ausgewiesen;
            }
        }

        foreach (var raum in client.PersonalNamespaces)
        {
            var ordner = await client.GetFoldersAsync(raum, false, ct);

            foreach (var kandidat in Papierkoerbe)
            {
                if (ordner.FirstOrDefault(o =>
                        o.Name.Equals(kandidat, StringComparison.OrdinalIgnoreCase)) is { } treffer)
                {
                    return treffer;
                }
            }
        }

        return null;
    }
}
