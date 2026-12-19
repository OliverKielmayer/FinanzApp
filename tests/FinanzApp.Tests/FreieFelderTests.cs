using System.Text;
using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Client.Pages;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Werte, die ein Mensch zu einem Beleg dazuschreibt.
/// </summary>
/// <remarks>
/// Die Leseregeln kennen je Dokumentart eine feste Liste von Feldern. Bei einem Beleg, dessen
/// Art gar nicht erkannt wird, ist diese Liste leer — und genau dort steht man vor einem
/// Schreiben, dessen Zahlen man sieht und nirgends hinschreiben kann.
/// </remarks>
public sealed class FreieFelderTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 19);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    // ── Die Regel für Namen und Schlüssel ─────────────────────────────────────────────────

    /// <summary>Leerraum zwischendrin wird zu einem Leerzeichen.</summary>
    /// <remarks>
    /// Sonst wären „Zähler nummer“ und „Zähler  nummer“ zwei Felder, und niemand sähe den
    /// Unterschied — am wenigsten der, der das zweite getippt hat.
    /// </remarks>
    [Theory]
    [InlineData("  Zählernummer  ", "Zählernummer")]
    [InlineData("Zähler\t\n nummer", "Zähler nummer")]
    [InlineData("Zähler   nummer", "Zähler nummer")]
    public void Der_Name_wird_geglaettet(string roh, string erwartet)
        => Assert.Equal(erwartet, FreeField.Name(roh));

    /// <summary>Was nichts hergibt, ist kein Name und kein Wert.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \t\r\n ")]
    public void Leerraum_ist_weder_Name_noch_Wert(string? roh)
    {
        Assert.Null(FreeField.Name(roh));
        Assert.Null(FreeField.Value(roh));
        Assert.Null(FreeField.Key(roh));
    }

    /// <summary>Derselbe Name ergibt denselben Schlüssel — auch anders geschrieben.</summary>
    /// <remarks>
    /// Daran hängt, dass ein zweiter Eintrag berichtigt statt danebenzustellen. Ohne das
    /// stünde dasselbe Feld zweimal da, mit zwei Werten, und welcher gilt, entschiede die
    /// Reihenfolge beim Lesen.
    /// </remarks>
    [Theory]
    [InlineData("Zählernummer", "zählernummer")]
    [InlineData("Zählernummer", "  Zählernummer  ")]
    [InlineData("Zählernummer", "ZÄHLERNUMMER")]
    public void Derselbe_Name_ergibt_denselben_Schluessel(string eins, string zwei)
        => Assert.Equal(FreeField.Key(eins), FreeField.Key(zwei));

    /// <summary>
    /// Zwei Namen, die sich erst spät unterscheiden, bekommen verschiedene Schlüssel.
    /// </summary>
    /// <remarks>
    /// Der lesbare Teil des Schlüssels ist gekürzt. Ohne den Abdruck dahinter landeten beide
    /// auf demselben Platz, und das zweite Paar überschriebe das erste — lautlos.
    /// </remarks>
    [Fact]
    public void Spaet_verschiedene_Namen_bekommen_verschiedene_Schluessel()
    {
        // Lang genug, dass der lesbare Teil beide gleich abschneidet — sonst prüft das hier
        // nichts. Beim Eichen aufgefallen: Mit kürzeren Namen blieb der Test grün, auch ohne
        // den Abdruck.
        var vorn = "Zählernummer der Wärmepumpe in der Garage";
        var links = FreeField.Key(vorn + " auf der linken Seite");
        var rechts = FreeField.Key(vorn + " auf der rechten Seite");

        Assert.Equal(FreeField.Key(vorn + " auf der linken Seite"), links);
        Assert.NotEqual(links, rechts);
    }

    /// <summary>Der Schlüssel bleibt im Maß der Ablage.</summary>
    [Fact]
    public void Der_Schluessel_passt_in_die_Ablage()
    {
        var lang = FreeField.Key(new string('ä', 300))!;

        Assert.True(lang.Length <= 60, $"{lang.Length} Zeichen — die Spalte fasst 60.");
        Assert.StartsWith(FreeField.Prefix, lang, StringComparison.Ordinal);
    }

    /// <summary>Name und Wert bleiben im Maß der Ablage.</summary>
    [Fact]
    public void Name_und_Wert_passen_in_die_Ablage()
    {
        Assert.Equal(FreeField.NameLength, FreeField.Name(new string('x', 500))!.Length);
        Assert.Equal(FreeField.ValueLength, FreeField.Value(new string('x', 900))!.Length);
    }

    /// <summary>
    /// Keine Leseregel trägt das Vorzeichen eines eingetragenen Paars.
    /// </summary>
    /// <remarks>
    /// Daran hängt alles andere: Stieße ein Regelschlüssel mit einem eingetragenen zusammen,
    /// überschriebe ein getippter Wert eine Lesung — und stünde danach als Lesung da.
    /// </remarks>
    [Fact]
    public void Keine_Leseregel_traegt_das_Vorzeichen()
    {
        var treffer = DocumentKindLibrary.All
            .SelectMany(k => k.Fields)
            .Select(f => f.Key)
            .Where(FreeField.Ist)
            .ToList();

        Assert.Empty(treffer);
    }

    /// <summary>Was kein Vorzeichen trägt, ist kein eingetragenes Paar.</summary>
    [Theory]
    [InlineData("betrag", false)]
    [InlineData("stichtag", false)]
    [InlineData(null, false)]
    [InlineData("frei:zaehlernummer-abc12345", true)]
    public void Das_Vorzeichen_entscheidet(string? schluessel, bool erwartet)
        => Assert.Equal(erwartet, FreeField.Ist(schluessel));

    // ── Am Beleg ──────────────────────────────────────────────────────────────────────────

    /// <summary>Ein eingetragenes Paar steht danach am Beleg — und zwar als eingetragen.</summary>
    [Fact]
    public async Task Ein_Paar_steht_danach_am_Beleg()
    {
        var beleg = await BelegAsync();

        using var context = database.Context();
        var dienst = Dienst(context);

        var neu = await dienst.AddFieldAsync(beleg, Paar("Zählernummer", "1EMH0000000042"));

        Assert.NotNull(neu);
        Assert.True(neu.ByHand);

        var felder = await dienst.FieldsAsync(beleg);
        var feld = Assert.Single(felder, f => f.ByHand);

        Assert.Equal("Zählernummer", feld.Label);
        Assert.Equal("1EMH0000000042", feld.Value);
    }

    /// <summary>
    /// Ein eingetragenes Paar wartet auf niemanden.
    /// </summary>
    /// <remarks>
    /// Gelesene Werte stehen als unbestätigt da, bis ein Mensch sie verantwortet — und der
    /// Eingang zählt sie als offene Arbeit. Ein getipptes Paar hat der Mensch geschrieben;
    /// stünde es als unbestätigt da, wäre es offene Arbeit, die niemand je erledigen kann.
    /// </remarks>
    [Fact]
    public async Task Ein_eingetragenes_Paar_ist_keine_offene_Arbeit()
    {
        var beleg = await BelegAsync();

        using var context = database.Context();
        await Dienst(context).AddFieldAsync(beleg, Paar("Zählernummer", "1EMH0000000042"));

        var zeile = await context.DocumentExtractions
            .SingleAsync(x => x.DocumentId == beleg && x.ByHand);

        Assert.True(zeile.Confirmed);
        Assert.Equal(1, zeile.Confidence);
        Assert.Null(zeile.SourcePage);
    }

    /// <summary>Derselbe Name ein zweites Mal berichtigt, statt danebenzustellen.</summary>
    [Fact]
    public async Task Derselbe_Name_berichtigt()
    {
        var beleg = await BelegAsync();

        using var context = database.Context();
        var dienst = Dienst(context);

        await dienst.AddFieldAsync(beleg, Paar("Zählernummer", "falsch abgelesen"));
        await dienst.AddFieldAsync(beleg, Paar("  zählernummer  ", "1EMH0000000042"));

        var feld = Assert.Single(await dienst.FieldsAsync(beleg), f => f.ByHand);

        Assert.Equal("1EMH0000000042", feld.Value);

        // Die neuere Schreibweise steht da: Wer den Namen anders tippt, meint ihn so.
        Assert.Equal("zählernummer", feld.Label);
    }

    /// <summary>Was nichts hergibt, wird nicht festgehalten.</summary>
    [Theory]
    [InlineData("", "Wert")]
    [InlineData("   ", "Wert")]
    [InlineData("Name", "")]
    [InlineData("Name", "  \t ")]
    public async Task Ohne_Name_oder_Wert_entsteht_nichts(string name, string wert)
    {
        var beleg = await BelegAsync();

        using var context = database.Context();
        var dienst = Dienst(context);

        Assert.Null(await dienst.AddFieldAsync(beleg, Paar(name, wert)));
        Assert.DoesNotContain(await dienst.FieldsAsync(beleg), f => f.ByHand);
    }

    /// <summary>Zu einem Beleg, den es nicht gibt, entsteht nichts.</summary>
    [Fact]
    public async Task Ohne_Beleg_entsteht_nichts()
    {
        using var context = database.Context();

        Assert.Null(await Dienst(context).AddFieldAsync(99999, Paar("Name", "Wert")));
        Assert.Empty(context.DocumentExtractions);
    }

    /// <summary>Ein eingetragenes Paar lässt sich wieder wegnehmen.</summary>
    [Fact]
    public async Task Ein_Paar_laesst_sich_wegnehmen()
    {
        var beleg = await BelegAsync();

        using var context = database.Context();
        var dienst = Dienst(context);

        var neu = await dienst.AddFieldAsync(beleg, Paar("Zählernummer", "1EMH0000000042"));

        Assert.True(await dienst.RemoveFieldAsync(beleg, neu!.Key));
        Assert.DoesNotContain(await dienst.FieldsAsync(beleg), f => f.ByHand);
    }

    /// <summary>
    /// Ein gelesener Wert lässt sich hier nicht wegnehmen.
    /// </summary>
    /// <remarks>
    /// Er gehört zum Leseabdruck. Ihn hier zu löschen hieße, den Abdruck zu verändern, ohne
    /// die Datei anzufassen — und beim nächsten Blick stünde er wieder da. Das sähe aus, als
    /// hätte das Löschen nicht funktioniert.
    /// </remarks>
    [Fact]
    public async Task Ein_gelesener_Wert_laesst_sich_hier_nicht_wegnehmen()
    {
        var beleg = await BelegAsync();

        using var context = database.Context();
        var dienst = Dienst(context);

        var gelesen = (await dienst.FieldsAsync(beleg)).FirstOrDefault(f => !f.ByHand);

        Assert.NotNull(gelesen);
        Assert.False(await dienst.RemoveFieldAsync(beleg, gelesen.Key));
        Assert.Contains(await dienst.FieldsAsync(beleg), f => f.Key == gelesen.Key);
    }

    /// <summary>
    /// Mit Vorzeichen, aber gelesen: wird auch nicht weggenommen.
    /// </summary>
    /// <remarks>
    /// Die Schwester der Prüfung darunter. Beim Eichen aufgefallen: Die Mutation, die die
    /// Herkunftsschranke entfernte, machte nichts rot — die Vorzeichenschranke fing den Fall
    /// schon ab. Zwei Schranken, von denen eine ungeprüft bleibt, sind in Wahrheit eine.
    /// </remarks>
    [Fact]
    public async Task Mit_Vorzeichen_aber_gelesen_wird_nichts_weggenommen()
    {
        var beleg = await BelegAsync();

        using var context = database.Context();

        context.DocumentExtractions.Add(new DocumentExtraction
        {
            DocumentId = beleg,
            FieldKey = FreeField.Key("Zählernummer")!,
            Label = "Zählernummer",
            Value = "1EMH0000000042",
            ByHand = false,
            CreatedAt = clock.Now,
        });

        await context.SaveChangesAsync();

        var schluessel = FreeField.Key("Zählernummer")!;

        Assert.False(await Dienst(context).RemoveFieldAsync(beleg, schluessel));
        Assert.Contains(context.DocumentExtractions, x => x.FieldKey == schluessel);
    }

    /// <summary>
    /// Ohne Vorzeichen wird nichts weggenommen, auch wenn es von Hand dasteht.
    /// </summary>
    /// <remarks>
    /// Zwei Schranken für dieselbe Sache, und das mit Absicht: Die eine fragt, ob ein Mensch
    /// den Wert eintrug, die andere, ob der Schlüssel zu einem eingetragenen Paar gehört.
    /// Fiele eine weg, bliebe die andere — aber nur, solange niemand die andere anfasst. Hier
    /// steht die zweite allein unter Spannung, sonst prüfte sie nichts.
    /// </remarks>
    [Fact]
    public async Task Ohne_Vorzeichen_wird_nichts_weggenommen()
    {
        var beleg = await BelegAsync();

        using var context = database.Context();

        context.DocumentExtractions.Add(new DocumentExtraction
        {
            DocumentId = beleg,
            FieldKey = "zaehlernummer",
            Label = "Zählernummer",
            Value = "1EMH0000000042",
            ByHand = true,
            Confirmed = true,
            CreatedAt = clock.Now,
        });

        await context.SaveChangesAsync();

        Assert.False(await Dienst(context).RemoveFieldAsync(beleg, "zaehlernummer"));
        Assert.Contains(
            context.DocumentExtractions, x => x.FieldKey == "zaehlernummer");
    }

    /// <summary>
    /// Eine zweite Nachschau räumt eingetragene Paare nicht weg.
    /// </summary>
    /// <remarks>
    /// <para>Die Nachschau leert den Leseabdruck und schreibt ihn neu. Ein eingetragenes Paar
    /// hat keine Regel — das ist ja der Grund, warum es jemand tippen musste — und stünde
    /// damit in keiner neuen Lesung. Ohne eigene Bedingung wäre es beim nächsten Öffnen weg,
    /// und zwar lautlos: Niemand merkt, dass etwas fehlt, was er selbst hingeschrieben
    /// hat.</para>
    /// <para><b>Geprüft über den Weg, den die Maske wirklich nimmt.</b> Ein zweites Einlesen
    /// derselben Datei kehrt schon an der Dublettenprüfung um und erreicht die Nachschau gar
    /// nicht — eine Prüfung darüber wäre grün, egal was hier im Quelltext stünde. Beim Eichen
    /// aufgefallen: Die Mutation, die den Schutz entfernte, machte nichts rot.</para>
    /// </remarks>
    [Fact]
    public async Task Eine_zweite_Nachschau_laesst_eingetragene_Paare_stehen()
    {
        var beleg = await BelegAsync();

        using (var context = database.Context())
        {
            await Dienst(context).AddFieldAsync(beleg, Paar("Zählernummer", "1EMH0000000042"));
        }

        using (var context = database.Context())
        {
            await Scans(context).ReviewAsync(beleg);
        }

        using var danach = database.Context();
        var felder = await Dienst(danach).FieldsAsync(beleg);

        Assert.Equal("1EMH0000000042", Assert.Single(felder, f => f.ByHand).Value);

        // Und die Nachschau hat auch wirklich gelesen: Stünde hier nichts, wäre die Zeile
        // darüber nur deshalb heil, weil gar nichts geschah.
        Assert.Contains(felder, f => !f.ByHand);
    }

    // ── Was darübersteht ──────────────────────────────────────────────────────────────────

    /// <summary>Die Zeile über dem Block zählt beide Herkünfte getrennt.</summary>
    [Theory]
    [InlineData(0, 0, "nichts gelesen — hier ist Platz für das, was auf dem Beleg steht")]
    [InlineData(3, 0, "3 gelesen")]
    [InlineData(0, 2, "2 eingetragen")]
    [InlineData(3, 1, "3 gelesen · 1 eingetragen")]
    public void Die_Zeile_darueber_zaehlt_getrennt(int gelesen, int eingetragen, string erwartet)
    {
        var felder = new List<DocumentFieldDto>();

        for (var i = 0; i < gelesen; i++)
        {
            felder.Add(Feld($"gelesen {i}", byHand: false));
        }

        for (var i = 0; i < eingetragen; i++)
        {
            felder.Add(Feld($"getippt {i}", byHand: true));
        }

        Assert.Equal(erwartet, ScanTriage.Werteliste(felder));
    }

    // ── Gerüst ────────────────────────────────────────────────────────────────────────────

    private static DocumentFieldDto Feld(string name, bool byHand) => new()
    {
        Key = byHand ? FreeField.Key(name)! : name,
        Label = name,
        Value = "egal",
        ByHand = byHand,
    };

    private static AddDocumentFieldRequest Paar(string name, string wert)
        => new() { Name = name, Value = wert };

    private DocumentService Dienst(FinanzAppDbContext context)
        => new(
            context, TestDatabase.PathService(root), new ObjectLabelService(context), clock,
            new PdfPigTextReader(), NullLogger<DocumentService>.Instance);

    /// <summary>Ein Beleg, den die Leseregeln kennen — damit auch Gelesenes danebensteht.</summary>
    private async Task<int> BelegAsync() => await AnalyseAsync();

    private DocumentScanService Scans(FinanzAppDbContext context)
        => new(
            context, Dienst(context), TestDatabase.PathService(root),
            new DepotStatementService(context), new StubReader(Statusreport()), clock);

    private async Task<int> AnalyseAsync()
    {
        using var context = database.Context();

        var scans = Scans(context);

        var vorschlag = await scans.AnalyseAsync(
            new MemoryStream(Encoding.UTF8.GetBytes("%PDF-1.4 Statusreport")), "beleg.pdf");

        return vorschlag.DocumentId;
    }

    private sealed class StubReader(PdfContent content) : IPdfTextReader
    {
        public PdfContent Read(Stream stream) => content;
    }

    private static PdfLine Line(int seite, params string[] zellen) => new(seite, zellen);

    private static PdfContent Statusreport() => new()
    {
        PageCount = 2,
        TextIsInvisible = false,
        ImageCount = 0,
        Lines =
        [
            Line(1, "Nordmuster Lebensversicherung AG"),
            Line(1, "Hamburg, 12.08.2025"),
            Line(1, "Versicherungsnummer:", "10020030-01"),
            Line(1, "hiermit übersenden wir Ihnen den jährlichen Statusreport"),
            Line(1, "Ihr Vertragsstand zum 31.07.2025"),
            Line(2, "Wert der Versicherung"),
            Line(2, "Rückkaufswert", "12.345,67 EUR"),
        ],
    };

    public void Dispose()
    {
        database.Dispose();

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
