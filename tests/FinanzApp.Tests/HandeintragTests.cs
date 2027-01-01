using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Was mit einer Zahl geschieht, die ein Mensch in den Prüfschritt tippt.
/// </summary>
/// <remarks>
/// <para><b>Sie lebte bisher nur im Zielobjekt.</b> Die Übernahme benutzte sie und legte sie
/// nicht ab; beim nächsten Öffnen stand das Feld wieder auf „nicht gelesen“. Drückte dann
/// jemand ein zweites Mal „Werte übernehmen“, griff der Rückfall — bei einer Abrechnung
/// das Netto — und überschrieb die getippte Zahl lautlos.</para>
/// <para><b>Was dabei nicht geschehen darf:</b> eine Lesung verdrängen. Steht eine da, ist die
/// Eingabe ein Widerspruch zu ihr, und beide nebeneinander zu behalten ist der Sinn des
/// Abdrucks. Der zweite Test hier prüft genau das.</para>
/// <para>Die Zahlen und Namen sind erfunden.</para>
/// </remarks>
public sealed class HandeintragTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2027, 1, 8);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private int eingeliefert;

    public HandeintragTests()
    {
        using var context = database.Context();

        context.Employments.Add(new Employment
        {
            Employer = "Musterbetrieb GmbH",
            Position = "Sachbearbeitung",
            StartsOn = new DateOnly(2019, 10, 1),
            IsActive = true,
            GrossMonthly = 9000m,
        });

        context.SaveChanges();
    }

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────────

    private sealed class StubReader(PdfContent content) : IPdfTextReader
    {
        public PdfContent Read(Stream stream) => content;
    }

    /// <summary>Ein Brutto von 9.000,00 und ein Netto von 5.000,00.</summary>
    private const string Brutto = "9.000,00";
    private const string Netto = "5.000,00";

    /// <summary>
    /// Eine Abrechnung, aus der sich <b>kein</b> Auszahlungsbetrag lesen lässt.
    /// </summary>
    /// <remarks>
    /// Weder eine Kontozeile mit IBAN noch eine Spaltenüberschrift „Auszahlungsbetrag“ — die
    /// beiden Wege, auf denen die Regel ihn sonst findet. Genau so kommt eine abfotografierte
    /// Abrechnung herein, deren Wertzeile die Texterkennung zerschlagen hat.
    /// </remarks>
    private static PdfContent Abrechnung() => new()
    {
        PageCount = 1,
        ImageCount = 1,
        TextIsInvisible = false,
        Lines =
        [
            new(1, ["Abrechnung der Brutto/Netto-Bezüge für Dezember 2025"]),
            new(1, ["Musterbetrieb GmbH"]),
            new(1, ["Lohnsteuer 1.000,00"]),
            new(1, ["Steuer/Sozialversicherung " + Brutto]),
            new(1, ["Netto-Bezüge / Netto-Abzüge " + Netto]),
            new(1, ["Abrechnungsdatum 22.12.2025"]),
        ],
    };

    private DocumentScanService Scans(FinanzAppDbContext context)
    {
        var paths = TestDatabase.PathService(root);

        var documents = new DocumentService(
            context, paths, new ObjectLabelService(context), clock,
            new PdfPigTextReader(), NullLogger<DocumentService>.Instance);

        return new DocumentScanService(
            context, documents, paths, new DepotStatementService(context),
            new StubReader(Abrechnung()), clock);
    }

    private async Task<int> EinliefernAsync()
    {
        using var context = database.Context();

        var documents = new DocumentService(
            context, TestDatabase.PathService(root), new ObjectLabelService(context), clock,
            new PdfPigTextReader(), NullLogger<DocumentService>.Instance);

        var intake = new ScanIntakeService(
            context, Scans(context), documents,
            new ScanInboxService(context, documents, clock), new AssetSheetParser(),
            new CamtStatementParser(), TestDatabase.NoActions(context, clock), clock);

        var datei = "%PDF-1.4 Abrechnung " + ++eingeliefert;

        var ergebnis = await intake.TakeInAsync(
            new MemoryStream(System.Text.Encoding.UTF8.GetBytes(datei)),
            "Abrechnung.pdf", "C:/Scans/Abrechnung.pdf");

        return ergebnis.DocumentId;
    }

    private async Task<ScanResultDto> UebernehmenAsync(
        int belegId, Dictionary<string, string>? eingaben = null, bool ersetzen = false)
    {
        using var context = database.Context();

        return await Scans(context).ConfirmAsync(new ConfirmScanRequest
        {
            DocumentId = belegId,
            Values = eingaben,
            Replace = ersetzen,
        });
    }

    private async Task<ScanAnalysisDto> PruefenAsync(
        int belegId, Dictionary<string, string>? eingaben = null)
    {
        using var context = database.Context();
        return await Scans(context).ReviewAsync(belegId, values: eingaben);
    }

    private DocumentExtraction? Abdruck(int belegId, string feld)
    {
        using var context = database.Context();
        return context.DocumentExtractions
            .FirstOrDefault(x => x.DocumentId == belegId && x.FieldKey == feld);
    }

    private static ScanFieldDto? Feld(ScanAnalysisDto schirm, string schluessel)
        => schirm.Fields.FirstOrDefault(f => f.Key == schluessel);

    // ── Die Lage, die es zu prüfen gilt ────────────────────────────────────────────────────

    /// <summary>
    /// <b>Die Grundlage aller folgenden Tests:</b> Aus dieser Abrechnung liest keine Regel
    /// einen Auszahlungsbetrag. Stimmte das nicht, prüften alle anderen etwas anderes, als
    /// sie behaupten.
    /// </summary>
    [Fact]
    public async Task Die_Abrechnung_gibt_keinen_Auszahlungsbetrag_her()
    {
        var belegId = await EinliefernAsync();

        var schirm = await PruefenAsync(belegId);

        Assert.True(Feld(schirm, "auszahlung")?.Missing);
        Assert.NotNull(Feld(schirm, "brutto")?.Number);
        Assert.NotNull(Feld(schirm, "netto")?.Number);
    }

    // ── Festhalten ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Eine_eingetragene_Zahl_ohne_Lesung_bleibt_am_Beleg()
    {
        var belegId = await EinliefernAsync();

        await UebernehmenAsync(belegId, new() { ["auszahlung"] = "4.800,00" });

        var abdruck = Abdruck(belegId, "auszahlung");

        Assert.NotNull(abdruck);
        Assert.Equal("4.800,00", abdruck.Value);
        Assert.True(abdruck.ByHand);
        Assert.True(abdruck.Confirmed);
        Assert.Null(abdruck.SourcePage);
    }

    /// <summary>
    /// <b>Und eine Lesung wird dabei nicht verdrängt.</b> Das ist die Entscheidung, die im
    /// Abdruck selbst begründet steht: Was vom Papier kam, muss dort erkennbar bleiben —
    /// sonst fände sich die Zahl nicht mehr, gegen die sich die Eingabe vergleichen lässt.
    /// </summary>
    [Fact]
    public async Task Eine_Lesung_wird_von_der_Eingabe_nicht_verdraengt()
    {
        var belegId = await EinliefernAsync();

        await UebernehmenAsync(belegId, new() { ["netto"] = "1.234,56" });

        var abdruck = Abdruck(belegId, "netto");

        Assert.NotNull(abdruck);
        Assert.Equal(Netto, abdruck.Value);
        Assert.False(abdruck.ByHand);
    }

    /// <summary>
    /// <b>Ein Feld, das diese Art nicht kennt, entsteht nicht.</b> Sonst wüchse der Abdruck
    /// mit jedem Tippfehler in einer Maske um eine Zeile, die niemand mehr liest.
    /// </summary>
    [Fact]
    public async Task Ein_Feld_ausserhalb_der_Art_wird_nicht_geschrieben()
    {
        var belegId = await EinliefernAsync();

        await UebernehmenAsync(belegId, new() { ["gibtesnicht"] = "1,00" });

        Assert.Null(Abdruck(belegId, "gibtesnicht"));
    }

    // ── Zurücklesen ────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Der_Eintrag_steht_beim_naechsten_Pruefschritt_wieder_da()
    {
        var belegId = await EinliefernAsync();

        await UebernehmenAsync(belegId, new() { ["auszahlung"] = "4.800,00" });

        var feld = Feld(await PruefenAsync(belegId), "auszahlung");

        Assert.NotNull(feld);
        Assert.False(feld.Missing);
        Assert.True(feld.ByHand);
        Assert.Equal(4800m, feld.Number);
    }

    /// <summary>
    /// <b>Was die Maske diesmal schickt, gilt vor dem Gespeicherten.</b> Wer gerade tippt,
    /// berichtigt damit auch seine eigene frühere Eingabe.
    /// </summary>
    [Fact]
    public async Task Was_die_Maske_schickt_gilt_vor_dem_Gespeicherten()
    {
        var belegId = await EinliefernAsync();

        await UebernehmenAsync(belegId, new() { ["auszahlung"] = "4.800,00" });

        var feld = Feld(
            await PruefenAsync(belegId, new() { ["auszahlung"] = "4.900,00" }), "auszahlung");

        Assert.Equal(4900m, feld?.Number);
    }

    /// <summary>
    /// <b>Eine zweite Eingabe ersetzt die erste.</b>
    /// </summary>
    /// <remarks>
    /// Ohne diesen Zweig stuende beim naechsten Oeffnen wieder die alte Zahl, waehrend im Ziel
    /// laengst die neue steht — derselbe Widerspruch wie zuvor, nur eine Runde spaeter.
    /// </remarks>
    [Fact]
    public async Task Eine_zweite_Eingabe_ersetzt_die_erste()
    {
        var belegId = await EinliefernAsync();

        await UebernehmenAsync(belegId, new() { ["auszahlung"] = "4.800,00" });
        await UebernehmenAsync(belegId, new() { ["auszahlung"] = "4.900,00" }, ersetzen: true);

        Assert.Equal("4.900,00", Abdruck(belegId, "auszahlung")?.Value);
        Assert.Equal(4900m, Feld(await PruefenAsync(belegId), "auszahlung")?.Number);
    }

    // ── Der Fall, der das Ganze ausgelöst hat ──────────────────────────────────────────────

    /// <summary>
    /// <b>Eine zweite Übernahme nimmt den Eintrag und nicht den Rückfall.</b>
    /// </summary>
    /// <remarks>
    /// Ohne den festgehaltenen Eintrag stünde hier das Netto: <c>Payout = auszahlung ?? netto</c>.
    /// Der Mensch sähe daneben „wird übernommen“ und bekäme eine andere Zahl, ohne Meldung.
    /// </remarks>
    [Fact]
    public async Task Die_zweite_Uebernahme_nimmt_den_Eintrag_und_nicht_den_Rueckfall()
    {
        var belegId = await EinliefernAsync();

        await UebernehmenAsync(belegId, new() { ["auszahlung"] = "4.800,00" });
        await UebernehmenAsync(belegId, ersetzen: true);

        using var context = database.Context();
        var zeile = context.Payslips.Single(p => p.DocumentId == belegId);

        Assert.Equal(4800m, zeile.Payout);
        Assert.NotEqual(5000m, zeile.Payout);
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
