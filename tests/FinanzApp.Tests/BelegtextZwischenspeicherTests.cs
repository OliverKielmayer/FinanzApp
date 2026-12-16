using System.Text;

using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;

using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Dass ein Beleg nicht zweimal gelesen wird — und was das nicht kosten darf.
/// </summary>
/// <remarks>
/// <para><b>Der Anlass.</b> Die Texterkennung startet je Seite ein eigenes Programm. An einer
/// Vertragszusammenfassung aus der echten Ablage gemessen: achtzehn Seiten, rund vier Minuten.
/// Diese vier Minuten fielen bei <em>jedem</em> Öffnen des Prüfschritts an, bei jeder
/// Berichtigung einer Zeile und bei jeder Übernahme mit Aufstellung — obwohl auf dem Papier
/// seither nichts anders stand.</para>
/// <para><b>Was hier gemessen wird, ist nicht die Zeit.</b> Eine Prüfung auf Sekunden wäre auf
/// einem anderen Rechner eine andere Prüfung. Gezählt wird stattdessen, wie oft der Leser
/// überhaupt gerufen wird — die Zahl, an der die Minuten hängen.</para>
/// <para><b>Und was dabei nicht verloren gehen darf.</b> Aufgehoben wird der Text, nicht das
/// Gelesene: Die Leseregeln laufen auch beim zweiten Mal vollständig darüber. Das ist nur
/// etwas wert, solange der aufgehobene Text alles trägt, woran eine Regel hängt — Spalten und
/// Seitenzahlen eingeschlossen. Ein Text ohne Spalten sähe heil aus und ließe die Regeln, die
/// an einer Beschriftung hängen, still ins Leere laufen.</para>
/// </remarks>
public sealed class BelegtextZwischenspeicherTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 16);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private readonly ZaehlenderLeser leser = new(Statusreport());

    public BelegtextZwischenspeicherTests()
    {
        using var context = database.Context();

        context.Policies.Add(new Policy
        {
            Name = "Muster bestpartner classic",
            Provider = "Nordmuster Leben",
            Kind = PolicyKind.CapitalLife,
            IsCapitalForming = true,
            PolicyNumber = "10020030-01",
        });

        context.SaveChanges();
    }

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────────

    /// <summary>Ein Leser, der mitzählt, wie oft er gerufen wurde.</summary>
    /// <remarks>
    /// Der ganze Sinn dieser Datei. Ob der Zwischenspeicher wirkt, ist an keinem Ergebnis zu
    /// sehen — beide Wege liefern dieselben Werte, und genau das sollen sie. Sichtbar wird es
    /// allein daran, dass der Leser schweigt.
    /// </remarks>
    private sealed class ZaehlenderLeser(PdfContent inhalt) : IPdfTextReader
    {
        public int Gelesen { get; private set; }

        public PdfContent Inhalt { get; set; } = inhalt;

        public PdfContent Read(Stream stream)
        {
            Gelesen++;
            return Inhalt;
        }

        /// <summary>Nach dem Ablegen auf null — gezählt wird erst ab dem Prüfschritt.</summary>
        public void Zuruecksetzen() => Gelesen = 0;
    }

    private DocumentScanService Service()
    {
        var context = database.Context();

        var documents = new DocumentService(
            context,
            TestDatabase.PathService(root),
            new ObjectLabelService(context),
            clock,
            new PdfPigTextReader(),
            NullLogger<DocumentService>.Instance);

        return new DocumentScanService(
            context,
            documents,
            TestDatabase.PathService(root),
            new DepotStatementService(context),
            leser,
            clock);
    }

    /// <summary>Legt einen Beleg ab und gibt seine Nummer zurück — der Zähler steht danach auf null.</summary>
    private async Task<int> AbgelegtAsync()
    {
        var vorschlag = await Service().AnalyseAsync(
            new MemoryStream(Encoding.UTF8.GetBytes("%PDF-1.4")), "statusreport.pdf");

        leser.Zuruecksetzen();
        return vorschlag.DocumentId;
    }

    private static PdfLine Line(int seite, params string[] zellen) => new(seite, zellen);

    private static PdfContent Content(params PdfLine[] zeilen) => new()
    {
        PageCount = zeilen.Length == 0 ? 0 : zeilen.Max(z => z.Page),
        Lines = zeilen,
        TextIsInvisible = false,
        ImageCount = 0,
    };

    private static PdfContent Statusreport(string rueckkauf = "12.345,67")
        => Content(
            Line(1, "Nordmuster Lebensversicherung AG"),
            Line(1, "Hamburg, 12.08.2025"),
            Line(1, "Versicherungsnummer:", "10020030-01"),
            Line(1, "hiermit übersenden wir Ihnen den jährlichen Statusreport"),
            Line(1, "Ihr Vertragsstand zum 31.07.2025"),
            Line(1, "Leistung im Erlebensfall zum Ablauf 01.08.2031"),
            Line(1, "garantierte Erlebensfallleistung", "20.000,00 EUR"),
            Line(1, "Gesamtleistung*", "21.234,56 EUR"),
            Line(2, "Wert der Versicherung"),
            Line(2, "Rückkaufswert", rueckkauf + " EUR"),
            Line(2, "Gesamtleistung*", "13.580,23 EUR"));

    public void Dispose()
    {
        database.Dispose();

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // ── Dass nicht zweimal gelesen wird ────────────────────────────────────────────────────

    /// <summary>
    /// Der zweite Blick auf denselben Beleg rührt die Datei nicht an.
    /// </summary>
    /// <remarks>
    /// Die Prüfung, um die es geht. Vorher stand hier eine Zwei, und die Zwei waren auf dem
    /// echten Beleg acht Minuten.
    /// </remarks>
    [Fact]
    public async Task Der_zweite_Blick_liest_die_Datei_nicht_noch_einmal()
    {
        var beleg = await AbgelegtAsync();

        await Service().ReviewAsync(beleg);
        await Service().ReviewAsync(beleg);

        Assert.Equal(1, leser.Gelesen);
    }

    /// <summary>
    /// „Noch einmal einlesen“ liest wirklich noch einmal.
    /// </summary>
    /// <remarks>
    /// Sonst wäre die Beschriftung eine Lüge — und der einzige Ausweg verbaut für den Fall,
    /// dass jemand die abgelegte Datei ausgetauscht hat, ohne dass es ihr anzusehen ist.
    /// </remarks>
    [Fact]
    public async Task Mit_neu_wird_die_Datei_wieder_gelesen()
    {
        var beleg = await AbgelegtAsync();

        await Service().ReviewAsync(beleg);
        await Service().ReviewAsync(beleg, neuLesen: true);

        Assert.Equal(2, leser.Gelesen);
    }

    /// <summary>
    /// Eine ausgetauschte Datei wird gelesen, ohne dass jemand darum bittet.
    /// </summary>
    /// <remarks>
    /// Der aufgehobene Text gilt für <em>diese</em> Datei. Liegt an derselben Stelle eine
    /// andere, zeigte der Prüfschritt sonst für immer Werte, die auf dem Papier nicht mehr
    /// stehen — und niemand käme auf die Idee, dass der Beleg daran schuld ist.
    /// </remarks>
    [Fact]
    public async Task Eine_ausgetauschte_Datei_wird_neu_gelesen()
    {
        var beleg = await AbgelegtAsync();

        await Service().ReviewAsync(beleg);

        var abgelegt = Directory.GetFiles(root, "*.pdf", SearchOption.AllDirectories).Single();
        await File.WriteAllTextAsync(abgelegt, "%PDF-1.4 und noch etwas mehr");

        await Service().ReviewAsync(beleg);

        Assert.Equal(2, leser.Gelesen);
    }

    // ── Dass dabei nichts verloren geht ────────────────────────────────────────────────────

    /// <summary>
    /// Was der Prüfschritt beim zweiten Mal zeigt, ist dasselbe wie beim ersten.
    /// </summary>
    /// <remarks>
    /// Eine schnelle Seite, die weniger findet, wäre der schlechtere Tausch. Verglichen werden
    /// die Felder mit ihren Werten — an ihnen hängt alles, was danach in den Vertrag wandert.
    /// </remarks>
    [Fact]
    public async Task Der_aufgehobene_Text_liefert_dieselben_Werte()
    {
        var beleg = await AbgelegtAsync();

        var erst = await Service().ReviewAsync(beleg);
        var dann = await Service().ReviewAsync(beleg);

        Assert.Equal(
            erst.Fields.Select(f => $"{f.Key}={f.Display}|{f.Number}"),
            dann.Fields.Select(f => $"{f.Key}={f.Display}|{f.Number}"));

        Assert.Equal(erst.AsOf, dann.AsOf);
        Assert.Equal(erst.TargetId, dann.TargetId);
        Assert.Equal(erst.PageCount, dann.PageCount);
    }

    /// <summary>
    /// Spalten und Seitenzahlen überstehen das Aufheben.
    /// </summary>
    /// <remarks>
    /// <para>Der Fließtext allein genügt nicht. Eine Leseregel, die an einer Beschriftung
    /// hängt, sucht in den Spalten einer Zeile: links steht, was es ist, rechts, wie viel.
    /// Zöge man sie zusammen, fände dieselbe Regel beim zweiten Mal nichts — und der Beleg
    /// behauptete, auf dem Papier stehe weniger als vorher.</para>
    /// <para>Die Seitenzahl steht an jedem übernommenen Wert. Ohne sie wüsste niemand mehr,
    /// wo eine Zahl herkam.</para>
    /// </remarks>
    [Fact]
    public void Spalten_und_Seiten_ueberstehen_das_Aufheben()
    {
        var vorher = Statusreport();

        var nachher = ScanTextStore.Read(ScanTextStore.Write(vorher));

        Assert.NotNull(nachher);
        Assert.Equal(vorher.PageCount, nachher.PageCount);
        Assert.Equal(vorher.Lines.Count, nachher.Lines.Count);

        Assert.Equal(
            vorher.Lines.Select(z => $"S{z.Page}: {string.Join(" | ", z.Cells)}"),
            nachher.Lines.Select(z => $"S{z.Page}: {string.Join(" | ", z.Cells)}"));
    }

    /// <summary>
    /// Die Herkunft des Textes übersteht das Aufheben ebenfalls.
    /// </summary>
    /// <remarks>
    /// An ihr hängt der Satz, den der Vorschlagsschritt über die Beschaffenheit sagt — und bei
    /// einer Texterkennung der Hinweis, dass man den Werten weniger trauen kann als einer
    /// sichtbaren Textebene. Als Zahl weggeschrieben wäre sie beim ersten Umsortieren der
    /// Aufzählung still etwas anderes.
    /// </remarks>
    [Fact]
    public void Die_Herkunft_des_Textes_uebersteht_das_Aufheben()
    {
        var vorher = Content(Line(1, "erkannt")) with
        {
            Source = TextSource.Recognition,
            TextIsInvisible = true,
            ImageCount = 3,
        };

        var nachher = ScanTextStore.Read(ScanTextStore.Write(vorher));

        Assert.NotNull(nachher);
        Assert.Equal(TextSource.Recognition, nachher.Source);
        Assert.True(nachher.TextIsInvisible);
        Assert.Equal(3, nachher.ImageCount);
    }

    /// <summary>
    /// Ein aufgehobener Text, mit dem nichts anzufangen ist, kostet nur Zeit.
    /// </summary>
    /// <remarks>
    /// Was dort steht, hat eine frühere Fassung dieser Anwendung geschrieben. Eine Form, die
    /// sie seither geändert hat, ist ein Grund neu zu lesen — und keiner, dem Benutzer den
    /// Prüfschritt mit einer Meldung zu verweigern, mit der er nichts anfangen kann.
    /// </remarks>
    [Fact]
    public async Task Ein_unlesbarer_Zwischenspeicher_laesst_den_Beleg_heil()
    {
        var beleg = await AbgelegtAsync();

        await Service().ReviewAsync(beleg);

        await using (var context = database.Context())
        {
            var eintrag = context.DocumentTextCaches.Single(t => t.DocumentId == beleg);
            eintrag.Content = "{kein JSON, das diese Fassung kennt";
            await context.SaveChangesAsync();
        }

        var geprueft = await Service().ReviewAsync(beleg);

        Assert.Equal(2, leser.Gelesen);
        Assert.NotEmpty(geprueft.Fields);
    }
}
