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

    // ── Ein Blatt, das auf dem Kopf stand ──────────────────────────────────────────────────

    /// <summary>Eine Tabelle aus lauter Wörtern, je eines je Zeile.</summary>
    private static string Woerter(params string[] woerter)
        => Kopf + "\n" + string.Join(
            "\n",
            woerter.Select((w, i) => Zeile(5, 1, 1, i + 1, 1, 10, 10 + (i * 30), 60, 20, w)));

    /// <summary>
    /// Gerader deutscher Text gilt nicht als verdreht.
    /// </summary>
    /// <remarks>
    /// <para>Die Gegenprobe zur Regel darunter, und die wichtigere von beiden: Schlüge sie
    /// auch hier an, liefe jedes Blatt zweimal durch Tesseract — und ein zweiter Lauf an einem
    /// geraden Blatt kann es nur verschlechtern.</para>
    /// <para><b>Mit <c>Quartal</c> und <c>System</c>, nicht ohne.</b> Deutscher Text hat
    /// vereinzelt <c>y</c> und <c>q</c>; ein Satz ganz ohne beide hielte auch die engste
    /// Schwelle aus und zeigte damit nichts. So steht die Quote knapp über null und die
    /// Prüfung wird rot, sobald die Schwelle zu eng gerät.</para>
    /// </remarks>
    [Fact]
    public void Gerader_Text_gilt_nicht_als_verdreht()
    {
        var erkannt = TesseractAusgabe.Lesen(Woerter(
            "Sehr", "geehrte", "Damen", "und", "Herren", "hiermit", "bestaetigen", "wir",
            "Ihnen", "den", "Eingang", "Ihrer", "Unterlagen", "zum", "Vertrag", "im",
            "laufenden", "Quartal", "sowie", "die", "Umstellung", "auf", "das", "System"));

        Assert.False(TesseractAusgabe.WirktVerdreht(erkannt));
    }

    /// <summary>
    /// Ein um 180 Grad gedrehtes Blatt wird erkannt.
    /// </summary>
    /// <remarks>
    /// Beim Drehen wird aus <c>h</c> ein <c>y</c> und aus <c>b</c> ein <c>q</c>. Tesseract
    /// liest das klaglos und meldet keinen Fehler — ohne diese Regel landete das Kauderwelsch
    /// als Text am Beleg, und der wäre über seinen Inhalt nie wieder zu finden.
    /// </remarks>
    [Fact]
    public void Ein_gedrehtes_Blatt_wird_erkannt()
    {
        var erkannt = TesseractAusgabe.Lesen(Woerter(
            "yq-stweadhzinupu", "Sarzıy", "qunsjy", "yqisop", "nuqey",
            "qyzuew", "Ta", "Sop", "yuqes", "EUIEr"));

        Assert.True(TesseractAusgabe.WirktVerdreht(erkannt));
    }

    /// <summary>
    /// Drei Zeichen entscheiden nichts.
    /// </summary>
    /// <remarks>
    /// Ein Fang aus einer Handvoll Buchstaben ergibt jede Quote, die man haben will — ein
    /// einziges <c>y</c> unter dreien sind drei Dutzend Prozent. Ohne Mindestfang liefe die
    /// Regel an fast leeren Blättern ständig an und schickte sie grundlos ein zweites Mal
    /// durch Tesseract.
    /// </remarks>
    [Fact]
    public void Ein_winziger_Fang_entscheidet_nichts()
    {
        var erkannt = TesseractAusgabe.Lesen(Woerter("yqy", "qyq"));

        Assert.False(TesseractAusgabe.WirktVerdreht(erkannt));
    }

    /// <summary>Ein Blatt ohne ein einziges Wort gilt nicht als verdreht.</summary>
    [Fact]
    public void Ein_leeres_Blatt_gilt_nicht_als_verdreht()
        => Assert.False(TesseractAusgabe.WirktVerdreht(TesseractAusgabe.Lesen(Kopf)));

    /// <summary>
    /// Zahlen und Zeichen zählen nicht mit.
    /// </summary>
    /// <remarks>
    /// <para>Sonst verdünnte eine Betragstabelle die Quote so weit, dass ein verdrehtes Blatt
    /// mit vielen Ziffern durchrutschte — und ein Beleg, der fast nur aus Zahlen besteht, ist
    /// genau der, bei dem niemand am Text merkt, dass er auf dem Kopf stand.</para>
    /// <para><b>Der Fang hier liegt knapp.</b> Über die Buchstaben gerechnet steht er gut
    /// über der Schwelle, über alle Zeichen gerechnet darunter — genau so entscheidet der
    /// Filter. Mit einem dichteren Kauderwelsch bliebe die Prüfung auch ohne ihn grün und
    /// bewiese nichts; nachgemessen, nicht geschätzt.</para>
    /// </remarks>
    [Fact]
    public void Nur_Buchstaben_zaehlen()
    {
        var mitZahlen = TesseractAusgabe.Lesen(Woerter(
            "1.234,56", "7.890,12", "3.456,78", "9.012,34", "5.678,90", "2.345,67", "8.901,23",
            "ypuejsuaßn", "qunsjieu", "ysnejuaw", "nuewnejsa", "sianuewne", "euiejsnuew",
            "jsnuewneu"));

        Assert.True(TesseractAusgabe.WirktVerdreht(mitZahlen));
    }

    /// <summary>
    /// Das Programm läuft ein zweites Mal, wenn der erste Fang verdreht wirkt.
    /// </summary>
    /// <remarks>
    /// <para>Am Verhalten ist das nicht zu sehen: Ein Programm, das den zweiten Lauf hat, und
    /// eines, das ihn nie auslöst, antworten bei jedem geraden Blatt gleich. Darum prüft diese
    /// Stelle den Quelltext — dieselbe Lage wie beim fehlenden Sammellauf des Lesers.</para>
    /// <para><b>Auf den Aufruf geprüft, nicht auf das Wort.</b> <c>--psm</c> steht auch im
    /// Kommentar darüber. Wer nur danach sucht, bleibt grün, nachdem der Schalter aus dem
    /// Aufruf verschwunden ist — beim Eichen ist genau das passiert.</para>
    /// <para>Und der erste Lauf bekommt keinen Seitenmodus mit: Liefe jedes Blatt mit
    /// Ausrichtungserkennung, dann wäre, was das an geraden Blättern anrichtet, nirgends
    /// gemessen.</para>
    /// </remarks>
    [Fact]
    public void Der_zweite_Lauf_haengt_an_der_Verdrehtheit()
    {
        var quelle = File.ReadAllText(Quelltext.Datei(
            "src", "FinanzApp.Texterkennung.Tesseract", "Program.cs"));

        Assert.Contains("ArgumentList.Add(\"--psm\")", quelle);
        Assert.Contains("WirktVerdreht", quelle);
        Assert.Contains("await Lesen(null)", quelle);
        Assert.Contains("await Lesen(\"1\")", quelle);
    }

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
