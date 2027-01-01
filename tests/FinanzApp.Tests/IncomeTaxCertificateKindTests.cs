using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Tests;

/// <summary>
/// Die Leseregel für die Lohnsteuerbescheinigung.
/// </summary>
/// <remarks>
/// <para><b>Sie liest ein Jahr und sonst nichts, und das ist gemessen.</b> Das amtliche
/// Formular setzt jeden Betrag in eine schmale Spalte am rechten Blattrand, Euro und Cent in
/// getrennten Kästchen. Über alle Bescheinigungen der Ablage gerechnet — Flachbettscans wie
/// Handyaufnahme — gab diese Spalte keinen einzigen geldförmigen Betrag her. Nicht einen
/// verlesenen, sondern gar keinen. Die Vorlage unten baut genau das nach: Beschriftungen, die
/// dastehen, und Werte, die fehlen.</para>
/// <para><b>Die Falle, um die es geht:</b> „Lohnsteuerbescheinigung“ allein ist kein
/// Kennzeichen. Das Wort steht auch in einer Steuererklärung — samt einem Bruttoarbeitslohn,
/// der dort sehr wohl lesbar ist. Eine Regel an diesem einen Wort zöge sie hier herein und
/// legte sie unter dem falschen Jahr ab.</para>
/// <para>Die Zahlen und Namen hier sind erfunden.</para>
/// </remarks>
public sealed class IncomeTaxCertificateKindTests
{
    private readonly DocumentFieldExtractor extractor = new();

    // ── Die Vorlage ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Eine Bescheinigung im Aufbau des Originals — ohne einen einzigen Betrag.
    /// </summary>
    /// <param name="ueberschrift">
    /// Die Zeile mit dem Jahr. Die Texterkennung bricht sie auf manchen Blättern hinter dem
    /// „für“ um; dann steht das Jahr allein in der nächsten Zeile.
    /// </param>
    private static PdfContent Bescheinigung(
        string ueberschrift = "Ausdruck der elektronischen Lohnsteuerbescheinigung für 2026",
        string? zweiteZeile = null)
        => new()
        {
            PageCount = 1,
            ImageCount = 1,
            TextIsInvisible = true,
            Lines =
            [
                new(1, [ueberschrift]),
                .. zweiteZeile is null ? Array.Empty<PdfLine>() : [new PdfLine(1, [zweiteZeile])],
                new(1, ["Nachstehende Daten wurden maschinell an die Finanzverwaltung"]),
                new(1, ["übermittelt. 1. Bescheinigungszeitraum vom -bis,"]),
                new(1, ["01.01.-31.12."]),
                new(1, ["Musterbetrieb GmbH*Musterweg 7*12345 Musterstadt"]),

                // Die Wertspalte des Formulars: Beschriftungen ohne ihre Zahlen. Genau so
                // kommt das Blatt aus der Texterkennung.
                new(1, ["3. Bruttoarbeitslohn einschl. Sachbezüge ohne"]),
                new(1, ["4. Einbehaltene Lohnsteuer von"]),
                new(1, ["5. Einbehaltener Solidaritätszuschlag von"]),
                new(1, ["Datum: 02.01.2027"]),
            ],
        };

    /// <summary>Eine Abrechnung, verkürzt auf das, was die Artbestimmung sieht.</summary>
    private static PdfContent Abrechnung()
        => new()
        {
            PageCount = 1,
            ImageCount = 1,
            TextIsInvisible = true,
            Lines =
            [
                new(1, ["Abrechnun der Brutto/Netto-Bezü e für Juni 2026"]),
                new(1, ["Lohnsteuer 412,75 Kirchensteuer 22,70"]),
            ],
        };

    /// <summary>Eine Steuererklärung: nennt das Wort, aber keinen Bescheinigungszeitraum.</summary>
    private static PdfContent Steuererklaerung()
        => new()
        {
            PageCount = 1,
            ImageCount = 0,
            TextIsInvisible = false,
            Lines =
            [
                new(1, ["Anlage N — Angaben aus der Lohnsteuerbescheinigung"]),
                new(1, ["Bruttoarbeitslohn einschließlich Sachbezüge 45.678,90"]),
            ],
        };

    private ReadValue? Wert(PdfContent inhalt, string feld)
        => extractor.Read(DocumentKindLibrary.IncomeTaxCertificate, inhalt)
            .Values.FirstOrDefault(w => w.Rule.Key == feld);

    // ── Die Artbestimmung ──────────────────────────────────────────────────────────────

    /// <summary><b>Die Bescheinigung wird erkannt.</b></summary>
    [Fact]
    public void Eine_Bescheinigung_wird_erkannt()
        => Assert.Equal(
            DocumentKindLibrary.IncomeTaxCertificate, DocumentKindLibrary.Detect(Bescheinigung()));

    /// <summary>
    /// <b>Eine Steuererklärung nicht.</b> Das ist die Eichung des zweiten Kennzeichens: Sie
    /// führt das Wort „Lohnsteuerbescheinigung“ und einen Bruttoarbeitslohn, aber keinen
    /// Bescheinigungszeitraum. Ohne das zweite Kennzeichen liefe sie hier herein.
    /// </summary>
    [Fact]
    public void Eine_Steuererklaerung_wird_nicht_dafuer_gehalten()
        => Assert.NotEqual(
            DocumentKindLibrary.IncomeTaxCertificate,
            DocumentKindLibrary.Detect(Steuererklaerung()));

    /// <summary>
    /// <b>Und eine Gehaltsabrechnung bleibt eine.</b> Beide kommen von derselben Stelle und
    /// nennen beide die Lohnsteuer; auseinander hält sie nur, was sonst noch dasteht.
    /// </summary>
    [Fact]
    public void Eine_Abrechnung_bleibt_eine_Abrechnung()
        => Assert.Equal(DocumentKindLibrary.Payslip, DocumentKindLibrary.Detect(Abrechnung()));

    /// <summary>
    /// <b>Und umgekehrt.</b> Die Bescheinigung trägt kein „Brutto/Netto“ — sonst nähme ihr die
    /// Abrechnung das Blatt weg, je nachdem welche Art in der Liste zuerst steht.
    /// </summary>
    [Fact]
    public void Die_Bescheinigung_wird_nicht_fuer_eine_Abrechnung_gehalten()
        => Assert.NotEqual(DocumentKindLibrary.Payslip, DocumentKindLibrary.Detect(Bescheinigung()));

    // ── Das Jahr ───────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <b>Das Jahr steht als dessen letzter Tag da.</b> Nicht als erster: Ein Papier über ein
    /// abgeschlossenes Jahr gehört neben die Dezemberabrechnung und nicht vor die vom Januar.
    /// </summary>
    [Fact]
    public void Das_Jahr_wird_als_Jahresende_gelesen()
        => Assert.Equal(new DateOnly(2026, 12, 31), Wert(Bescheinigung(), "jahr")?.Date);

    /// <summary>
    /// <b>Nicht das Datum des Ausdrucks.</b> Das steht auf dem Blatt und fällt ins FOLGENDE
    /// Jahr — wer danach ginge, legte die Bescheinigung für ein Jahr unter das nächste.
    /// </summary>
    [Fact]
    public void Nicht_der_Tag_des_Ausdrucks()
        => Assert.NotEqual(2027, Wert(Bescheinigung(), "jahr")?.Date?.Year);

    /// <summary>
    /// <b>Bricht die Erkennung die Überschrift um, bleibt das Jahr leer.</b> Das kommt in der
    /// Ablage vor, und es ist kein Versehen: Die zweite Zeile zu lesen hieße zu raten, was
    /// darin steht. Ohne Jahr heißt die Datei „ohne-Jahr“ und wartet auf eine Hand.
    /// </summary>
    [Fact]
    public void Eine_umgebrochene_Ueberschrift_liefert_kein_Jahr()
        => Assert.Null(
            Wert(
                Bescheinigung(
                    "Ausdruck der elektronischen Lohnsteuerbescheinigung für",
                    zweiteZeile: "2024"),
                "jahr"));

    /// <summary>
    /// <b>Die Regel hängt nicht an der Rechtschreibung des Wörtchens.</b> Die Erkennung macht
    /// aus „für“ schon einmal „fur“; der Anker ist das lange Wort davor.
    /// </summary>
    [Fact]
    public void Ein_verlesenes_Woertchen_stoert_nicht()
        => Assert.Equal(
            new DateOnly(2025, 12, 31),
            Wert(
                Bescheinigung("Ausdruck der elektronischen Lohnsteuerbescheinigung fur 2025"),
                "jahr")?.Date);

    /// <summary>
    /// <b>Ohne die Regel ist eine nackte Jahreszahl kein Datum.</b> Die Eichung der einen
    /// Zeile, um die es geht: Stünde diese Lesart allgemein im Datumsleser, machte jede
    /// vierstellige Zahl neben einer Datumsbeschriftung still einen Jahrestag daraus.
    /// </summary>
    [Fact]
    public void Ohne_die_Regel_ist_eine_Jahreszahl_kein_Datum()
    {
        var ohne = new DocumentFieldRule
        {
            Key = "jahr", Label = "Jahr", Kind = DocumentValueKind.Date,
            Locator = DocumentLocator.Pattern,
            Pattern = @"Lohnsteuerbescheinigung\s+f\wr\s+((?:19|20)\d{2})",
        };

        var art = DocumentKindLibrary.IncomeTaxCertificate with { Fields = [ohne] };

        Assert.Null(extractor.Read(art, Bescheinigung()).Values
            .FirstOrDefault(w => w.Rule.Key == "jahr")?.Date);
    }

    // ── Was sie nicht verspricht ───────────────────────────────────────────────────────

    /// <summary>
    /// <b>Kein Feld für einen Betrag.</b> Die Wertspalte des Formulars überlebt die
    /// Texterkennung nicht, und ein Feld, das nie etwas fängt, wäre ein Versprechen, das die
    /// Regel nicht einlöst. Fällt diese Prüfung, hat jemand eines eingebaut — dann gehört ein
    /// echter Beleg dagegen gemessen, bevor es bleibt.
    /// </summary>
    [Fact]
    public void Kein_Feld_verspricht_einen_Betrag()
        => Assert.DoesNotContain(
            DocumentKindLibrary.IncomeTaxCertificate.Fields,
            f => f.Kind is DocumentValueKind.Money);

    /// <summary>
    /// <b>Und kein Leitwert.</b> Daran hängt der Übernahmeweg: Eine Art ohne Leitwert legt ab
    /// und schreibt nichts in den Bestand. Trüge sie einen, liefe die Übernahme in den Weg für
    /// Gehaltsabrechnungen und scheiterte dort an einem Gesamt-Brutto, das es hier nicht gibt.
    /// </summary>
    [Fact]
    public void Kein_Feld_ist_Leitwert()
        => Assert.DoesNotContain(DocumentKindLibrary.IncomeTaxCertificate.Fields, f => f.Lead);

    /// <summary>
    /// <b>Jede andere Art führt einen.</b> Die Gegenprobe zur Regel darüber: Ohne sie wäre
    /// „kein Leitwert“ keine Aussage, sondern nur ein Zustand dieser einen Art.
    /// </summary>
    [Fact]
    public void Jede_andere_Art_fuehrt_einen_Leitwert()
        => Assert.All(
            DocumentKindLibrary.All.Where(a => a != DocumentKindLibrary.IncomeTaxCertificate),
            art => Assert.Contains(art.Fields, f => f.Lead));

    /// <summary>
    /// <b>Der Name nennt das Jahr und keinen Tag.</b> Eine Datei namens
    /// „Lohnsteuerbescheinigung_2026-12-31“ nennt einen Tag, an dem nichts geschehen ist.
    /// </summary>
    [Fact]
    public void Der_Dateiname_nennt_das_Jahr()
    {
        Assert.Contains("{jahr}", DocumentKindLibrary.IncomeTaxCertificate.FileTemplate);
        Assert.DoesNotContain("{stichtag}", DocumentKindLibrary.IncomeTaxCertificate.FileTemplate);
    }

    /// <summary>
    /// <b>Sie liegt bei den Finanzen.</b> Dort hat der Inhaber die Bescheinigungen abgelegt,
    /// die schon im Bestand lagen — zu den Steuerunterlagen, wo sie gebraucht werden. Eine
    /// Leseregel, die sie nach „Arbeit“ räumte, zerschlüge diese Entscheidung.
    /// </summary>
    [Fact]
    public void Sie_liegt_bei_den_Finanzen()
        => Assert.Equal(DocumentArea.Finance, DocumentKindLibrary.IncomeTaxCertificate.Area);
}
