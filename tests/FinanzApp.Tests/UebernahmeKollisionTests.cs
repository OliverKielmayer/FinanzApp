using System.Runtime.CompilerServices;
using System.Text;
using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Was geschieht, wenn ein zweiter Beleg denselben Punkt einer Reihe beansprucht.
/// </summary>
/// <remarks>
/// <para>Alle vier Übernahmeziele schreiben in eine nach einem Datum geordnete Reihe: der
/// Bericht an seinen Stichtag, die Aufstellung an ihren, die Abrechnung an ihren Monat, die
/// Kennzahl an ihren Gültigkeitstag. Bis zum 18.12.2026 reagierten sie darauf <b>vierfach
/// verschieden</b> — zweimal stummes Überschreiben, einmal Verweigern mit Weg zum Ersetzen,
/// einmal Verweigern ohne.</para>
/// <para><b>Das stumme Überschreiben war das gefährliche Ende.</b> Ein Vertragsschreiben trug
/// zwei Zählernummern, die Leseregel nahm die falsche, und eine Übernahme hätte die richtige
/// am selben Gültigkeitstag lautlos ersetzt — mit einer Erfolgsmeldung. Aufgehalten hat das
/// kein Programmteil.</para>
/// <para><b>Das Verweigern war das andere Ende.</b> Lagen zwei Belege zu einem Monat vor — eine
/// Abrechnung und ihre Nachberechnung —, galt der, der zuerst drankam, und das Verhältnis der
/// beiden ließ sich nirgends hinschreiben.</para>
/// <para>Diese Prüfungen halten beide Enden fest: Ohne ausdrückliche Erlaubnis weicht nichts,
/// und mit ihr weicht es samt Vermerk, wer wen korrigiert.</para>
/// </remarks>
public sealed class UebernahmeKollisionTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 8, 29);
    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private readonly int policeId;
    private readonly int depotId;

    public UebernahmeKollisionTests()
    {
        using var context = database.Context();

        var police = new Policy
        {
            Name = "Muster bestpartner classic",
            Provider = "Nordmuster Leben",
            Kind = PolicyKind.CapitalLife,
            IsCapitalForming = true,
            PolicyNumber = "10020030-01",
        };

        var depot = new Depot { Name = "Musterdepot", Broker = "Musterbank", Number = "9988776655" };

        context.Policies.Add(police);
        context.Depots.Add(depot);
        context.SaveChanges();

        policeId = police.Id;
        depotId = depot.Id;
    }

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────────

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

    /// <param name="bytes">
    /// Verschiedene Bytes sind verschiedene Dateien. Mit denselben griffe die Dublettenprüfung,
    /// und die Kollision käme gar nicht erst zustande.
    /// </param>
    private async Task<(int DocumentId, ScanResultDto Ergebnis)> UebernehmenAsync(
        PdfContent inhalt, string bytes, bool ersetzen = false, bool korrigiert = false)
    {
        var vorschlag = await Service(inhalt).AnalyseAsync(
            new MemoryStream(Encoding.UTF8.GetBytes(bytes)), "beleg.pdf");

        var ergebnis = await Service(inhalt).ConfirmAsync(new ConfirmScanRequest
        {
            DocumentId = vorschlag.DocumentId,
            Replace = ersetzen,
            Corrects = korrigiert,
        });

        return (vorschlag.DocumentId, ergebnis);
    }

    private static PdfLine Line(int seite, params string[] zellen) => new(seite, zellen);

    private static PdfContent Content(params PdfLine[] zeilen) => new()
    {
        PageCount = zeilen.Length == 0 ? 0 : zeilen.Max(z => z.Page),
        Lines = zeilen,
        TextIsInvisible = false,
        ImageCount = 0,
    };

    /// <summary>Ein Statusreport mit erfundenen Zahlen, im Aufbau des Originals.</summary>
    private static PdfContent Statusreport(string gesamt)
        => Content(
            Line(1, "Nordmuster Lebensversicherung AG"),
            Line(1, "Hamburg, 12.08.2025"),
            Line(1, "Versicherungsnummer:", "10020030-01"),
            Line(1, "hiermit übersenden wir Ihnen den jährlichen Statusreport"),
            Line(1, "Ihr Vertragsstand zum 31.07.2025"),
            Line(1, "Leistung im Erlebensfall zum Ablauf 01.08.2031"),
            Line(1, "garantierte Erlebensfallleistung", "20.000,00 EUR"),
            Line(1, "Gesamtleistung*", "21.234,56 EUR"),
            Line(1, "Leistung im Todesfall"),
            Line(1, "Gesamtleistung", "21.234,56 EUR"),
            Line(2, "Wert der Versicherung"),
            Line(2, "Rückkaufswert", "12.345,67 EUR"),
            Line(2, "erreichter Wert der Überschussbeteiligung (Ansammlungsguthaben)*", "1.234,56 EUR"),
            Line(2, "Gesamtleistung*", gesamt + " EUR"),
            Line(2, "Für die Zukunft nicht garantierte Bewertungsreserven**", "23,45 EUR"),
            Line(2, "Für die Zukunft nicht garantierte Schlussüberschüsse***", "678,90 EUR"),
            Line(2, "Leistung bei Berufsunfähigkeit zum 01.08.2025"),
            Line(2, "monatliche Berufsunfähigkeitsrente", "2.500,00 EUR"));

    /// <summary>Eine Quartalsaufstellung mit erfundenen Zahlen, im Aufbau des Originals.</summary>
    private static PdfContent Quartalsaufstellung(string kurs, string wert)
        => Content(
            Line(1, "Musterbank AG"),
            Line(1, "15.07.2026"),
            Line(1, "Depot-Nr.:", "9988776655"),
            Line(1, "Referenz-Nr.:", "9876543210"),
            Line(1, "Quartalsaufstellung nach Art. 63 Delegierte Verordnung"),
            Line(1, "MIFID II per 30.06.2026"),
            Line(1, "Stück", "500", "WKN: TEST99", $"EUR {kurs}", wert, "EUR"),
            Line(1, "ISIN:", "IE00TEST0001"),
            Line(1, "Weltfonds-Muster UCITS ETF"),
            Line(1, "Verwahrart:", "Wertpapierrechnung"),
            Line(1, "Lagerstelle:", "1419"),
            Line(1, "Lagerland:", "Luxemburg"),
            Line(1, "Depotwert", wert, "EUR"));

    private List<PolicyReport> Berichte()
    {
        using var context = database.Context();
        return [.. context.PolicyReports.Where(r => r.PolicyId == policeId)];
    }

    private List<DocumentLink> Verknuepfungen(int belegId)
    {
        using var context = database.Context();
        return [.. context.DocumentLinks.Where(l => l.DocumentId == belegId)];
    }

    public void Dispose()
    {
        database.Dispose();

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // ── Die Versicherung: bisher stummes Überschreiben ──────────────────────────────────────

    [Fact]
    public async Task Ein_zweiter_Bericht_zum_selben_Stichtag_weicht_nicht_von_allein()
    {
        await UebernehmenAsync(Statusreport("13.580,23"), "%PDF-1.4 erster");

        var (_, zweiter) = await UebernehmenAsync(Statusreport("99.999,99"), "%PDF-1.4 zweiter");

        Assert.False(zweiter.Saved);
        Assert.NotEmpty(zweiter.Replaces);

        // Und der Bestand ist unberührt: ein Bericht, mit dem ersten Wert.
        var berichte = Berichte();
        Assert.Single(berichte);
        Assert.Equal(13580.23m, berichte[0].Value);
    }

    [Fact]
    public async Task Die_Ablehnung_sagt_was_dasteht_und_woher_es_stammt()
    {
        var (ersterBeleg, _) = await UebernehmenAsync(Statusreport("13.580,23"), "%PDF-1.4 erster");

        var (_, zweiter) = await UebernehmenAsync(Statusreport("99.999,99"), "%PDF-1.4 zweiter");

        // Zuerst, dass überhaupt abgelehnt wurde. Ohne diese Zeile blieb die Prüfung bei der
        // Eichung grün, als der Riegel entfernt war: Die Liste entsteht in beiden Fällen —
        // beim Ersetzen trägt sie den Vermerk —, und eine Prüfung nur über sie misst nicht,
        // ob angehalten wurde.
        Assert.False(zweiter.Saved);

        var punkt = Assert.Single(zweiter.Replaces);

        Assert.Contains("31.07.2025", punkt.Label, StringComparison.Ordinal);
        Assert.Equal(ersterBeleg, punkt.DocumentId);

        // Der Betrag steht als Baustein da und nicht als fertiger Satz — sonst entkäme er
        // der Maske „Beträge verbergen“.
        Assert.Contains(punkt.Current, teil => teil.Money == 13580.23m);
    }

    [Fact]
    public async Task Mit_Erlaubnis_weicht_der_vorhandene_Stand()
    {
        await UebernehmenAsync(Statusreport("13.580,23"), "%PDF-1.4 erster");

        var (_, zweiter) = await UebernehmenAsync(
            Statusreport("99.999,99"), "%PDF-1.4 zweiter", ersetzen: true);

        Assert.True(zweiter.Saved);

        var berichte = Berichte();
        Assert.Single(berichte);
        Assert.Equal(99999.99m, berichte[0].Value);
    }

    // ── Das Depot: bisher Ablehnung ohne Auskunft ───────────────────────────────────────────

    [Fact]
    public async Task Die_Aufstellung_nennt_bei_der_Ablehnung_ihren_Bestand()
    {
        await UebernehmenAsync(Quartalsaufstellung("100,500", "50.250,00"), "%PDF-1.4 erste");

        var (_, zweite) = await UebernehmenAsync(
            Quartalsaufstellung("120,000", "60.000,00"), "%PDF-1.4 zweite");

        Assert.False(zweite.Saved);

        var punkt = Assert.Single(zweite.Replaces);
        Assert.Contains("30.06.2026", punkt.Label, StringComparison.Ordinal);
        Assert.Contains(punkt.Current, teil => teil.Money == 50250.00m);
    }

    // ── Die Rolle an der Verknüpfung ────────────────────────────────────────────────────────

    [Fact]
    public async Task Der_Vermerk_haengt_als_Rolle_an_der_Verknuepfung()
    {
        var (ersterBeleg, _) = await UebernehmenAsync(Statusreport("13.580,23"), "%PDF-1.4 erster");

        var (zweiterBeleg, ergebnis) = await UebernehmenAsync(
            Statusreport("99.999,99"), "%PDF-1.4 zweiter", ersetzen: true, korrigiert: true);

        Assert.True(ergebnis.Saved);

        var auf = Verknuepfungen(zweiterBeleg)
            .Where(l => l.TargetType == LinkTargetType.Document)
            .ToList();

        var korrektur = Assert.Single(auf);
        Assert.Equal(ersterBeleg, korrektur.TargetId);
        Assert.Equal(DocumentLinkRole.Correction, korrektur.Role);
    }

    [Fact]
    public async Task Ohne_Vermerk_entsteht_keine_Verknuepfung_zwischen_Belegen()
    {
        await UebernehmenAsync(Statusreport("13.580,23"), "%PDF-1.4 erster");

        var (zweiterBeleg, ergebnis) = await UebernehmenAsync(
            Statusreport("99.999,99"), "%PDF-1.4 zweiter", ersetzen: true);

        Assert.True(ergebnis.Saved);

        Assert.DoesNotContain(
            Verknuepfungen(zweiterBeleg), l => l.TargetType == LinkTargetType.Document);
    }

    // ── Zwei Formprüfungen, beide gegen einen Fehler von heute ─────────────────────────────

    /// <summary>
    /// Ein Beleg lässt sich als Ziel einer Verknüpfung benennen.
    /// </summary>
    /// <remarks>
    /// <para>Die Zuordnung in <c>ObjectLabelService.ResolveAsync</c> endet mit einem
    /// Auffangfall, der <c>null</c> liefert — und <c>LinkAsync</c> weist eine Verknüpfung auf
    /// ein unbenennbares Ziel ab. Eine Art, die im Enum steht und dort fehlt, sieht deshalb
    /// vollständig aus und scheitert erst beim ersten echten Versuch.</para>
    /// <para>Genau das ist in dieser Anwendung zweimal geschehen: beim Arbeitgeber, als die
    /// erste Gehaltsabrechnung übernommen werden sollte, und am 18.12.2026 beim Beleg selbst,
    /// als der erste Korrekturvermerk entstehen sollte. Beide Male mit derselben Meldung.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_Beleg_ist_als_Ziel_einer_Verknuepfung_benennbar()
    {
        var (beleg, _) = await UebernehmenAsync(Statusreport("13.580,23"), "%PDF-1.4 einziger");

        using var context = database.Context();

        var name = await new ObjectLabelService(context)
            .ResolveAsync(LinkTargetType.Document, beleg);

        Assert.False(string.IsNullOrWhiteSpace(name),
            "ResolveAsync beantwortet LinkTargetType.Document nicht — LinkAsync weist damit "
            + "jede Verknüpfung von Beleg auf Beleg ab.");
    }

    /// <summary>
    /// Jede Stelle, die eine Verknüpfung nach außen reicht, trägt ihre Rolle mit.
    /// </summary>
    /// <remarks>
    /// Es sind zwei: das Anlegen in <c>LinkAsync</c> und die Beleganzeige. Wer an einer ein
    /// Feld ergänzt und die andere übersieht, baut es genau für die Anzeige nicht ein, für die
    /// es gedacht war — ein Feld ohne Schreiber, und keine Prüfung, die davon etwas merkt.
    /// Diese schon.
    /// </remarks>
    [Fact]
    public void Jede_Stelle_die_eine_Verknuepfung_herausgibt_traegt_die_Rolle()
    {
        var quelle = File.ReadAllText(Path.Combine(
            Wurzel(), "src", "FinanzApp.Api", "Application", "DocumentService.cs"));

        var stellen = quelle.Split("new DocumentLinkDto").Skip(1).ToList();

        Assert.True(stellen.Count >= 2,
            $"Erwartet werden mindestens zwei Stellen, gefunden: {stellen.Count}. Wurde eine "
            + "umbenannt, prüft diese Prüfung nichts mehr.");

        var ohne = stellen
            .Select((stelle, nummer) => (nummer, kopf: stelle[..Math.Min(stelle.Length, 600)]))
            .Where(x => !x.kopf.Contains("Role =", StringComparison.Ordinal))
            .Select(x => $"Stelle {x.nummer + 1}")
            .ToList();

        Assert.True(ohne.Count == 0,
            "Diese Stellen bauen ein DocumentLinkDto ohne Rolle: " + string.Join(", ", ohne));
    }

    /// <summary>Der Quellbaum, vom Ort dieser Datei aus.</summary>
    /// <remarks>
    /// Nicht über <c>AppContext.BaseDirectory</c>: Wird mit eigenem Ausgabeordner gebaut, liegt
    /// der außerhalb des Baums, und die Prüfung fiele nur dort um — bei allen anderen bliebe
    /// sie grün. Die schlimmste Art von Fehlschlag.
    /// </remarks>
    private static string Wurzel([CallerFilePath] string hier = "")
    {
        var ordner = new DirectoryInfo(Path.GetDirectoryName(hier)!);

        while (ordner is not null && !File.Exists(Path.Combine(ordner.FullName, "FinanzApp.sln")))
        {
            ordner = ordner.Parent;
        }

        return ordner?.FullName
               ?? throw new InvalidOperationException("FinanzApp.sln nicht gefunden.");
    }

    [Fact]
    public async Task Der_erste_Beleg_verknuepft_sich_nicht_mit_sich_selbst()
    {
        var (beleg, ergebnis) = await UebernehmenAsync(
            Statusreport("13.580,23"), "%PDF-1.4 einziger", ersetzen: true, korrigiert: true);

        Assert.True(ergebnis.Saved);
        Assert.Empty(ergebnis.Replaces);

        Assert.DoesNotContain(
            Verknuepfungen(beleg), l => l.TargetType == LinkTargetType.Document);
    }
}
