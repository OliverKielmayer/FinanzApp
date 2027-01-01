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
    /// Der erste Lauf bekommt die Ausrichtungserkennung mit.
    /// </summary>
    /// <remarks>
    /// <para>Am Verhalten ist das nicht zu sehen: Ob der Seitenmodus im ersten oder im zweiten
    /// Lauf steht, antworten beide Fassungen bei jedem geraden Blatt gleich. Darum prüft diese
    /// Stelle den Quelltext — dieselbe Lage wie beim fehlenden Sammellauf des Lesers.</para>
    /// <para><b>Auf den Aufruf geprüft, nicht auf das Wort.</b> <c>--psm</c> steht auch im
    /// Kommentar darüber. Wer nur danach sucht, bleibt grün, nachdem der Schalter aus dem
    /// Aufruf verschwunden ist — beim Eichen ist genau das passiert.</para>
    /// <para><b>Die Reihenfolge ist der ganze Punkt.</b> Solange der Seitenmodus erst im
    /// zweiten Lauf kam, entschied die Regel darunter, ob er überhaupt lief — und die sieht
    /// ein quer liegendes Blatt nicht. Eine Prüfung, die nur beide Aufrufe zählt, bliebe beim
    /// Zurücktauschen grün; nachgemessen gegen die alte Fassung, und dagegen wird sie rot.</para>
    /// </remarks>
    [Fact]
    public void Der_erste_Lauf_bekommt_die_Ausrichtungserkennung()
    {
        var quelle = File.ReadAllText(Quelltext.Datei(
            "src", "FinanzApp.Texterkennung.Tesseract", "Program.cs"));

        Assert.Contains("ArgumentList.Add(\"--psm\")", quelle);

        var mitAusrichtung = quelle.IndexOf("await Lesen(\"1\")", StringComparison.Ordinal);
        var ohneAusrichtung = quelle.IndexOf("await Lesen(null)", StringComparison.Ordinal);

        Assert.True(mitAusrichtung >= 0, "Der Lauf mit Ausrichtungserkennung fehlt.");
        Assert.True(ohneAusrichtung >= 0, "Der Lauf ohne Seitenmodus fehlt.");
        Assert.True(
            mitAusrichtung < ohneAusrichtung,
            "Die Ausrichtungserkennung gehört in den ERSTEN Lauf — sonst entscheidet die "
            + "Verdrehtheitsregel darüber, und die sieht ein quer liegendes Blatt nicht.");
    }

    /// <summary>
    /// Der Lauf ohne Seitenmodus bleibt als Rückfall stehen.
    /// </summary>
    /// <remarks>
    /// Die Ausrichtungserkennung hängt an einer eigenen Datendatei, und die kommt aus einem
    /// eigenen Paket. Fällt sie weg, scheitert jeder Lauf mit <c>--psm 1</c> — und seit er der
    /// erste ist, hängt daran nicht mehr ein verdrehtes Blatt, sondern jeder Beleg überhaupt.
    /// Ohne diesen Rückfall bekäme nach einer Paketänderung keiner mehr Text, und am Verhalten
    /// wäre nicht zu sehen, warum.
    /// </remarks>
    [Fact]
    public void Ohne_Ausrichtungserkennung_bleibt_der_gewohnte_Lauf()
    {
        var quelle = File.ReadAllText(Quelltext.Datei(
            "src", "FinanzApp.Texterkennung.Tesseract", "Program.cs"));

        Assert.Contains("await Lesen(null)", quelle);
        Assert.Contains("WirktVerdreht", quelle);
    }

    // ── Ein Blatt, das quer lag ───────────────────────────────────────────────────────────

    /// <summary>Ein Wort auf der aufrechten Seite — so, wie es nachher dastehen soll.</summary>
    private sealed record Platz(int Zeile, string Text, int Links, int Oben, int Breite, int Hoehe);

    /// <summary>Wie das Blatt beim Fotografieren lag.</summary>
    private enum Kippung
    {
        Keine,

        /// <summary>Auf der linken Seite: Die Leserichtung läuft im Bild nach oben.</summary>
        Links,

        /// <summary>Auf der rechten Seite: Die Leserichtung läuft im Bild nach unten.</summary>
        Rechts,
    }

    /// <summary>
    /// Baut die Tabelle, die Tesseract für eine so gekippte Seite ausgäbe.
    /// </summary>
    /// <remarks>
    /// <para>Mit Ausrichtungserkennung liest Tesseract den Text richtig und gibt die Wörter in
    /// Lesereihenfolge aus — die <em>Kästen</em> aber im ursprünglichen Bild. Genau das wird
    /// hier nachgebaut: Die Seite wird in den Bildrahmen zurückgedreht, die Reihenfolge der
    /// Wörter bleibt.</para>
    /// <para>Das ist die Umkehrung dessen, was geprüft wird. Deshalb ist die Prüfung eine
    /// Rundreise: Was hier hineingedreht wird, muss genauso wieder herauskommen.</para>
    /// </remarks>
    private static string AlsTabelle(
        IReadOnlyList<Platz> seite, int seiteBreit, int seiteHoch, Kippung kippung)
    {
        var zeilen = new List<string> { Kopf };

        var (bildBreit, bildHoch) = kippung == Kippung.Keine
            ? (seiteBreit, seiteHoch)
            : (seiteHoch, seiteBreit);

        zeilen.Add(Zeile(1, 0, 0, 0, 0, 0, 0, bildBreit, bildHoch, string.Empty));

        var nummern = new Dictionary<int, int>();

        foreach (var p in seite)
        {
            nummern[p.Zeile] = nummern.GetValueOrDefault(p.Zeile) + 1;

            var (links, oben, breite, hoehe) = kippung switch
            {
                Kippung.Links =>
                    (p.Oben, seiteBreit - (p.Links + p.Breite), p.Hoehe, p.Breite),
                Kippung.Rechts =>
                    (seiteHoch - (p.Oben + p.Hoehe), p.Links, p.Hoehe, p.Breite),
                _ => (p.Links, p.Oben, p.Breite, p.Hoehe),
            };

            zeilen.Add(Zeile(5, 1, 1, p.Zeile, nummern[p.Zeile], links, oben, breite, hoehe, p.Text));
        }

        return string.Join("\n", zeilen);
    }

    /// <summary>Ein Formular mit zwei Zeilen: Beschriftung links, Wert rechts.</summary>
    private static readonly Platz[] Formular =
    [
        new(1, "Bruttoarbeitslohn", 100, 300, 420, 30),
        new(1, "einschl.", 540, 300, 180, 30),
        new(1, "Sachbezüge", 740, 300, 250, 30),
        new(1, "45.678,90", 1600, 300, 220, 30),
        new(2, "Einbehaltene", 100, 400, 300, 30),
        new(2, "Lohnsteuer", 420, 400, 240, 30),
        new(2, "von", 680, 400, 90, 30),
        new(2, "7.654,32", 1600, 400, 200, 30),
    ];

    /// <summary>Ein gerades Blatt wird nicht angefasst.</summary>
    /// <remarks>
    /// Die wichtigere Hälfte der Regel: Griffe sie auch hier, dann drehte sie jeden heilen
    /// Scan in die Senkrechte — und aus einer Anwendung, die Fotos liest, würde eine, die
    /// keinen einzigen Beleg mehr versteht.
    /// </remarks>
    [Fact]
    public void Ein_gerades_Blatt_bleibt_unveraendert()
    {
        var erkannt = TesseractAusgabe.Lesen(AlsTabelle(Formular, 2000, 1000, Kippung.Keine));

        Assert.Equal(TesseractAusgabe.BoxOrientation.Upright, TesseractAusgabe.Lage(erkannt));
        Assert.Equal(2000, erkannt.Breite);
        Assert.Equal(1000, erkannt.Hoehe);

        var wert = erkannt.Woerter.Single(w => w.Text == "45.678,90");
        Assert.Equal(1600, wert.Links);
        Assert.Equal(300, wert.Oben);
    }

    /// <summary>
    /// Ein quer liegendes Blatt kommt aufrecht heraus — beide Seiten.
    /// </summary>
    /// <remarks>
    /// Die Rundreise: Das Formular wird in den Bildrahmen gekippt, durch die Erkennung
    /// geschickt und muss danach Kasten für Kasten wieder dastehen, wo es stand. Eine
    /// Abbildung, die das nicht leistet, schiebt Beschriftungen und Werte gegeneinander —
    /// und das merkt hinterher niemand mehr an der Zahl.
    /// </remarks>
    [Theory]
    [InlineData(Kippung.Links)]
    [InlineData(Kippung.Rechts)]
    private void Ein_quer_liegendes_Blatt_wird_geradegestellt(Kippung kippung)
    {
        var erkannt = TesseractAusgabe.Lesen(AlsTabelle(Formular, 2000, 1000, kippung));

        Assert.Equal(2000, erkannt.Breite);
        Assert.Equal(1000, erkannt.Hoehe);

        foreach (var p in Formular)
        {
            var wort = erkannt.Woerter.Single(w => w.Text == p.Text);

            Assert.Equal(p.Links, wort.Links);
            Assert.Equal(p.Links + p.Breite, wort.Rechts);
            Assert.Equal(p.Oben, wort.Oben);
            Assert.Equal(p.Hoehe, wort.Hoehe);
        }

        // Und danach steht es gerade: Ein zweiter Durchgang fände nichts mehr zu drehen.
        Assert.Equal(TesseractAusgabe.BoxOrientation.Upright, TesseractAusgabe.Lage(erkannt));
    }

    /// <summary>
    /// Nach dem Geradestellen steht der Wert wieder bei seiner Beschriftung.
    /// </summary>
    /// <remarks>
    /// <para>Das ist der Grund für den ganzen Schritt, und er liegt nicht in dieser Datei: Die
    /// Anwendung wirft die Zeilennummer der Erkennung weg und baut aus den <em>Kästen</em>
    /// eigene Zeilen — nach der Höhenmitte gruppiert, von links nach rechts sortiert. Erst
    /// dadurch liest sie ein Foto wie eine Textebene.</para>
    /// <para>Mit ungedrehten Kästen zerfällt dabei jede Zeile in so viele, wie sie Wörter hat,
    /// und keine Leseregel dieser Anwendung findet mehr eine Beschriftung neben ihrem Wert.
    /// Genau so lagen die beiden Handyaufnahmen, und genau so hätte der Seitenmodus allein
    /// nichts geholfen.</para>
    /// </remarks>
    [Theory]
    [InlineData(Kippung.Keine)]
    [InlineData(Kippung.Links)]
    [InlineData(Kippung.Rechts)]
    private void Beschriftung_und_Wert_stehen_danach_in_einer_Zeile(Kippung kippung)
    {
        var erkannt = TesseractAusgabe.Lesen(AlsTabelle(Formular, 2000, 1000, kippung));

        var woerter = OcrLayout.Words(
            [.. erkannt.Woerter.Select(w => new OcrWord(w.Zeile, w.Text, w.Links, w.Rechts, w.Oben, w.Hoehe))]);

        var zeilen = TextLayout.Lines(1, woerter).Select(z => z.Text).ToList();

        Assert.Contains(zeilen, z => z.Contains("Bruttoarbeitslohn") && z.Contains("45.678,90"));
        Assert.Contains(zeilen, z => z.Contains("Lohnsteuer") && z.Contains("7.654,32"));
    }

    /// <summary>
    /// Zwei Wörter untereinander entscheiden nichts.
    /// </summary>
    /// <remarks>
    /// In einer Tabelle steht eine Beschriftung ständig über ihrem Wert, und die Erkennung
    /// fasst die beiden gelegentlich zu einer Zeile zusammen. Entschiede eine solche Zeile
    /// über die Lage, drehte ein einziger Tabellenrest das ganze Blatt.
    /// </remarks>
    [Fact]
    public void Zwei_Woerter_untereinander_kippen_kein_Blatt()
    {
        Platz[] spalte =
        [
            new(1, "Betrag", 100, 100, 200, 30),
            new(1, "77,77", 100, 400, 200, 30),
        ];

        var erkannt = TesseractAusgabe.Lesen(AlsTabelle(spalte, 2000, 1000, Kippung.Keine));

        Assert.Equal(TesseractAusgabe.BoxOrientation.Upright, TesseractAusgabe.Lage(erkannt));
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
