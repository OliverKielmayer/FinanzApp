using System.Text;
using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Das Vertragsende — und was es überall sonst bedeutet.
/// </summary>
/// <remarks>
/// <para><b>Das Feld hatte Leser und keinen Schreiber.</b> <c>EndsOn</c> stand seit jeher im
/// Bestand und wurde im Steuerbericht sogar gerechnet; einzutragen war es nirgends. Wer einen
/// beendeten Vertrag hatte, konnte das der Anwendung nicht sagen — und sie rechnete seinen
/// Betrag in jeder Kostensumme für immer weiter.</para>
/// <para><b>Ein Ende muss beim Lesen wirken.</b> Niemand fasst einen Vertrag am Tag nach
/// seinem Ende noch einmal an. Deshalb prüft diese Datei nicht nur, dass sich ein Ende
/// eintragen lässt, sondern jede Stelle, an der ein Betrag danach noch auftauchen könnte —
/// und die eine, an der er auftauchen <em>muss</em>.</para>
/// </remarks>
public sealed class ContractPeriodTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 8, 20);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private static readonly DateOnly Heute = new(2026, 8, 20);

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────

    private DocumentService Dokumente(FinanzAppDbContext context) => new(
        context, TestDatabase.PathService(root), new ObjectLabelService(context), clock,
        new PdfPigTextReader(), NullLogger<DocumentService>.Instance);

    private PropertyService Objekte()
    {
        var context = database.Context();
        return new PropertyService(
            context, Dokumente(context), clock,
            new ParticipationService(context, TestDatabase.SignedIn(null)));
    }

    private HoldingsService Bestand()
    {
        var context = database.Context();

        var dashboard = new DashboardService(
            context, new AccountService(context), TestDatabase.Portfolio(context),
            new LoanService(context), new BudgetService(context, clock), clock,
            new ParticipationService(context, TestDatabase.SignedIn(null)));

        return new HoldingsService(
            context, dashboard,
            new VehicleService(context, Dokumente(context), clock),
            TestDatabase.Portfolio(context), new AccountService(context), clock);
    }

    private CreateFormService Masken()
    {
        var context = database.Context();
        return new CreateFormService(
            context, clock, Dokumente(context), new ObjectLabelService(context),
            new NoPolicyDocumentAnalyzer());
    }

    /// <summary>Ein Objekt, an dem Verträge hängen können.</summary>
    private int Immobilie()
    {
        using var context = database.Context();
        var objekt = new Property { Name = "Haus Musterweg 3", MarketValue = 400_000m };
        context.Properties.Add(objekt);
        context.SaveChanges();
        return objekt.Id;
    }

    private int Vertrag(
        string name, decimal betrag, DateOnly? ende = null,
        int? objektId = null, string? nummer = null)
    {
        using var context = database.Context();

        var vertrag = new Contract
        {
            Name = name,
            Provider = "Stadtwerke Musterstadt",
            ContractNumber = nummer,
            Amount = betrag,
            PaymentInterval = PremiumInterval.Monthly,
            PropertyId = objektId,
            StartsOn = new DateOnly(2020, 1, 1),
            EndsOn = ende,
        };

        context.Contracts.Add(vertrag);
        context.SaveChanges();
        return vertrag.Id;
    }

    // ── Die Regel selbst ───────────────────────────────────────────────────────────────

    /// <summary>Ohne Ende läuft der Vertrag weiter.</summary>
    /// <remarks>
    /// Das ist der Normalfall und der Grund, warum das Feld leer sein darf: Ein Vertrag ohne
    /// eingetragenes Ende ist nicht „unbekannt und deshalb vorbei“, sondern laufend.
    /// </remarks>
    [Fact]
    public void Ohne_Ende_laeuft_der_Vertrag()
    {
        Assert.True(new Contract { Name = "Strom", Provider = "X" }.IsRunning(Heute));
    }

    /// <summary>
    /// Am letzten Tag läuft er noch, einen Tag später nicht mehr.
    /// </summary>
    /// <remarks>
    /// Das Ende ist der letzte <em>gültige</em> Tag, nicht der erste ungültige. Eine Grenze um
    /// einen Tag verschoben kostet einen Monatsbetrag in der Jahressumme und fällt niemandem
    /// auf — die Zahl sieht in beiden Fällen plausibel aus.
    /// </remarks>
    [Fact]
    public void Die_Grenze_liegt_am_Ende_selbst()
    {
        var vertrag = new Contract { Name = "Strom", Provider = "X", EndsOn = Heute };

        Assert.True(vertrag.IsRunning(Heute));
        Assert.True(vertrag.IsRunning(Heute.AddDays(-1)));
        Assert.False(vertrag.IsRunning(Heute.AddDays(1)));
    }

    // ── Die Objektkosten ───────────────────────────────────────────────────────────────

    /// <summary>Ein beendeter Vertrag zählt nicht in die Jahreskosten des Objekts.</summary>
    [Fact]
    public async Task Ein_beendeter_Vertrag_zaehlt_nicht_in_den_Objektkosten()
    {
        var objekt = Immobilie();
        Vertrag("Strom", 100m, objektId: objekt);
        Vertrag("Gas", 50m, objektId: objekt, ende: new DateOnly(2021, 5, 31));

        var seite = await Objekte().GetAsync(objekt);

        Assert.Equal(1_200m, seite!.CostsLastTwelveMonths);
    }

    /// <summary>
    /// Er steht trotzdem in der Vertragsliste des Objekts, und zwar als beendet.
    /// </summary>
    /// <remarks>
    /// Ihn zu verstecken wäre die bequemere Lösung und die schlechtere: Dann fehlte in der
    /// Kostensumme ein Betrag, und es gäbe nichts auf der Seite, was erklärt, warum. Siehe die
    /// Zeile im Bestand, die aus demselben Grund stehen bleibt.
    /// </remarks>
    [Fact]
    public async Task Ein_beendeter_Vertrag_steht_weiter_in_der_Liste()
    {
        var objekt = Immobilie();
        Vertrag("Gas", 50m, objektId: objekt, ende: new DateOnly(2021, 5, 31));

        var zeile = (await Objekte().GetAsync(objekt))!.Contracts.Single();

        Assert.False(zeile.IsRunning);
        Assert.Equal(new DateOnly(2021, 5, 31), zeile.EndsOn);
    }

    /// <summary>Ein laufender Vertrag trägt kein Ende und gilt als laufend.</summary>
    [Fact]
    public async Task Ein_laufender_Vertrag_bleibt_laufend()
    {
        var objekt = Immobilie();
        Vertrag("Strom", 100m, objektId: objekt);

        var zeile = (await Objekte().GetAsync(objekt))!.Contracts.Single();

        Assert.True(zeile.IsRunning);
        Assert.Null(zeile.EndsOn);
    }

    // ── Der Bestand ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Im Bestand trägt ein beendeter Vertrag keine Jahreszahl, bleibt aber stehen.
    /// </summary>
    /// <remarks>
    /// Dieselbe Trennung wie beim Arbeitsverhältnis eine Zeile darüber im selben Dienst: Die
    /// Zeile bleibt auffindbar, die Summe kennt nur Laufendes. Der Prototyp summierte beide
    /// Arbeitsverhältnisse und nannte darüber eine kleinere Zahl — zwei Größen für dasselbe.
    /// </remarks>
    [Fact]
    public async Task Im_Bestand_traegt_ein_beendeter_Vertrag_keine_Jahreszahl()
    {
        Vertrag("Strom", 100m);
        Vertrag("Gas", 50m, ende: new DateOnly(2021, 5, 31));

        var bestand = await Bestand().GetAsync(HoldingClass.Housing);

        var strom = bestand.Rows.Single(z => z.Name == "Strom");
        var gas = bestand.Rows.Single(z => z.Name == "Gas");

        Assert.Equal(1_200m, strom.YearlyCost);
        Assert.Null(gas.YearlyCost);
        Assert.Equal("beendet", gas.Note);
    }

    // ── Der Fixkostenbericht ───────────────────────────────────────────────────────────

    /// <summary>
    /// Der Fixkostenbericht lässt beendete Verträge aus.
    /// </summary>
    /// <remarks>
    /// Hier verschwindet die Zeile wirklich, und das ist der Unterschied zum Bestand: Der
    /// Bericht beantwortet die Frage „was kostet mich das Leben im Monat“. Eine Zeile mit null
    /// wäre dort keine Auskunft, sondern eine Verwechslungsgefahr.
    /// </remarks>
    [Fact]
    public async Task Der_Fixkostenbericht_laesst_beendete_Vertraege_aus()
    {
        Vertrag("Strom", 100m);
        Vertrag("Gas", 50m, ende: new DateOnly(2021, 5, 31));

        var bericht = await database.Reports(clock).GetFixedCostsAsync(new FixedCostsRequest());

        Assert.Contains(bericht.Rows, z => z.Name == "Strom");
        Assert.DoesNotContain(bericht.Rows, z => z.Name == "Gas");
    }

    // ── Die eine Stelle, an der ein beendeter Vertrag gefunden werden MUSS ─────────────

    /// <summary>
    /// Ein alter Beleg findet seinen beendeten Vertrag.
    /// </summary>
    /// <remarks>
    /// <para>Der ganze Grund, warum ein Ende eingetragen wird, ist ein Vertrag, den es nicht
    /// mehr gibt — und genau dessen Belege liegen noch in der Ablage und wollen zugeordnet
    /// werden. Eine Jahresabrechnung kommt Monate nach dem Ende.</para>
    /// <para>Ein Filter auf „läuft noch“ an dieser Stelle hätte alles kaputt gemacht, wofür
    /// das Ende gebaut wurde: Der Beleg fände nichts, und die Meldung riete dem Benutzer, den
    /// Vertrag anzulegen, den er gerade angelegt hat.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_alter_Beleg_findet_seinen_beendeten_Vertrag()
    {
        var beendet = Vertrag(
            "Strom", 100m, ende: new DateOnly(2021, 5, 31), nummer: "111 222 333 444");

        // Ein Vertragsschreiben desselben Anschlusses, Monate nach dem Ende übernommen.
        var inhalt = new PdfContent
        {
            PageCount = 2,
            ImageCount = 0,
            TextIsInvisible = false,
            Lines =
            [
                new(1, ["Ihre Vertragszusammenfassung für Ihre Stromlieferung"]),
                new(1, ["05.03.2020"]),
                new(2, ["Vertragskontonummer", "111 222 333 444"]),
                new(2, ["Ihr voraussichtlicher Lieferbeginn:01.03.2020"]),
                new(2, ["Ihr Produkt: Musterstrom Fix Natur"]),
            ],
        };

        var vorschlag = await Scan(inhalt).AnalyseAsync(
            new MemoryStream(Encoding.UTF8.GetBytes("%PDF-1.4 Zusammenfassung")), "alt.pdf");

        Assert.Equal(beendet, vorschlag.TargetId);

        // Und die Übernahme geht durch — nicht nur die Vorschau.
        var ergebnis = await Scan(inhalt).ConfirmAsync(new ConfirmScanRequest
        {
            DocumentId = vorschlag.DocumentId,
        });

        Assert.NotNull(ergebnis);

        using var context = database.Context();
        Assert.Equal(
            new DateOnly(2021, 5, 31), context.Contracts.Single(v => v.Id == beendet).EndsOn);
    }

    private sealed class StubReader(PdfContent content) : IPdfTextReader
    {
        public PdfContent Read(Stream stream) => content;
    }

    private DocumentScanService Scan(PdfContent inhalt)
    {
        var context = database.Context();

        return new DocumentScanService(
            context, Dokumente(context), TestDatabase.PathService(root),
            new DepotStatementService(context), new StubReader(inhalt), clock);
    }

    // ── Das Formular ───────────────────────────────────────────────────────────────────

    /// <summary>Beginn und Ende lassen sich beim Anlegen eintragen.</summary>
    [Fact]
    public async Task Das_Formular_nimmt_Beginn_und_Ende_entgegen()
    {
        var ergebnis = await Masken().CreateAsync(CreateObjectType.Contract, Felder(
            start: "2020-03-01", ende: "2021-05-31"));

        Assert.True(ergebnis.Ok);

        using var context = database.Context();
        var vertrag = context.Contracts.Single(c => c.Id == ergebnis.Id);

        Assert.Equal(new DateOnly(2020, 3, 1), vertrag.StartsOn);
        Assert.Equal(new DateOnly(2021, 5, 31), vertrag.EndsOn);
    }

    /// <summary>
    /// Ein Ende vor dem Beginn wird abgewiesen, und zwar am Feld.
    /// </summary>
    /// <remarks>
    /// Verdreht ergäbe die Spanne null Monate. Der Steuerbericht rechnet Verträge anteilig
    /// nach den Monaten, die sie im Jahr liefen — die Position fiele dort ohne erkennbaren
    /// Grund weg, und niemand suchte den Fehler im Vertragsformular.
    /// </remarks>
    [Fact]
    public async Task Ein_Ende_vor_dem_Beginn_wird_abgewiesen()
    {
        var ergebnis = await Masken().CreateAsync(CreateObjectType.Contract, Felder(
            start: "2021-05-31", ende: "2020-03-01"));

        Assert.False(ergebnis.Ok);
        Assert.Equal("endsOn", ergebnis.FieldKey);

        using var context = database.Context();
        Assert.Empty(context.Contracts);
    }

    /// <summary>
    /// Die Änderungsmaske bringt beide Daten mit — sonst löscht das nächste Speichern sie.
    /// </summary>
    /// <remarks>
    /// Die stillste Art, einen Wert zu verlieren: Das Formular kennt das Feld, die Vorbelegung
    /// nicht. Wer dann irgendetwas anderes am Vertrag ändert, schickt ein leeres Ende mit.
    /// </remarks>
    [Fact]
    public async Task Die_Aenderungsmaske_bringt_beide_Daten_mit()
    {
        var angelegt = await Masken().CreateAsync(CreateObjectType.Contract, Felder(
            start: "2020-03-01", ende: "2021-05-31"));

        var maske = await Masken().GetFormAsync(CreateObjectType.Contract, angelegt.Id!.Value);

        Assert.Equal("2020-03-01", maske!.Values.GetValueOrDefault("startsOn"));
        Assert.Equal("2021-05-31", maske.Values.GetValueOrDefault("endsOn"));

        // Und zurückgeschickt bleibt es stehen.
        Assert.True((await Masken().UpdateAsync(
            CreateObjectType.Contract, angelegt.Id.Value,
            new Dictionary<string, string?>(maske.Values))).Ok);

        using var context = database.Context();
        Assert.Equal(
            new DateOnly(2021, 5, 31),
            context.Contracts.Single(c => c.Id == angelegt.Id.Value).EndsOn);
    }

    /// <summary>Ein Ende lässt sich nachtragen, ohne den Vertrag neu anzulegen.</summary>
    [Fact]
    public async Task Das_Ende_laesst_sich_nachtragen()
    {
        var angelegt = await Masken().CreateAsync(CreateObjectType.Contract, Felder());
        var maske = await Masken().GetFormAsync(CreateObjectType.Contract, angelegt.Id!.Value);

        var ergebnis = await Masken().UpdateAsync(
            CreateObjectType.Contract, angelegt.Id.Value,
            new Dictionary<string, string?>(maske!.Values) { ["endsOn"] = "2021-05-31" });

        Assert.True(ergebnis.Ok);

        using var context = database.Context();
        Assert.Equal(
            new DateOnly(2021, 5, 31),
            context.Contracts.Single(c => c.Id == angelegt.Id.Value).EndsOn);
    }

    private static Dictionary<string, string?> Felder(string? start = null, string? ende = null)
        => new()
        {
            ["provider"] = "Stadtwerke Musterstadt",
            ["name"] = "Strom",
            ["amount"] = "100,00",
            ["rhythm"] = nameof(PremiumInterval.Monthly),
            ["objekt"] = "Lebenshaltung",
            ["startsOn"] = start,
            ["endsOn"] = ende,
        };

    public void Dispose()
    {
        database.Dispose();

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
