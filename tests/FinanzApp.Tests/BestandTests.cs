using System.Text;
using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Configuration;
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

    // ── Was aus der Einstellung ankommt ───────────────────────────────────────────────────

    private static ArchiveOptions? Gebunden(params (string Schluessel, string? Wert)[] zeilen)
        => new ConfigurationBuilder()
            .AddInMemoryCollection(zeilen.ToDictionary(z => z.Schluessel, z => z.Wert))
            .Build()
            .GetSection(ArchiveOptions.SectionName)
            .Get<ArchiveOptions>();

    [Fact]
    public void Ordner_Stichtag_und_Auslassliste_kommen_an()
    {
        var o = Gebunden(
            ("Bestand:Folder", "/archiv"),
            ("Bestand:From", "2025-01-01"),
            ("Bestand:Skip", ".svn;Sicherung"));

        Assert.NotNull(o);
        Assert.True(o.Configured);
        Assert.Equal(new DateOnly(2025, 1, 1), o.From);
        Assert.Equal(".svn;Sicherung", o.Skip);
    }

    /// <summary>
    /// Ohne eingetragenen Ordner läuft nichts — und genau so steht es voreingestellt da.
    /// </summary>
    /// <remarks>
    /// Compose kann eine Einhängung nicht weglassen, also steht dort immer ein Ordner. Was
    /// entscheidet, ist allein dieser Eintrag: Ist er leer, wird nichts nachgezogen, gleich
    /// was eingehängt ist.
    /// </remarks>
    [Fact]
    public void Ohne_Ordner_ist_das_Nachziehen_aus()
    {
        var o = Gebunden(("Bestand:Folder", ""), ("Bestand:From", ""));

        Assert.NotNull(o);
        Assert.False(o.Configured);
    }

    /// <summary>Ein leerer Stichtag heißt „alle“ und nicht „Fehler“.</summary>
    /// <remarks>
    /// So kommt er aus Compose an, wenn niemand ihn gesetzt hat. Würde die Bindung daran
    /// scheitern, startete die ganze Anwendung nicht mehr — wegen einer Einstellung, die
    /// niemand gebraucht hat.
    /// </remarks>
    [Fact]
    public void Ein_leerer_Stichtag_ist_kein_Fehler()
    {
        var o = Gebunden(("Bestand:Folder", "/archiv"), ("Bestand:From", ""));

        Assert.NotNull(o);
        Assert.Null(o.From);
    }

    // ── Die Obergrenze je Datei ───────────────────────────────────────────────────────────

    /// <summary>
    /// Die eingetragene Obergrenze kommt auch an.
    /// </summary>
    /// <remarks>
    /// <para>Gebunden wird über denselben Weg wie in der Anwendung, nicht über einen Blick in
    /// die Datei. Ein Abschnitt, der anders heißt als der, nach dem gefragt wird, liefert
    /// stillschweigend den Vorgabewert — die Zahl stünde richtig in der Datei und wirkte
    /// trotzdem nicht. Ein Blick in die Datei sähe das nicht.</para>
    /// <para>Woran das hängt: Eröffnungsunterlagen einer Bank und ein Steuerbescheid mit allen
    /// Anlagen haben dreistellige Megabyte. Was die Grenze abweist, fehlt in der Ablage, und
    /// das merkt man erst, wenn man es sucht.</para>
    /// </remarks>
    [Fact]
    public void Die_Obergrenze_je_Datei_kommt_aus_der_Einstellung_an()
    {
        var pfad = Path.Combine(AppContext.BaseDirectory, "Einstellungen", "appsettings.json");

        var optionen = new ConfigurationBuilder()
            .AddJsonFile(pfad)
            .Build()
            .GetSection(DocumentStorageOptions.SectionName)
            .Get<DocumentStorageOptions>();

        Assert.NotNull(optionen);
        Assert.True(
            optionen.MaxFileSizeMegabytes >= 200,
            $"Die Obergrenze steht bei {optionen.MaxFileSizeMegabytes} MB — zu wenig für "
            + "Eröffnungsunterlagen und Bescheide mit Anlagen.");
    }

    // ── Ohne Texterkennung wird gar nicht erst angefangen ─────────────────────────────────

    private readonly string archiv =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private ArchiveImportService Bestandsdienst(
        FinanzAppDbContext context,
        string erkennungsbefehl,
        bool trotzdem = false,
        int sekunden = 120,
        int belege = 1)
    {
        Directory.CreateDirectory(archiv);
        for (var i = 0; i < belege; i++)
        {
            File.WriteAllText(Path.Combine(archiv, $"beleg{i}.pdf"), $"%PDF-1.4 Beleg {i}");
        }

        return new ArchiveImportService(
            Service(Unbekannt(), context),
            TestDatabase.PathService(root),
            new ImageTextReader(
                new OcrOptions { Command = erkennungsbefehl },
                NullLogger<ImageTextReader>.Instance),
            new ArchiveOptions
            {
                Folder = archiv,
                AllowWithoutRecognition = trotzdem,
                MaxSecondsPerRun = sekunden,
            },
            NullLogger<ArchiveImportService>.Instance);
    }

    // ── Nur die eingestellten Dateiarten ──────────────────────────────────────────────────

    /// <summary>
    /// Was nicht zu den eingestellten Dateiarten gehört, wird nicht angefasst.
    /// </summary>
    /// <remarks>
    /// Die Ablage wird in einem Lauf durchgegangen und die Dateiart im Code geprüft, nicht
    /// über ein Suchmuster je Art. Das spart auf einer langsamen Einhängung einen Lauf je
    /// Art — kostet aber die Sicherheit, die das Suchmuster mitbrachte. Also hier geprüft.
    /// </remarks>
    [Fact]
    public async Task Eine_fremde_Dateiart_bleibt_liegen()
    {
        using var context = database.Context();
        var dienst = Bestandsdienst(context, "programm", belege: 1);

        File.WriteAllText(Path.Combine(archiv, "notiz.txt"), "kein Beleg");
        File.WriteAllText(Path.Combine(archiv, "tabelle.xlsx"), "auch nicht");

        var ergebnis = await dienst.RunAsync(max: 10);

        Assert.Equal(1, ergebnis.Seen);
        Assert.Equal(1, ergebnis.Added);
        Assert.Equal(1, ergebnis.Position);
    }

    /// <summary>Eine Dateiart wird ohne Rücksicht auf Groß- und Kleinschreibung erkannt.</summary>
    [Fact]
    public async Task Die_Schreibweise_der_Dateiart_ist_gleichgueltig()
    {
        using var context = database.Context();
        var dienst = Bestandsdienst(context, "programm", belege: 1);

        File.WriteAllText(Path.Combine(archiv, "GROSS.PDF"), "%PDF-1.4 Gross");

        var ergebnis = await dienst.RunAsync(max: 10);

        Assert.Equal(2, ergebnis.Seen);
    }

    // ── Ein Durchgang setzt fort, wo der letzte aufhörte ──────────────────────────────────

    /// <summary>
    /// Der nächste Durchgang fängt dort an, wo der letzte stehengeblieben ist.
    /// </summary>
    /// <remarks>
    /// <para>Fängt jeder Durchgang vorn an, liest er jede Datei noch einmal — nur um am
    /// Abdruck zu erkennen, dass sie längst da ist. Bei einer gewachsenen Ablage sind das
    /// Gigabytes je Durchgang. Zusammen mit der Zeitgrenze wird daraus eine Falle: Kein
    /// Durchgang kommt mehr bis ans Ende, jeder meldet „es kommt noch etwas“, der Schirm ruft
    /// erneut — und das endlos, ohne dass ein einziger Beleg dazukommt.</para>
    /// <para>Genau das ist beim zweiten Lauf gegen die echte Ablage passiert. Die Belege
    /// waren schon alle drin bis auf einen, und der stand ganz hinten.</para>
    /// </remarks>
    [Fact]
    public async Task Der_naechste_Durchgang_setzt_fort()
    {
        using var context = database.Context();

        var erster = await Bestandsdienst(context, "programm", belege: 4).RunAsync(max: 2);

        Assert.Equal(2, erster.Added);
        Assert.True(erster.More);
        Assert.Equal(2, erster.Position);

        using var zweiter = database.Context();
        var rest = await Bestandsdienst(zweiter, "programm", belege: 4)
            .RunAsync(max: 2, abStelle: erster.Position);

        Assert.Equal(2, rest.Added);
        Assert.False(rest.More);
        Assert.Equal(4, rest.Position);
    }

    /// <summary>Was vor der Stelle liegt, wird nicht einmal angesehen.</summary>
    /// <remarks>
    /// Das ist der ganze Zweck: nicht „schon geprüft und verworfen“, sondern gar nicht erst
    /// gelesen. Deshalb zählt hier <c>Seen</c> und nicht <c>Duplicates</c>.
    /// </remarks>
    [Fact]
    public async Task Was_vor_der_Stelle_liegt_wird_nicht_gelesen()
    {
        using var context = database.Context();
        var ergebnis = await Bestandsdienst(context, "programm", belege: 4)
            .RunAsync(max: 10, abStelle: 3);

        Assert.Equal(1, ergebnis.Seen);
        Assert.Equal(1, ergebnis.Added);
    }

    /// <summary>Eine Stelle hinter dem Ende tut nichts und behauptet nichts.</summary>
    [Fact]
    public async Task Hinter_dem_Ende_ist_Schluss()
    {
        using var context = database.Context();
        var ergebnis = await Bestandsdienst(context, "programm", belege: 2)
            .RunAsync(max: 10, abStelle: 99);

        Assert.Equal(0, ergebnis.Seen);
        Assert.Equal(0, ergebnis.Added);
        Assert.False(ergebnis.More, "Es kommt nichts mehr — das darf er nicht behaupten.");
    }

    // ── Ein Durchgang endet an der Uhr ────────────────────────────────────────────────────

    /// <summary>
    /// Ist die Zeit um, hört der Durchgang auf und sagt, dass noch etwas kommt.
    /// </summary>
    /// <remarks>
    /// <para>Die Obergrenze an Belegen allein reicht nicht. Wie lange ein Beleg braucht, steht
    /// vorher nicht fest: Ein Text-PDF ist in Sekundenbruchteilen gelesen, ein eingescanntes
    /// Blatt geht durch die Texterkennung und braucht ein Vielfaches davon — je Seite. Eine
    /// Zahl, die bei dem einen passt, lässt den anderen in die Zeitgrenze des Browsers laufen,
    /// und dann steht ein Fehler da, obwohl alles geklappt hat.</para>
    /// <para>Genau so ist es beim ersten Lauf gegen die echte Ablage passiert: Der erste
    /// Durchgang kam durch, der zweite wurde mittendrin abgebrochen. Abgelegt war, was er bis
    /// dahin geschafft hatte — aber der Schirm meldete einen Fehler und hörte auf nachzurufen.</para>
    /// </remarks>
    [Fact]
    public async Task Ist_die_Zeit_um_endet_der_Durchgang()
    {
        using var context = database.Context();
        var ergebnis = await Bestandsdienst(context, "programm", sekunden: 0, belege: 2)
            .RunAsync(100);

        Assert.Equal(0, ergebnis.Added);
        Assert.True(ergebnis.More, "Der Durchgang muss sagen, dass noch etwas kommt.");
    }

    /// <summary>Mit Zeit im Rücken läuft er durch und meldet nichts Weiteres.</summary>
    [Fact]
    public async Task Mit_Zeit_laeuft_er_durch()
    {
        using var context = database.Context();
        var ergebnis = await Bestandsdienst(context, "programm", sekunden: 120, belege: 2)
            .RunAsync(100);

        Assert.Equal(2, ergebnis.Added);
        Assert.False(ergebnis.More, "Es kommt nichts mehr — das darf er nicht behaupten.");
    }

    /// <summary>
    /// Ohne eingerichtete Texterkennung läuft der Bestandsimport nicht an.
    /// </summary>
    /// <remarks>
    /// Ein eingescanntes Blatt ist ein Bild. Ohne Erkennung bekommt es keinen Text, kein Datum
    /// vom Blatt und keine Leseregel — es liegt in der Ablage und ist über die Suche nicht zu
    /// finden. Bei einem einzelnen Beleg sieht man das im Posteingang. Beim Bestand sieht es
    /// niemand: Der kommt dort nicht an, und hinterher weist die Dublettenprüfung ein zweites
    /// Einliefern ab. Der Fehler wäre also still und nicht mehr zu heilen.
    /// </remarks>
    [Fact]
    public async Task Ohne_Texterkennung_wird_gar_nicht_erst_angefangen()
    {
        using var context = database.Context();
        var ergebnis = await Bestandsdienst(context, erkennungsbefehl: string.Empty).RunAsync(10);

        Assert.Equal(0, ergebnis.Seen);
        Assert.Equal(0, ergebnis.Added);
        Assert.Contains("Texterkennung", ergebnis.Note, StringComparison.Ordinal);
    }

    /// <summary>Wer es ausdrücklich will, darf trotzdem.</summary>
    /// <remarks>
    /// Eine Schranke und keine Schikane: Wer eine Ablage aus lauter Text-PDF hat, braucht keine
    /// Erkennung und soll nicht an ihr scheitern.
    /// </remarks>
    [Fact]
    public async Task Wer_es_ausdruecklich_will_zieht_auch_ohne_Erkennung_nach()
    {
        using var context = database.Context();
        var ergebnis = await Bestandsdienst(context, string.Empty, trotzdem: true).RunAsync(10);

        Assert.Equal(1, ergebnis.Seen);
        Assert.Equal(1, ergebnis.Added);
    }

    /// <summary>Mit eingerichteter Erkennung läuft er ohnehin.</summary>
    [Fact]
    public async Task Mit_Texterkennung_laeuft_er()
    {
        using var context = database.Context();
        var ergebnis = await Bestandsdienst(context, erkennungsbefehl: "irgendein-programm").RunAsync(10);

        Assert.Equal(1, ergebnis.Added);
    }

    public void Dispose()
    {
        database.Dispose();

        if (Directory.Exists(archiv))
        {
            Directory.Delete(archiv, recursive: true);
        }


        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
