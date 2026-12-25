using System.Text;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Ein abfotografierter Beleg: erkannt als Bild, gelesen oder ehrlich ungelesen.
/// </summary>
/// <remarks>
/// Die Erkennung selbst steckt in einem eigenen Programm und braucht Windows. Was hier geprüft
/// wird, ist alles davor und danach: wer welche Datei bekommt, was aus den erkannten Wörtern
/// wird, und was dasteht, wenn gar keine Erkennung eingerichtet ist.
/// </remarks>
public sealed class ImageTextTests
{
    // ── Welche Datei ist ein Bild ──────────────────────────────────────────────────────────

    [Theory]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, true)]                      // JPEG
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, true)]  // PNG
    [InlineData(new byte[] { 0x42, 0x4D, 0x36, 0x00 }, true)]                      // BMP
    [InlineData(new byte[] { 0x49, 0x49, 0x2A, 0x00 }, true)]                      // TIFF
    [InlineData(new byte[] { 0x25, 0x50, 0x44, 0x46 }, false)]                     // %PDF
    [InlineData(new byte[] { 0x3C, 0x3F, 0x78, 0x6D }, false)]                     // <?xm
    [InlineData(new byte[] { }, false)]
    public void Das_Format_steht_in_den_ersten_Bytes(byte[] kopf, bool bild)
        => Assert.Equal(bild, ImageFormats.LooksLikeImage(kopf));

    [Fact]
    public void Ein_RIFF_ist_nur_mit_WEBP_ein_Bild()
    {
        Assert.True(ImageFormats.LooksLikeImage("RIFF0000WEBP"u8));

        // Dieselben vier Anfangsbytes trägt eine WAV-Datei.
        Assert.False(ImageFormats.LooksLikeImage("RIFF0000WAVE"u8));
    }

    [Fact]
    public void Eine_HEIC_Aufnahme_vom_iPhone_gilt_als_Bild()
    {
        Assert.True(ImageFormats.LooksLikeImage("\0\0\0\u0018ftypheic"u8));
        Assert.False(ImageFormats.LooksLikeImage("\0\0\0\u0018ftypqt  "u8));
    }

    /// <summary>
    /// JPEG 2000, in seinen beiden Gestalten — und was ihm nur ähnlich sieht.
    /// </summary>
    /// <remarks>
    /// <para>Solange diese Kennung fehlte, reichte <c>Groesstes</c> die Rohbytes einer so
    /// kodierten Seite nicht weiter. PdfPig dekodiert JPEG 2000 nicht, also scheiterte der
    /// Weg über PNG, und die Rohbytes galten als „kein Bild“: Der Erkennung wurde nie etwas
    /// vorgelegt, und der Beleg kam mit leerem Text in die Ablage. Nicht die Erkennung lag
    /// daneben — sie lief gar nicht erst an.</para>
    /// <para>Je ein Gegenstück zu jeder Gestalt, denn beide Kennungen fangen mit etwas an,
    /// das für sich genommen nichts bedeutet: vier Nullbytes trägt jeder ISO-Behälter, und
    /// <c>FF 4F</c> ohne <c>FF 51</c> dahinter ist kein Codestrom.</para>
    /// </remarks>
    [Fact]
    public void Ein_JPEG_2000_gilt_als_Bild()
    {
        // Der Behälter: die Signaturbox „jP“ mit ihrer festen Länge und ihrem festen Inhalt.
        Assert.True(ImageFormats.LooksLikeImage(
            new byte[] { 0x00, 0x00, 0x00, 0x0C, 0x6A, 0x50, 0x20, 0x20, 0x0D, 0x0A, 0x87, 0x0A }));

        // Dieselbe Box, aber ohne ihren Inhalt — ein beliebiger Behälter.
        Assert.False(ImageFormats.LooksLikeImage(
            new byte[] { 0x00, 0x00, 0x00, 0x0C, 0x6A, 0x50, 0x20, 0x20, 0x00, 0x00, 0x00, 0x00 }));

        // Der nackte Codestrom: SOC, unmittelbar gefolgt von SIZ.
        Assert.True(ImageFormats.LooksLikeImage(new byte[] { 0xFF, 0x4F, 0xFF, 0x51, 0x00, 0x29 }));

        // SOC allein sagt nichts.
        Assert.False(ImageFormats.LooksLikeImage(new byte[] { 0xFF, 0x4F, 0x00, 0x00 }));
    }

    /// <summary>
    /// Die Endung entscheidet nicht.
    /// </summary>
    /// <remarks>
    /// Eine Handyaufnahme, die jemand „Beleg.pdf“ genannt hat, liefe sonst in den PDF-Leser und
    /// käme als „ließ sich nicht als PDF lesen“ zurück — über eine Datei, die bestens lesbar ist.
    /// </remarks>
    [Fact]
    public void Ein_falsch_benanntes_Bild_geht_trotzdem_zur_Erkennung()
    {
        using var jpeg = new MemoryStream([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10]);

        var inhalt = Reader(befehl: string.Empty).Read(jpeg);

        Assert.Equal(TextSource.Image, inhalt.Source);
    }

    [Fact]
    public void Ein_PDF_geht_weiter_an_den_PDF_Leser()
    {
        using var pdf = new MemoryStream(Encoding.ASCII.GetBytes("%PDF-1.4 kaputt"));

        var inhalt = Reader(befehl: string.Empty).Read(pdf);

        Assert.Equal(TextSource.PdfTextLayer, inhalt.Source);
        Assert.Equal("die Datei ließ sich nicht als PDF lesen", inhalt.Note);
    }

    // ── Der dritte Weg: Text, der einfach dasteht ─────────────────────────────────

    /// <summary>
    /// Eine Tabelle in Windows-1252 wird gelesen, Umlaute und Eurozeichen inbegriffen.
    /// </summary>
    /// <remarks>
    /// Die echte Vermögensübersicht kommt so: kein Bild, kein PDF, und bis hierher deshalb
    /// „nicht zu lesen“ — obwohl ihr Inhalt offen auf der Platte steht. Das Eurozeichen ist dabei
    /// die Probe auf den Zeichensatz: In Latin-1 ist <c>0x80</c> ein Steuerzeichen, erst
    /// Windows-1252 macht ein € daraus.
    /// </remarks>
    [Fact]
    public void Eine_Tabelle_in_Windows_1252_wird_gelesen()
    {
        using var csv = new MemoryStream(
        [
            .. Encoding.Latin1.GetBytes("Kategorie;Stand\nVermögen;1.234,00 "),
            0x80,
        ]);

        var inhalt = Reader(befehl: string.Empty).Read(csv);

        Assert.Equal(TextSource.Text, inhalt.Source);
        Assert.Equal("Text, wie er in der Datei steht", inhalt.Note);
        Assert.Equal(
            ["Kategorie;Stand", "Vermögen;1.234,00 €"],
            inhalt.Lines.Select(z => z.Text));
    }

    /// <summary>
    /// Die Bytemarke am Anfang ist eine Angabe über die Datei, kein Zeichen darin.
    /// </summary>
    /// <remarks>
    /// Bliebe sie stehen, trüge das erste Wort jedes Belegs ein unsichtbares Zeichen vorneweg
    /// — und keine Suche nach diesem Wort fände ihn.
    /// </remarks>
    [Fact]
    public void Eine_Bytemarke_ist_kein_Zeichen_im_Text()
    {
        using var txt = new MemoryStream(
            [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes("Grüße")]);

        var inhalt = Reader(befehl: string.Empty).Read(txt);

        Assert.Equal(TextSource.Text, inhalt.Source);
        Assert.Equal("Grüße", Assert.Single(inhalt.Lines).Text);
    }

    /// <summary>
    /// Viele Steuerzeichen sind keine Eigenart mehr, sondern die Beschaffenheit.
    /// </summary>
    /// <remarks>
    /// Kein einziges Nullbyte steht hier drin — die Schranke daneben griffe also nicht. Was
    /// entscheidet, ist das Maß: sechs Steuerzeichen auf acht Bytes. Ohne diese Zählung stünde
    /// der Inhalt eines Umschlags als „Text“ in der Ablage.
    /// </remarks>
    [Fact]
    public void Viele_Steuerzeichen_sind_keine_Eigenart_mehr()
    {
        using var binaer = new MemoryStream([0x50, 0x4B, 0x03, 0x04, 0x14, 0x08, 0x08, 0x01]);

        var inhalt = Reader(befehl: string.Empty).Read(binaer);

        Assert.Equal(TextSource.PdfTextLayer, inhalt.Source);
        Assert.Equal("die Datei ließ sich nicht als PDF lesen", inhalt.Note);
    }

    /// <summary>
    /// Ein einziges Nullbyte reicht — anders als ein Steuerzeichen.
    /// </summary>
    /// <remarks>
    /// Der Unterschied zum <c>0x1A</c> nebenan: Ein Steuerzeichen ist eine Eigenart, ein
    /// Nullbyte eine Beschaffenheit. Hier stehen fünfzehn lesbare Zeichen und genau ein
    /// Nullbyte — nach dem Maß allein ginge das als Tabelle durch. Ein UTF-16-Text, der so
    /// gelesen als Gestammel in der Ablage stünde, besteht zur Hälfte daraus.
    /// </remarks>
    [Fact]
    public void Ein_einziges_Nullbyte_reicht_fuer_binaer()
    {
        using var binaer = new MemoryStream(
            [.. Encoding.ASCII.GetBytes("Kategorie;Stand"), 0x00]);

        var inhalt = Reader(befehl: string.Empty).Read(binaer);

        Assert.Equal(TextSource.PdfTextLayer, inhalt.Source);
        Assert.Equal("die Datei ließ sich nicht als PDF lesen", inhalt.Note);
    }

    /// <summary>Ein einzelnes Steuerzeichen macht aus einer Tabelle keine Binärdatei.</summary>
    /// <remarks>
    /// Alte Werkzeuge hängen <c>0x1A</c> ans Ende. Wäre schon das ein Ausschluss, bliebe eine
    /// bestens lesbare Tabelle wegen eines einzigen Bytes stumm.
    /// </remarks>
    [Fact]
    public void Ein_einzelnes_Steuerzeichen_macht_keine_Binaerdatei()
    {
        using var csv = new MemoryStream(
            [.. Encoding.ASCII.GetBytes("Kategorie;Stand"), 0x1A]);

        var inhalt = Reader(befehl: string.Empty).Read(csv);

        Assert.Equal(TextSource.Text, inhalt.Source);
        Assert.Equal("Kategorie;Stand", Assert.Single(inhalt.Lines).Text);
    }

    /// <summary>
    /// Die PDF-Kennung entscheidet, ob ein unlesbares PDF ein kaputtes PDF ist oder Text.
    /// </summary>
    /// <remarks>
    /// Dieselben Zeichen, einmal mit Kennung und einmal ohne. Mit ihr ist die Datei ein kaputtes
    /// PDF und soll das auch heißen — sonst käme der Inhalt ihres Umschlags als „Text“ in die
    /// Ablage, und der Nutzer suchte nach einem Lesefehler statt nach einer heilen Datei.
    /// </remarks>
    [Fact]
    public void Die_PDF_Kennung_entscheidet_ueber_den_dritten_Weg()
    {
        using var mitKennung = new MemoryStream(Encoding.ASCII.GetBytes("%PDF-1.4 kaputt"));
        using var ohneKennung = new MemoryStream(Encoding.ASCII.GetBytes("1.4 kaputt"));

        var leser = Reader(befehl: string.Empty);

        Assert.Equal(TextSource.PdfTextLayer, leser.Read(mitKennung).Source);
        Assert.Equal(TextSource.Text, leser.Read(ohneKennung).Source);
    }

    /// <summary>
    /// Eine leere Datei ist keine Textdatei, in der nichts steht.
    /// </summary>
    /// <remarks>
    /// Der Unterschied trägt: „gelesen, nichts gefunden“ sagt, dass eine Datei dastand und
    /// durchgesehen wurde. Bei null Bytes stand nichts da, was sich hätte durchsehen lassen.
    /// </remarks>
    [Fact]
    public void Eine_leere_Datei_ist_keine_Textdatei()
    {
        using var nichts = new MemoryStream([]);

        var inhalt = Reader(befehl: string.Empty).Read(nichts);

        Assert.Equal(TextSource.PdfTextLayer, inhalt.Source);
    }

    /// <summary>Gelesen und leer ist etwas anderes als nicht zu lesen.</summary>
    [Fact]
    public void Eine_Textdatei_ohne_Inhalt_sagt_das_auch()
    {
        using var leer = new MemoryStream(Encoding.ASCII.GetBytes("\n   \n\n"));

        var inhalt = Reader(befehl: string.Empty).Read(leer);

        Assert.Equal(TextSource.Text, inhalt.Source);
        Assert.Empty(inhalt.Lines);
        Assert.Equal("eine Textdatei, in der nichts steht", inhalt.Note);
    }

    // ── Ohne eingerichtete Erkennung ───────────────────────────────────────────────────────

    /// <summary>
    /// Ohne Erkennung sagt der Beleg, dass er ein Bild ist — und nicht, er sei kaputt.
    /// </summary>
    /// <remarks>
    /// Vorher lief ein JPEG in den PDF-Leser und kam als „ließ sich nicht als PDF lesen“ zurück.
    /// Das schickt den Nutzer auf die Suche nach einem Dateifehler, den es nicht gibt. Die
    /// Auskunft, die weiterhilft, ist: es ist ein Bild, und es ist keine Erkennung eingerichtet.
    /// </remarks>
    [Fact]
    public void Ohne_Erkennung_heisst_ein_Bild_ein_Bild()
    {
        using var jpeg = new MemoryStream([0xFF, 0xD8, 0xFF, 0xE0]);

        var inhalt = Reader(befehl: string.Empty).Read(jpeg);

        Assert.Empty(inhalt.Lines);
        Assert.False(inhalt.HasTextLayer);
        Assert.Equal(1, inhalt.PageCount);
        Assert.Contains("ohne eingerichtete Texterkennung", inhalt.Note);
    }

    /// <summary>
    /// Ein fehlendes Erkennungsprogramm verhindert die Ablage nicht.
    /// </summary>
    /// <remarks>
    /// Der Beleg ist schon da, wenn gelesen wird. Ihn an einer Einrichtung scheitern zu lassen,
    /// die mit ihm nichts zu tun hat, hieße: ein fotografierter Zettel geht verloren, weil ein
    /// Pfad in einer Einstellungsdatei nicht stimmt.
    /// </remarks>
    [Fact]
    public void Ein_fehlendes_Programm_gibt_eine_leere_Erkennung_zurueck()
    {
        using var jpeg = new MemoryStream([0xFF, 0xD8, 0xFF, 0xE0]);

        var inhalt = Reader(befehl: "gibt-es-nicht-hoffentlich.exe").Read(jpeg);

        Assert.Empty(inhalt.Lines);
        Assert.Equal(TextSource.Recognition, inhalt.Source);
        Assert.Contains("keinen Text gefunden", inhalt.Note);
    }

    // ── Ein Scan im PDF-Umschlag ───────────────────────────────────────────────────────────

    /// <summary>
    /// Ein PDF ohne Textebene legt sein Seitenbild der Erkennung vor.
    /// </summary>
    /// <remarks>
    /// Ein Flachbettscanner liefert genau das: null Schriftobjekte, ein Bild. Vorher endete der
    /// Weg hier, weil der PDF-Leser nichts fand und niemand weitersah.
    /// </remarks>
    [Fact]
    public void Ein_PDF_ohne_Textebene_legt_sein_Seitenbild_vor()
    {
        using var pdf = new MemoryStream(BildPdf([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10]));

        var inhalt = Reader(befehl: "gibt-es-nicht-hoffentlich.exe").Read(pdf);

        Assert.Equal(TextSource.Recognition, inhalt.Source);
    }

    /// <summary>
    /// Eine Erkennung, die nichts findet, sagt das — sie tut nicht so, als wäre sie nie gelaufen.
    /// </summary>
    /// <remarks>
    /// <para>Der Fall stammt von einem leeren Scan: ein volles Seitenbild, und die Erkennung
    /// lieferte null Wörter. Der Beleg meldete daraufhin „nur Bild — ohne Texterkennung nichts
    /// auszulesen“ und schickte damit auf die Suche nach einer Einrichtung, die längst steht.
    /// Dasselbe Bild als lose Datei sagte es im selben Haus richtig.</para>
    /// <para>Der Unterschied, auf den es ankommt: <em>nicht eingerichtet</em> gegen
    /// <em>eingerichtet und nichts gefunden</em>. Beides endet ohne Text, aber nur das eine ist
    /// etwas, woran man drehen kann.</para>
    /// </remarks>
    [Fact]
    public void Eine_leere_Erkennung_heisst_nicht_keine_Erkennung()
    {
        using var pdf = new MemoryStream(BildPdf([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10]));

        var inhalt = Reader(befehl: "gibt-es-nicht-hoffentlich.exe").Read(pdf);

        Assert.Empty(inhalt.Lines);
        Assert.Contains("keinen Text gefunden", inhalt.Note);
    }

    /// <summary>Ohne eingerichtete Erkennung bleibt es beim Befund des PDF-Lesers.</summary>
    [Fact]
    public void Ohne_Erkennung_bleibt_ein_Bild_PDF_bei_seinem_Befund()
    {
        using var pdf = new MemoryStream(BildPdf([0xFF, 0xD8, 0xFF, 0xE0]));

        var inhalt = Reader(befehl: string.Empty).Read(pdf);

        Assert.Equal(TextSource.PdfTextLayer, inhalt.Source);
        Assert.Contains("ohne Texterkennung", inhalt.Note);
    }

    /// <summary>
    /// Eine Textebene, die nur Leerraum hergibt, hält das Seitenbild nicht auf.
    /// </summary>
    /// <remarks>
    /// <para>„Hat eine Textebene“ und „hat Text“ sind nicht dasselbe, und die Weiche fragt nach
    /// dem zweiten: <see cref="PdfContent.HasTextLayer"/> zählt Zeilen, und Zeilen aus lauter
    /// Leerraum entstehen gar nicht erst. Ein Blatt mit Schriftbefehlen und ohne Schrift kommt
    /// deshalb bei der Erkennung an.</para>
    /// <para>Festgehalten, weil der Verdacht naheliegt und falsch ist: Ein Versicherungsschein
    /// blieb leer, und die erste Vermutung war diese Weiche. Sie war es nicht — er ließ sich gar
    /// nicht erst öffnen. Ohne diese Probe stünde die Vermutung beim nächsten Mal wieder da.</para>
    /// </remarks>
    [Fact]
    public void Eine_leere_Textebene_haelt_das_Seitenbild_nicht_auf()
    {
        var bytes = ScanPdf([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10], text: "    ", kennwort: false);

        using var nurPdf = new MemoryStream(bytes);
        var roh = new PdfPigTextReader().Read(nurPdf);

        // Erst die Voraussetzung: ein heiles Blatt mit einem Bild und ohne lesbaren Text.
        Assert.Equal(1, roh.PageCount);
        Assert.False(roh.HasTextLayer);
        Assert.True(roh.ImageCount > 0);

        using var pdf = new MemoryStream(bytes);
        Assert.Equal(TextSource.Recognition, Reader(befehl: "gibt-es-nicht-hoffentlich.exe").Read(pdf).Source);
    }

    // ── Ein PDF hinter einem Kennwort ──────────────────────────────────────────────────────

    /// <summary>
    /// Ein kennwortgeschütztes PDF sagt, dass es eines ist — und nicht, es sei kaputt.
    /// </summary>
    /// <remarks>
    /// <para>Der Fall stammt von einem Versicherungsschein, der zweimal eingeliefert wurde und
    /// beide Male ohne ein einziges Zeichen in der Ablage lag: AES-128, Benutzerkennwort
    /// gesetzt. Der Leser kam nicht hinein, der Fang darunter machte daraus null Seiten und
    /// null Bilder, und der Beleg meldete „ließ sich nicht als PDF lesen“.</para>
    /// <para>Das schickt auf die Suche nach einer heilen Datei. Heil war sie; verschlossen war
    /// sie. Dieselbe Unterscheidung wie bei der Erkennung: nicht eingerichtet gegen
    /// eingerichtet und nichts gefunden — gleiche leere Maske, verschiedene Abhilfe.</para>
    /// </remarks>
    [Fact]
    public void Ein_PDF_hinter_einem_Kennwort_sagt_das_auch()
    {
        using var pdf = new MemoryStream(
            ScanPdf([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10], text: null, kennwort: true));

        var inhalt = Reader(befehl: "gibt-es-nicht-hoffentlich.exe").Read(pdf);

        Assert.True(inhalt.IsEncrypted);
        Assert.Contains("kennwortgeschützt", inhalt.Note);
        Assert.DoesNotContain("ließ sich nicht als PDF lesen", inhalt.Note);
    }

    /// <summary>
    /// Null Bilder heißt bei einem verschlossenen PDF nicht „nichts vorzulegen“.
    /// </summary>
    /// <remarks>
    /// Die Weiche liest <see cref="PdfContent.ImageCount"/> als Befund — zu Recht, solange die
    /// Datei offen war. War sie es nicht, ist die Null keine Messung, sondern ihr Fehlen, und
    /// der Beleg darf nicht aussehen wie ein PDF, an dem es nichts zu erkennen gibt. Genau
    /// daran hing es: drei Bildobjekte stecken in der Datei, gezählt hat sie niemand.
    /// </remarks>
    [Fact]
    public void Ein_verschlossenes_PDF_wird_nicht_fuer_bildlos_gehalten()
    {
        using var pdf = new MemoryStream(
            ScanPdf([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10], text: null, kennwort: true));

        var inhalt = new PdfPigTextReader().Read(pdf);

        Assert.Equal(0, inhalt.PageCount);
        Assert.Equal(0, inhalt.ImageCount);
        Assert.True(inhalt.IsEncrypted);
    }

    // ── Aus erkannten Wörtern werden Zeilen ────────────────────────────────────────────────

    /// <summary>
    /// Ein zerlegtes Datum wird wieder eins.
    /// </summary>
    /// <remarks>
    /// Windows gibt „31.12.2025“ als drei Wörter zurück: „31“, „.“, „12.2025“. Am Abstand ist
    /// das nicht zu erkennen — der Punkt stand genauso weit vom Nachbarn entfernt wie zwei
    /// echte Wörter. Zu erkennen ist es daran, dass ein Punkt für sich kein Wort ist.
    /// </remarks>
    [Fact]
    public void Ein_zerlegtes_Datum_wird_wieder_zusammengesetzt()
    {
        var zeilen = Lines([
            Wort(0, "Stichtag", 40, 180, 40, 30),
            Wort(0, "31", 341, 375, 47, 27),
            Wort(0, ".", 385, 389, 71, 3),
            Wort(0, "12.2025", 396, 526, 47, 27),
        ]);

        var zeile = Assert.Single(zeilen);
        Assert.Contains("31.12.2025", zeile.Cells);
    }

    /// <summary>
    /// Ein Satzende klebt nicht am nächsten Wort.
    /// </summary>
    /// <remarks>
    /// Der Unterschied zum Datum steckt im Zeichen danach: auf einen Punkt folgt in „31.12.“
    /// eine Ziffer und in „Betrag. Der Rest“ ein Wort. Am Abstand wäre beides dasselbe, und
    /// „Betrag.Der“ fände keine Regel wieder.
    /// </remarks>
    [Fact]
    public void Ein_Satzende_klebt_nicht_am_naechsten_Wort()
    {
        var zeilen = Lines([
            Wort(0, "Betrag", 40, 140, 40, 30),
            Wort(0, ".", 142, 146, 60, 6),
            Wort(0, "Der", 152, 210, 40, 30),
        ]);

        var zeile = Assert.Single(zeilen);
        Assert.Equal("Betrag. Der", zeile.Text);
    }

    /// <summary>
    /// Was weit auseinandersteht, gehört nicht zusammen.
    /// </summary>
    /// <remarks>
    /// „Seite.“ am linken Rand und die Zahl am rechten: die Zeichenklassen allein würden hier
    /// kleben, und aus zwei Spalten würde eine.
    /// </remarks>
    [Fact]
    public void Was_sich_nicht_beruehrt_wird_nicht_geklebt()
    {
        var zeilen = Lines([
            Wort(0, "Seite.", 40, 140, 40, 30),
            Wort(0, "2", 900, 920, 40, 30),
        ]);

        var zeile = Assert.Single(zeilen);
        Assert.Equal(["Seite.", "2"], zeile.Cells);
    }

    [Fact]
    public void Ueber_Zeilen_hinweg_wird_nichts_geklebt()
    {
        var zeilen = Lines([
            Wort(0, "Summe", 40, 140, 40, 30),
            Wort(0, ".", 150, 154, 60, 6),
            Wort(1, "1234", 40, 140, 200, 30),
        ]);

        Assert.Equal(2, zeilen.Count);
        Assert.Contains("Summe.", zeilen[0].Cells);
        Assert.Contains("1234", zeilen[1].Cells);
    }

    /// <summary>
    /// Ein Nullzeichen ist der Wortabstand einer Schrift ohne Zuordnung.
    /// </summary>
    /// <remarks>
    /// <para>Ein echter Versicherungsschein liefert jedes seiner Leerzeichen als
    /// <c>U+0000</c>, 28.853 Mal auf 74 Seiten. Weil das Zeichen kein Trenner ist, kommt die
    /// ganze Zeile als <em>ein</em> Wort an — deshalb steht sie hier auch so da.</para>
    /// <para>Was dahinter stand, kam nie in der Ablage an: von 235.643 gelesenen Zeichen
    /// blieben 26, genau das Stück vor dem ersten Nullzeichen. Der Eintrag sah danach aus wie
    /// ein Scan, aus dem nichts zu holen ist — dabei war die Datei in Ordnung.</para>
    /// </remarks>
    [Fact]
    public void Ein_Nullzeichen_wird_zum_Wortabstand()
    {
        var zeilen = Lines([
            Wort(0, "Musterleben\0Lebensversicherung\0a.G.", 40, 400, 40, 30),
        ]);

        var zeile = Assert.Single(zeilen);
        Assert.Equal("Musterleben Lebensversicherung a.G.", zeile.Text);
        Assert.DoesNotContain('\0', zeile.Text);
    }

    /// <summary>
    /// Ein geschütztes Leerzeichen ist ein Leerzeichen.
    /// </summary>
    /// <remarks>
    /// Bliebe es stehen, fände die Suche nach „1.234,00 €“ den Betrag nicht — zwei Zeichen, die
    /// gleich aussehen und nicht gleich sind. Genau daran scheiterte die Umsetzung schon
    /// einmal: Sie tauschte ein Leerzeichen gegen ein Leerzeichen, und niemand sah es.
    /// </remarks>
    [Fact]
    public void Ein_geschuetztes_Leerzeichen_wird_ein_gewoehnliches()
    {
        var zeilen = Lines([
            Wort(0, "1.234,00\u00A0€", 40, 200, 40, 30),
        ]);

        var zeile = Assert.Single(zeilen);
        Assert.Equal("1.234,00 €", zeile.Text);
    }

    /// <summary>
    /// Beschriftung links, Wert rechts — die Struktur, an der die Leseregeln hängen.
    /// </summary>
    [Fact]
    public void Ein_weiter_Zwischenraum_trennt_die_Spalten()
    {
        var zeilen = Lines([
            Wort(0, "Anteilsguthaben", 46, 312, 247, 34),
            Wort(0, "12.345,67", 706, 880, 247, 34),
            Wort(0, "EUR", 900, 960, 247, 34),
        ]);

        var zeile = Assert.Single(zeilen);
        Assert.Equal(["Anteilsguthaben", "12.345,67 EUR"], zeile.Cells);
    }

    /// <summary>
    /// Im Bild wächst Y nach unten — die obere Zeile kommt zuerst.
    /// </summary>
    /// <remarks>
    /// Im PDF ist es umgekehrt. Stünde die Umrechnung falsch herum, läse die Anwendung jedes
    /// Blatt von unten nach oben, und zwar ohne eine einzige Fehlermeldung.
    /// </remarks>
    [Fact]
    public void Die_obere_Zeile_steht_zuerst()
    {
        var zeilen = Lines([
            Wort(1, "unten", 40, 140, 400, 30),
            Wort(0, "oben", 40, 140, 100, 30),
        ]);

        Assert.Equal("oben", zeilen[0].Text);
        Assert.Equal("unten", zeilen[1].Text);
    }

    // ── Das mitgelieferte Erkennungsprogramm ───────────────────────────────────────────────

    /// <summary>
    /// Liegt das Programm neben der Anwendung, wird es gefunden — ohne einen Eintrag.
    /// </summary>
    /// <remarks>
    /// Ein Pfad in der Konfiguration sieht auf jedem Rechner anders aus und hat in einem
    /// öffentlichen Repository nichts verloren. Deshalb legt der Bau das Programm neben die
    /// API. Geprüft wird hier das Nachsehen, nicht der Bau.
    /// </remarks>
    [Fact]
    public void Das_mitgelieferte_Programm_wird_neben_der_Anwendung_gefunden()
    {
        var basis = Ordner();
        Directory.CreateDirectory(Path.Combine(basis, OcrOptions.BundledFolder));
        var programm = Path.Combine(basis, OcrOptions.BundledFolder, OcrOptions.BundledFileName);
        File.WriteAllText(programm, string.Empty);

        try
        {
            Assert.Equal(programm, OcrOptions.BundledCommand(basis));
        }
        finally
        {
            Directory.Delete(basis, recursive: true);
        }
    }

    /// <summary>Liegt keins daneben, wird keines erfunden.</summary>
    /// <remarks>
    /// Ein Pfad auf eine Datei, die es nicht gibt, wäre schlechter als gar keiner: Die
    /// Anwendung hielte sich für eingerichtet und meldete bei jedem Bild einen Fehlschlag,
    /// statt einmal zu sagen, dass keine Erkennung da ist.
    /// </remarks>
    [Fact]
    public void Ohne_mitgeliefertes_Programm_bleibt_es_bei_nichts()
    {
        var basis = Ordner();
        Directory.CreateDirectory(basis);

        try
        {
            Assert.Null(OcrOptions.BundledCommand(basis));
        }
        finally
        {
            Directory.Delete(basis, recursive: true);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Ohne_Basisverzeichnis_wird_nicht_gesucht(string? basis)
        => Assert.Null(OcrOptions.BundledCommand(basis));

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────────

    private static string Ordner()
        => Path.Combine(Path.GetTempPath(), "finanzapp-ocr-test-" + Guid.NewGuid().ToString("N"));

    /// <summary>
    /// Ein PDF mit einem Seitenbild und ohne eine einzige Schrift — ein Scan.
    /// </summary>
    /// <remarks>
    /// Von Hand gebaut und nicht aus einer Datei geladen: Ein echter Scan ließe sich nicht
    /// beilegen, ohne das Papier mitzuliefern, auf dem er entstanden ist. Die Struktur ist die
    /// eines Flachbettscanners — Katalog, eine Seite, ein Bild-XObject, ein Inhaltsstrom, der
    /// es zeichnet.
    /// </remarks>
    private static byte[] BildPdf(byte[] bild)
        => ScanPdf(bild, text: null, kennwort: false);

    /// <summary>
    /// Derselbe Scan, wahlweise mit einer Textebene und wahlweise hinter einem Kennwort.
    /// </summary>
    /// <param name="text">
    /// Was die Textebene zeichnet. <c>null</c> heißt: keine Schrift auf dem Blatt.
    /// </param>
    /// <param name="kennwort">
    /// Setzt das Verschlüsselungswörterbuch. <c>/O</c> und <c>/U</c> sind ausgedacht und passen
    /// zu keinem Kennwort, schon gar nicht zum leeren — genau daran prallt der Leser ab.
    /// </param>
    /// <remarks>
    /// Der echte Versicherungsschein wäre hier der falsche Zeuge: Er trägt die Daten eines
    /// Vertrags, und er gehört nicht ins Repository. Nachgebaut ist an ihm ohnehin nur, worauf
    /// es ankommt — ein Blatt, ein Bild darauf, ein Schloss davor.
    /// </remarks>
    private static byte[] ScanPdf(byte[]? bild, string? text, bool kennwort)
    {
        using var strom = new MemoryStream();
        var stellen = new List<long>();

        void Schreiben(string text) => strom.Write(Encoding.ASCII.GetBytes(text));

        void Objekt(int nummer, string woerterbuch, byte[]? daten = null)
        {
            stellen.Add(strom.Position);
            Schreiben($"{nummer} 0 obj\n{woerterbuch}\n");

            if (daten is not null)
            {
                Schreiben("stream\n");
                strom.Write(daten);
                Schreiben("\nendstream\n");
            }

            Schreiben("endobj\n");
        }

        Schreiben("%PDF-1.4\n");
        Objekt(1, "<< /Type /Catalog /Pages 2 0 R >>");
        Objekt(2, "<< /Type /Pages /Kids [3 0 R] /Count 1 >>");
        Objekt(3, "<< /Type /Page /Parent 2 0 R /Resources 4 0 R "
                  + "/MediaBox [0 0 595 842] /Contents 5 0 R >>");
        Objekt(4, "<< /ProcSet [/PDF /ImageB /Text] /XObject << /Im1 6 0 R >> "
                  + "/Font << /F1 7 0 R >> >>");

        var gezeichnet = bild is null ? string.Empty : "q 595 0 0 842 0 0 cm /Im1 Do Q\n";
        var geschrieben = text is null ? string.Empty : $"BT /F1 12 Tf 50 700 Td ({text}) Tj ET\n";
        var inhalt = Encoding.ASCII.GetBytes(gezeichnet + geschrieben);

        Objekt(5, $"<< /Length {inhalt.Length} >>", inhalt);
        Objekt(6, "<< /Type /XObject /Subtype /Image /Width 8 /Height 8 /ColorSpace /DeviceRGB "
                  + $"/BitsPerComponent 8 /Filter /DCTDecode /Length {bild?.Length ?? 0} >>",
            bild ?? []);
        Objekt(7, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica "
                  + "/Encoding /WinAnsiEncoding >>");

        if (kennwort)
        {
            Objekt(8, "<< /Filter /Standard /V 2 /R 3 /Length 128 /P -4 "
                      + $"/O {Ausgedacht(17)} /U {Ausgedacht(71)} >>");
        }

        var xref = strom.Position;
        Schreiben($"xref\n0 {stellen.Count + 1}\n0000000000 65535 f \n");

        foreach (var stelle in stellen)
        {
            Schreiben($"{stelle:D10} 00000 n \n");
        }

        var schloss = kennwort
            ? "/Encrypt 8 0 R /ID [<0102030405060708090A0B0C0D0E0F10> "
              + "<0102030405060708090A0B0C0D0E0F10>] "
            : string.Empty;

        Schreiben($"trailer\n<< /Size {stellen.Count + 1} /Root 1 0 R {schloss}>>\n"
                  + $"startxref\n{xref}\n%%EOF\n");

        return strom.ToArray();
    }

    /// <summary>32 Bytes, die zu keinem Kennwort passen — als PDF-Zeichenkette geschrieben.</summary>
    private static string Ausgedacht(byte anfang)
        => "(" + string.Concat(Enumerable.Range(0, 32)
            .Select(i => "\\" + System.Convert.ToString((byte)(anfang + (i * 5)), 8)
                .PadLeft(3, '0'))) + ")";

    private static OcrWord Wort(int zeile, string text, double links, double rechts,
        double oben, double hoehe)
        => new(zeile, text, links, rechts, oben, hoehe);

    private static List<PdfLine> Lines(IReadOnlyList<OcrWord> woerter)
        => [.. TextLayout.Lines(1, OcrLayout.Words(woerter))];

    private static ScanTextReader Reader(string befehl)
        => new(
            new PdfPigTextReader(),
            new ImageTextReader(
                new OcrOptions { Command = befehl, TimeoutSeconds = 5 },
                NullLogger<ImageTextReader>.Instance),
            NullLogger<ScanTextReader>.Instance);
}
