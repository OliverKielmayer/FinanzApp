using System.Runtime.CompilerServices;

using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;

using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Der Tag, den das Sprachmodell auf diesem Rechner vom Blatt liest.
/// </summary>
/// <remarks>
/// <para><b>Der Unterschied zum Leseknopf nebenan.</b> Dort geht ein Blatt aus dem Haus, und
/// die Prüfungen halten fest, was das eingrenzt. Hier geht keins hinaus: Dieser Weg fragt
/// ausschließlich das Modell auf diesem Rechner. Was er nicht lesen kann, lässt er liegen —
/// und genau das ist die Prüfung, auf die es ankommt.</para>
/// <para><b>Was hier nicht geprüft wird:</b> ob das Modell richtig liest. Das hält kein Test
/// fest. Es wurde gemessen, nicht behauptet — siehe die Anmerkung an
/// <see cref="OllamaDocumentReader.Datumsfrage"/>.</para>
/// </remarks>
public sealed class BelegDatumAusModellTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 28);
    private readonly string ablage = Path.Combine(
        Path.GetTempPath(), "finanzapp-tests", "modelldatum", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        database.Dispose();

        if (Directory.Exists(ablage))
        {
            Directory.Delete(ablage, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    // --- Der Nachtrag ------------------------------------------------------

    [Fact]
    public async Task Ein_Beleg_vom_Einlesetag_bekommt_den_Tag_vom_Blatt()
    {
        var id = await AufDemEinlesetag();
        var leser = new FesterDatumsleser(new DateOnly(1987, 6, 13));

        var fund = await Nachtragen(leser, id);

        Assert.Equal(1, fund.Changed);
        Assert.Equal(new DateOnly(1987, 6, 13), await DatumVon(id));
    }

    [Fact]
    public async Task Ein_gesetztes_Datum_bleibt_stehen()
    {
        var id = await AufDemEinlesetag(datum: new DateOnly(2020, 1, 2));
        var leser = new FesterDatumsleser(new DateOnly(1987, 6, 13));

        var fund = await Nachtragen(leser, id);

        Assert.Equal(0, fund.Changed);
        Assert.Equal(1, fund.AlreadyDated);
        Assert.Equal(new DateOnly(2020, 1, 2), await DatumVon(id));

        // Nicht gelesen und nicht gefragt: Die Schranke steht vor dem Modell und nicht
        // dahinter, sonst kostete jeder bereits datierte Beleg eine Anfrage.
        Assert.Empty(leser.Gefragt);
    }

    [Fact]
    public async Task Schweigt_das_Modell_bleibt_der_Einlesetag()
    {
        var id = await AufDemEinlesetag();
        var leser = new FesterDatumsleser(null);

        var fund = await Nachtragen(leser, id);

        Assert.Equal(0, fund.Changed);
        Assert.Equal(1, fund.Silent);
        Assert.Equal(clock.Today, await DatumVon(id));
    }

    /// <summary>
    /// Ein Tag aus der Zukunft wird nicht geschrieben.
    /// </summary>
    /// <remarks>
    /// Ein Brief, der morgen geschrieben wird, liegt heute nicht in der Ablage. Das faengt
    /// die Gegenprobe des Lesers nicht: Sie prueft, ob der Tag auf dem Blatt steht, und eine
    /// Frist oder ein Ablaufdatum steht dort sehr wohl. Am 28.12.2026 trug danach genau ein
    /// Beleg des Bestandes einen Tag aus dem uebernaechsten Jahr.
    /// </remarks>
    [Fact]
    public async Task Ein_Tag_aus_der_Zukunft_wird_nicht_geschrieben()
    {
        var id = await AufDemEinlesetag();
        var leser = new FesterDatumsleser(clock.Today.AddDays(1));

        var fund = await Nachtragen(leser, id);

        Assert.Equal(0, fund.Changed);
        Assert.Equal(1, fund.Silent);
        Assert.Equal(clock.Today, await DatumVon(id));
    }

    /// <summary>Der gestrige Tag gilt — die Schranke liegt hinter heute und nicht davor.</summary>
    [Fact]
    public async Task Der_gestrige_Tag_gilt()
    {
        var id = await AufDemEinlesetag();
        var gestern = clock.Today.AddDays(-1);

        var fund = await Nachtragen(new FesterDatumsleser(gestern), id);

        Assert.Equal(1, fund.Changed);
        Assert.Equal(gestern, await DatumVon(id));
    }

    // --- Die Schranke, auf die es ankommt ----------------------------------

    [Fact]
    public async Task Ohne_Text_wird_kein_Beleg_weitergereicht()
    {
        var id = await AufDemEinlesetag(text: null);
        var leser = new FesterDatumsleser(new DateOnly(1987, 6, 13));

        var fund = await Nachtragen(leser, id);

        Assert.Equal(0, fund.Changed);
        Assert.Equal(1, fund.WithoutText);

        // Der Kern dieser Prüfung: Nicht nur ungeschrieben, sondern ungefragt. Ein Beleg,
        // den das Modell hier nicht lesen kann, geht nirgendwo anders hin.
        Assert.Empty(leser.Gefragt);
    }

    [Fact]
    public void Der_Stapel_verlangt_den_oertlichen_Leser()
    {
        var quelle = Quelltext("src/FinanzApp.Api/Application/DocumentReadingService.cs");

        // Am Typ und nicht an einer Bedingung: IDocumentReaderChoice gäbe einen Beleg ohne
        // Text nach draußen. Wer das hier auf die Wahl umstellt, öffnet genau den Weg, den
        // „Ohne_Text_wird_kein_Beleg_weitergereicht" zuhält -- und zwar lautlos.
        Assert.Contains("ILocalDateReader oertlich", quelle);
    }

    [Fact]
    public void Die_geeichte_Frage_steht_so_im_Quelltext()
    {
        var frage = OllamaDocumentReader.Datumsfrage("Musterstadt, den 11.08.2025");

        // Wort für Wort das, womit gemessen wurde. Wer die Frage ändert, ändert die Antwort
        // -- und die vierzehn Gegenproben gelten dann für etwas anderes.
        Assert.Contains("das Briefdatum", frage);
        Assert.Contains("Nicht ein Stichtag, nicht eine Frist, nicht ein Geburtsdatum", frage);
        Assert.Contains("nicht der Beginn oder das Ende eines Zeitraums", frage);
        Assert.Contains("\"datum\": \"JJJJ-MM-TT\"", frage);
        Assert.Contains("Musterstadt, den 11.08.2025", frage);
    }

    // --- Die Meldung -------------------------------------------------------

    [Fact]
    public async Task Die_Zahlen_nennen_jeden_Grund_einzeln()
    {
        var vomBlatt = await AufDemEinlesetag();
        var ohneText = await AufDemEinlesetag(text: null);
        var schonDatiert = await AufDemEinlesetag(datum: new DateOnly(2020, 1, 2));

        var leser = new FesterDatumsleser(new DateOnly(1987, 6, 13));
        var fund = await Nachtragen(leser, vomBlatt, ohneText, schonDatiert);

        Assert.Equal(1, fund.Changed);
        Assert.Equal(0, fund.Silent);
        Assert.Equal(1, fund.WithoutText);
        Assert.Equal(1, fund.AlreadyDated);
    }

    [Fact]
    public async Task Ein_Beleg_den_es_nicht_gibt_zaehlt_als_unberuehrt()
    {
        var fund = await Nachtragen(new FesterDatumsleser(null), 99_999);

        Assert.Equal(0, fund.Changed);
        Assert.Equal(1, fund.AlreadyDated);
    }

    // --- Gerüst ------------------------------------------------------------

    /// <remarks>
    /// Der Weg beginnt an dieser Datei und nicht am Ausgabeordner: Dieses Haus baut mit
    /// eigenem <c>BaseOutputPath</c> ausserhalb des Arbeitsordners, und ein Aufwaertsweg von
    /// dort faende die Projektmappe nie. Dieselbe Loesung und derselbe Grund wie bei
    /// <c>LaborAufstellungTests</c>.
    /// </remarks>
    private static string Quelltext(string pfad, [CallerFilePath] string hier = "")
    {
        var ordner = new DirectoryInfo(Path.GetDirectoryName(hier)!);

        while (ordner is not null && !File.Exists(Path.Combine(ordner.FullName, "FinanzApp.sln")))
        {
            ordner = ordner.Parent;
        }

        Assert.NotNull(ordner);

        return File.ReadAllText(Path.Combine(ordner.FullName, pfad));
    }

    private int gezaehlt;

    /// <summary>Ein Beleg, dessen Datum noch auf dem Tag der Einlieferung steht.</summary>
    private async Task<int> AufDemEinlesetag(
        DateOnly? datum = null, string? text = "Musterstadt, den 13.06.1987")
    {
        var context = database.Context();
        var name = $"Scannen{++gezaehlt:0000}.pdf";

        var beleg = new Document
        {
            HouseholdId = database.HouseholdId,
            FileName = name,
            Title = Path.GetFileNameWithoutExtension(name),
            Extension = ".pdf",

            // Je Beleg ein eigener Pfad: Die Ablage laesst zwei gleiche nicht zu, und das
            // ist richtig so.
            RelativePath = $"Sonstiges/{name}",
            ContentText = text,
            CreatedAt = clock.Now,
            UpdatedAt = clock.Now,
            DocumentDate = datum ?? clock.Today,
        };

        context.Documents.Add(beleg);
        await context.SaveChangesAsync();

        return beleg.Id;
    }

    private async Task<DateOnly?> DatumVon(int id)
    {
        var context = database.Context();

        return (await context.Documents.FindAsync(id))?.DocumentDate;
    }

    private async Task<ModelDateResultDto> Nachtragen(ILocalDateReader leser, params int[] ids)
    {
        var context = database.Context();

        var dienst = new DocumentReadingService(
            context,
            new DocumentService(
                context,
                TestDatabase.PathService(ablage),
                new ObjectLabelService(context),
                clock,
                new PdfPigTextReader(), NullLogger<DocumentService>.Instance),
            new KeineWahl(),
            leser,
            clock);

        return await dienst.DateFromModelBatchAsync(
            new BatchModelDateRequest { DocumentIds = ids });
    }

    /// <summary>Gibt immer denselben Tag — und hält fest, wonach gefragt wurde.</summary>
    private sealed class FesterDatumsleser(DateOnly? tag) : ILocalDateReader
    {
        public List<string?> Gefragt { get; } = [];

        public bool CanRead(string? text) => !string.IsNullOrWhiteSpace(text);

        public Task<DateOnly?> DatumAsync(string? text, CancellationToken ct = default)
        {
            Gefragt.Add(text);

            return Task.FromResult(tag);
        }
    }

    /// <summary>Die Wahl, die der Stapel nicht benutzen darf.</summary>
    private sealed class KeineWahl : IDocumentReaderChoice
    {
        public IDocumentReader For(string? text)
            => throw new InvalidOperationException(
                "Der Stapel darf die Wahl nicht fragen: Sie gaebe einen Beleg ohne Text "
                + "nach draussen.");
    }
}
