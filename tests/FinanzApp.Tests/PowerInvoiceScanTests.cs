using System.Text;
using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Was eine Stromrechnung am Vertrag hinterlässt.
/// </summary>
/// <remarks>
/// <para><b>Der Verbrauch ist das Eigene dieser Art.</b> Grund- und Arbeitspreis bringt das
/// Vertragsschreiben mit; die Menge, die durch den Zähler ging, steht nur auf der Rechnung —
/// und dort nicht als eine Zahl, sondern verteilt auf ein bis vier Preiszeilen.</para>
/// <para><b>Gerechnet wird nur, wenn die Rechnung aufgeht.</b> Fehlt eine Zeile, ist die
/// Mengensumme zu klein, und an ihr selbst ist das nicht zu sehen. Die Beträge derselben
/// Zeilen müssen deshalb den ausgewiesenen Abrechnungsbetrag netto treffen.</para>
/// </remarks>
public sealed class PowerInvoiceScanTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 3, 20);
    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private readonly int vertragId;

    public PowerInvoiceScanTests()
    {
        using var context = database.Context();

        var vertrag = new Contract
        {
            Name = "Strom",
            Provider = "Musterstrom AG",

            // Mit Leerzeichen wie auf dem Papier — zugeordnet wird über die Ziffern.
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

    /// <summary>Analysieren und übernehmen — der ganze Weg.</summary>
    private async Task UebernehmenAsync(PdfContent inhalt)
    {
        var vorschlag = await Service(inhalt).AnalyseAsync(
            new MemoryStream(Encoding.UTF8.GetBytes("%PDF-1.4 Stromrechnung")), "rechnung.pdf");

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

    private static PdfLine Line(int seite, params string[] zellen) => new(seite, zellen);

    /// <summary>Eine Jahresabrechnung, im Zellenschnitt der abgelegten Rechnungen.</summary>
    /// <param name="posten">Die Zeilen unter „Abrechnung aus Messwerten“.</param>
    /// <param name="netto">
    /// Der ausgewiesene Nettobetrag. Ein verstellter Wert ist eine Rechnung, deren Zeilen
    /// nicht vollständig gelesen wurden.
    /// </param>
    private static PdfContent Rechnung(
        IReadOnlyList<PdfLine>? posten = null, string netto = "420,00")
    {
        List<PdfLine> zeilen =
        [
            Line(1, "Musterstrom AG | Musterstraße 1 | 11111 Musterstadt", "Ihre Rechnung"),
            Line(1, "Ihr Vertragskonto 111 222 333 444", "203", "Y32"),
            Line(1, "05.03.2026"),
            Line(1, "Jahresabrechnung", "Nettobetrag", "Umsatzsteuer", "Bruttobetrag"),
            Line(1, "Strom", "420,00 € (19,0 %)", "79,80 €", "499,80 €"),
            Line(1, "Forderung", "23,80 €"),
            Line(2, "Seite 2, 05.03.2026 Ihr Vertragskonto 111 222 333 444"),
            Line(2, "Berechnungsnachweis zur Rechnung vom 05.03.2026"),
            Line(2, "Rechnungsnummer 111222333444, Abrechnungszeitraum 01.01.2025 bis 31.12.2025"),
            Line(2, "Lieferstelle: Musterweg 3, 12345 Musterstadt"),
            Line(2, "Berechnungsgrundlagen für Strom"),
            Line(2, "Zähler: 99887766"),
            Line(2, "Abrechnungsgrundlage: Musterstrom Fix Natur"),
        ];

        zeilen.AddRange(posten ??
        [
            Line(2, "Verbrauchspreis (01.01.25 bis 31.12.25)",
                "30,00 Ct/kWh x 1.000 kWh", "300,00 €"),
            Line(2, "Grundpreis (01.01.25 bis 31.12.25)", "Jahresbetrag", "=", "120,00 €"),
        ]);

        zeilen.AddRange(
        [
            Line(2, "Abrechnungsbetrag netto", netto + " €"),
            Line(2, "19,0 % Umsatzsteuer", "79,80 €"),
            Line(2, "Abrechnungsbetrag brutto", "499,80 €"),
            Line(2, "Information zur Abrechnung:"),
        ]);

        return new PdfContent
        {
            PageCount = 2,
            ImageCount = 0,
            TextIsInvisible = false,
            Lines = zeilen,
        };
    }

    public void Dispose() => database.Dispose();

    // ── Der Verbrauch ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// Die Mengen der Preiszeilen ergeben zusammen den Verbrauch.
    /// </summary>
    /// <remarks>
    /// Er gilt <b>ab dem Beginn</b> des abgerechneten Zeitraums und nicht ab seinem Ende — eine
    /// Kennzahl trägt ein Von-Datum, und „Verbrauch ab dem 31.12.“ wäre herumgedreht.
    /// </remarks>
    [Fact]
    public async Task Der_Verbrauch_wird_als_Kennzahl_geschrieben()
    {
        await UebernehmenAsync(Rechnung());

        var verbrauch = Kennzahlen().Single(f => f.Key == "verbrauch");

        Assert.Equal(1000m, verbrauch.Number);
        Assert.Equal("kWh", verbrauch.Unit);
        Assert.Equal(new DateOnly(2025, 1, 1), verbrauch.ValidFrom);
    }

    /// <summary>
    /// Hoch- und Niedertarif werden zusammengezählt.
    /// </summary>
    [Fact]
    public async Task Zwei_Zaehlwerke_ergeben_einen_Verbrauch()
    {
        await UebernehmenAsync(Rechnung(
            posten:
            [
                Line(2, "Verbrauchspreis HT (01.01.25 bis 31.12.25)",
                    "30,00 Ct/kWh x 400 kWh", "120,00 €"),
                Line(2, "Verbrauchspreis NT (01.01.25 bis 31.12.25)",
                    "30,00 Ct/kWh x 600 kWh", "180,00 €"),
                Line(2, "Grundpreis (01.01.25 bis 31.12.25)", "Jahresbetrag", "=", "120,00 €"),
            ]));

        Assert.Equal(1000m, Kennzahlen().Single(f => f.Key == "verbrauch").Number);
    }

    /// <summary>
    /// Geht die Rechnung nicht auf, wird kein Verbrauch geschrieben.
    /// </summary>
    /// <remarks>
    /// <para>Die Prüfung, an der die ganze Rechnerei hängt. Eine übersehene Zeile macht die
    /// Mengensumme zu klein — und zwar still: An „700 kWh“ ist nicht zu erkennen, dass es 1.000
    /// sein müssten. Die Beträge derselben Zeilen haben dagegen eine Gegenzahl auf dem Papier.</para>
    /// <para>Hier fehlt dem Zeilensatz die Grundpreiszeile, während der ausgewiesene
    /// Nettobetrag sie weiter enthält.</para>
    /// </remarks>
    [Fact]
    public async Task Geht_die_Rechnung_nicht_auf_bleibt_der_Verbrauch_aus()
    {
        await UebernehmenAsync(Rechnung(
            posten:
            [
                Line(2, "Verbrauchspreis (01.01.25 bis 31.12.25)",
                    "30,00 Ct/kWh x 1.000 kWh", "300,00 €"),
            ]));

        Assert.DoesNotContain(Kennzahlen(), f => f.Key == "verbrauch");
    }

    /// <summary>
    /// Was trotzdem ankommt: Tarif, Zählernummer und Vertragskonto.
    /// </summary>
    /// <remarks>
    /// Eine Rechnung, deren Zeilen nicht aufgehen, ist nicht wertlos — nur ihr Verbrauch ist es.
    /// </remarks>
    [Fact]
    public async Task Die_uebrigen_Kennzahlen_kommen_auch_ohne_Verbrauch_an()
    {
        await UebernehmenAsync(Rechnung(
            posten: [Line(2, "Verbrauchspreis (01.01.25 bis 31.12.25)",
                "30,00 Ct/kWh x 1.000 kWh", "300,00 €")]));

        var kennzahlen = Kennzahlen();

        Assert.Equal("Musterstrom Fix Natur", kennzahlen.Single(f => f.Key == "tarif").Text);
        Assert.Equal("99887766", kennzahlen.Single(f => f.Key == "zaehlernummer").Text);
        Assert.Equal("111 222 333 444", kennzahlen.Single(f => f.Key == "vertragskonto").Text);
    }

    /// <summary>
    /// Eine Zeile ohne lesbaren Betrag lässt die Summe ausfallen.
    /// </summary>
    /// <remarks>
    /// Ungelesen und null sehen in einer Summe gleich aus, und das ist genau der Unterschied,
    /// auf den es hier ankommt: Die Zeile ist da, ihre Menge steht lesbar daneben — nur ihr
    /// Betrag ist beschädigt. Ohne diesen Zweig liefe die Summe über einen Wert, den niemand
    /// gelesen hat.
    /// </remarks>
    [Fact]
    public async Task Eine_Zeile_ohne_lesbaren_Betrag_laesst_den_Verbrauch_aus()
    {
        await UebernehmenAsync(Rechnung(
            posten:
            [
                // „3OO,OO €“ — die Texterkennung hat die Nullen als Buchstaben gelesen.
                Line(2, "Verbrauchspreis (01.01.25 bis 31.12.25)",
                    "30,00 Ct/kWh x 1.000 kWh", "3OO,OO €"),
                Line(2, "Grundpreis (01.01.25 bis 31.12.25)", "Jahresbetrag", "=", "120,00 €"),
            ]));

        Assert.DoesNotContain(Kennzahlen(), f => f.Key == "verbrauch");
    }

    // ── Was eine Rechnung nicht darf ───────────────────────────────────────────────────

    /// <summary>
    /// Eine Rechnung setzt den Vertragsbeginn nicht.
    /// </summary>
    /// <remarks>
    /// Ihr Stichtag ist der Anfang des abgerechneten Zeitraums, nicht der Tag, an dem der
    /// Vertrag begann. Übernommen als Beginn stünde am Vertrag der 1. Januar des abgerechneten
    /// Jahres — eine Behauptung, die auf keinem Papier steht, und beim nächsten Jahr eine
    /// andere.
    /// </remarks>
    [Fact]
    public async Task Eine_Rechnung_setzt_den_Vertragsbeginn_nicht()
    {
        await UebernehmenAsync(Rechnung());

        Assert.Null(Vertrag().StartsOn);
    }

    /// <summary>
    /// Der Beleg hängt danach am Vertrag.
    /// </summary>
    [Fact]
    public async Task Die_Rechnung_wird_dem_Vertrag_zugeordnet()
    {
        await UebernehmenAsync(Rechnung());

        using var context = database.Context();

        Assert.Contains(
            context.DocumentLinks,
            l => l.TargetType == LinkTargetType.Contract && l.TargetId == vertragId);
    }
}
