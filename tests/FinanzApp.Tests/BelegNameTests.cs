using FinanzApp.Api.Application;

namespace FinanzApp.Tests;

/// <summary>
/// Wie ein Beleg heißt, wenn man ihn in eine Liste stellt.
/// </summary>
/// <remarks>
/// <para>Ein Scanner zählt seine Seiten durch. Dieser Titel landet unverändert am Beleg,
/// während der <em>Dateiname</em> von der Ablage gebaut wird und die Art, das Objekt und das
/// Datum kennt. In der Vorgangsliste stand deshalb „Zu erledigen: Scannen0003“ — eine Zeile,
/// die nur sagt, dass es eine dritte Seite war.</para>
/// <para><b>Hergeleitet, nicht gespeichert.</b> Der Titel am Beleg bleibt, wie der Scanner ihn
/// vergeben hat. Wer ihn später selbst pflegt, hat sofort wieder seinen eigenen Namen vor sich
/// — es gibt nichts zurückzunehmen.</para>
/// </remarks>
public sealed class BelegNameTests
{
    // ── Wann der Dateiname einspringt ──────────────────────────────────────────────────────

    /// <summary>
    /// Ein Gerätename wird durch das ersetzt, was die Ablage weiß.
    /// </summary>
    [Theory]
    [InlineData("Scannen")]
    [InlineData("Scannen0003")]
    [InlineData("Scan_20260820_0001")]
    [InlineData("IMG 4711")]
    [InlineData("dokument")]

    // Der Titel, den das Einliefern hinterlässt: der Abdruck der Datei, beziehungsweise eine
    // GUID. Er sagt so wenig wie „Scannen0003“ und weicht deshalb demselben Weg.
    [InlineData("a1b2c3d4e5f60718293a4b5c6d7e8f901a2b3c4d5e6f708192a3b4c5d6e7f801")]
    [InlineData("b7e2c9d4-3f16-4a8b-9c05-2d7e1f6a8b30")]
    public void Ein_Geraetename_weicht_dem_Dateinamen(string titel)
        => Assert.Equal(
            "Arztrechnung Musterklinik Nordstadt · 03.04.2026",
            BelegName.Fuer(titel, "Arztrechnung_Musterklinik_Nordstadt_2026-04-03.pdf",
                dateinameErzeugt: true, new DateOnly(2026, 4, 3)));

    /// <summary>
    /// Was ein Mensch geschrieben hat, bleibt stehen.
    /// </summary>
    /// <remarks>
    /// Die Grenze muss eng sein: „Scan der Police“ sieht nur im ersten Wort nach Gerät aus und
    /// ist ein Titel, den jemand gewählt hat. Ihn zu überschreiben wäre schlimmer als ein
    /// Stummel, denn der Stummel sagt wenigstens nichts Falsches.
    /// </remarks>
    [Theory]
    [InlineData("Scan der Police")]
    [InlineData("Gebührenbescheid 2026")]
    [InlineData("Scannen 0003 Zahnarzt")]

    // Gegenprobe zum Abdruck: zu kurz für eine Prüfsumme, und ein Buchstabe jenseits von f
    // macht aus einer Zeichenkette ohnehin keinen Hexwert.
    [InlineData("deadbeefcafe")]
    [InlineData("a1b2c3d4e5f60718293a4b5c6d7e8f901a2b3c4d5e6f708192a3b4c5d6e7f8zz")]
    public void Ein_gepflegter_Titel_bleibt(string titel)
        => Assert.Equal(
            titel,
            BelegName.Fuer(titel, "Arztrechnung_Musterklinik_Nordstadt_2026-04-03.pdf",
                dateinameErzeugt: true, new DateOnly(2026, 4, 3)));

    /// <summary>
    /// Ohne erzeugten Dateinamen gewinnt der Umweg nichts.
    /// </summary>
    /// <remarks>
    /// Dann stammt auch die Datei vom Gerät und heißt genauso. Der Titel bleibt, und niemand
    /// hat etwas verloren.
    /// </remarks>
    [Fact]
    public void Ein_Geraetename_ohne_erzeugte_Datei_bleibt()
        => Assert.Equal(
            "Scannen0003",
            BelegName.Fuer("Scannen0003", "Scannen0003.pdf",
                dateinameErzeugt: false, new DateOnly(2026, 4, 3)));

    /// <summary>Auch der Dateiname kann ein Gerätename sein — dann hilft er nicht.</summary>
    [Fact]
    public void Ein_Dateiname_vom_Geraet_hilft_nicht()
        => Assert.Equal(
            "Scannen0003",
            BelegName.Fuer("Scannen0003", "Scannen0007.pdf",
                dateinameErzeugt: true, new DateOnly(2026, 4, 3)));

    // ── Das Datum ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Zwei Rechnungen desselben Hauses unterscheiden sich nur im Datum.
    /// </summary>
    /// <remarks>
    /// Ohne das Datum stünden in der Vorgangsliste zwei Zeilen, die Zeichen für Zeichen gleich
    /// heißen — und niemand wüsste, welche er gerade erledigt.
    /// </remarks>
    [Fact]
    public void Zwei_Belege_derselben_Stelle_bleiben_unterscheidbar()
    {
        var erste = BelegName.Fuer("Scannen0003",
            "Arztrechnung_Musterklinik_Nordstadt_2026-04-03.pdf", true, new DateOnly(2026, 4, 3));
        var zweite = BelegName.Fuer("Scannen0015",
            "Arztrechnung_Musterklinik_Nordstadt_2026-05-23.pdf", true, new DateOnly(2026, 5, 23));

        Assert.NotEqual(erste, zweite);
        Assert.EndsWith("03.04.2026", erste);
        Assert.EndsWith("23.05.2026", zweite);
    }

    /// <summary>Ohne Datum im Namen hilft das Datum am Beleg.</summary>
    [Fact]
    public void Fehlt_das_Datum_im_Namen_zaehlt_das_am_Beleg()
        => Assert.Equal(
            "Betreiberwechsel · 25.04.2026",
            BelegName.Fuer("Scannen", "Betreiberwechsel.pdf", true, new DateOnly(2026, 4, 25)));

    /// <summary>Ohne jedes Datum bleibt der Name für sich.</summary>
    [Fact]
    public void Ohne_jedes_Datum_steht_der_Name_allein()
        => Assert.Equal(
            "Betreiberwechsel",
            BelegName.Fuer("Scannen", "Betreiberwechsel.pdf", true, belegdatum: null));

    /// <summary>
    /// Ein unmögliches Datum im Namen wird nicht abgetrennt.
    /// </summary>
    /// <remarks>
    /// Der 31. Februar steht in keinem Kalender. Dann ist die Ziffernfolge kein Datum, und sie
    /// gehört zum Namen — besser ein Name mit Zahlen darin als ein Absturz.
    /// </remarks>
    [Fact]
    public void Ein_unmoegliches_Datum_bleibt_Teil_des_Namens()
        => Assert.Equal(
            "Vertrag 2026-02-31 · 25.04.2026",
            BelegName.Fuer("Scannen", "Vertrag_2026-02-31.pdf", true, new DateOnly(2026, 4, 25)));

    // ── Die Schreibweise ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// Unterstriche werden zu Leerzeichen, Bindestriche bleiben.
    /// </summary>
    /// <remarks>
    /// Die Ablage trennt ihre Felder mit Unterstrichen. Was dazwischen einen Bindestrich trägt,
    /// trug ihn schon vorher — „Buche-Regalbrett“ ist ein Wort und keine zwei.
    /// </remarks>
    [Fact]
    public void Unterstriche_werden_Leerzeichen_und_Bindestriche_bleiben()
        => Assert.Equal(
            "Rechnung Buche-Regalbrett · 02.05.2026",
            BelegName.Fuer("Scannen", "Rechnung_Buche-Regalbrett_2026-05-02.pdf",
                true, new DateOnly(2026, 5, 2)));

    /// <summary>Ein Punkt im Namen übersteht das Abtrennen der Erweiterung.</summary>
    [Fact]
    public void Ein_Punkt_im_Namen_bleibt_erhalten()
        => Assert.Equal(
            "Information Haus Musterweg Str. 10 · 25.04.2026",
            BelegName.Fuer("Scannen0013", "Information_Haus_Musterweg_Str._10_2026-04-25.pdf",
                true, new DateOnly(2026, 4, 25)));

    /// <summary>Ohne Titel und ohne Datei bleibt nichts übrig, und das ist kein Fehler.</summary>
    [Fact]
    public void Ohne_alles_bleibt_es_leer()
        => Assert.Equal(string.Empty, BelegName.Fuer(null, null, true, null));

    // ── Das Datum aus dem Dateinamen ───────────────────────────────────────────────────────

    /// <summary>
    /// Die Form, die die Anwendung selbst schreibt: das Datum am Ende des Namens.
    /// </summary>
    [Theory]
    [InlineData("Musterbericht_2019-05-17.pdf", 2019, 5, 17)]
    [InlineData("Information_Musterwerke_2021-07-23.pdf", 2021, 7, 23)]
    [InlineData("Arztrechnung_Musterklinik_2026-04-22.pdf", 2026, 4, 22)]
    [InlineData("2026-01-07", 2026, 1, 7)]
    public void Ein_Datum_am_Namensende_wird_gelesen(string datei, int jahr, int monat, int tag)
        => Assert.Equal(new DateOnly(jahr, monat, tag), BelegName.DatumAus(datei));

    /// <summary>
    /// Eine laufende Nummer hinter dem Datum sagt nichts über den Tag.
    /// </summary>
    /// <remarks>
    /// Sie kommt vom Browser, wenn derselbe Name zweimal geladen wird, oder vom Eingang, wenn
    /// derselbe Name zweimal ankommt. Für den Anzeigenamen muss sie erhalten bleiben — sie
    /// unterscheidet zwei Dateien. Für das Datum ist sie gleichgültig.
    /// </remarks>
    [Theory]
    [InlineData("Musterbericht_2019-05-17_3.pdf", 2019, 5, 17)]
    [InlineData("Musterbericht_2018-03-09_7.pdf", 2018, 3, 9)]
    [InlineData("Lieferschein_Geraet_2021-07-23 2.pdf", 2021, 7, 23)]
    public void Eine_laufende_Nummer_hinter_dem_Datum_stoert_nicht(
        string datei, int jahr, int monat, int tag)
        => Assert.Equal(new DateOnly(jahr, monat, tag), BelegName.DatumAus(datei));

    /// <summary>Eine Uhrzeit hinter dem Datum ebenso wenig.</summary>
    [Theory]
    [InlineData("Kassenbon_2021-07-23_10.39.pdf", 2021, 7, 23)]
    [InlineData("Beleg_2026-03-01_08:15.pdf", 2026, 3, 1)]
    public void Eine_Uhrzeit_hinter_dem_Datum_stoert_nicht(
        string datei, int jahr, int monat, int tag)
        => Assert.Equal(new DateOnly(jahr, monat, tag), BelegName.DatumAus(datei));

    /// <summary>
    /// Steht hinter dem Datum ein Wort, ist das Datum nicht das des Belegs.
    /// </summary>
    /// <remarks>
    /// <c>Vertrag_2021-07-23_Anlage</c> nennt den Vertrag, zu dem die Anlage gehört. Die Anlage
    /// selbst kann von jedem Tag sein. Wer hier liest, rät.
    /// </remarks>
    [Theory]
    [InlineData("Vertrag_2021-07-23_Anlage.pdf")]
    [InlineData("Police_2019-05-17_Nachtrag.pdf")]
    public void Ein_Wort_hinter_dem_Datum_macht_es_unbrauchbar(string datei)
        => Assert.Null(BelegName.DatumAus(datei));

    /// <summary>
    /// Was nicht die ISO-Form trägt, wird nicht geraten.
    /// </summary>
    /// <remarks>
    /// <c>Muster07_20190517_00112233</c> sieht nach einem Datum aus und steht neben einer Zahl, die
    /// genauso aussieht. An der echten Ablage gemessen bringt das lockere Muster genau einen
    /// Beleg mehr und nimmt dafür Belegnummern mit.
    /// </remarks>
    [Theory]
    [InlineData("Scannen0003.pdf")]
    [InlineData("Muster07_20190517_00112233.pdf")]
    [InlineData("Rechnung_17.05.2019.pdf")]
    [InlineData("Police.pdf")]
    [InlineData("")]
    [InlineData(null)]
    public void Ohne_ISO_Form_wird_nichts_geraten(string? datei)
        => Assert.Null(BelegName.DatumAus(datei));

    /// <summary>Den 31. Februar gibt es nicht, und ein Name, der ihn nennt, nennt kein Datum.</summary>
    [Theory]
    [InlineData("Rechnung_2026-02-31.pdf")]
    [InlineData("Rechnung_2026-13-01.pdf")]
    [InlineData("Rechnung_2026-00-10.pdf")]
    public void Ein_unmoeglicher_Tag_ist_kein_Datum(string datei)
        => Assert.Null(BelegName.DatumAus(datei));

    /// <summary>
    /// Der Anzeigename behält die laufende Nummer — sonst heißen zwei Belege gleich.
    /// </summary>
    /// <remarks>
    /// Die Gegenprobe zu <see cref="Eine_laufende_Nummer_hinter_dem_Datum_stoert_nicht"/>: Für
    /// das Datum darf der Zusatz wegfallen, für den Namen nicht. Fasst jemand später beide
    /// Muster zu einem zusammen, fällt diese Prüfung.
    /// </remarks>
    [Fact]
    public void Der_Anzeigename_behaelt_die_laufende_Nummer()
    {
        var drei = BelegName.Fuer("Scannen0003", "Musterbericht_2019-05-17_3.pdf", true, null);
        var vier = BelegName.Fuer("Scannen0003", "Musterbericht_2019-05-17_4.pdf", true, null);

        Assert.NotEqual(drei, vier);
        Assert.Contains("3", drei);
        Assert.Contains("4", vier);
    }
}
