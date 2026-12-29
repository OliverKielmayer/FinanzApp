using System.Text;
using FinanzApp.Api.Infrastructure;

namespace FinanzApp.Tests;

/// <summary>
/// Was jemand in ein Antragsformular eingetragen hat.
/// </summary>
/// <remarks>
/// <para><b>Woher das kommt.</b> Die ausgefüllten Felder eines PDF-Formulars stehen nicht im
/// Seiteninhalt, sondern im <c>AcroForm</c> daneben. Bis zum 29.12.2026 las die Anwendung
/// deshalb den Fragebogen und übersah die Antworten: Im Bestand nachgemessen trugen einige
/// Antragsunterlagen so hunderte Zeichen, die kein Leser je zu sehen bekam — während von
/// denselben Belegen tausende Zeichen laufender Text gelesen wurden. Nichts deutete auf eine
/// Lücke hin.</para>
/// <para><b>Warum ein echtes PDF im Test.</b> Die übrigen Prüfungen dieser Anwendung geben dem
/// Leser die Attrappe <c>%PDF-1.4</c>; für Formularfelder taugt das nicht — das Feld muss
/// wirklich im Dokument stehen, sonst prüft nichts den Weg, auf den es ankommt. Das Dokument
/// hier ist von Hand gesetzt, unkomprimiert und klein genug, um es zu lesen.</para>
/// </remarks>
public sealed class FormularfeldTests
{
    /// <summary>Ein PDF mit genau einem Formularfeld, aus Beschriftung und Wert gesetzt.</summary>
    /// <remarks>
    /// Die Querverweistabelle wird gerechnet, nicht abgeschrieben: Ein von Hand gezählter
    /// Versatz stimmt genau so lange, bis jemand ein Zeichen am Text ändert, und ein PDF mit
    /// falscher Tabelle öffnet sich bei manchen Lesern trotzdem — die Prüfung würde dann aus
    /// dem falschen Grund grün.
    /// </remarks>
    private static byte[] Formular(string feldart, string beschriftung, string wert)
    {
        string[] objekte =
        [
            "<< /Type /Catalog /Pages 2 0 R /AcroForm << /Fields [4 0 R] >> >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Annots [4 0 R] >>",
            $"<< /Type /Annot /Subtype /Widget /FT {feldart} /T ({beschriftung}) "
                + $"/V {wert} /Rect [10 10 190 40] /P 3 0 R >>",
        ];

        var bau = new StringBuilder("%PDF-1.7\n");
        var versatz = new List<int>();

        for (var i = 0; i < objekte.Length; i++)
        {
            versatz.Add(bau.Length);
            bau.Append($"{i + 1} 0 obj\n{objekte[i]}\nendobj\n");
        }

        var tabelle = bau.Length;
        bau.Append($"xref\n0 {objekte.Length + 1}\n0000000000 65535 f \n");

        foreach (var stelle in versatz)
        {
            bau.Append($"{stelle:D10} 00000 n \n");
        }

        bau.Append($"trailer\n<< /Size {objekte.Length + 1} /Root 1 0 R >>\nstartxref\n{tabelle}\n%%EOF");

        return Encoding.ASCII.GetBytes(bau.ToString());
    }

    private static List<PdfLine> Gelesen(byte[] pdf)
    {
        using var strom = new MemoryStream(pdf);
        var inhalt = new PdfPigTextReader().Read(strom);

        // FormLines, nicht Lines: Dort stehen die Antworten, getrennt vom Seiteninhalt --
        // siehe Ein_Formularfeld_gilt_nicht_als_Textebene.
        return [.. inhalt.FormLines];
    }

    /// <summary>
    /// <b>Das gebaute Dokument ist eines — sonst prüft nichts den Leser.</b>
    /// </summary>
    /// <remarks>
    /// Mindestfang. Wäre das PDF kaputt, fiele der Leser in seinen eigenen Fangzweig und gäbe
    /// eine leere Maske zurück; jede Prüfung auf „Feld nicht gefunden“ wäre dann grün, ohne
    /// je ein Formular gesehen zu haben.
    /// </remarks>
    [Fact]
    public void Das_gebaute_Dokument_laesst_sich_oeffnen()
    {
        using var strom = new MemoryStream(Formular("/Tx", "Betrag", "(Musterwert)"));
        var inhalt = new PdfPigTextReader().Read(strom);

        Assert.Equal(1, inhalt.PageCount);
        Assert.False(inhalt.IsEncrypted);
    }

    /// <summary>
    /// <b>Eine eingetragene Antwort wird gelesen.</b>
    /// </summary>
    [Fact]
    public void Ein_ausgefuelltes_Textfeld_kommt_im_Text_an()
    {
        var zeilen = Gelesen(Formular("/Tx", "Beitrag jaehrlich", "(Musterwert 44,90)"));

        Assert.Contains(zeilen, z => z.Text.Contains("Musterwert 44,90", StringComparison.Ordinal));
    }

    /// <summary>
    /// <b>Die Frage steht beim Wert.</b>
    /// </summary>
    /// <remarks>
    /// Beschriftung links, Wert rechts — dieselbe Form wie eine gelesene Zeile, denn daran
    /// hängt die Zuordnung. Ein nackter Wert ohne seine Frage wäre im Text nicht zuzuordnen.
    /// </remarks>
    [Fact]
    public void Die_Beschriftung_steht_beim_Wert()
    {
        var zeilen = Gelesen(Formular("/Tx", "Beitrag jaehrlich", "(Musterwert 44,90)"));
        var zeile = Assert.Single(zeilen, z => z.Text.Contains("Musterwert", StringComparison.Ordinal));

        Assert.Equal(2, zeile.Cells.Count);
        Assert.Equal("Beitrag jaehrlich", zeile.Cells[0]);
        Assert.Equal("Musterwert 44,90", zeile.Cells[1]);
    }

    /// <summary>
    /// <b>Ein angekreuztes Kästchen ist eine Antwort.</b>
    /// </summary>
    /// <remarks>
    /// In einem Antrag trägt es oft die ganze Aussage — die Frage steht im laufenden Text, das
    /// Kreuz daneben. Es kommt als Name, nicht als Zeichenkette.
    /// </remarks>
    [Fact]
    public void Ein_angekreuztes_Kaestchen_kommt_an()
    {
        var zeilen = Gelesen(Formular("/Btn", "Einverstanden", "/Ja"));

        Assert.Contains(zeilen, z => z.Text.Contains("Ja", StringComparison.Ordinal));
    }

    /// <summary>
    /// <b>Ein leeres Kästchen ist keine.</b>
    /// </summary>
    /// <remarks>
    /// <c>/Off</c> heißt „nicht angekreuzt“. Stünde es im Text, trüge ein Antrag mehr
    /// Nicht-Antworten als Antworten, und jede Leseregel müsste sie aussortieren.
    /// </remarks>
    [Fact]
    public void Ein_leeres_Kaestchen_steht_nicht_im_Text()
    {
        var zeilen = Gelesen(Formular("/Btn", "Einverstanden", "/Off"));

        Assert.DoesNotContain(zeilen, z => z.Text.Contains("Off", StringComparison.Ordinal));
        Assert.DoesNotContain(zeilen, z => z.Text.Contains("Einverstanden", StringComparison.Ordinal));
    }

    /// <summary>
    /// <b>Ein Feld ohne Antwort wird weggelassen.</b>
    /// </summary>
    /// <remarks>
    /// Ein Formular hat mehr leere Felder als ausgefüllte. Stünden ihre Beschriftungen alle im
    /// Text, erstickte der Beleg an seinem eigenen Fragebogen.
    /// </remarks>
    [Fact]
    public void Ein_unausgefuelltes_Feld_steht_nicht_im_Text()
    {
        var ohne = Formular("/Tx", "Nie ausgefuellt", "()");
        var zeilen = Gelesen(ohne);

        Assert.DoesNotContain(zeilen, z => z.Text.Contains("Nie ausgefuellt", StringComparison.Ordinal));
    }

    /// <summary>
    /// <b>Ein Formularfeld macht aus einem Scan kein gelesenes Blatt.</b>
    /// </summary>
    /// <remarks>
    /// <para>Die gefährlichste Verwechslung an dieser Stelle, und sie wäre eine
    /// <em>Verschlechterung</em> gewesen. Ein eingescanntes Antragsformular hat beides: ein
    /// Foto der Seite ohne jede Schrift, und daneben im AcroForm die Antworten. Stünden die
    /// Antworten in <c>Lines</c>, wäre <c>HasTextLayer</c> wahr — und
    /// <c>ScanTextReader</c> ließe die Bilderkennung aus, weil das Blatt gelesen aussieht.
    /// Am 29.12.2026 nachgerechnet: Aus tausenden Zeichen Fließtext wären ein paar hundert
    /// Zeichen Formularantworten geworden.</para>
    /// <para>Darum liegen sie in <c>FormLines</c>. <c>PlainText</c> nimmt beide, die
    /// Strukturleser nur <c>Lines</c> — Formularzeilen tragen keine Spalten aus Koordinaten.</para>
    /// </remarks>
    [Fact]
    public void Ein_Formularfeld_gilt_nicht_als_Textebene()
    {
        using var strom = new MemoryStream(Formular("/Tx", "Beitrag", "(Musterwert)"));
        var inhalt = new PdfPigTextReader().Read(strom);

        Assert.False(inhalt.HasTextLayer, "Ein Formularfeld allein ist keine Textebene");
        Assert.Empty(inhalt.Lines);
        Assert.NotEmpty(inhalt.FormLines);
    }

    /// <summary>
    /// <b>Der Volltext trägt die Antwort trotzdem.</b>
    /// </summary>
    /// <remarks>
    /// Getrennt geführt heißt nicht weggelassen: Was in die Ablage geht und was die Suche
    /// findet, ist <c>PlainText</c>, und der nimmt beide Listen.
    /// </remarks>
    [Fact]
    public void Der_Volltext_enthaelt_die_Antwort()
    {
        using var strom = new MemoryStream(Formular("/Tx", "Beitrag", "(Musterwert)"));
        var inhalt = new PdfPigTextReader().Read(strom);

        Assert.Contains("Musterwert", inhalt.PlainText, StringComparison.Ordinal);
    }

    /// <summary>
    /// <b>Die Antwort trägt eine Seite.</b>
    /// </summary>
    /// <remarks>
    /// Jeder übernommene Wert muss sagen können, woher er stammt — sonst steht er in der
    /// Übernahme ohne Herkunft da.
    /// </remarks>
    [Fact]
    public void Die_Antwort_traegt_ihre_Seite()
    {
        var zeilen = Gelesen(Formular("/Tx", "Beitrag", "(Musterwert)"));
        var zeile = Assert.Single(zeilen, z => z.Text.Contains("Musterwert", StringComparison.Ordinal));

        Assert.Equal(1, zeile.Page);
    }
}
