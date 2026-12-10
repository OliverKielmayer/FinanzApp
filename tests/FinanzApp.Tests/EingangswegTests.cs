using System.Text;
using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Der Weg, auf dem ein Beleg hereinkam — Ordner, Postfach oder von Hand.
/// </summary>
/// <remarks>
/// <para>Drei Wege münden im Posteingang, und bis zum 10.12.2026 sah man ihnen nicht an, welcher
/// es war. Die Herkunft stand nur im Klartext der Beschreibung: beim Ordner samt Pfad, beim
/// Postfach samt Betreff und Absender, bei der Kamera gar nicht.</para>
/// <para>Daraus einen Filter zu bauen hieße, ihn an eine Formulierung zu binden — und das ist
/// hier schon einmal schiefgegangen: Eine frühere Fassung setzte <em>allen</em> Wegen denselben
/// Vorspann voran („Aus dem überwachten Ordner übernommen: …“), auch dem Postfach. Wer nach
/// diesem Satz filterte, bekäme Mails als Scanner-Belege zurück.</para>
/// <para>Deshalb ein eigenes Feld. Diese Prüfungen halten fest, dass es auf jedem der drei Wege
/// gesetzt wird — und dass es leer bleibt, wo niemand einen Weg genannt hat.</para>
/// </remarks>
public sealed class EingangswegTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 10);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private int eingeliefert;

    /// <summary>
    /// Ein <b>erkannter</b> Beleg trägt den Weg, den der Dienst gemeldet hat.
    /// </summary>
    /// <remarks>
    /// <para>Erkannt und nicht erkannt laufen durch verschiedene Zweige, und jeder schreibt den
    /// Weg für sich. Eine Prüfung über nur einen von beiden sagt über den anderen nichts — bei
    /// der Eichung deckten die zwei Stellen einander zu, und keine Probe kippte etwas.</para>
    /// <para>Das Postfach und nicht der Ordner: Der Ordner ist der häufigere Fall und sähe auch
    /// dann richtig aus, wenn gar nichts durchgereicht würde.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_erkannter_Beleg_traegt_den_gemeldeten_Weg()
    {
        var id = await TakeInAsync(IntakeSource.Mailbox, Statusreport(), "statusreport.pdf");

        using var context = database.Context();
        Assert.Equal(IntakeSource.Mailbox, (await context.Documents.FindAsync(id))!.Source);
    }

    /// <summary>
    /// Auch der nicht erkannte Zettel trägt seinen Weg.
    /// </summary>
    /// <remarks>
    /// Er läuft durch einen anderen Zweig als ein erkannter Beleg — den, der unter „Sonstiges“
    /// ablegt. Gerade dort zählt der Weg: Wer vor einem Zettel steht, den die Erkennung nicht
    /// einordnen konnte, will als Erstes wissen, woher er kam.
    /// </remarks>
    [Fact]
    public async Task Ein_nicht_erkannter_Zettel_traegt_seinen_Weg()
    {
        var id = await TakeInAsync(
            IntakeSource.Folder, Content(Line(1, "Ein Zettel ohne Merkmale")), "zettel.pdf");

        using var context = database.Context();
        Assert.Equal(IntakeSource.Folder, (await context.Documents.FindAsync(id))!.Source);
    }

    /// <summary>
    /// Ohne gemeldeten Weg bleibt das Feld leer — es rät nicht.
    /// </summary>
    /// <remarks>
    /// Ein Vorgabewert wie „Ordner“ wäre bequem und falsch: Im Posteingang sähe ein geratener
    /// Weg genauso aus wie ein gewusster, und niemand könnte den Unterschied noch feststellen.
    /// Dasselbe gilt für die Belege aus der Zeit vor diesem Feld.
    /// </remarks>
    [Fact]
    public async Task Ohne_gemeldeten_Weg_bleibt_das_Feld_leer()
    {
        var id = await TakeInAsync(IntakeSource.None);

        using var context = database.Context();
        Assert.Equal(IntakeSource.None, (await context.Documents.FindAsync(id))!.Source);
    }

    /// <summary>
    /// Der Posteingang reicht den Weg bis zur Zeile durch.
    /// </summary>
    /// <remarks>
    /// Am Dokument gesetzt zu sein genügt nicht: Der Filter sitzt im Browser und sieht nur,
    /// was der Vertrag mitbringt. Zwischen Datenbank und Zeile liegen eine Abbildung und ein
    /// Vertrag, und beide können den Wert verlieren, ohne dass etwas rot wird.
    /// </remarks>
    [Fact]
    public async Task Der_Posteingang_nennt_den_Weg_jedes_Belegs()
    {
        await TakeInAsync(IntakeSource.Mailbox, Content(Line(1, "Erster Zettel")), "eins.pdf");
        await TakeInAsync(IntakeSource.Folder, Content(Line(1, "Zweiter Zettel")), "zwei.pdf");

        using var context = database.Context();
        var documents = Documents(context);
        var eingang = await new ScanInboxService(context, documents, clock).GetAsync();

        // Eine Prüfung über eine leere Liste sagt nichts.
        Assert.Equal(2, eingang.Items.Count);

        Assert.Equal(
            [IntakeSource.Folder, IntakeSource.Mailbox],
            eingang.Items.Select(i => i.Source).OrderBy(s => s));
    }

    public void Dispose()
    {
        database.Dispose();

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class StubReader(PdfContent content) : IPdfTextReader
    {
        public PdfContent Read(Stream stream) => content;
    }

    private async Task<int> TakeInAsync(
        IntakeSource via, PdfContent? inhalt = null, string dateiname = "scan_0001.pdf")
    {
        using var context = database.Context();

        var bytes = Encoding.UTF8.GetBytes($"%PDF-1.4 Beleg {++eingeliefert}");

        var ergebnis = await Service(inhalt ?? Content(Line(1, "Ein Zettel")), context)
            .TakeInAsync(new MemoryStream(bytes), dateiname, source: null, via);

        return ergebnis.DocumentId;
    }

    private DocumentService Documents(FinanzAppDbContext context)
        => new(context, TestDatabase.PathService(root), new ObjectLabelService(context), clock,
            new PdfPigTextReader(), NullLogger<DocumentService>.Instance);

    private ScanIntakeService Service(PdfContent inhalt, FinanzAppDbContext context)
    {
        var documents = Documents(context);

        var scans = new DocumentScanService(
            context, documents, TestDatabase.PathService(root),
            new DepotStatementService(context), new StubReader(inhalt), clock);

        return new ScanIntakeService(
            context, scans, documents, new ScanInboxService(context, documents, clock),
            new AssetSheetParser(), new CamtStatementParser(),
            TestDatabase.NoActions(context, clock), clock);
    }

    /// <summary>Ein Statusreport im Aufbau des Originals, mit erfundenen Zahlen.</summary>
    private static PdfContent Statusreport() => Content(
        Line(1, "Nordmuster Lebensversicherung AG"),
        Line(1, "Hamburg, 12.08.2025"),
        Line(1, "Versicherungsnummer:", "10020030-01"),
        Line(1, "hiermit übersenden wir Ihnen den jährlichen Statusreport"),
        Line(1, "Ihr Vertragsstand zum 31.07.2025"),
        Line(2, "Wert der Versicherung"),
        Line(2, "Rückkaufswert", "12.345,67 EUR"));

    private static PdfLine Line(int seite, params string[] zellen) => new(seite, zellen);

    private static PdfContent Content(params PdfLine[] zeilen) => new()
    {
        PageCount = zeilen.Length == 0 ? 0 : zeilen.Max(z => z.Page),
        Lines = zeilen,
        TextIsInvisible = false,
        ImageCount = 0,
    };
}
