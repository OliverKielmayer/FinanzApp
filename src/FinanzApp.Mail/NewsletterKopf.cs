using MimeKit;

namespace FinanzApp.Mail;

/// <summary>
/// Was eine Massenmail über ihre eigene Abmeldung verrät.
/// </summary>
/// <param name="Url">Die Abmelde-Adresse im Netz, falls die Mail eine nennt.</param>
/// <param name="Mailto">Die Abmelde-Mailadresse, falls die Mail eine nennt.</param>
/// <param name="OneClick">
/// Ob ein einziger Druck genügt: Die Mail trägt <c>List-Unsubscribe-Post</c> nach RFC 8058,
/// und dann meldet ein POST auf <paramref name="Url"/> ohne Rückfrage ab.
/// </param>
public sealed record Abmeldeweg(string? Url, string? Mailto, bool OneClick)
{
    /// <summary>Ob überhaupt ein Weg dasteht.</summary>
    public bool Gangbar => Url is not null || Mailto is not null;
}

/// <summary>
/// Liest den <c>List-Unsubscribe</c>-Kopf, an dem sich Massenmail erkennen lässt.
/// </summary>
/// <remarks>
/// <para><b>Warum dieser Kopf und kein Wortfilter.</b> Eine Liste verdächtiger Wörter im
/// Betreff („Rabatt“, „Gewinn“) trifft irgendwann die Beitragsrechnung, die eine Gutschrift
/// ankündigt. Der Kopf dagegen steht nur dort, wo ein Verteiler dahinter liegt: Wer
/// gewerblich an viele schickt, muss nach UWG und DSGVO einen Abmeldeweg anbieten, und die
/// grossen Versender setzen ihn als Kopfzeile, weil die Postfächer sonst aussortieren.
/// Geschäftspost an einen einzelnen Empfänger trägt ihn nicht.</para>
/// <para><b>Was er nicht leistet.</b> Er sagt nichts darüber, ob der Inhalt wichtig ist. An
/// demselben Verteiler kann eine Änderung der Geschäftsbedingungen hängen wie ein
/// Weihnachtsgruss. Darum entscheidet er hier nur über den Weg, nie über das Wegwerfen —
/// und eine Liste zum Behalten steht daneben.</para>
/// <para><b>Die Form.</b> RFC 2369 schreibt spitze Klammern und Kommas vor:
/// <c>&lt;mailto:raus@example.org&gt;, &lt;https://example.org/raus?k=7&gt;</c>. Die
/// Reihenfolge ist frei, beide Teile sind einzeln erlaubt, und Leerraum zwischen ihnen
/// kommt vor. Deshalb wird hier nicht auf eine Form geprüft, sondern eingesammelt, was
/// zwischen den Klammern steht.</para>
/// </remarks>
public static class NewsletterKopf
{
    private const string Kopf = "List-Unsubscribe";
    private const string KopfPost = "List-Unsubscribe-Post";

    /// <summary>Das Wort, mit dem RFC 8058 den Einklick ankündigt.</summary>
    private const string Einklick = "List-Unsubscribe=One-Click";

    /// <summary>Liest den Abmeldeweg aus einer Nachricht, oder gibt <c>null</c> zurück.</summary>
    public static Abmeldeweg? Lesen(MimeMessage nachricht)
    {
        ArgumentNullException.ThrowIfNull(nachricht);

        var zeile = nachricht.Headers[Kopf];

        if (string.IsNullOrWhiteSpace(zeile))
        {
            return null;
        }

        string? url = null;
        string? mailto = null;

        foreach (var eintrag in Klammerinhalte(zeile))
        {
            // Nur diese beiden Protokolle. Ein <ftp://…> oder ein nackter Text waere ein
            // Weg, den hier niemand gehen kann — er stuende als Knopf da und taete nichts.
            if (url is null && (eintrag.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                                || eintrag.StartsWith("http://", StringComparison.OrdinalIgnoreCase)))
            {
                url = eintrag;
            }
            else if (mailto is null && eintrag.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
            {
                mailto = eintrag;
            }
        }

        if (url is null && mailto is null)
        {
            return null;
        }

        // Der Einklick gilt nur zusammen mit einer Netzadresse: RFC 8058 laesst den POST auf
        // die URL gehen. Stuende hier nur eine Mailadresse, waere "ein Druck genuegt" eine
        // Zusage, die kein Knopf einloesen kann.
        var einklick = url is not null
            && (nachricht.Headers[KopfPost] ?? "").Contains(Einklick, StringComparison.OrdinalIgnoreCase);

        return new Abmeldeweg(url, mailto, einklick);
    }

    /// <summary>Alles, was zwischen spitzen Klammern steht, getrimmt und ohne Leeres.</summary>
    private static IEnumerable<string> Klammerinhalte(string zeile)
    {
        var ab = 0;

        while (true)
        {
            var auf = zeile.IndexOf('<', ab);

            if (auf < 0)
            {
                yield break;
            }

            var zu = zeile.IndexOf('>', auf + 1);

            if (zu < 0)
            {
                yield break;
            }

            var inhalt = zeile[(auf + 1)..zu].Trim();

            if (inhalt.Length > 0)
            {
                yield return inhalt;
            }

            ab = zu + 1;
        }
    }
}
