using System.Text;

using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;

using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Dass der Prüfschritt die Beträge gegen den gespeicherten Belegtext hält.
/// </summary>
/// <remarks>
/// <para><b>Der Anlass.</b> Die Anwendung hält zwei Texte je Beleg: den Zwischenspeicher mit
/// den Spalten, auf die die Leseregeln angewiesen sind, und den flachen Text am Dokument aus
/// der Einlieferung. Beide stammen aus Texterkennungsläufen zu verschiedenen Zeiten. Bis zu
/// dieser Prüfung sprach keiner mit dem anderen.</para>
/// <para><b>Was in der echten Ablage dabei herauskam.</b> Am 28.12.2026 an vier
/// Gehaltsabrechnungen gemessen: zweimal waren sich beide einig; einmal schwieg der
/// Zwischenspeicher, während der Belegtext zwei Leitwerte anstandslos hergab — die Übernahme
/// war deshalb gesperrt und ein Mensch hätte abgetippt, was die Anwendung längst gelesen
/// hatte; und einmal nannten die beiden Texte verschiedene Beträge. Der Prüfschritt zeigte in
/// allen Fällen genau eine Zahl und sagte nichts dazu.</para>
/// <para><b>Gemeldet, nicht entschieden.</b> Welche der beiden Lesungen die richtige ist,
/// lässt sich nicht ausrechnen — der flache Text trägt keinen Fingerabdruck seiner Datei. Die
/// Prüfung hört nur auf, die Frage zu verschweigen.</para>
/// <para><b>Die Gegenprobe gehört dazu.</b> Eine Meldung, die bei jedem Beleg erscheint, ist
/// so wertlos wie eine, die nie erscheint. Darum steht hier zu jedem Fund ein Fall, in dem
/// nichts zu melden ist — auch einer, dessen Werte an Beschriftungen hängen und nicht an
/// Mustern, weil der flache Text keine Spalten hat.</para>
/// </remarks>
public sealed class ZweiteLesungTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 28);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private int eingeliefert;

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────────

    private sealed class StubReader(PdfContent content) : IPdfTextReader
    {
        public PdfContent Read(Stream stream) => content;
    }

    private DocumentScanService Dienst(PdfContent inhalt, FinanzAppDbContext context)
    {
        var paths = TestDatabase.PathService(root);

        var documents = new DocumentService(
            context, paths, new ObjectLabelService(context), clock,
            new PdfPigTextReader(), NullLogger<DocumentService>.Instance);

        return new DocumentScanService(
            context, documents, paths, new DepotStatementService(context),
            new StubReader(inhalt), clock);
    }

    private static PdfLine Zeile(params string[] zellen) => new(1, zellen);

    private static PdfContent Inhalt(params PdfLine[] zeilen) => new()
    {
        PageCount = 1,
        Lines = zeilen,
        TextIsInvisible = false,
        ImageCount = 0,
    };

    /// <summary>Ein Gehaltszettel, wie die Texterkennung ihn hergibt.</summary>
    /// <remarks>
    /// Die Beträge hängen hier an Mustern und nicht an Beschriftungen — darum eignet er sich
    /// für den Widerspruch. Die Zahlen sind erfunden.
    /// </remarks>
    private static PdfContent Gehaltszettel(string brutto = "9.111,22", string netto = "5.333,44")
        => Inhalt(
            Zeile("Musterwerke GmbH"),
            Zeile("Abrechnung der Brutto/Netto-Bezüge für Juni 1987", "13.06.1987"),
            Zeile("Gesamt-Brutto Steuer/Sozialversicherung", brutto),
            Zeile("Steuer-Brutto | Lohnsteuer | Kirchensteuer"),
            Zeile("Netto-Bezüge/Netto-Abzüge", netto));

    /// <summary>Derselbe Zettel, aber ohne die Zeile, die das Netto trägt.</summary>
    private static PdfContent GehaltszettelOhneNetto(string brutto = "9.111,22")
        => Inhalt(
            Zeile("Musterwerke GmbH"),
            Zeile("Abrechnung der Brutto/Netto-Bezüge für Juni 1987", "13.06.1987"),
            Zeile("Gesamt-Brutto Steuer/Sozialversicherung", brutto),
            Zeile("Steuer-Brutto | Lohnsteuer | Kirchensteuer"));

    /// <summary>
    /// Ein Stromvertrag, wie die Texterkennung ihn hergibt.
    /// </summary>
    /// <remarks>
    /// <para>Für den Datumsfall gebraucht, und nicht der Gehaltszettel: Dessen Prüfschritt
    /// führt gar kein Datum. Monat und Abrechnungstag tragen dort den Vorschlag und stehen
    /// deshalb nicht in der Werteliste — die Liste zeigt Leitwerte und den Stichtag.</para>
    /// <para>Die drei Marker entscheiden die Art: „Lieferstelle“ macht es zu einem
    /// Versorgungsvertrag, „Grundpreis“ zu einem mit Preisen, „Strom“ zu einem über Strom.
    /// Alle Angaben sind erfunden.</para>
    /// </remarks>
    private static PdfContent Stromvertrag(string kuendbar = "31.03.1991")
        => Inhalt(
            Zeile("Musterwerke GmbH"),
            Zeile("Lieferstelle", "Musterstadt, Musterweg 1"),
            Zeile("Wir werden Sie ab dem 01.01.1991 mit Strom beliefern."),
            Zeile("Grundpreis Euro/Monat", "12,34"),
            Zeile("Verbrauchspreis pro kWh", "31,77"),
            Zeile($"Der Vertrag ist nächstmöglich zum {kuendbar} kündbar."));

    /// <summary>Liefert einen Beleg ein und gibt seine Nummer zurück.</summary>
    private async Task<int> AbgelegtAsync(PdfContent inhalt)
    {
        await using var context = database.Context();

        var vorschlag = await Dienst(inhalt, context).AnalyseAsync(
            new MemoryStream(Encoding.UTF8.GetBytes($"%PDF-1.4 {++eingeliefert}")),
            $"zettel{eingeliefert}.pdf");

        return vorschlag.DocumentId;
    }

    /// <summary>Setzt den flachen Belegtext — die zweite Lesung desselben Blattes.</summary>
    private async Task ZweiteLesungAsync(int beleg, PdfContent inhalt)
    {
        await using var context = database.Context();

        var dokument = await context.Documents.FindAsync(beleg);
        dokument!.ContentText = inhalt.PlainText;

        await context.SaveChangesAsync();
    }

    private async Task<ScanAnalysisDto> PruefschrittAsync(int beleg, PdfContent inhalt)
    {
        await using var context = database.Context();
        return await Dienst(inhalt, context).ReviewAsync(beleg);
    }

    private static ScanFieldDto Feld(ScanAnalysisDto schritt, string beschriftung)
        => schritt.Fields.Single(f => f.Label == beschriftung);

    /// <summary>
    /// Auch ein Datum, das die zweite Lesung anders liest, steht am Wert.
    /// </summary>
    /// <remarks>
    /// <para>Anfangs sah die Gegenprobe nur auf Beträge. Gemessen am 28.12.2026 trug der echte
    /// Bestand bei den Datumsfeldern keinen einzigen Widerspruch — bei vierzehn vergleichbaren
    /// Paaren, was wenig ist, und die Messung war an einem künstlich verdorbenen Tag geeicht,
    /// nicht an einem echten Fund.</para>
    /// <para>Gebaut wurde es trotzdem, weil es dieselbe gekippte Ziffer ist, die beim Betrag
    /// auffiel. Nur fällt sie beim Datum später auf: Ein falscher Betrag sticht ins Auge, ein
    /// falsches Belegdatum räumt den Beleg still in den falschen Jahrgang.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_Datum_liest_die_zweite_Lesung_anders()
    {
        var beleg = await AbgelegtAsync(Stromvertrag(kuendbar: "31.03.1991"));
        await ZweiteLesungAsync(beleg, Stromvertrag(kuendbar: "29.02.1984"));

        var schritt = await PruefschrittAsync(beleg, Stromvertrag(kuendbar: "31.03.1991"));
        var kuendbar = Feld(schritt, "Nächstmöglich kündbar");

        Assert.Equal("31.03.1991", kuendbar.Display);
        Assert.Equal("zweite Lesung nennt 29.02.1984", kuendbar.Warning);
        Assert.True(kuendbar.IsUncertain);
    }

    /// <summary>
    /// Zwei Lesungen, die dasselbe Datum lesen, melden nichts.
    /// </summary>
    /// <remarks>
    /// Die Gegenprobe zur Gegenprobe. Ohne sie bliebe offen, ob die Meldung am Widerspruch
    /// hängt oder einfach an jedem Datum — und eine Warnung, die immer dasteht, liest
    /// niemand mehr.
    /// </remarks>
    [Fact]
    public async Task Zwei_einige_Lesungen_melden_auch_beim_Datum_nichts()
    {
        var beleg = await AbgelegtAsync(Stromvertrag());
        await ZweiteLesungAsync(beleg, Stromvertrag());

        var schritt = await PruefschrittAsync(beleg, Stromvertrag());
        var kuendbar = Feld(schritt, "Nächstmöglich kündbar");

        Assert.Equal("31.03.1991", kuendbar.Display);
        Assert.Null(kuendbar.Warning);
        Assert.False(kuendbar.IsUncertain);
    }

    public void Dispose()
    {
        database.Dispose();

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // ── Was gemeldet wird ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// Nennen die beiden Texte verschiedene Beträge, steht das am Wert.
    /// </summary>
    /// <remarks>
    /// Der Fall aus der echten Ablage: ein Ziffernpaar gekippt. Gezeigt wird weiter der Wert
    /// des Prüfschritts — welcher der richtige ist, weiß hier niemand — aber er gilt nicht
    /// mehr als sicher, und daneben steht, was die andere Lesung sagt.
    /// </remarks>
    [Fact]
    public async Task Ein_Widerspruch_steht_am_Wert()
    {
        var beleg = await AbgelegtAsync(Gehaltszettel(netto: "5.333,44"));
        await ZweiteLesungAsync(beleg, Gehaltszettel(netto: "5.353,44"));

        var schritt = await PruefschrittAsync(beleg, Gehaltszettel(netto: "5.333,44"));
        var netto = Feld(schritt, "Netto-Verdienst");

        Assert.Equal(5333.44m, netto.Number);
        Assert.Contains("5.353,44", netto.Warning);
        Assert.True(netto.IsUncertain, "Ein Wert mit zwei Lesungen ist keine sichere Zahl.");
    }

    /// <summary>
    /// Was nur der Belegtext hergibt, wird angeboten statt verschwiegen.
    /// </summary>
    /// <remarks>
    /// Ohne diese Zeile stünde das Feld als „nicht gelesen“ da. In der echten Ablage hielt
    /// genau das eine Übernahme auf, obwohl der Wert zwei Tabellen weiter längst gespeichert
    /// war.
    /// </remarks>
    [Fact]
    public async Task Was_nur_die_zweite_Lesung_hergibt_wird_angeboten()
    {
        var beleg = await AbgelegtAsync(GehaltszettelOhneNetto());
        await ZweiteLesungAsync(beleg, Gehaltszettel(netto: "5.333,44"));

        var schritt = await PruefschrittAsync(beleg, GehaltszettelOhneNetto());
        var netto = Feld(schritt, "Netto-Verdienst");

        Assert.Equal(5333.44m, netto.Number);
        Assert.False(netto.Missing, "Der Wert steht da — er ist nicht einzutragen.");
        Assert.Contains("zweiten Lesung", netto.Warning);
    }

    // ── Und wann nicht ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Sind sich beide Texte einig, ist nichts zu melden.
    /// </summary>
    [Fact]
    public async Task Zwei_einige_Lesungen_melden_nichts()
    {
        var beleg = await AbgelegtAsync(Gehaltszettel());
        await ZweiteLesungAsync(beleg, Gehaltszettel());

        var schritt = await PruefschrittAsync(beleg, Gehaltszettel());

        Assert.Null(Feld(schritt, "Netto-Verdienst").Warning);
        Assert.Null(Feld(schritt, "Gesamt-Brutto im Monat").Warning);
    }

    /// <summary>
    /// Ohne gespeicherten Belegtext bleibt der Prüfschritt, was er war.
    /// </summary>
    /// <remarks>
    /// Der ganze gewachsene Bestand kam vor dem Zwischenspeicher herein. Ein Beleg ohne
    /// zweiten Text darf nicht plötzlich Warnungen tragen — es gibt nichts gegenzuhalten.
    /// </remarks>
    [Fact]
    public async Task Ohne_zweite_Lesung_steht_nichts_da()
    {
        var beleg = await AbgelegtAsync(Gehaltszettel());

        await using (var context = database.Context())
        {
            var dokument = await context.Documents.FindAsync(beleg);
            dokument!.ContentText = null;
            await context.SaveChangesAsync();
        }

        var schritt = await PruefschrittAsync(beleg, Gehaltszettel());

        Assert.Null(Feld(schritt, "Netto-Verdienst").Warning);
        Assert.Equal(5333.44m, Feld(schritt, "Netto-Verdienst").Number);
    }

    /// <summary>
    /// Der flache Text hat keine Spalten — das ist Schweigen und kein Widerspruch.
    /// </summary>
    /// <remarks>
    /// <para>Die Gegenprobe, ohne die diese Prüfung nicht zu verantworten wäre. Der
    /// Zwischenspeicher führt jede Zelle einzeln; der flache Text wirft sie zu einer Zeile
    /// zusammen. Eine Regel, die ihren Wert in der Zelle neben der Beschriftung sucht, findet
    /// dort nichts mehr.</para>
    /// <para>Fände sie stattdessen <em>irgendetwas</em>, stünde an jedem solchen Beleg eine
    /// Warnung, und die Meldung wäre nach drei Belegen nichts mehr wert. Hier steht der Beweis,
    /// dass sie schweigt: derselbe Zettel, einmal in Spalten und einmal flach.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_Wert_aus_der_Nachbarzelle_schlaegt_nicht_Alarm()
    {
        var beleg = await AbgelegtAsync(Gehaltszettel());

        // Der flache Text, wie ihn die Einlieferung ablegt: Zellen mit Leerzeichen verbunden.
        await ZweiteLesungAsync(beleg, Gehaltszettel());

        var schritt = await PruefschrittAsync(beleg, Gehaltszettel());

        Assert.All(schritt.Fields, f => Assert.Null(f.Warning));
    }
}
