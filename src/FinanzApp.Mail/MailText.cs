using System.Text;
using MimeKit;
using MimeKit.Text;

namespace FinanzApp.Mail;

/// <summary>
/// Der lesbare Text einer Mail — ohne HTML.
/// </summary>
/// <remarks>
/// <para><b>Warum nicht einfach das HTML aufheben.</b> Was hier herauskommt, landet in der
/// Datenbank und später auf einem Bildschirm. Fremdes HTML gehört dorthin nur gesäubert, und
/// die Säuberung gehört an <em>eine</em> Stelle. Ferngeladene Bilder in einer Mail sind
/// Zählpixel: Sie verraten dem Absender, dass und wann jemand geöffnet hat, und von welcher
/// Leitung. Text kann das nicht.</para>
/// <para><b>Ein Tokenizer und kein regulärer Ausdruck.</b> MimeKit bringt einen HTML-Leser mit.
/// Ein Ausdruck, der <c>&lt;...&gt;</c> wegschneidet, zerbricht am ersten <c>&lt;</c> in einem
/// Text, an einem Attribut mit <c>&gt;</c> darin und am Inhalt eines <c>script</c>-Blocks — und
/// zwar still: Es käme Text heraus, nur der falsche.</para>
/// <para><b>Diese Datei gehört noch nicht an ihren endgültigen Platz.</b> Der Ordnerdienst
/// kennt nur <c>FinanzApp.Shared</c>, und dort darf MimeKit nicht hinein: Shared geht in den
/// Browser, und eine MIME-Bibliothek hat im Browser nichts zu suchen. Sobald die API selbst
/// Postfächer liest (Stufe zwei), braucht sie denselben Wandler — <b>dann wird er
/// herausgezogen und nicht abgeschrieben.</b> Eine zweite Abschrift liefe still auseinander,
/// und beide Fassungen sähen für sich richtig aus.</para>
/// </remarks>
public static class MailText
{
    /// <summary>Wie eine Mail heisst, die keinen Betreff traegt.</summary>
    /// <remarks>
    /// An einer Stelle, weil drei Leser daran haengen: die Eingangsliste, die Uebernahme und
    /// die Titelregel. Stuende das Wort dreimal da, triebe es beim ersten Umformulieren
    /// auseinander — und die Titelregel setzte den Platzhalter als Titel ein, statt ihn zu
    /// verwerfen. Siehe <c>MailTitle</c>.
    /// </remarks>
    public const string OhneBetreff = "(ohne Betreff)";

    /// <summary>Was die Nachricht an lesbarem Text hergibt.</summary>
    /// <returns>
    /// Der Text und die Angabe, ob er aus einer HTML-Fassung gewonnen wurde. Das zweite gehört
    /// an die Anzeige: Aus HTML gewonnener Text verliert Tabellen und Einrückungen, und wer
    /// eine zerrupfte Rechnung sieht, soll wissen, dass nicht die Mail kaputt ist.
    /// </returns>
    /// <remarks>
    /// <b>Klartext hat Vorrang.</b> Eine Mail, die beides mitschickt, meint mit dem
    /// Klartextteil genau das: „so, wenn du kein HTML kannst“. Ihn zu übergehen und das HTML
    /// aufzudröseln wäre mehr Arbeit für ein schlechteres Ergebnis.
    /// </remarks>
    public static (string Text, bool FromHtml) Read(MimeMessage message)
    {
        if (message.TextBody is { } klartext && !string.IsNullOrWhiteSpace(klartext))
        {
            return (Aufraeumen(klartext), false);
        }

        if (message.HtmlBody is { } html && !string.IsNullOrWhiteSpace(html))
        {
            return (FromHtml(html), true);
        }

        return (string.Empty, false);
    }

    /// <summary>HTML in Text, so gut es ohne Darstellung geht.</summary>
    /// <remarks>
    /// <para>Was ein Absatz, eine Zeile oder eine Tabellenzeile beendet, wird zum Umbruch. Ohne
    /// das stünde eine Rechnung als ein einziger Block da, in dem Betrag und Bezeichnung
    /// aneinanderkleben.</para>
    /// <para><c>script</c>, <c>style</c>, <c>head</c> und <c>title</c> fallen ganz weg. Ihr
    /// Inhalt ist kein Text, den jemand lesen wollte — und ein Stylesheet im Vorgang wäre
    /// hundert Zeilen Rauschen vor dem ersten Wort.</para>
    /// </remarks>
    public static string FromHtml(string html)
    {
        var aus = new StringBuilder();
        var leser = new HtmlTokenizer(new StringReader(html));

        // Wie tief wir in etwas stecken, das gar nicht gelesen werden soll. Eine Zahl und kein
        // Schalter: <style> in <head> kommt vor, und ein Schalter ginge beim ersten </style>
        // wieder an, obwohl der Kopf noch läuft.
        var stumm = 0;

        while (leser.ReadNextToken(out var marke))
        {
            switch (marke.Kind)
            {
                case HtmlTokenKind.Tag when marke is HtmlTagToken element:
                    Element(element);
                    break;

                case HtmlTokenKind.Data when stumm == 0 && marke is HtmlDataToken daten:
                    aus.Append(daten.Data);
                    break;


                // ScriptData, Comment, DocType und CData sind nie Text für Menschen.
                default:
                    break;
            }
        }

        // Nicht noch einmal auflösen. Der Leser gibt Entitäten bereits als Zeichen heraus;
        // ein zweites HtmlDecode machte aus dem Text „&lt;“ das Zeichen „<“ — und damit aus
        // einer Mail, die über HTML schreibt, eine, die HTML enthält.
        //
        // Aufgefallen ist das erst bei der Eichung: Die Zeile wegzunehmen änderte an keiner
        // Prüfung etwas. Eine Zeile, die nichts bewirkt, ist entweder überflüssig oder tut
        // etwas, wonach niemand gefragt hat. Hier war es das Zweite.
        return Aufraeumen(aus.ToString());

        void Element(HtmlTagToken element)
        {
            if (Verschwiegen(element.Id))
            {
                // Leere Elemente (<link>, <meta>) haben kein Ende und dürften nie stumm machen.
                if (!element.IsEmptyElement)
                {
                    stumm += element.IsEndTag ? -1 : 1;
                    stumm = Math.Max(stumm, 0);
                }

                return;
            }

            if (stumm == 0 && Trennt(element.Id))
            {
                Umbruch();
            }
        }

        // Ein Umbruch je Block — und nur, wenn seit dem letzten noch Text kam.
        //
        // Ohne diese Bedingung setzte jedes <p> zwei: einen beim Öffnen und einen beim
        // Schließen, und aus zwei Absätzen würde einer mit Leerzeile dazwischen. Nur auf das
        // schließende Element zu hören wäre die naheliegende Antwort und die falsche: In
        // Mail-HTML stehen <li> und <div> reihenweise unverschlossen da, und dann bliebe der
        // Umbruch ganz aus.
        //
        // Zurückgelaufen wird über Leerraum hinweg: Zwischen </p> und <p> steht in jeder
        // erzeugten Mail eine Einrückung, und die zählt nicht als Text.
        void Umbruch()
        {
            for (var i = aus.Length - 1; i >= 0; i--)
            {
                if (aus[i] == '\n')
                {
                    return;
                }

                if (!char.IsWhiteSpace(aus[i]))
                {
                    break;
                }
            }

            if (aus.Length > 0)
            {
                aus.Append('\n');
            }
        }
    }

    private static bool Verschwiegen(HtmlTagId id) =>
        id is HtmlTagId.Script or HtmlTagId.Style or HtmlTagId.Head or HtmlTagId.Title;

    private static bool Trennt(HtmlTagId id) =>
        id is HtmlTagId.P or HtmlTagId.Div or HtmlTagId.Br or HtmlTagId.TR or HtmlTagId.LI
            or HtmlTagId.Table or HtmlTagId.BlockQuote or HtmlTagId.HR
            or HtmlTagId.H1 or HtmlTagId.H2 or HtmlTagId.H3 or HtmlTagId.H4
            or HtmlTagId.H5 or HtmlTagId.H6;

    /// <summary>
    /// Leerraum zusammenziehen, ohne die Gliederung zu verlieren.
    /// </summary>
    /// <remarks>
    /// <para>Eine HTML-Mail ist voller Zeilenumbrüche und Einrückungen, die zur Quelle gehören
    /// und nicht zum Text. Ungefiltert stünden zwischen zwei Sätzen zwanzig leere Zeilen.</para>
    /// <para><b>Zwei Umbrüche bleiben.</b> Ein Absatz ist eine Aussage über den Text, kein
    /// Leerraum: Wer ihn wegräumt, macht aus einer gegliederten Mail eine Wand.</para>
    /// <para>Das geschützte Leerzeichen (U+00A0) wird zum gewöhnlichen. Es kommt aus
    /// <c>&amp;nbsp;</c> massenhaft vor, und stehen gelassen bricht die Anzeige später an
    /// Stellen nicht um, an denen sie es sollte.</para>
    /// </remarks>
    private static string Aufraeumen(string roh)
    {
        var zeilen = roh.Replace(' ', ' ').Replace("\r\n", "\n").Replace('\r', '\n')
            .Split('\n')
            .Select(z => z.Trim());

        var aus = new StringBuilder();
        var leere = 0;

        foreach (var zeile in zeilen)
        {
            if (zeile.Length == 0)
            {
                leere++;
                continue;
            }

            if (aus.Length > 0)
            {
                aus.Append(leere > 0 ? "\n\n" : "\n");
            }

            aus.Append(zeile);
            leere = 0;
        }

        return aus.ToString();
    }
}
