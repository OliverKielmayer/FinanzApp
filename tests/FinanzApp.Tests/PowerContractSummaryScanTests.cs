using System.Text;
using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Was eine Vertragszusammenfassung am Vertrag hinterlässt.
/// </summary>
/// <remarks>
/// <para><b>Die Schlüssel sind dieselben wie beim Vertragsschreiben</b> — darauf kommt es an.
/// Zwei Verträge vergleichen heißt, dass beide ihre Grundgrößen unter demselben Namen
/// ablegen; zwei Absender, die „Grundpreis“ verschieden nennen, sind nicht vergleichbar.</para>
/// <para><b>Zwei Tarife sind der eine Fall, den es vorher nicht gab.</b> Hoch- und Niedertarif
/// gehören beide an den Vertrag, und einen davon als „den“ Arbeitspreis abzulegen wäre still
/// falsch. Die Beschriftung sagt es deshalb, sobald es zwei gibt.</para>
/// </remarks>
public sealed class PowerContractSummaryScanTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 3, 20);
    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private readonly int vertragId;

    public PowerContractSummaryScanTests()
    {
        using var context = database.Context();

        var vertrag = new Contract
        {
            Name = "Strom",
            Provider = "Musterstrom AG",
            ContractNumber = "111 222 333 444",
            Area = DocumentArea.Housing,
        };

        context.Contracts.Add(vertrag);
        context.SaveChanges();

        vertragId = vertrag.Id;
    }

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────

    private sealed class StubReader(PdfContent content) : IPdfTextReader
    {
        public PdfContent Read(Stream stream) => content;
    }

    private DocumentScanService Service(PdfContent inhalt)
    {
        var context = database.Context();

        var documents = new DocumentService(
            context,
            TestDatabase.PathService(root),
            new ObjectLabelService(context),
            clock,
            new PdfPigTextReader(), NullLogger<DocumentService>.Instance);

        return new DocumentScanService(
            context,
            documents,
            TestDatabase.PathService(root),
            new DepotStatementService(context),
            new StubReader(inhalt),
            clock);
    }

    private async Task UebernehmenAsync(PdfContent inhalt)
    {
        var vorschlag = await Service(inhalt).AnalyseAsync(
            new MemoryStream(Encoding.UTF8.GetBytes("%PDF-1.4 Zusammenfassung")), "vertrag.pdf");

        await Service(inhalt).ConfirmAsync(new ConfirmScanRequest
        {
            DocumentId = vorschlag.DocumentId,
        });
    }

    private Contract Vertrag()
    {
        using var context = database.Context();
        return context.Contracts.Single(c => c.Id == vertragId);
    }

    private List<ContractFact> Kennzahlen()
    {
        using var context = database.Context();
        return [.. context.ContractFacts.Where(f => f.ContractId == vertragId)];
    }

    private ContractFact Kennzahl(string key)
        => Kennzahlen().Single(f => f.Key == key);

    private static PdfLine Line(int seite, params string[] zellen) => new(seite, zellen);

    /// <summary>
    /// Eine Zusammenfassung mit allem, was die Übernahme braucht — und einer Preistafel nach
    /// Wahl.
    /// </summary>
    private static PdfContent Zusammenfassung(IReadOnlyList<PdfLine>? preise = null) => new()
    {
        PageCount = 4,
        ImageCount = 1,
        TextIsInvisible = false,
        Lines =
        [
            Line(1, "Ihre Vertragszusammenfassung für Ihre Stromlieferung"),
            Line(1, "05.03.2020"),
            Line(2, "Vertragskontonummer", "111 222 333 444"),
            Line(2, "Zählernummer", "99887766"),
            Line(2, "Ihr voraussichtlicher Lieferbeginn:01.03.2020"),
            Line(2, "Ihr Produkt: Musterstrom Fix Natur"),
            Line(2, "Sie haben eine eingeschränkte Preisgarantie bis 31.12.2021."),
            Line(2, "Der Vertrag kann unter Einhaltung einer Frist von 1 Monat erstmals zum "
                    + "01.09.2021 gekündigt wer-"),
            Line(3, "Juli", "31.07.2020", "300,00 €"),
            Line(3, "19% 57,00 €", "357,00 €"),
            Line(3, "Stand:30.01.2020", "Nettopreis", "Endpreis inkl.19 % USt.*"),
            .. preise ??
            [
                Line(3, "Verbrauchspreis pro kWh", "20,00 Ct", "23,80 Ct"),
                Line(3, "Grundpreis pro Monat"),
                Line(3, "bei konventioneller/moderner Messeinrichtung", "10,00 €", "11,90 €"),
            ],
        ],
    };

    /// <summary>Die Preistafel eines Wärmestromvertrags: zwei Tarife, Grundpreis je Jahr.</summary>
    private static IReadOnlyList<PdfLine> Zweitarif() =>
    [
        Line(3, "Verbrauchspreis pro kWh"),
        Line(3, "Niedertarifzeit (Nachtaufladung)", "20,00. Ct", "23,80 Ct"),
        Line(3, "Hochtarifzeit (Tagnachladung)", "30,00 Ct", "35,70 Ct"),
        Line(3, "Grundpreis pro Jahr"),
        Line(3, "bei konventioneller/moderner Messeinrichtung", "100,00 €", "119,00 €"),
    ];

    // ── Ein Tarif oder zwei ────────────────────────────────────────────────────────────

    /// <summary>Bei einem Tarif heißt die Kennzahl schlicht „Arbeitspreis“.</summary>
    [Fact]
    public async Task Mit_einem_Tarif_heisst_die_Kennzahl_nur_Arbeitspreis()
    {
        await UebernehmenAsync(Zusammenfassung());

        Assert.Equal("Arbeitspreis", Kennzahl("arbeitspreis").Label);
        Assert.DoesNotContain(Kennzahlen(), f => f.Key == "arbeitspreis_nt");
    }

    /// <summary>
    /// Bei zwei Tarifen sagt die Beschriftung, welcher von beiden dasteht.
    /// </summary>
    /// <remarks>
    /// Der Schlüssel bleibt derselbe — sonst verglichen sich ein Eintarif- und ein
    /// Zweitarifvertrag nicht mehr. Nur die Beschriftung wird genauer, und zwar genau dann,
    /// wenn daneben ein zweiter Preis steht.
    /// </remarks>
    [Fact]
    public async Task Mit_zwei_Tarifen_heisst_sie_Arbeitspreis_Hochtarif()
    {
        await UebernehmenAsync(Zusammenfassung(Zweitarif()));

        Assert.Equal("Arbeitspreis Hochtarif", Kennzahl("arbeitspreis").Label);
        Assert.Equal("Arbeitspreis Niedertarif", Kennzahl("arbeitspreis_nt").Label);
    }

    /// <summary>Beide Tarife liegen in Euro je Kilowattstunde, nicht in Cent.</summary>
    /// <remarks>
    /// Die Einheit ist bei jeder Zahl Pflicht: 23,80 ct/kWh und 0,2380 €/kWh sind dieselbe
    /// Größe, und ein Vergleich, bei dem einer in Cent abliegt, ist still falsch.
    /// </remarks>
    [Fact]
    public async Task Beide_Tarife_liegen_in_Euro_je_Kilowattstunde()
    {
        await UebernehmenAsync(Zusammenfassung(Zweitarif()));

        Assert.Equal(0.3570m, Kennzahl("arbeitspreis").Number);
        Assert.Equal("€/kWh", Kennzahl("arbeitspreis").Unit);
        Assert.Equal(0.2380m, Kennzahl("arbeitspreis_nt").Number);
        Assert.Equal("€/kWh", Kennzahl("arbeitspreis_nt").Unit);
    }

    // ── Der Grundpreis und seine Einheit ───────────────────────────────────────────────

    /// <summary>Der Grundpreis bleibt in der Einheit, in der er dasteht.</summary>
    /// <remarks>
    /// Ein Jahrespreis durch zwölf stünde auf keinem Papier. Der Schlüssel ist derselbe, die
    /// Einheit nicht — und sie ist es, die den Vergleich trägt.
    /// </remarks>
    [Fact]
    public async Task Der_Grundpreis_behaelt_seine_Einheit()
    {
        await UebernehmenAsync(Zusammenfassung(Zweitarif()));

        Assert.Equal(119.00m, Kennzahl("grundpreis").Number);
        Assert.Equal("€/Jahr", Kennzahl("grundpreis").Unit);
    }

    [Fact]
    public async Task Beim_Monatsblatt_steht_die_Monatseinheit()
    {
        await UebernehmenAsync(Zusammenfassung());

        Assert.Equal(11.90m, Kennzahl("grundpreis").Number);
        Assert.Equal("€/Monat", Kennzahl("grundpreis").Unit);
    }

    // ── Die übrigen Kennzahlen ─────────────────────────────────────────────────────────

    /// <summary>Die Preisgarantie wird als Datum abgelegt, nicht als Text.</summary>
    [Fact]
    public async Task Die_Preisgarantie_wird_als_Datum_abgelegt()
    {
        await UebernehmenAsync(Zusammenfassung());

        var garantie = Kennzahl("preisgarantie_bis");

        Assert.Equal(ContractFactKind.Date, garantie.Kind);
        Assert.Equal(new DateOnly(2021, 12, 31), garantie.Date);
    }

    /// <summary>
    /// Ein Vertragsschreiben setzt den Vertragsbeginn — anders als eine Rechnung.
    /// </summary>
    /// <remarks>
    /// Hier steht der Lieferbeginn als solcher auf dem Papier. Eine Jahresabrechnung trägt an
    /// derselben Stelle nur den Anfang ihres Abrechnungszeitraums und darf den Beginn deshalb
    /// nicht anfassen.
    /// </remarks>
    [Fact]
    public async Task Eine_Zusammenfassung_setzt_den_Vertragsbeginn()
    {
        await UebernehmenAsync(Zusammenfassung());

        Assert.Equal(new DateOnly(2020, 3, 1), Vertrag().StartsOn);
    }

    /// <summary>Abschlag und Tarif kommen mit.</summary>
    [Fact]
    public async Task Abschlag_und_Tarif_kommen_mit()
    {
        await UebernehmenAsync(Zusammenfassung());

        Assert.Equal(357.00m, Kennzahl("abschlag").Number);
        Assert.Equal("Musterstrom Fix Natur", Kennzahl("tarif").Text);
    }

    public void Dispose()
    {
        database.Dispose();

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
