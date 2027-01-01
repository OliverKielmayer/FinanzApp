using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Was mit einem Beleg geschieht, den jemand in der App selbst einliest.
/// </summary>
/// <remarks>
/// <para><b>Er kam bisher in keine Arbeitsliste.</b> Der Gedanke dahinter war richtig: Wer von
/// Hand einliest, steht ja vor dem Prüfschritt. Am Telefon stimmt das nur, solange niemand
/// unterbrochen wird — und danach lag der Beleg in der Ablage, ohne dass irgendetwas auf ihn
/// zeigte. Bei einem, dessen Art keine Leseregel erkennt, gab es nicht einmal einen Weg
/// zurück in den Prüfschritt.</para>
/// <para><b>Die Falle beim Beheben:</b> Derselbe Leseweg wird auch vom überwachten Ordner
/// benutzt, und der legt seinen Eintrag selbst an. Ein zweiter an der falschen Stelle hätte
/// dort jeden Beleg doppelt in die Liste gestellt.</para>
/// <para>Die Zahlen und Namen sind erfunden.</para>
/// </remarks>
public sealed class HandwegPosteingangTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2027, 1, 8);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private int eingeliefert;

    private sealed class StubReader(PdfContent content) : IPdfTextReader
    {
        public PdfContent Read(Stream stream) => content;
    }

    /// <summary>Ein Zettel, dessen Art keine Leseregel erkennt — der Fall aus der Ablage.</summary>
    private static PdfContent Unbekannt() => new()
    {
        PageCount = 1,
        ImageCount = 0,
        TextIsInvisible = false,
        Lines =
        [
            new(1, ["Musterversicherung AG"]),
            new(1, ["Bestätigung zu Ihrem Anliegen"]),
            new(1, ["Wir haben Ihre Mitteilung erhalten und vorgemerkt."]),
        ],
    };

    /// <summary>Eine Abrechnung — hier greift eine Leseregel.</summary>
    private static PdfContent Erkannt() => new()
    {
        PageCount = 1,
        ImageCount = 0,
        TextIsInvisible = false,
        Lines =
        [
            new(1, ["Abrechnung der Brutto/Netto-Bezüge für Dezember 2025"]),
            new(1, ["Lohnsteuer 1.000,00"]),
            new(1, ["Steuer/Sozialversicherung 9.000,00"]),
            new(1, ["Netto-Bezüge / Netto-Abzüge 5.000,00"]),
        ],
    };

    private ScanIntakeService Dienst(PdfContent inhalt, FinanzAppDbContext context)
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

    private MemoryStream Datei()
        => new(System.Text.Encoding.UTF8.GetBytes("%PDF-1.4 Zettel " + ++eingeliefert));

    private async Task<ScanAnalysisDto> VonHandAsync(PdfContent inhalt)
    {
        using var context = database.Context();
        return await Dienst(inhalt, context).ByHandAsync(Datei(), "Scannen0007.pdf");
    }

    private async Task<ScanIntakeResultDto> AusDemOrdnerAsync(PdfContent inhalt)
    {
        using var context = database.Context();
        return await Dienst(inhalt, context).TakeInAsync(
            Datei(), "Scannen0008.pdf", @"C:\Scans\Scannen0008.pdf", via: IntakeSource.Folder);
    }

    private int EintraegeZu(int belegId)
    {
        using var context = database.Context();
        return context.ScanInbox.Count(x => x.DocumentId == belegId);
    }

    private bool Abgelegt(int belegId)
    {
        using var context = database.Context();
        return context.ScanInbox.Single(x => x.DocumentId == belegId).FiledAt is not null;
    }

    // ── Der Fall, der das Ganze ausgelöst hat ──────────────────────────────────────────────

    /// <summary>
    /// <b>Der nicht erkannte Zettel wartet im Posteingang.</b> Vorher lag er in der Ablage,
    /// und nichts zeigte auf ihn.
    /// </summary>
    [Fact]
    public async Task Ein_von_Hand_eingelesener_Zettel_wartet_im_Posteingang()
    {
        var gelesen = await VonHandAsync(Unbekannt());

        Assert.Equal(1, EintraegeZu(gelesen.DocumentId));
        Assert.False(Abgelegt(gelesen.DocumentId));
    }

    /// <summary>
    /// <b>Und er steht dort als „prüfen“.</b> Dieser Weg ordnet nichts zu — weder Typ noch
    /// Ziel. „Erkannt“ wäre im Posteingang die Zusage, es sei schon etwas geschehen.
    /// </summary>
    [Fact]
    public async Task Er_steht_als_zu_pruefen_im_Posteingang()
    {
        var gelesen = await VonHandAsync(Erkannt());

        using var context = database.Context();
        Assert.False(context.ScanInbox.Single(x => x.DocumentId == gelesen.DocumentId).Recognised);
    }

    // ── Die Falle beim Beheben ─────────────────────────────────────────────────────────────

    /// <summary>
    /// <b>Der überwachte Ordner bekommt weiterhin genau einen Eintrag.</b>
    /// </summary>
    /// <remarks>
    /// Er geht durch denselben Leseweg. Wäre der Eintrag dort hineingebaut worden statt in den
    /// Handweg, stünde jeder Beleg aus dem Ordner doppelt in der Liste.
    /// </remarks>
    [Fact]
    public async Task Der_Ordnerweg_bekommt_keinen_zweiten_Eintrag()
    {
        var eingang = await AusDemOrdnerAsync(Unbekannt());

        Assert.Equal(1, EintraegeZu(eingang.DocumentId));
    }

    // ── Was der Eintrag nicht tun darf ─────────────────────────────────────────────────────

    /// <summary>
    /// <b>Eine Dublette kommt nicht in die Arbeitsliste.</b> Sie liegt schon in der Ablage und
    /// womöglich längst an ihrem Platz; sie noch einmal vorzulegen hieße, Arbeit zu erfinden.
    /// </summary>
    [Fact]
    public async Task Eine_Dublette_kommt_nicht_noch_einmal_in_den_Posteingang()
    {
        using var context = database.Context();
        var dienst = Dienst(Unbekannt(), context);

        var inhalt = System.Text.Encoding.UTF8.GetBytes("%PDF-1.4 derselbe Zettel");

        var erst = await dienst.ByHandAsync(new MemoryStream(inhalt), "Scannen0009.pdf");
        var nochmal = await dienst.ByHandAsync(new MemoryStream(inhalt), "Scannen0009.pdf");

        Assert.Equal(erst.DocumentId, nochmal.DocumentId);
        Assert.Equal(1, EintraegeZu(erst.DocumentId));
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
