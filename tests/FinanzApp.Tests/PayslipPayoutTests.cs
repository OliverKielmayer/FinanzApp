using FinanzApp.Api.Infrastructure;

namespace FinanzApp.Tests;

/// <summary>
/// Der Auszahlungsbetrag einer Gehaltsabrechnung — der zweite Leseweg.
/// </summary>
/// <remarks>
/// <para>Ein PDF mit eigener Textebene setzt Spaltenüberschrift und Betrag in <em>eine</em>
/// Zeile; die Texterkennung am Foto bricht dieselbe Tabelle anders um. Beide Formen stehen in
/// der echten Ablage nebeneinander, und jede trägt Belege, die die andere nicht findet.</para>
/// <para>Die Beträge hier sind erfunden und rund. Sie sollen die <em>Form</em> prüfen, und
/// eine runde Zahl zeigt sofort, welche Spalte gemeint ist.</para>
/// </remarks>
public sealed class PayslipPayoutTests
{
    private readonly DocumentFieldExtractor extractor = new();

    private const string Brutto = "9.000,00";
    private const string Auszahlung = "4.800,00";

    private static PdfLine Line(params string[] zellen) => new(1, zellen);

    private static PdfContent Content(params PdfLine[] zeilen) => new()
    {
        PageCount = 1,
        Lines = zeilen,
        TextIsInvisible = false,
        ImageCount = 1,
    };

    /// <summary>Die Kopfzeile der Tabelle, wie die Erkennung sie liefert.</summary>
    private static PdfLine Kopf(string letzte = "Auszahlungsbetrag")
        => Line("Bank", "Musterbank", "SV-AG-Anteil", "Zus. AG-Kosten", "Gesamtkosten", letzte);

    /// <summary>Die Zeile mit dem Gesamt-Brutto — ohne sie greift kein Riegel.</summary>
    private static PdfLine Steuerzeile() => Line("Steuer/Sozialversicherung " + Brutto);

    private decimal? Gelesen(PdfContent inhalt)
        => extractor.Read(DocumentKindLibrary.Payslip, inhalt)
            .Values.FirstOrDefault(w => w.Rule.Key == "auszahlung")?.Number;

    // ── Der zweite Weg ──

    [Fact]
    public void Der_Betrag_unter_der_Ueberschrift_wird_gelesen()
    {
        var wert = Gelesen(Content(
            Steuerzeile(),
            Kopf(),
            Line("1234 56", "7.200,00", Auszahlung)));

        Assert.Equal(4800.00m, wert);
    }

    /// <summary>
    /// Eine Zeile dazwischen stört nicht: Die Erkennung schiebt dort mitunter eine Zeile aus
    /// der Nachbarspalte ein, die gar keinen Betrag trägt.
    /// </summary>
    [Fact]
    public void Eine_Zeile_dazwischen_stoert_nicht()
    {
        var wert = Gelesen(Content(
            Steuerzeile(),
            Kopf(),
            Line("Konto", "DE12 3456 7890 1234"),
            Line("1234 56", "7.200,00", Auszahlung)));

        Assert.Equal(4800.00m, wert);
    }

    /// <summary>
    /// Zwei Zeilen dazwischen sind zu viel. So weit unten steht keine Wertzeile mehr, sondern
    /// der nächste Abschnitt — und dessen Zahlen gehören einer anderen Spalte.
    /// </summary>
    [Fact]
    public void Zwei_Zeilen_dazwischen_sind_zu_viel()
    {
        var wert = Gelesen(Content(
            Steuerzeile(),
            Kopf(),
            Line("Konto"),
            Line("DE12 3456 7890 1234"),
            Line("1234 56", "7.200,00", Auszahlung)));

        Assert.Null(wert);
    }

    // ── Was nicht als Überschrift gilt ──

    /// <summary>
    /// Dasselbe Wort mitten in einem Satz ist keine Spaltenüberschrift.
    /// </summary>
    /// <remarks>
    /// Aus der echten Ablage: „Der Auszahlungsbetrag wird mit der Abrechnung verrechnet.“ Das
    /// steht links neben der Tabelle, und die Zahl darunter gehört zu einer anderen Spalte. Ein
    /// Leser, der das Wort nur <em>sucht</em>, statt die letzte Zelle zu prüfen, nimmt sie.
    /// </remarks>
    [Fact]
    public void Die_Beschriftung_mitten_im_Satz_zaehlt_nicht()
    {
        var wert = Gelesen(Content(
            Steuerzeile(),
            Line("Bank", "Der Auszahlungsbetrag wird mit der", "Gesamtkosten"),
            Line("Abrechnung 11/2026 verrechnet.", "7.200,00", Auszahlung)));

        Assert.Null(wert);
    }

    /// <summary>
    /// Die Überschrift muss in derselben Spalte stehen wie der Wert.
    /// </summary>
    /// <remarks>
    /// Genommen wird die letzte Zelle der Wertzeile. Steht die Beschriftung in der Mitte und
    /// eine weitere dahinter, gehört der Betrag ganz rechts jener anderen — hier wären es die
    /// Gesamtkosten, und die sind größer als die Auszahlung.
    /// </remarks>
    [Fact]
    public void Die_Ueberschrift_muss_in_derselben_Spalte_stehen()
    {
        var wert = Gelesen(Content(
            Steuerzeile(),
            Line("Bank", "Musterbank", "Auszahlungsbetrag", "Gesamtkosten"),
            Line("1234 56", Auszahlung, "7.200,00")));

        Assert.Null(wert);
    }

    /// <summary>Steht die Beschriftung nicht am Ende der Zelle, ist es keine Überschrift.</summary>
    [Fact]
    public void Die_Beschriftung_muss_die_Zelle_beenden()
    {
        var wert = Gelesen(Content(
            Steuerzeile(),
            Kopf("Auszahlungsbetrag in Euro je Monat"),
            Line("1234 56", "7.200,00", Auszahlung)));

        Assert.Null(wert);
    }

    // ── Was keine Zahl ist ──

    /// <summary>
    /// Eine zerlesene Zelle wird nicht angeschnitten.
    /// </summary>
    /// <remarks>
    /// Die Erkennung hängt an einen Betrag mitunter ein Zeichen an und zerlegt seine
    /// Tausendergruppe falsch. Ein Muster, das sich daraus das passende Stück herausschneidet,
    /// liefert einen <em>falschen</em> Betrag — und der stünde dann als sicherer Wert da. Die
    /// ganze Zelle muss die Zahl sein.
    /// </remarks>
    [Fact]
    public void Eine_zerlesene_Zelle_wird_nicht_angeschnitten()
    {
        var wert = Gelesen(Content(
            Steuerzeile(),
            Kopf(),
            Line("1234 56", "7.200,00", "123.4.567,89_")));

        Assert.Null(wert);
    }

    // ── Der Vorrang ──

    /// <summary>
    /// Der erste Weg behält den Vorrang. Der zweite ist eine Ergänzung und keine Ablösung —
    /// sonst änderten sich Werte, die seit je richtig gelesen werden.
    /// </summary>
    [Fact]
    public void Der_erste_Weg_behaelt_den_Vorrang()
    {
        var wert = Gelesen(Content(
            Steuerzeile(),
            Line("Konto", "DE12 3456 7890 1234 5678 90", "7.200,00", "4.321,00"),
            Kopf(),
            Line("1234 56", "7.200,00", Auszahlung)));

        Assert.Equal(4321.00m, wert);
    }

    // ── Der Riegel gegen die Nachbarspalte ──

    /// <summary>
    /// Ein Betrag weit unter dem Brutto stammt aus einer anderen Spalte.
    /// </summary>
    /// <remarks>
    /// Drei Belege der echten Ablage tragen an dieser Stelle eine Zahl, die um
    /// Größenordnungen zu klein ist — die Erkennung hat der Wertzeile ihre führenden Stellen
    /// genommen. Ohne Riegel stünde sie als sicherer Auszahlungsbetrag da.
    /// </remarks>
    [Fact]
    public void Ein_Betrag_weit_unter_dem_Brutto_wird_verworfen()
    {
        var wert = Gelesen(Content(
            Steuerzeile(),
            Kopf(),
            Line("1234 56", "7.200,00", "3,50")));

        Assert.Null(wert);
    }

    /// <summary>
    /// Auch eine Null wird verworfen — und das ist Absicht.
    /// </summary>
    /// <remarks>
    /// <para>Eine Auszahlung von null ist denkbar: Wo ein Vorschuss das ganze Netto aufzehrt,
    /// bleibt nichts übrig. In der echten Ablage kommt die Null aber aus der Texterkennung und
    /// nicht vom Papier — zwei Abrechnungen tragen sie bei vierstelligem Netto, mit voller
    /// Sicherheit und bestätigt.</para>
    /// <para>Der Handel ist bewusst: Wer wirklich nichts ausgezahlt bekam, trägt die Null von
    /// Hand ein. Das kostet einen Griff. Eine erfundene Null, die niemand mehr hinterfragt,
    /// kostet die Zahl.</para>
    /// </remarks>
    [Fact]
    public void Eine_Null_gilt_als_unplausibel()
    {
        var wert = Gelesen(Content(
            Steuerzeile(),
            Kopf(),
            Line("1234 56", "7.200,00", "0,00")));

        Assert.Null(wert);
    }

    /// <summary>
    /// Ohne Brutto greift der Riegel nicht.
    /// </summary>
    /// <remarks>
    /// Er soll die Zahl aus der Nachbarspalte abfangen, nicht jede Zahl, die er nicht prüfen
    /// kann. Ein Riegel, der mangels Vergleich zuschlägt, nimmt mehr weg als er abhält.
    /// </remarks>
    [Fact]
    public void Ohne_Brutto_greift_der_Riegel_nicht()
    {
        var wert = Gelesen(Content(
            Kopf(),
            Line("1234 56", "7.200,00", "3,50")));

        Assert.Equal(3.50m, wert);
    }

    /// <summary>Der Riegel prüft auch den ersten Weg — er hängt am Feld, nicht am Leseort.</summary>
    [Fact]
    public void Der_Riegel_gilt_auch_fuer_den_ersten_Weg()
    {
        var wert = Gelesen(Content(
            Steuerzeile(),
            Line("Konto", "DE12 3456 7890 1234 5678 90", "7.200,00", "3,50")));

        Assert.Null(wert);
    }
}
