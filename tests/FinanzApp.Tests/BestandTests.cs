using System.Text;
using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Das Nachziehen einer gewachsenen Ablage.
/// </summary>
/// <remarks>
/// <para>Gemessen an einer echten Ablage: Auf nachgezogenem Material griff fast nie eine
/// Leseregel. Das ist kein Mangel der Regeln — sie sind für den täglichen Zulauf geschrieben,
/// für Statusberichte und Abrechnungen, die jeden Monat gleich aussehen. Ein über Jahre
/// gewachsenes Archiv ist anderes Papier.</para>
/// <para>Daraus folgen die beiden Regeln, die hier geprüft werden. Der Bestand kommt nicht in
/// den Posteingang, weil Hunderte unerkannte Zettel dort die wenigen begraben würden, die
/// wirklich auf eine Entscheidung warten. Und der Ordner, in dem eine Datei lag, gilt als
/// Bereich, wo sonst nichts bekannt ist — ohne ihn läge der ganze Bestand unter „Sonstiges“,
/// und ein Bereichsfilter mit einer einzigen Schublade ist keiner.</para>
/// </remarks>
public sealed class BestandTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 13);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private sealed class StubReader(PdfContent content) : IPdfTextReader
    {
        public PdfContent Read(Stream stream) => content;
    }

    private ScanIntakeService Service(PdfContent inhalt, FinanzAppDbContext context)
    {
        var paths = TestDatabase.PathService(root);
        var documents = new DocumentService(
            context, paths, new ObjectLabelService(context), clock,
            new PdfPigTextReader(), NullLogger<DocumentService>.Instance);

        var scans = new DocumentScanService(
            context, documents, paths, new DepotStatementService(context),
            new StubReader(inhalt), clock);

        return new ScanIntakeService(
            context, scans, documents, new ScanInboxService(context, documents, clock),
            new AssetSheetParser(), new CamtStatementParser(),
            TestDatabase.NoActions(context, clock), clock);
    }

    private int eingeliefert;

    private async Task<ScanIntakeResultDto> Einliefern(
        PdfContent inhalt, IntakeSource weg, DocumentArea? bereich = null)
    {
        using var context = database.Context();
        var datei = $"%PDF-1.4 Beleg {++eingeliefert}";

        return await Service(inhalt, context).TakeInAsync(
            new MemoryStream(Encoding.UTF8.GetBytes(datei)), "Scannen0007.pdf",
            source: null, via: weg, bereich: bereich);
    }

    private static PdfContent Inhalt(params string[] zeilen) => new()
    {
        PageCount = 1,
        Lines = [.. zeilen.Select(z => new PdfLine(1, [z]))],
        TextIsInvisible = false,
        ImageCount = 0,
    };

    /// <summary>Ein Zettel, den keine Leseregel einordnet — erfundene Angaben.</summary>
    private static PdfContent Unbekannt() => Inhalt(
        "Musterverein für Gartenbau e. V.",
        "Einladung zur Jahresversammlung",
        "Wir treffen uns wie immer im Gemeindehaus.");

    /// <summary>Ein Gebührenbescheid, den die Leseregeln kennen — erfundene Angaben.</summary>
    private static PdfContent Bescheid() => Inhalt(
        "Landkreis Musterkreis Abfallwirtschaftsamt",
        "Musterstadt, den 12.03.2026",
        "Abfallgebührenbescheid 2026",
        "Festsetzung der Gebühr nach Veranlagung",
        "Gesamtbetrag 2026 63,40",
        "Gegen diesen Bescheid kann Widerspruch erhoben werden");

    private int ImEingang()
    {
        using var context = database.Context();
        return context.ScanInbox.Count();
    }

    private Document Geladen(int id)
    {
        using var context = database.Context();
        return context.Documents.Single(d => d.Id == id);
    }

    // ── Der Posteingang bleibt eine Arbeitsliste ───────────────────────────────────────────

    [Fact]
    public async Task Der_Bestand_legt_keinen_Eintrag_im_Posteingang_an()
    {
        var ergebnis = await Einliefern(Unbekannt(), IntakeSource.Archive);

        Assert.Equal(0, ImEingang());
        Assert.Null(ergebnis.InboxId);

        // Abgelegt ist er trotzdem — sonst wäre er verloren und nicht nur unaufdringlich.
        Assert.NotEqual(0, ergebnis.DocumentId);
        Assert.Equal("Scannen0007.pdf", Geladen(ergebnis.DocumentId).FileName);
    }

    [Theory]
    [InlineData(IntakeSource.None)]
    [InlineData(IntakeSource.Folder)]
    [InlineData(IntakeSource.Mailbox)]
    [InlineData(IntakeSource.Camera)]
    public async Task Jeder_andere_Weg_legt_weiter_einen_Eintrag_an(IntakeSource weg)
    {
        var ergebnis = await Einliefern(Unbekannt(), weg);

        Assert.Equal(1, ImEingang());
        Assert.NotNull(ergebnis.InboxId);
    }

    /// <summary>Auch ein erkannter Beleg aus dem Bestand bleibt aus der Arbeitsliste.</summary>
    /// <remarks>
    /// Erkannt heißt nicht „wartet auf jemanden“. Gerade beim Nachziehen ist das Gegenteil der
    /// Fall: Was die Regeln verstanden haben, ist fertig abgelegt.
    /// </remarks>
    [Fact]
    public async Task Auch_ein_erkannter_Beleg_aus_dem_Bestand_bleibt_draussen()
    {
        await Einliefern(Bescheid(), IntakeSource.Archive);

        Assert.Equal(0, ImEingang());
    }

    // ── Der Ordner als Bereich ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Der_Ordner_entscheidet_wo_keine_Leseregel_griff()
    {
        var ergebnis = await Einliefern(
            Unbekannt(), IntakeSource.Archive, bereich: DocumentArea.Health);

        Assert.Equal(DocumentArea.Health, Geladen(ergebnis.DocumentId).Area);
    }

    [Fact]
    public async Task Ohne_Ordner_und_ohne_Leseregel_bleibt_es_Sonstiges()
    {
        var ergebnis = await Einliefern(Unbekannt(), IntakeSource.Archive);

        Assert.Equal(DocumentArea.Other, Geladen(ergebnis.DocumentId).Area);
    }

    /// <summary>Was auf dem Papier steht, schlägt den Ordner.</summary>
    /// <remarks>
    /// <para>Ein Gebührenbescheid, der im Ordner „Gesundheit“ lag, ist kein
    /// Gesundheitsbeleg. Wer den Ordner gewinnen ließe, machte aus dem schwächsten Zeichen
    /// das stärkste — und das Papier selbst hätte keine Stimme.</para>
    /// <para>Im täglichen Zulauf bewegt derselbe Vorschlag nichts: Dort steht ein Mensch im
    /// Posteingang davor und nimmt ihn an oder nicht. Beim Bestand steht dort niemand.</para>
    /// </remarks>
    [Fact]
    public async Task Was_auf_dem_Papier_steht_schlaegt_den_Ordner()
    {
        var ausBestand = await Einliefern(
            Bescheid(), IntakeSource.Archive, bereich: DocumentArea.Health);

        Assert.Equal(DocumentArea.Housing, Geladen(ausBestand.DocumentId).Area);
    }

    /// <summary>Im täglichen Zulauf ändert sich nichts.</summary>
    [Fact]
    public async Task Der_taegliche_Zulauf_landet_weiter_in_Sonstiges()
    {
        var ausScanner = await Einliefern(Bescheid(), IntakeSource.Folder);

        Assert.Equal(DocumentArea.Other, Geladen(ausScanner.DocumentId).Area);
    }

    // ── Vom Ordnernamen zum Bereich ────────────────────────────────────────────────────────

    [Theory]
    [InlineData("Versicherungen", DocumentArea.Insurance)]
    [InlineData("Gesundheit", DocumentArea.Health)]
    [InlineData("Arztbriefe", DocumentArea.Health)]
    [InlineData("Wohnen und Immobilien", DocumentArea.Housing)]
    [InlineData("Arbeit und Beruf", DocumentArea.Work)]
    [InlineData("Finanzen und Steuern", DocumentArea.Finance)]
    [InlineData("Fahrzeuge", DocumentArea.Vehicle)]
    [InlineData("Persönliche Dokumente", DocumentArea.Personal)]
    public void Der_Ordnername_fuehrt_zum_Bereich(string ordner, DocumentArea erwartet)
        => Assert.Equal(erwartet, ArchiveImportService.Bereich(ordner));

    /// <summary>Groß und klein geschrieben ist derselbe Ordner.</summary>
    [Fact]
    public void Die_Schreibweise_des_Ordners_ist_gleichgueltig()
        => Assert.Equal(DocumentArea.Vehicle, ArchiveImportService.Bereich("FAHRZEUGE"));

    /// <summary>Was nicht passt, bleibt „Sonstiges“ — und das ist richtig so.</summary>
    /// <remarks>
    /// Ein falsch geratener Bereich wäre schlimmer als keiner: Er sieht aus wie eine Auskunft.
    /// </remarks>
    [Theory]
    [InlineData("Sonstiges")]
    [InlineData("Alte Daten")]
    [InlineData("Scaneingang")]
    [InlineData("")]
    public void Ein_fremder_Ordner_bleibt_ohne_Bereich(string ordner)
        => Assert.Equal(DocumentArea.Other, ArchiveImportService.Bereich(ordner));

    public void Dispose()
    {
        database.Dispose();

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
