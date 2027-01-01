using FinanzApp.Api.Infrastructure;
using FinanzApp.Texterkennung.Tesseract;
using UglyToad.PdfPig;

namespace FinanzApp.Tests;

/// <summary>
/// Das durchsuchbare PDF aus einem fotografierten Blatt.
/// </summary>
/// <remarks>
/// <para>Worauf es ankommt: Text und Bild müssen zueinander stehen. Das Erkennungsprogramm
/// stellt die Wörter gerade und lässt das Bild liegen — wer beides ohne die Drehung
/// zusammenlegt, bekommt ein Blatt, auf dem jede Zeile quer zum Text steht. Gerade die quer
/// gehaltenen Aufnahmen sind der Grund für diese Klasse, also ist das kein Randfall.</para>
/// <para>Kein echtes Bild liegt hier: Das JPEG besteht nur aus seinem Kopf, das PNG ist ein
/// Farbverlauf von acht mal sechs Punkten.</para>
/// </remarks>
public sealed class SearchablePdfTests
{
    // ── Was hineingeht ───────────────────────────────────────────────────────

    /// <summary>
    /// Ein JPEG, das nur seinen Kopf hat.
    /// </summary>
    /// <remarks>
    /// PdfPig bettet JPEG unverändert ein und liest daraus allein die Maße — Bilddaten braucht
    /// es dafür nicht. Das trifft sich: Ein echtes Foto aus der Ablage dürfte hier nicht liegen.
    /// </remarks>
    private static byte[] Jpeg(int breite, int hoehe) =>
    [
        0xFF, 0xD8,                                     // Anfang
        0xFF, 0xC0, 0x00, 0x11, 0x08,                   // Rahmen, acht Bit je Kanal
        (byte)(hoehe >> 8), (byte)(hoehe & 0xFF),
        (byte)(breite >> 8), (byte)(breite & 0xFF),
        0x03,                                           // drei Kanäle
        0x01, 0x11, 0x00,
        0x02, 0x11, 0x01,
        0x03, 0x11, 0x01,
        0xFF, 0xD9,                                     // Ende
    ];

    /// <summary>Acht mal sechs Punkte Farbverlauf.</summary>
    private static byte[] Png() => Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAgAAAAGCAIAAABxZ0isAAAAmklEQVR42mNgkLeLrZm96+YPcbPQksmbLn7g"
        + "1/PN6V51kkHQwD+vd83pV5wa7mmtSw4/YlSwj6uds/sWg5JjQv28vXd+S1lGlE/beuWzkGFAft/aM68ZjIMK"
        + "J6w/95ZH2yuzY/mxpyzKTokN8/fd/cPgkty08MD9f7I20VUzd1z/JmoSXDRxw/l3vAwoNr5gV3NNaV508MF/"
        + "OQCMwkhxfjKfSwAAAABJRU5ErkJggg==");

    private static OcrResponse Antwort(int breite, int hoehe, int drehung, params OcrWord[] woerter)
        => new(true, null, breite, hoehe, "de", woerter, drehung);

    /// <summary>Zwei Zeilen eines geraden Blattes.</summary>
    /// <remarks>
    /// <b>Mit Umlaut, und das ist kein Beiwerk.</b> Die Vorlage war erst durchweg ASCII, und
    /// genau das ließ den Fehler durch, der am ersten echten Beleg zuschlug: Die vierzehn
    /// Grundschriften tragen kein „ü“, PdfPig bricht daran ab, und ein einziges solches
    /// Zeichen riß das ganze PDF mit. Sechsundzwanzig Prüfungen blieben grün. In einer
    /// deutschen Belegablage gibt es kaum ein Blatt ohne Umlaut.
    /// </remarks>
    private static readonly OcrWord[] Gerade =
    [
        new(1, "Bezüge", 100, 520, 300, 30),
        new(1, "45.678,90", 1600, 1820, 300, 30),
        new(2, "Lohnsteuer", 100, 440, 400, 30),
        new(2, "7.654,32", 1600, 1800, 400, 30),
    ];

    // ── Die Seite ──────────────────────────────────────────────────────────────

    [Fact]
    public void Aus_einem_Bild_wird_ein_Blatt()
    {
        var ergebnis = SearchablePdf.Build(Jpeg(2000, 1000), Antwort(2000, 1000, 0, Gerade));

        Assert.True(ergebnis.Ok);
        Assert.Equal(4, ergebnis.Words);
        Assert.Equal(0, ergebnis.Skipped);

        using var pdf = PdfDocument.Open(ergebnis.Bytes!);
        Assert.Equal(1, pdf.NumberOfPages);
    }

    /// <summary>
    /// Die Seite passt auf A4.
    /// </summary>
    /// <remarks>
    /// Punkt für Bildpunkt gerechnet wäre eine Handyaufnahme ein Blatt von gut einem Meter
    /// Kantenlänge — zu sehen erst, wenn es jemand zu drucken versucht.
    /// </remarks>
    [Theory]
    [InlineData(2000, 1000)]
    [InlineData(1000, 2000)]
    [InlineData(3024, 4032)]
    public void Die_Seite_passt_auf_A4(int breite, int hoehe)
    {
        var ergebnis = SearchablePdf.Build(Jpeg(breite, hoehe), Antwort(breite, hoehe, 0, Gerade));

        using var pdf = PdfDocument.Open(ergebnis.Bytes!);
        var seite = pdf.GetPage(1);

        var lang = Math.Max(seite.Width, seite.Height);
        var kurz = Math.Min(seite.Width, seite.Height);

        // Beide Kanten gegen die lange zu prüfen reicht nicht: Ein Blatt von 631 auf 842 bestünde
        // das und passte doch nicht. Die kurze Kante ist die, an der es scheitert.
        Assert.True(lang <= 842.5, $"zu lang: {lang:F0}");
        Assert.True(kurz <= 595.5, $"zu breit für A4: {kurz:F0}");
        Assert.True(lang > 595, $"kleiner als nötig: {lang:F0}");
    }

    /// <summary>Das Seitenverhältnis des Bildes bleibt, wie es war.</summary>
    /// <remarks>Ein gestauchtes Blatt wäre schlimmer als ein großes.</remarks>
    [Fact]
    public void Das_Blatt_wird_nicht_gestaucht()
    {
        var ergebnis = SearchablePdf.Build(Jpeg(3024, 4032), Antwort(3024, 4032, 0, Gerade));

        using var pdf = PdfDocument.Open(ergebnis.Bytes!);
        var seite = pdf.GetPage(1);

        Assert.Equal(3024d / 4032d, seite.Width / seite.Height, 3);
    }

    // ── Der Text ───────────────────────────────────────────────────────────────

    /// <summary>Jedes erkannte Wort steht im Blatt.</summary>
    [Fact]
    public void Der_erkannte_Text_steht_im_Blatt()
    {
        var ergebnis = SearchablePdf.Build(Jpeg(2000, 1000), Antwort(2000, 1000, 0, Gerade));

        using var pdf = PdfDocument.Open(ergebnis.Bytes!);
        var text = pdf.GetPage(1).Text;

        foreach (var wort in Gerade)
        {
            Assert.Contains(wort.Text, text, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Der Text ist da und doch nicht zu sehen.
    /// </summary>
    /// <remarks>
    /// Das ist der ganze Kunstgriff. Stünde die Schrift sichtbar darin, läge das Erkannte als
    /// Kauderwelsch über dem Foto — niemand könnte das Blatt mehr lesen.
    /// </remarks>
    [Fact]
    public void Die_Schrift_ist_unsichtbar()
    {
        var ergebnis = SearchablePdf.Build(Jpeg(2000, 1000), Antwort(2000, 1000, 0, Gerade));

        using var pdf = PdfDocument.Open(ergebnis.Bytes!);
        var buchstaben = pdf.GetPage(1).Letters;

        Assert.NotEmpty(buchstaben);
        Assert.All(buchstaben, b => Assert.Equal(
            UglyToad.PdfPig.Core.TextRenderingMode.Neither, b.RenderingMode));
    }

    // ── Die Drehung ──────────────────────────────────────────────────────────

    /// <summary>
    /// Das fertige Blatt braucht keine Drehung mehr — auch das quer fotografierte nicht.
    /// </summary>
    /// <remarks>
    /// Der naheliegende Weg wäre <c>/Rotate</c> gewesen. Er dreht aber die Schrift mit, und die
    /// liefe danach senkrecht über das Blatt. Hier wird stattdessen das Bild gedreht, und die
    /// Seite steht von vornherein gerade. Ein Anzeigeprogramm, das <c>/Rotate</c> übergeht — es
    /// gibt solche —, zeigt dieses Blatt trotzdem richtig.
    /// </remarks>
    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(270)]
    public void Das_Blatt_braucht_keine_Drehung(int drehung)
    {
        var ergebnis = SearchablePdf.Build(Bildmasse(drehung), Antwort(2000, 1000, drehung, Gerade));

        using var pdf = PdfDocument.Open(ergebnis.Bytes!);
        Assert.Equal(0, pdf.GetPage(1).Rotation.Value);
    }

    /// <summary>
    /// Das Bild deckt die Seite, gleich wie es aufgenommen wurde.
    /// </summary>
    /// <remarks>
    /// <para>Das ist die Probe auf die Drehung selbst. Ein quer aufgenommenes Blatt ist hoch und
    /// schmal, die Seite breit und flach. Ohne Kippung ragte das Bild oben hinaus und ließe
    /// rechts eine leere Fläche — ein halb abgeschnittenes Schreiben, und niemand sähe, dass
    /// der fehlende Teil je da war.</para>
    /// <para>Geprüft wird an der Lage, die ein Leser im fertigen PDF findet, nicht an der
    /// Rechnung, die sie erzeugt hat.</para>
    /// </remarks>
    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(270)]
    public void Das_Bild_deckt_die_Seite(int drehung)
    {
        var ergebnis = SearchablePdf.Build(Bildmasse(drehung), Antwort(2000, 1000, drehung, Gerade));

        using var pdf = PdfDocument.Open(ergebnis.Bytes!);
        var seite = pdf.GetPage(1);
        var flaeche = Assert.Single(seite.GetImages()).Bounds;

        // Über die vier Ecken gerechnet und nicht über Links und Unten: Bei einem gedrehten
        // Bild gibt der Leser sie in anderer Reihenfolge zurück, und „Links“ trägt dann die
        // größere Zahl. Die Hülle ist von der Benennung unabhängig.
        var ecken = new[] { flaeche.BottomLeft, flaeche.TopLeft, flaeche.TopRight, flaeche.BottomRight };

        Assert.Equal(0, ecken.Min(e => e.X), 1);
        Assert.Equal(0, ecken.Min(e => e.Y), 1);
        Assert.Equal(seite.Width, ecken.Max(e => e.X), 1);
        Assert.Equal(seite.Height, ecken.Max(e => e.Y), 1);
    }

    /// <summary>
    /// Das Bild liegt richtig herum und nicht nur irgendwie auf der Seite.
    /// </summary>
    /// <remarks>
    /// <para><b>Warum die Deckung allein nicht reicht.</b> Zeichnete man ein quer aufgenommenes
    /// Blatt ohne jede Drehung in dieselbe Fläche, deckte es die Seite genauso — nur wäre es
    /// dabei plattgequetscht. Zwei vertauschte Drehungen deckten sie ebenfalls, nur gespiegelt.
    /// Beides blieb unbemerkt, solange nur die Hülle gemessen wurde.</para>
    /// <para>Deshalb wird hier geprüft, wo die <em>eigene</em> Ecke des Bildes landet: bei einem
    /// geraden Blatt unten links, bei einem nach links gekippten oben links, bei einem nach
    /// rechts gekippten unten rechts. Drei verschiedene Punkte, und kein Fehlgriff trifft
    /// zufällig den richtigen.</para>
    /// </remarks>
    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(270)]
    public void Das_Bild_liegt_richtig_herum(int drehung)
    {
        var ergebnis = SearchablePdf.Build(Bildmasse(drehung), Antwort(2000, 1000, drehung, Gerade));

        using var pdf = PdfDocument.Open(ergebnis.Bytes!);
        var seite = pdf.GetPage(1);
        var unten = Assert.Single(seite.GetImages()).Bounds.BottomLeft;

        var (x, y) = drehung switch
        {
            90 => (0d, seite.Height),
            270 => (seite.Width, 0d),
            _ => (0d, 0d),
        };

        Assert.Equal(x, unten.X, 1);
        Assert.Equal(y, unten.Y, 1);
    }

    /// <summary>Das Foto zu einem geraden Blatt von zweitausend auf tausend.</summary>
    /// <remarks>Quer gehalten liegt dasselbe Blatt hochkant im Bild.</remarks>
    private static byte[] Bildmasse(int drehung)
        => drehung is 90 or 270 ? Jpeg(1000, 2000) : Jpeg(2000, 1000);

    /// <summary>
    /// Ein quer fotografiertes Blatt steht hinterher so da, wie die Wörter es meinen.
    /// </summary>
    /// <remarks>
    /// <para>Im Foto liegt das Blatt hoch: tausend breit, zweitausend hoch. Das Schreiben selbst
    /// ist quer — die Erkennung meldet es so. Nach der Drehung muss die angezeigte Seite dem
    /// Schreiben folgen und nicht dem Foto, sonst hätte die ganze Drehung nichts bewirkt.</para>
    /// <para>Dass die Seite selbst im Rahmen des Bildes aufgespannt wird, ist davon unberührt:
    /// Sie muss es, damit das Foto hineinpasst. Das Anzeigeprogramm dreht sie danach.</para>
    /// </remarks>
    [Fact]
    public void Das_gedrehte_Blatt_folgt_den_Woertern()
    {
        var ergebnis = SearchablePdf.Build(Jpeg(1000, 2000), Antwort(2000, 1000, 90, Gerade));

        using var pdf = PdfDocument.Open(ergebnis.Bytes!);
        var seite = pdf.GetPage(1);

        Assert.True(seite.Width > seite.Height, $"steht hochkant: {seite.Width} × {seite.Height}");
        Assert.Equal(2000d / 1000d, seite.Width / seite.Height, 3);
    }

    // ── Die Rundreise ─────────────────────────────────────────────────────

    /// <summary>Ein quer liegendes Blatt, wie die Erkennung die Kästen meldet.</summary>
    /// <remarks>
    /// Die Wörter einer Zeile stehen im Bild untereinander, und jedes ist schmal und hoch statt
    /// breit und niedrig. Genau daran erkennt <c>Lage</c> die Kippung.
    /// </remarks>
    private static Erkanntes ImBild(bool nachOben)
    {
        var woerter = new List<Wort>();

        foreach (var (zeile, links) in new[] { (1, 700), (2, 500) })
        {
            for (var n = 0; n < 4; n++)
            {
                // Nach oben lesend: Das spätere Wort steht höher im Bild.
                var oben = nachOben ? 1500 - (n * 300) : 300 + (n * 300);

                woerter.Add(new Wort(zeile, $"Wort{zeile}{n}", links, links + 40, oben, 250));
            }
        }

        return new Erkanntes(1000, 2000, woerter);
    }

    /// <summary>
    /// Gedreht und wieder zurück steht jedes Wort da, wo es im Foto stand.
    /// </summary>
    /// <remarks>
    /// <para>Die Rundreise durch beide Seiten: Das Erkennungsprogramm stellt die Kästen gerade,
    /// der PDF-Erzeuger rechnet sie in den Bildrahmen zurück, und das Anzeigeprogramm dreht die
    /// Seite wieder gerade. Stimmt eine der drei Abbildungen nicht, liegt der Text neben dem
    /// Blatt — und niemand sieht es, weil er unsichtbar ist.</para>
    /// <para><b>Warum hier die geraden Kästen stehen und nicht die aus dem Foto.</b> Ein Leser
    /// gibt die Seite bereits gedreht zurück; er rechnet also die letzte der drei Abbildungen
    /// heraus. Zurück bleiben die ersten beiden, und die müssen einander aufheben: Was gerade
    /// hineingeht, muss gerade wieder herauskommen. Eine falsche Rückrechnung fällt dadurch
    /// nicht etwa weniger auf, sondern genauso — sie verschiebt das Wort.</para>
    /// <para>Geprüft wird am fertigen PDF und nicht an der Rechnung: Was zählt, ist die Stelle,
    /// an der ein Anzeigeprogramm den Buchstaben findet.</para>
    /// </remarks>
    [Theory]
    [InlineData(true, 90)]
    [InlineData(false, 270)]
    public void Gedreht_und_zurueck_steht_das_Wort_am_Platz(bool nachOben, int erwarteteDrehung)
    {
        var imBild = ImBild(nachOben);
        var gerade = TesseractAusgabe.Geradestellen(imBild);

        Assert.Equal(erwarteteDrehung, gerade.Drehung);

        var antwort = Antwort(
            gerade.Breite, gerade.Hoehe, gerade.Drehung,
            [.. gerade.Woerter.Select(w => new OcrWord(w.Zeile, w.Text, w.Links, w.Rechts, w.Oben, w.Hoehe))]);

        var ergebnis = SearchablePdf.Build(Jpeg(imBild.Breite, imBild.Hoehe), antwort);

        Assert.True(ergebnis.Ok);
        Assert.Equal(imBild.Woerter.Count, ergebnis.Words);

        using var pdf = PdfDocument.Open(ergebnis.Bytes!);
        var seite = pdf.GetPage(1);
        var mass = seite.Width / gerade.Breite;

        foreach (var wort in gerade.Woerter)
        {
            var anfang = AnfangVon(seite, wort.Text);

            Assert.Equal(wort.Links * mass, anfang.StartBaseLine.X, 1);
            Assert.Equal((gerade.Hoehe - (wort.Oben + wort.Hoehe)) * mass, anfang.StartBaseLine.Y, 1);
        }
    }

    /// <summary>Der erste Buchstabe eines Wortes auf der Seite.</summary>
    private static UglyToad.PdfPig.Content.Letter AnfangVon(
        UglyToad.PdfPig.Content.Page seite, string wort)
    {
        for (var i = 0; i + wort.Length <= seite.Letters.Count; i++)
        {
            var passt = true;

            for (var n = 0; n < wort.Length && passt; n++)
            {
                passt = seite.Letters[i + n].Value == wort[n].ToString();
            }

            if (passt)
            {
                return seite.Letters[i];
            }
        }

        throw new Xunit.Sdk.XunitException($"Das Wort steht nicht im Blatt: {wort}");
    }

    // ── Was nicht geht ───────────────────────────────────────────────────

    /// <summary>
    /// Ein PNG geht auch.
    /// </summary>
    /// <remarks>
    /// Der zweite Zweig der Einbettung. Würde nur JPEG geprüft, bliebe die Hälfte der Regel
    /// ungemessen — und ein Bildschirmfoto ist in dieser Ablage kein seltener Gast.
    /// </remarks>
    [Fact]
    public void Ein_PNG_geht_auch()
    {
        var ergebnis = SearchablePdf.Build(Png(), Antwort(8, 6, 0, Gerade));

        Assert.True(ergebnis.Ok, $"abgelehnt: {ergebnis.Refusal}");

        using var pdf = PdfDocument.Open(ergebnis.Bytes!);
        Assert.Equal(1, pdf.NumberOfPages);
    }

    /// <summary>
    /// Ein Format, das sich nicht einbetten lässt, wird abgelehnt — mit Grund.
    /// </summary>
    /// <remarks>
    /// Die Anwendung nimmt acht Bildformate an; in eine Seite legen lassen sich unverändert nur
    /// zwei. Wer ein HEIC-Foto schickt, soll das erfahren und nicht ein leeres Blatt bekommen.
    /// </remarks>
    [Fact]
    public void Ein_fremdes_Format_wird_abgelehnt()
    {
        var ergebnis = SearchablePdf.Build([0x47, 0x49, 0x46, 0x38], Antwort(100, 100, 0, Gerade));

        Assert.False(ergebnis.Ok);
        Assert.Equal(SearchablePdfRefusal.Encoding, ergebnis.Refusal);
    }

    [Fact]
    public void Ohne_Woerter_entsteht_nichts()
    {
        var ergebnis = SearchablePdf.Build(Jpeg(2000, 1000), Antwort(2000, 1000, 0));

        Assert.False(ergebnis.Ok);
        Assert.Equal(SearchablePdfRefusal.NoWords, ergebnis.Refusal);
    }

    [Fact]
    public void Ohne_Masse_entsteht_nichts()
    {
        var ergebnis = SearchablePdf.Build(Jpeg(2000, 1000), Antwort(0, 0, 0, Gerade));

        Assert.False(ergebnis.Ok);
        Assert.Equal(SearchablePdfRefusal.NoSize, ergebnis.Refusal);
    }

    /// <summary>
    /// Ein Kasten ohne Breite wird übergangen, und das wird gezählt.
    /// </summary>
    /// <remarks>
    /// Still ausfallen dürfte er nicht: Am Ende stünde eine Textebene mit Löchern da, die
    /// niemand sieht und in der eine Suche grundlos nichts findet.
    /// </remarks>
    [Fact]
    public void Ein_Kasten_ohne_Breite_wird_gezaehlt()
    {
        var ergebnis = SearchablePdf.Build(
            Jpeg(2000, 1000),
            Antwort(2000, 1000, 0,
                new OcrWord(1, "Lohnsteuer", 100, 440, 400, 30),
                new OcrWord(1, ".", 500, 500, 400, 30)));

        Assert.True(ergebnis.Ok);
        Assert.Equal(1, ergebnis.Words);
        Assert.Equal(1, ergebnis.Skipped);
    }

    /// <summary>
    /// Ein Zeichen, das die Schrift nicht trägt, reißt das Blatt nicht mit.
    /// </summary>
    /// <remarks>
    /// <para><b>Genau das geschah am ersten echten Beleg.</b> Die Abfangliste war eng gefaßt,
    /// PdfPig warf eine Art, die nicht darin stand, und aus einem einzigen Zeichen wurde ein
    /// Foto ohne PDF — stumm, denn die Einlieferung lief weiter.</para>
    /// <para>Was das Wort kostet, ist das Wort. Was es nicht kosten darf, ist das Blatt: Ein
    /// verrauschter Rand liefert regelmäßig Einzelstücke aus fremden Alphabeten, und ein Beleg
    /// mit tausend Zeilen hätte sonst wegen einer davon keine Textebene.</para>
    /// </remarks>
    [Fact]
    public void Ein_unmoegliches_Zeichen_uebergeht_nur_sein_Wort()
    {
        var ergebnis = SearchablePdf.Build(
            Jpeg(2000, 1000),
            Antwort(2000, 1000, 0,
                new OcrWord(1, "Bezüge", 100, 440, 300, 30),
                new OcrWord(1, "漢字", 500, 700, 400, 30),
                new OcrWord(1, "Abzüge", 800, 1100, 500, 30)));

        Assert.True(ergebnis.Ok);
        Assert.Equal(2, ergebnis.Words);
        Assert.Equal(1, ergebnis.Skipped);

        // Das Blatt muss sich danach noch öffnen lassen, und die übrigen Wörter müssen
        // darin stehen: Ein PDF, das zwar entsteht und dann zerrissen ist, wäre schlimmer
        // als gar keines.
        using var pdf = PdfDocument.Open(ergebnis.Bytes!);
        var text = pdf.GetPage(1).Text;

        Assert.Contains("Bezüge", text, StringComparison.Ordinal);
        Assert.Contains("Abzüge", text, StringComparison.Ordinal);
    }

    /// <summary>Ein leeres Wort zählt ebenso wenig mit.</summary>
    [Fact]
    public void Ein_leeres_Wort_wird_gezaehlt()
    {
        var ergebnis = SearchablePdf.Build(
            Jpeg(2000, 1000),
            Antwort(2000, 1000, 0,
                new OcrWord(1, "Lohnsteuer", 100, 440, 400, 30),
                new OcrWord(1, "   ", 500, 700, 400, 30)));

        Assert.Equal(1, ergebnis.Words);
        Assert.Equal(1, ergebnis.Skipped);
    }
}
