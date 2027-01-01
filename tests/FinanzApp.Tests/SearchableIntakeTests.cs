using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Was bei der Einlieferung eines Fotos in der Ablage landet.
/// </summary>
/// <remarks>
/// <para>Ein Handyfoto ist in der Ablage eine Sackgasse: nicht durchsuchbar, nicht mit anderen
/// Unterlagen in einem Zug zu drucken, und wer es weitergibt, gibt ein Bild weiter statt eines
/// Schreibens. Der Bildleser macht beim Lesen ein PDF daraus, und abgelegt wird dieses — das
/// Foto ist als Foto fort.</para>
/// <para>Geprüft wird hier der Weg und nicht der Erzeuger: Was der Leser zurückgibt, muss
/// unter dem richtigen Namen auf der Platte liegen. Dass aus einem Bild ein lesbares PDF wird,
/// steht in <see cref="SearchablePdfTests"/>.</para>
/// </remarks>
public sealed class SearchableIntakeTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2027, 1, 1);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private sealed class StubReader(PdfContent content) : IPdfTextReader
    {
        public PdfContent Read(Stream stream) => content;
    }

    /// <summary>Die Bytes, die der Erzeuger geliefert hätte.</summary>
    /// <remarks>
    /// Ein Merkmal und kein echtes PDF: Geprüft wird, dass genau diese Bytes dort ankommen.
    /// Ein richtiges PDF machte die Probe nicht schärfer, nur schwerer zu lesen.
    /// </remarks>
    private static readonly byte[] Ersatzfassung =
        System.Text.Encoding.UTF8.GetBytes("%PDF-1.7 durchsuchbare Fassung");

    /// <summary>Die Bytes, die als Foto hereinkamen.</summary>
    /// <remarks>
    /// Auch das ist ein Merkmal und kein JPEG: Der Leser ist hier gestellt und sieht die Bytes
    /// gar nicht an. Was zählt, ist allein, dass sie nachher <em>nicht</em> auf der Platte
    /// liegen — und dass ihr Abdruck die Dublette trotzdem findet.
    /// </remarks>
    private static readonly byte[] Foto =
        System.Text.Encoding.UTF8.GetBytes("ein Foto vom Handy");

    /// <summary>Was der Bildleser aus einem Foto macht — erkannter Text und die Ersatzfassung.</summary>
    private static PdfContent AusDemBild(bool mitErsatz = true)
        => new()
        {
            PageCount = 1,
            ImageCount = 1,
            TextIsInvisible = false,
            Source = TextSource.Recognition,
            SearchableCopy = mitErsatz ? Ersatzfassung : null,
            Lines =
            [
                new(1, ["Ein Zettel, den keine Leseregel kennt"]),
                new(1, ["Betrag 77,77"]),
            ],
        };

    private ScanIntakeService Intake(PdfContent inhalt, FinanzAppDbContext context)
    {
        var paths = TestDatabase.PathService(root);

        var documents = new DocumentService(
            context, paths, new ObjectLabelService(context), clock,
            new PdfPigTextReader(), NullLogger<DocumentService>.Instance);

        var scans = new DocumentScanService(
            context, documents, paths, new DepotStatementService(context),
            new StubReader(inhalt), clock);

        return new ScanIntakeService(
            context, scans, documents,
            new ScanInboxService(context, documents, clock), new AssetSheetParser(),
            new CamtStatementParser(), TestDatabase.NoActions(context, clock), clock);
    }

    private async Task<ScanIntakeResultDto> EinliefernAsync(
        PdfContent inhalt, byte[] datei, string name)
    {
        using var context = database.Context();

        return await Intake(inhalt, context)
            .TakeInAsync(new MemoryStream(datei), name, $@"C:\Scans\{name}");
    }

    private byte[] AufDerPlatte(string relativerPfad)
        => File.ReadAllBytes(Path.Combine(root, relativerPfad.Replace('/', Path.DirectorySeparatorChar)));

    // ── Das Foto wird zum PDF ───────────────────────────────────────────────

    [Fact]
    public async Task Aus_dem_Foto_wird_ein_PDF()
    {
        var eingang = await EinliefernAsync(AusDemBild(), Foto, "IMG_0042.jpg");

        using var context = database.Context();
        var beleg = context.Documents.Single(d => d.Id == eingang.DocumentId);

        Assert.Equal(".pdf", beleg.Extension);
        Assert.EndsWith(".pdf", beleg.FileName, StringComparison.Ordinal);
        Assert.DoesNotContain(".jpg", beleg.RelativePath, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Auf der Platte liegt die Ersatzfassung und nicht das Foto.
    /// </summary>
    /// <remarks>
    /// Der Name allein bewiese nichts: Eine Datei, die <c>.pdf</c> heißt und ein JPEG enthält,
    /// ist schlimmer als ein ehrlich benanntes Foto — jedes Anzeigeprogramm scheitert daran,
    /// und der Name sagt, es läge am Programm.
    /// </remarks>
    [Fact]
    public async Task Auf_der_Platte_liegt_das_PDF()
    {
        var eingang = await EinliefernAsync(AusDemBild(), Foto, "IMG_0042.jpg");

        using var context = database.Context();
        var beleg = context.Documents.Single(d => d.Id == eingang.DocumentId);

        Assert.Equal(Ersatzfassung, AufDerPlatte(beleg.RelativePath));
    }

    /// <summary>Der erkannte Text bleibt, und er bleibt erkannter Text.</summary>
    /// <remarks>
    /// Die Herkunft ist der Punkt: Sie steht auf „aus dem Bild erkannt“ und nicht auf
    /// „Textebene eines PDF“. Stimmte sie nicht, sagte der Beleg über sich selbst, seine Zahlen
    /// stünden gedruckt auf dem Papier.
    /// </remarks>
    [Fact]
    public async Task Der_erkannte_Text_bleibt()
    {
        var eingang = await EinliefernAsync(AusDemBild(), Foto, "IMG_0042.jpg");

        using var context = database.Context();
        var beleg = context.Documents.Single(d => d.Id == eingang.DocumentId);

        Assert.Equal(TextSource.Recognition, beleg.TextSource);
        Assert.Contains("77,77", beleg.ContentText);
    }

    /// <summary>
    /// Dasselbe Foto kommt kein zweites Mal herein.
    /// </summary>
    /// <remarks>
    /// <para>Die Dublettenprüfung fragt mit dem Abdruck der <em>eingelieferten</em> Datei. Wird
    /// an ihrer Stelle etwas anderes abgelegt, muss der Abdruck des Fotos mitgehen — sonst
    /// vergleicht sie den des Fotos mit dem des PDF und findet nie etwas.</para>
    /// <para>Schlimmer noch, weil es nicht auffällt: Der Beleg läge doppelt da, und niemand
    /// bekäme einen Hinweis. Genau dieser Fall ist im gewachsenen Bestand schon vorgekommen.</para>
    /// </remarks>
    [Fact]
    public async Task Dasselbe_Foto_kommt_kein_zweites_Mal_herein()
    {
        var erst = await EinliefernAsync(AusDemBild(), Foto, "IMG_0042.jpg");
        var zweit = await EinliefernAsync(AusDemBild(), Foto, "IMG_0042.jpg");

        Assert.Equal(ScanIntakeOutcome.Duplicate, zweit.Outcome);
        Assert.Equal(erst.DocumentId, zweit.DuplicateOfDocumentId);
    }

    /// <summary>Ein Foto, auf dem eine Leseregel gefasst hat.</summary>
    private static PdfContent ErkanntesBild()
        => new()
        {
            PageCount = 1,
            ImageCount = 1,
            TextIsInvisible = false,
            Source = TextSource.Recognition,
            SearchableCopy = Ersatzfassung,
            Lines =
            [
                new(1, ["Ausdruck der elektronischen Lohnsteuerbescheinigung für 2026"]),
                new(1, ["1. Bescheinigungszeitraum vom -bis,"]),
                new(1, ["01.01.-31.12."]),
            ],
        };

    /// <summary>
    /// Auch der erkannte Beleg wird ersetzt — und bleibt eine Dublette.
    /// </summary>
    /// <remarks>
    /// Die Einlieferung legt an zwei Stellen ab: an einer, wenn eine Leseregel gefasst hat, und
    /// an einer zweiten, wenn keine griff. Sie sehen einander ähnlich und sind es nicht — die
    /// erste setzt Ordner und Namen aus der Belegart. Würde nur die zweite geprüft, bliebe
    /// genau der Weg ungemessen, über den jeder erkannte Beleg geht.
    /// </remarks>
    [Fact]
    public async Task Auch_der_erkannte_Beleg_wird_ersetzt()
    {
        var erst = await EinliefernAsync(ErkanntesBild(), Foto, "IMG_0043.jpg");

        using var context = database.Context();
        var beleg = context.Documents.Single(d => d.Id == erst.DocumentId);

        Assert.Equal("lohnsteuerbescheinigung", beleg.ScanKind);
        Assert.Equal(".pdf", beleg.Extension);
        Assert.Equal(Ersatzfassung, AufDerPlatte(beleg.RelativePath));

        var zweit = await EinliefernAsync(ErkanntesBild(), Foto, "IMG_0043.jpg");
        Assert.Equal(ScanIntakeOutcome.Duplicate, zweit.Outcome);
    }

    // ── Was unangetastet bleibt ────────────────────────────────────────────

    /// <summary>
    /// Was kein Bild war, wird nicht ersetzt.
    /// </summary>
    /// <remarks>
    /// Die wichtigere Hälfte der Regel. Griffe sie auch hier, schriebe die Einlieferung jedes
    /// eingereichte PDF neu — und aus einem Schreiben mit eigener Textebene würde eines mit
    /// einer erfundenen.
    /// </remarks>
    [Fact]
    public async Task Ein_PDF_wird_nicht_angefasst()
    {
        var pdf = System.Text.Encoding.UTF8.GetBytes("%PDF-1.4 ein eingereichtes Schreiben");

        var eingang = await EinliefernAsync(AusDemBild(mitErsatz: false), pdf, "Schreiben.pdf");

        using var context = database.Context();
        var beleg = context.Documents.Single(d => d.Id == eingang.DocumentId);

        Assert.Equal(pdf, AufDerPlatte(beleg.RelativePath));
        Assert.Equal(".pdf", beleg.Extension);
    }

    /// <summary>
    /// Auch der Zettel, den keine Leseregel kennt, wird ersetzt.
    /// </summary>
    /// <remarks>
    /// Die Einlieferung hat zwei Ablagestellen: eine für den erkannten Beleg und eine für den
    /// unerkannten. Es ist die zweite, durch die das meiste geht — und ein Foto, das niemand
    /// einordnen konnte, ist gerade das, was später über die Suche wiedergefunden werden muss.
    /// </remarks>
    [Fact]
    public async Task Auch_der_unerkannte_Zettel_wird_ersetzt()
    {
        var eingang = await EinliefernAsync(AusDemBild(), Foto, "IMG_0042.jpg");

        using var context = database.Context();
        var beleg = context.Documents.Single(d => d.Id == eingang.DocumentId);

        // Keine Leseregel greift auf diesen Zeilen: Es ist der unerkannte Weg.
        Assert.Null(beleg.ScanKind);
        Assert.Equal(".pdf", beleg.Extension);
        Assert.Equal(Ersatzfassung, AufDerPlatte(beleg.RelativePath));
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
