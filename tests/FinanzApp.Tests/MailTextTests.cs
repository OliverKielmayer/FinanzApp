using FinanzApp.Ordnerdienst;
using MimeKit;

namespace FinanzApp.Tests;

/// <summary>
/// Was aus einer Mail an lesbarem Text herauskommt.
/// </summary>
/// <remarks>
/// <para>Der Text geht in die Datenbank und von dort auf einen Bildschirm. HTML darf dabei
/// nicht durchrutschen: Ferngeladene Bilder in einer Mail sind Zählpixel, und fremdes Markup
/// auf einer eigenen Seite ist in jedem Fall die falsche Richtung.</para>
/// <para><b>Geprüft wird an gebauten Nachrichten, nicht an echten.</b> Jede Mail hier ist
/// erfunden. Eine Mail aus dem Bestand des Nutzers in eine Prüfung zu schreiben hiesse, sie in
/// ein öffentliches Verzeichnis zu stellen.</para>
/// </remarks>
public sealed class MailTextTests
{
    /// <summary>
    /// Der Klartextteil hat Vorrang.
    /// </summary>
    /// <remarks>
    /// Eine Mail, die beides mitschickt, meint mit dem Klartextteil genau das: „so, wenn du
    /// kein HTML kannst“. Ihn zu übergehen wäre mehr Arbeit für ein schlechteres Ergebnis.
    /// </remarks>
    [Fact]
    public void Der_Klartext_hat_Vorrang_vor_der_HTML_Fassung()
    {
        var mail = Beide("So steht es im Klartext.", "<p>So steht es im HTML.</p>");

        var (text, ausHtml) = MailText.Read(mail);

        Assert.Equal("So steht es im Klartext.", text);
        Assert.False(ausHtml);
    }

    /// <summary>
    /// Ohne Klartextteil wird das HTML zu Text — und es steht dann auch dabei.
    /// </summary>
    [Fact]
    public void Ohne_Klartext_kommt_der_Text_aus_dem_HTML()
    {
        var mail = NurHtml("<p>Erste Zeile.</p><p>Zweite Zeile.</p>");

        var (text, ausHtml) = MailText.Read(mail);

        Assert.Equal("Erste Zeile.\nZweite Zeile.", text);
        Assert.True(ausHtml);
    }

    /// <summary>
    /// Skript und Stilangaben fallen ganz weg.
    /// </summary>
    /// <remarks>
    /// Ihr Inhalt ist kein Text, den jemand lesen wollte. Ein Stylesheet im Vorgang wären
    /// hundert Zeilen Rauschen vor dem ersten Wort — und der Inhalt eines Skripts ist das,
    /// woran ein naiver Entferner als Erstes scheitert.
    /// </remarks>
    [Fact]
    public void Skript_und_Stil_kommen_nicht_mit()
    {
        var text = MailText.FromHtml(
            "<html><head><style>.a { color: red; }</style><title>Weg</title></head>"
            + "<body><script>var x = 1 < 2;</script><p>Nur das hier.</p></body></html>");

        Assert.Equal("Nur das hier.", text);
    }

    /// <summary>
    /// Ein spitzes Zeichen im Text bringt den Leser nicht durcheinander.
    /// </summary>
    /// <remarks>
    /// Genau hier zerbricht der reguläre Ausdruck, der <c>&lt;...&gt;</c> wegschneidet: Er
    /// frisst alles zwischen dem ersten <c>&lt;</c> im Text und dem nächsten <c>&gt;</c> —
    /// und was fehlt, merkt niemand.
    /// </remarks>
    [Fact]
    public void Ein_spitzes_Zeichen_im_Text_frisst_nichts_weg()
    {
        var text = MailText.FromHtml("<p>Gilt f&#252;r Betr&#228;ge &lt; 100 Euro.</p>");

        Assert.Equal("Gilt für Beträge < 100 Euro.", text);
    }

    /// <summary>
    /// Was eine Zeile beendet, wird zum Umbruch.
    /// </summary>
    /// <remarks>
    /// Ohne das stünde eine Rechnung als ein Block da, in dem Bezeichnung und Betrag
    /// aneinanderkleben — lesbar wäre sie dann nicht mehr.
    /// </remarks>
    [Fact]
    public void Tabellenzeilen_und_Umbrueche_trennen()
    {
        var text = MailText.FromHtml(
            "<table><tr><td>Grundpreis</td></tr><tr><td>Arbeitspreis</td></tr></table>"
            + "Erste<br>Zweite");

        Assert.Equal("Grundpreis\nArbeitspreis\nErste\nZweite", text);
    }

    /// <summary>
    /// Eine geschriebene Entität bleibt stehen und wird nicht ein zweites Mal aufgelöst.
    /// </summary>
    /// <remarks>
    /// <c>&amp;amp;lt;</c> ist der <em>Text</em> „&amp;lt;“ und nicht das Zeichen „&lt;“. Wer
    /// nach dem Leser noch einmal auflöst, macht daraus das Zeichen — und aus einer Mail, die
    /// über HTML schreibt, wird eine, die HTML enthält.
    /// </remarks>
    [Fact]
    public void Eine_geschriebene_Entitaet_wird_nicht_zweimal_aufgeloest()
    {
        Assert.Equal("&lt; und <", MailText.FromHtml("<p>&amp;lt; und &lt;</p>"));
    }

    /// <summary>
    /// Auch Elemente ohne Abschluss trennen.
    /// </summary>
    /// <remarks>
    /// In Mail-HTML stehen <c>li</c> und <c>div</c> reihenweise unverschlossen da. Hörte die
    /// Regel nur auf das schließende Element, klebte eine ganze Aufzählung in einer Zeile —
    /// und man sähe es der Regel nicht an, weil sie bei sauberem HTML stimmt.
    /// </remarks>
    [Fact]
    public void Auch_nicht_geschlossene_Elemente_trennen()
    {
        Assert.Equal("Erstens\nZweitens", MailText.FromHtml("<ul><li>Erstens<li>Zweitens</ul>"));
    }

    /// <summary>
    /// Leerraum aus der Quelle verschwindet, Absätze bleiben.
    /// </summary>
    /// <remarks>
    /// Eine HTML-Mail ist voller Einrückungen, die zur Quelle gehören und nicht zum Text.
    /// Ungefiltert stünden zwischen zwei Sätzen zwanzig leere Zeilen. <b>Zwei Umbrüche bleiben
    /// aber:</b> Ein Absatz ist eine Aussage über den Text, und wer ihn wegräumt, macht aus
    /// einer gegliederten Mail eine Wand.
    /// </remarks>
    [Fact]
    public void Leerraum_faellt_weg_der_Absatz_bleibt()
    {
        var text = MailText.Read(Klartext("Oben.\n\n\n\n   \n\nUnten.   ")).Text;

        Assert.Equal("Oben.\n\nUnten.", text);
    }

    /// <summary>
    /// Eine Mail ganz ohne Text liefert nichts — und behauptet auch nichts.
    /// </summary>
    /// <remarks>
    /// Der Fall kommt vor: eine Nachricht, die nur einen Anhang trägt. Leer ist die ehrliche
    /// Antwort; ein erfundener Platzhaltersatz stünde später am Vorgang, als hätte ihn jemand
    /// geschrieben.
    /// </remarks>
    [Fact]
    public void Eine_Mail_ohne_Text_liefert_leer()
    {
        var mail = new MimeMessage { Subject = "Nur ein Anhang" };
        mail.Body = new MimePart("application", "pdf")
        {
            Content = new MimeContent(new MemoryStream([1, 2, 3])),
            FileName = "beleg.pdf",
        };

        var (text, ausHtml) = MailText.Read(mail);

        Assert.Equal(string.Empty, text);
        Assert.False(ausHtml);
    }

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────────

    private static MimeMessage Klartext(string text) =>
        new() { Subject = "Erfunden", Body = new TextPart("plain") { Text = text } };

    private static MimeMessage NurHtml(string html) =>
        new() { Subject = "Erfunden", Body = new TextPart("html") { Text = html } };

    private static MimeMessage Beide(string text, string html)
    {
        var alternativ = new MultipartAlternative
        {
            new TextPart("plain") { Text = text },
            new TextPart("html") { Text = html },
        };

        return new MimeMessage { Subject = "Erfunden", Body = alternativ };
    }
}
