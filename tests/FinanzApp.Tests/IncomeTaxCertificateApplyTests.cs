using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Was die Übernahme einer Lohnsteuerbescheinigung tut — und was nicht.
/// </summary>
/// <remarks>
/// <para><b>Sie ist die erste Art ohne Leitwert.</b> Bis dahin trug jede einen, und die
/// Übernahme hieß: eine Zahl in den Bestand schreiben. Hier gibt es keine, weil die Wertspalte
/// des amtlichen Formulars die Texterkennung nicht überlebt. Die Übernahme legt deshalb ab und
/// verknüpft — und schreibt nichts.</para>
/// <para><b>Woran das hängt:</b> an der Abwesenheit eines Leitwerts, nicht am Namen der Art.
/// Liefe der Beleg stattdessen in den Weg für Gehaltsabrechnungen, scheiterte er dort an einem
/// Gesamt-Brutto, das auf einer Bescheinigung gar nicht steht — mit einer Meldung, die etwas
/// anderes behauptet, als der Fall ist.</para>
/// <para>Die Zahlen und Namen hier sind erfunden.</para>
/// </remarks>
public sealed class IncomeTaxCertificateApplyTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2027, 1, 8);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private readonly int stelleId;

    private int eingeliefert;

    public IncomeTaxCertificateApplyTests()
    {
        using var context = database.Context();

        var stelle = new Employment
        {
            Employer = "Musterbetrieb GmbH",
            Position = "Sachbearbeitung",
            StartsOn = new DateOnly(2019, 10, 1),
            IsActive = true,
            GrossMonthly = 4500m,
        };

        context.Employments.Add(stelle);
        context.SaveChanges();
        stelleId = stelle.Id;
    }

    private sealed class StubReader(PdfContent content) : IPdfTextReader
    {
        public PdfContent Read(Stream stream) => content;
    }

    /// <summary>Eine Bescheinigung im Aufbau des Originals — ohne einen einzigen Betrag.</summary>
    private static PdfContent Bescheinigung()
        => new()
        {
            PageCount = 1,
            ImageCount = 1,
            TextIsInvisible = true,
            Lines =
            [
                new(1, ["Ausdruck der elektronischen Lohnsteuerbescheinigung für 2026"]),
                new(1, ["Nachstehende Daten wurden maschinell an die Finanzverwaltung"]),
                new(1, ["übermittelt. 1. Bescheinigungszeitraum vom -bis,"]),
                new(1, ["01.01.-31.12."]),
                new(1, ["Musterbetrieb GmbH*Musterweg 7*12345 Musterstadt"]),
                new(1, ["3. Bruttoarbeitslohn einschl. Sachbezüge ohne"]),
                new(1, ["4. Einbehaltene Lohnsteuer von"]),
                new(1, ["Datum: 02.01.2027"]),
            ],
        };

    private DocumentScanService Scans(PdfContent inhalt, FinanzAppDbContext context)
    {
        var paths = TestDatabase.PathService(root);

        var documents = new DocumentService(
            context, paths, new ObjectLabelService(context), clock,
            new PdfPigTextReader(), NullLogger<DocumentService>.Instance);

        return new DocumentScanService(
            context, documents, paths, new DepotStatementService(context),
            new StubReader(inhalt), clock);
    }

    private ScanIntakeService Intake(PdfContent inhalt, FinanzAppDbContext context)
    {
        var documents = new DocumentService(
            context, TestDatabase.PathService(root), new ObjectLabelService(context), clock,
            new PdfPigTextReader(), NullLogger<DocumentService>.Instance);

        return new ScanIntakeService(
            context, Scans(inhalt, context), documents,
            new ScanInboxService(context, documents, clock), new AssetSheetParser(),
            new CamtStatementParser(), TestDatabase.NoActions(context, clock), clock);
    }

    private async Task<ScanIntakeResultDto> EinliefernAsync(PdfContent inhalt)
    {
        using var context = database.Context();

        var datei = $"%PDF-1.4 Bescheinigung {++eingeliefert}";

        return await Intake(inhalt, context).TakeInAsync(
            new MemoryStream(System.Text.Encoding.UTF8.GetBytes(datei)),
            "Scannen0004.pdf", @"C:\Scans\Scannen0004.pdf");
    }

    private async Task<ScanResultDto> UebernehmenAsync(int belegId)
    {
        using var context = database.Context();

        return await Scans(Bescheinigung(), context)
            .ConfirmAsync(new ConfirmScanRequest { DocumentId = belegId });
    }

    // ── Der ganze Bogen ────────────────────────────────────────────────────────────────

    /// <summary>
    /// <b>Die Übernahme läuft durch.</b> Genau das tat sie nicht, solange es diesen Weg nicht
    /// gab: Der Beleg lief in den Weg für Gehaltsabrechnungen und brach dort mit der Meldung
    /// ab, die Texterkennung habe das Gesamt-Brutto nicht hergeben können.
    /// </summary>
    [Fact]
    public async Task Die_Uebernahme_laeuft_durch()
    {
        var eingang = await EinliefernAsync(Bescheinigung());

        var ergebnis = await UebernehmenAsync(eingang.DocumentId);

        Assert.True(ergebnis.Saved);
        Assert.Null(ergebnis.Problem);
    }

    /// <summary>
    /// <b>Und sie verspricht nicht mehr, als sie tut.</b> Kein Leitwert in der Meldung, weil
    /// keiner gelesen wurde — und das Wort „abgelegt“ statt „erfasst“.
    /// </summary>
    [Fact]
    public async Task Die_Meldung_nennt_keinen_Leitwert()
    {
        var eingang = await EinliefernAsync(Bescheinigung());

        var ergebnis = await UebernehmenAsync(eingang.DocumentId);

        Assert.Null(ergebnis.LeadNumber);
        Assert.Null(ergebnis.LeadLabel);
        Assert.Contains("abgelegt", ergebnis.Title, StringComparison.Ordinal);
    }

    /// <summary>
    /// <b>Sie schreibt keine Lohnabrechnungszeile.</b> Die Bescheinigung nennt kein
    /// Monatsbrutto; eine Zeile daraus wäre erfunden.
    /// </summary>
    [Fact]
    public async Task Es_entsteht_keine_Lohnabrechnungszeile()
    {
        var eingang = await EinliefernAsync(Bescheinigung());

        await UebernehmenAsync(eingang.DocumentId);

        using var pruef = database.Context();
        Assert.Empty(pruef.Payslips);
    }

    /// <summary>
    /// <b>Der Beleg hängt danach am Arbeitsverhältnis.</b> Von dort kommt er, und dort sucht
    /// ihn jemand, der wissen will, was diese Stelle im Jahr bescheinigt hat.
    /// </summary>
    [Fact]
    public async Task Der_Beleg_haengt_am_Arbeitsverhaeltnis()
    {
        var eingang = await EinliefernAsync(Bescheinigung());

        await UebernehmenAsync(eingang.DocumentId);

        using var pruef = database.Context();

        var verknuepfung = pruef.DocumentLinks.Single(
            l => l.DocumentId == eingang.DocumentId && l.TargetType == LinkTargetType.Employer);

        Assert.Equal(stelleId, verknuepfung.TargetId);
    }

    /// <summary>
    /// <b>Und liegt bei den Finanzen.</b> Nicht unter „Arbeit“: Dort sucht niemand eine
    /// Steuerunterlage, und der Inhaber hat die Bescheinigungen, die schon im Bestand lagen,
    /// selbst zu den Finanzen gelegt.
    /// </summary>
    [Fact]
    public async Task Der_Beleg_liegt_bei_den_Finanzen()
    {
        var eingang = await EinliefernAsync(Bescheinigung());

        using (var context = database.Context())
        {
            // So kommt ein Beleg herein, den beim Einliefern noch keine Regel erkannte.
            var vorher = context.Documents.Single(d => d.Id == eingang.DocumentId);
            vorher.Area = DocumentArea.Other;
            context.SaveChanges();
        }

        await UebernehmenAsync(eingang.DocumentId);

        using var pruef = database.Context();
        Assert.Equal(DocumentArea.Finance, pruef.Documents.Single(
            d => d.Id == eingang.DocumentId).Area);
    }

    /// <summary>
    /// <b>Der Dateiname nennt das Jahr.</b> Hereingekommen ist sie als „Scannen0004“ — ein
    /// Name, unter dem sie niemand wiederfindet.
    /// </summary>
    [Fact]
    public async Task Der_Dateiname_nennt_das_bescheinigte_Jahr()
    {
        var eingang = await EinliefernAsync(Bescheinigung());

        using var pruef = database.Context();

        var beleg = pruef.Documents.Single(d => d.Id == eingang.DocumentId);

        Assert.Contains("2026", beleg.FileName, StringComparison.Ordinal);
        Assert.DoesNotContain("Scannen", beleg.FileName, StringComparison.Ordinal);
    }

    /// <summary>
    /// <b>Das Belegdatum ist das Jahresende und nicht der Tag des Ausdrucks.</b> Der steht auf
    /// dem Blatt und fällt ins folgende Jahr.
    /// </summary>
    [Fact]
    public async Task Das_Belegdatum_ist_das_Jahresende()
    {
        var eingang = await EinliefernAsync(Bescheinigung());

        using var pruef = database.Context();

        Assert.Equal(
            new DateOnly(2026, 12, 31),
            pruef.Documents.Single(d => d.Id == eingang.DocumentId).DocumentDate);
    }

    // ── Der Prüfschritt ist der Schirm davor ───────────────────────────────────

    /// <summary>
    /// <b>Der Prüfschritt führt keine Werteliste — und liest den Stichtag trotzdem.</b>
    /// </summary>
    /// <remarks>
    /// Das ist die Ursache eines Fehlers, den erst der Blick auf den laufenden Schirm zeigte:
    /// Die Werteliste lässt Kopfwerte — Stichtag, Absender, Vertragsnummer — bewusst weg,
    /// weil sie oben im Vorschlag stehen. Eine Art, die NUR einen Kopfwert führt, hat damit
    /// null Zeilen, und der Werteschirm stand leer da: Schrittleiste, ein scharfes
    /// „Werte übernehmen“, darunter nichts. Geradegezogen wurde es am Schirm — er steigt
    /// jetzt beim Vorschlag ein. Die Zahl hier ist der Grund dafür und gehört gemessen,
    /// damit niemand sie später für einen Lesefehler hält.
    /// </remarks>
    [Fact]
    public async Task Der_Pruefschritt_fuehrt_keine_Werteliste()
    {
        var eingang = await EinliefernAsync(Bescheinigung());

        using var context = database.Context();

        var pruefung = await Scans(Bescheinigung(), context).ReviewAsync(eingang.DocumentId);

        Assert.Empty(pruefung.Fields);
        Assert.Equal(new DateOnly(2026, 12, 31), pruefung.AsOf);
        Assert.Null(pruefung.Blocker);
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
