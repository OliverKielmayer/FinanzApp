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

    /// <summary>Der ganze Einlieferungsweg, wie ihn der Ordnerdienst nimmt.</summary>
    /// <remarks>
    /// Nicht der Prüfschritt allein: Zwischen dem Dienst und der Belegerkennung liegt die
    /// Weiche, die Vermögensübersicht und Kontoauszug abzweigt. Ein Zwischenspeicher, der nur
    /// unterhalb dieser Weiche gefüllt würde, sähe in jeder Prüfung am Prüfschritt richtig aus
    /// und bliebe in der echten Ablage leer.
    /// </remarks>
    private ScanIntakeService Eingang()
    {
        var context = database.Context();
        var paths = TestDatabase.PathService(root);

        var documents = new DocumentService(
            context, paths, new ObjectLabelService(context), clock,
            new PdfPigTextReader(), NullLogger<DocumentService>.Instance);

        var scans = new DocumentScanService(
            context, documents, paths, new DepotStatementService(context), leser, clock);

        return new ScanIntakeService(
            context, scans, documents, new ScanInboxService(context, documents, clock),
            new AssetSheetParser(), new CamtStatementParser(),
            TestDatabase.NoActions(context, clock), clock);
    }

    /// <summary>Legt einen Beleg ab und gibt seine Nummer zurück — der Zähler steht danach auf null.</summary>
    private async Task<int> AbgelegtAsync()
    {
        var vorschlag = await Service().AnalyseAsync(
            new MemoryStream(Encoding.UTF8.GetBytes("%PDF-1.4")), "statusreport.pdf");

        leser.Zuruecksetzen();
        return vorschlag.DocumentId;
    }

    /// <summary>Ein abgelegter Beleg, dessen Text niemand aufgehoben hat.</summary>
    /// <remarks>
    /// So sieht alles aus, was vor dem Zwischenspeicher in die Ablage kam — und das ist der
    /// ganze gewachsene Bestand. Für ihn gilt weiter: Der erste Blick kostet die volle
    /// Erkennung, jeder weitere nichts.
    /// </remarks>
    private async Task<int> OhneAufgehobenenTextAsync()
    {
        var beleg = await AbgelegtAsync();

        await using var context = database.Context();

        context.DocumentTextCaches.RemoveRange(
            context.DocumentTextCaches.Where(e => e.DocumentId == beleg));

        await context.SaveChangesAsync();
        return beleg;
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
    /// <para>Die Prüfung, um die es geht. Vorher stand hier eine Zwei, und die Zwei waren auf
    /// dem echten Beleg acht Minuten.</para>
    /// <para>Gemessen am gewachsenen Bestand und nicht am frisch Eingelieferten: Dessen Text
    /// liegt seit der Einlieferung bereit, dort gäbe es gar nichts mehr zu messen. Was hier
    /// steht, gilt für jeden Beleg, der vor dem Zwischenspeicher abgelegt wurde.</para>
    /// </remarks>
    [Fact]
    public async Task Der_zweite_Blick_liest_die_Datei_nicht_noch_einmal()
    {
        var beleg = await OhneAufgehobenenTextAsync();

        await Service().ReviewAsync(beleg);
        await Service().ReviewAsync(beleg);

        Assert.Equal(1, leser.Gelesen);
    }

    /// <summary>
    /// Der <em>erste</em> Blick auf einen eingelieferten Beleg rührt die Datei auch nicht an.
    /// </summary>
    /// <remarks>
    /// <para>Der Zwischenspeicher allein half dem nicht, der einen Beleg zum ersten Mal
    /// aufschlägt — und das ist der Regelfall, denn jeder Beleg wird einmal zum ersten Mal
    /// geprüft. Die Einlieferung liest die Datei ohnehin, um die Art zu bestimmen; sie hebt
    /// den Text seither im selben Zug auf.</para>
    /// <para>Die Null ist der ganze Punkt: Nicht „einmal statt zweimal“, sondern gar nicht.
    /// Was der Dienst kostet, wartet niemand ab.</para>
    /// </remarks>
    [Fact]
    public async Task Der_erste_Blick_nimmt_den_Text_aus_der_Einlieferung()
    {
        var beleg = await AbgelegtAsync();

        await Service().ReviewAsync(beleg);

        Assert.Equal(0, leser.Gelesen);
    }

    /// <summary>
    /// Auch auf dem ganzen Weg des Ordnerdienstes wird der Text aufgehoben.
    /// </summary>
    /// <remarks>
    /// Die Prüfung darüber liefert von Hand ein, am Prüfschritt vorbei. Hierher kommt der
    /// echte Bestand: aus dem überwachten Ordner, über den Eingang, durch die Weiche. Ohne
    /// diese Prüfung stünde die Verbesserung in einer Abzweigung, die der Dienst nie nimmt.
    /// </remarks>
    [Fact]
    public async Task Der_Weg_des_Ordnerdienstes_hebt_den_Text_auf()
    {
        var eingang = await Eingang().TakeInAsync(
            new MemoryStream(Encoding.UTF8.GetBytes("%PDF-1.4 aus dem Ordner")),
            "statusreport.pdf", source: "Ordner", via: IntakeSource.Archive);

        leser.Zuruecksetzen();

        await Service().ReviewAsync(eingang.DocumentId);

        Assert.Equal(0, leser.Gelesen);
    }

    /// <summary>
    /// Auch der nicht erkannte Zettel bringt seinen Text mit.
    /// </summary>
    /// <remarks>
    /// Gerade er: Der Prüfschritt bestimmt die Art aus der Datei und nicht aus dem
    /// gespeicherten Abdruck — ein Beleg ohne Art ist deshalb genau der, den eine spätere
    /// Leseregel noch einmal aufschlägt. Prüfbar ist das hier nicht am Leser, denn ohne Art
    /// gibt es noch keinen Prüfschritt; also wird nachgesehen, was abgelegt wurde.
    /// </remarks>
    [Fact]
    public async Task Auch_der_nicht_erkannte_Zettel_bringt_seinen_Text_mit()
    {
        leser.Inhalt = Content(Line(1, "Ein Zettel"), Line(1, "ohne", "Merkmale"));

        var vorschlag = await Service().AnalyseAsync(
            new MemoryStream(Encoding.UTF8.GetBytes("%PDF-1.4")), "unbekannt.pdf");

        Assert.Null(vorschlag.KindKey);

        await using var context = database.Context();
        var eintrag = context.DocumentTextCaches.Single(e => e.DocumentId == vorschlag.DocumentId);
        var wieder = ScanTextStore.Read(eintrag.Content);

        Assert.NotNull(wieder);
        Assert.Equal(
            leser.Inhalt.Lines.Select(z => string.Join(" | ", z.Cells)),
            wieder.Lines.Select(z => string.Join(" | ", z.Cells)));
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

        // Die Eins trägt beides: Der gewöhnliche Blick hat nicht gelesen, der ausdrückliche
        // schon. Eine Null hieße, der Knopf tue nichts; eine Zwei, der Zwischenspeicher greife
        // beim ersten Blick nicht.
        Assert.Equal(1, leser.Gelesen);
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

        var abgelegt = Directory.GetFiles(root, "*.pdf", SearchOption.AllDirectories).Single();
        await File.WriteAllTextAsync(abgelegt, "%PDF-1.4 und noch etwas mehr");

        await Service().ReviewAsync(beleg);

        Assert.Equal(1, leser.Gelesen);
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
        var beleg = await OhneAufgehobenenTextAsync();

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
    /// Was die Einlieferung aufgehoben hat, ist dasselbe, was ein frisches Lesen ergibt.
    /// </summary>
    /// <remarks>
    /// Die Gegenprobe zur Verbesserung selbst. Der aufgehobene Text entsteht jetzt an einer
    /// anderen Stelle als der, die ihn liest — aus einem Strom, der gleich darauf in die Ablage
    /// geschrieben wird, statt aus der abgelegten Datei. Wäre dabei auch nur eine Spalte
    /// anders, zeigte der Prüfschritt beim ersten Mal etwas anderes als beim zweiten, und
    /// welches davon stimmt, wüsste niemand.
    /// </remarks>
    [Fact]
    public async Task Der_bei_der_Einlieferung_aufgehobene_Text_liefert_dieselben_Werte()
    {
        var beleg = await AbgelegtAsync();

        var aufgehoben = await Service().ReviewAsync(beleg);
        var frisch = await Service().ReviewAsync(beleg, neuLesen: true);

        Assert.Equal(
            frisch.Fields.Select(f => $"{f.Key}={f.Display}|{f.Number}"),
            aufgehoben.Fields.Select(f => $"{f.Key}={f.Display}|{f.Number}"));

        Assert.Equal(frisch.AsOf, aufgehoben.AsOf);
        Assert.Equal(frisch.TargetId, aufgehoben.TargetId);
        Assert.Equal(frisch.PageCount, aufgehoben.PageCount);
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

        await using (var context = database.Context())
        {
            var eintrag = context.DocumentTextCaches.Single(t => t.DocumentId == beleg);
            eintrag.Content = "{kein JSON, das diese Fassung kennt";
            await context.SaveChangesAsync();
        }

        var geprueft = await Service().ReviewAsync(beleg);

        Assert.Equal(1, leser.Gelesen);
        Assert.NotEmpty(geprueft.Fields);
    }

    /// <summary>
    /// Ein Prüfschritt, der mit einer Meldung endet, wirft das Gelesene trotzdem nicht weg.
    /// </summary>
    /// <remarks>
    /// <para>Die Nachschau liest zuerst und entscheidet danach — und sie kann danach noch
    /// abbrechen: wenn aus der Datei keine Belegart zu holen ist, und wenn eine Berichtigung
    /// auf eine Zeile zeigt, die es nicht gibt. In beiden Fällen kommt sie nie bis zu der
    /// Stelle, die den Beleg beschreibt und dabei speichert. Ohne das eigene Speichern im
    /// Lesen wäre die Erkennung dann umsonst gelaufen, und der nächste Versuch zahlte sie
    /// noch einmal — in der echten Ablage liegen Schreiben ohne Belegart, an denen das jedes
    /// Mal aufs Neue passierte.</para>
    /// <para>Gemessen am gewachsenen Bestand: Was heute hereinkommt, bringt seinen Text schon
    /// aus der Einlieferung mit und käme gar nicht erst bis zum Leser.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_Pruefschritt_der_abbricht_wirft_das_Gelesene_nicht_weg()
    {
        leser.Inhalt = Content(Line(1, "Ein Zettel"), Line(1, "ohne", "Merkmale"));

        var vorschlag = await Service().AnalyseAsync(
            new MemoryStream(Encoding.UTF8.GetBytes("%PDF-1.4")), "unbekannt.pdf");

        await using (var context = database.Context())
        {
            context.DocumentTextCaches.RemoveRange(
                context.DocumentTextCaches.Where(e => e.DocumentId == vorschlag.DocumentId));

            await context.SaveChangesAsync();
        }

        leser.Zuruecksetzen();

        await Assert.ThrowsAsync<RuleViolationException>(
            () => Service().ReviewAsync(vorschlag.DocumentId));

        await Assert.ThrowsAsync<RuleViolationException>(
            () => Service().ReviewAsync(vorschlag.DocumentId));

        Assert.Equal(1, leser.Gelesen);
    }
}
