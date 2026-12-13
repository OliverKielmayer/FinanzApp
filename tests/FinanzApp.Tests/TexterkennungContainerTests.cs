using FinanzApp.Api.Infrastructure;
using FinanzApp.Texterkennung.Tesseract;

namespace FinanzApp.Tests;

/// <summary>
/// Die Texterkennung des Containers.
/// </summary>
/// <remarks>
/// <para>Unter Windows liest die eingebaute Erkennung, im Container Tesseract. Zwei Programme,
/// ein Name, eine Antwortform — die Anwendung muss nicht wissen, welches davon neben ihr
/// liegt. Geprüft wird hier die Übersetzung von Tesseracts Tabelle in diese Form; dafür muss
/// Tesseract auf dem prüfenden Rechner nicht installiert sein.</para>
/// <para>Warum das zählt: Ohne Erkennung bekommt ein eingescanntes Blatt im Container gar
/// keinen Text. Ohne Text greift keine Leseregel, findet keine Suche und steht kein Datum vom
/// Blatt — der Beleg liegt da und ist nicht wiederzufinden.</para>
/// </remarks>
public sealed class TexterkennungContainerTests
{
    /// <summary>Die Spalten, die Tesseract ausgibt.</summary>
    private const string Kopf =
        "level\tpage_num\tblock_num\tpar_num\tline_num\tword_num\tleft\ttop\twidth\theight\tconf\ttext";

    private static string Zeile(
        int stufe, int block, int absatz, int zeile, int wort,
        int links, int oben, int breite, int hoehe, string text)
        => $"{stufe}\t1\t{block}\t{absatz}\t{zeile}\t{wort}\t{links}\t{oben}\t{breite}\t{hoehe}\t96\t{text}";

    [Fact]
    public void Die_Masse_des_Bildes_stehen_in_der_ersten_Zeile()
    {
        var erkannt = TesseractAusgabe.Lesen(
            $"{Kopf}\n{Zeile(1, 0, 0, 0, 0, 0, 0, 2480, 3508, "")}");

        Assert.Equal(2480, erkannt.Breite);
        Assert.Equal(3508, erkannt.Hoehe);
    }

    [Fact]
    public void Ein_Wort_bringt_seinen_Kasten_mit()
    {
        var erkannt = TesseractAusgabe.Lesen(
            $"{Kopf}\n{Zeile(5, 1, 1, 1, 1, 100, 200, 60, 20, "Rechnung")}");

        var wort = Assert.Single(erkannt.Woerter);
        Assert.Equal("Rechnung", wort.Text);
        Assert.Equal(100, wort.Links);
        Assert.Equal(160, wort.Rechts);
        Assert.Equal(200, wort.Oben);
        Assert.Equal(20, wort.Hoehe);
    }

    /// <summary>
    /// Zwei Absätze nebeneinander sind nicht eine Zeile.
    /// </summary>
    /// <remarks>
    /// Tesseract zählt die Zeile innerhalb ihres Absatzes und fängt in jedem Absatz wieder bei
    /// eins an. Die Anwendung gruppiert nach dieser Zahl, um Satzzeichen an ihre Nachbarn zu
    /// kleben. Gäbe man die Zahl weiter, wie sie dasteht, klebte ein Punkt aus der linken
    /// Spalte an eine Zahl aus der rechten — und aus zwei Spalten würde eine Zeile.
    /// </remarks>
    [Fact]
    public void Zwei_Abschnitte_teilen_sich_keine_Zeilennummer()
    {
        var erkannt = TesseractAusgabe.Lesen($"""
            {Kopf}
            {Zeile(5, 1, 1, 1, 1, 100, 200, 60, 20, "links")}
            {Zeile(5, 2, 1, 1, 1, 900, 200, 60, 20, "rechts")}
            """);

        Assert.Equal(2, erkannt.Woerter.Select(w => w.Zeile).Distinct().Count());
    }

    /// <summary>Dieselbe Zeile desselben Absatzes bleibt eine Zeile.</summary>
    [Fact]
    public void Woerter_einer_Zeile_bleiben_beisammen()
    {
        var erkannt = TesseractAusgabe.Lesen($"""
            {Kopf}
            {Zeile(5, 1, 1, 1, 1, 100, 200, 30, 20, "31")}
            {Zeile(5, 1, 1, 1, 2, 132, 200, 8, 20, ".")}
            {Zeile(5, 1, 1, 1, 3, 142, 200, 70, 20, "12.2025")}
            """);

        Assert.Single(erkannt.Woerter.Select(w => w.Zeile).Distinct());
    }

    /// <summary>Alles, was kein Wort ist, bleibt draußen.</summary>
    /// <remarks>
    /// Die Stufen eins bis vier beschreiben Seite, Block, Absatz und Zeile. Sie tragen Kästen,
    /// aber keinen Text; kämen sie mit, stünden leere Wörter zwischen den echten.
    /// </remarks>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Die_Gliederungszeilen_sind_keine_Woerter(int stufe)
    {
        var erkannt = TesseractAusgabe.Lesen(
            $"{Kopf}\n{Zeile(stufe, 1, 1, 1, 0, 100, 200, 60, 20, "")}");

        Assert.Empty(erkannt.Woerter);
    }

    [Fact]
    public void Ein_leeres_Wort_zaehlt_nicht()
    {
        var erkannt = TesseractAusgabe.Lesen(
            $"{Kopf}\n{Zeile(5, 1, 1, 1, 1, 100, 200, 60, 20, "   ")}");

        Assert.Empty(erkannt.Woerter);
    }

    /// <summary>
    /// Die Sprache des Papiers, in Tesseracts Schreibweise.
    /// </summary>
    /// <remarks>
    /// Die Anwendung führt die Sprache mit zwei Buchstaben, Tesseract will drei. Ohne
    /// Übersetzung fiele Tesseract auf Englisch zurück und verlöse deutsche Wörter, ohne es
    /// zu melden — es lieferte Text, nur den falschen.
    /// </remarks>
    [Theory]
    [InlineData("de", "deu")]
    [InlineData("DE", "deu")]
    [InlineData("en", "eng")]
    [InlineData("", "deu")]
    [InlineData(null, "deu")]
    public void Die_Sprache_wird_uebersetzt(string? zwei, string erwartet)
        => Assert.Equal(erwartet, TesseractAusgabe.Sprache(zwei));

    /// <summary>Wer drei Buchstaben einträgt, meint Tesseract und wird durchgelassen.</summary>
    [Fact]
    public void Eine_unbekannte_Sprache_geht_unveraendert_durch()
        => Assert.Equal("nld", TesseractAusgabe.Sprache("nld"));

    // ── Welches Programm die Anwendung neben sich findet ───────────────────────────────────

    /// <summary>
    /// Der Name ohne Endung wird gefunden — so heißt das Programm unter Linux.
    /// </summary>
    /// <remarks>
    /// Vorher suchte die Anwendung allein nach der .exe. Im Container lag das Programm also
    /// da und wurde nicht benutzt, und kein Scan bekam Text.
    /// </remarks>
    [Theory]
    [InlineData("FinanzApp.Texterkennung.exe")]
    [InlineData("FinanzApp.Texterkennung")]
    public void Beide_Namen_des_Erkennungsprogramms_werden_gefunden(string name)
    {
        var basis = Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(basis, OcrOptions.BundledFolder));
        var programm = Path.Combine(basis, OcrOptions.BundledFolder, name);

        try
        {
            File.WriteAllText(programm, string.Empty);
            Assert.Equal(programm, OcrOptions.BundledCommand(basis));
        }
        finally
        {
            Directory.Delete(basis, recursive: true);
        }
    }

    [Fact]
    public void Ohne_Programm_daneben_gibt_es_keinen_Befehl()
    {
        var basis = Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(basis, OcrOptions.BundledFolder));

        try
        {
            Assert.Null(OcrOptions.BundledCommand(basis));
        }
        finally
        {
            Directory.Delete(basis, recursive: true);
        }
    }
}
