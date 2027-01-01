using System.Text;

using FinanzApp.Api.Application;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;

using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Dass ein Beleg mit falschem Text noch einmal gelesen werden kann — und was das nicht darf.
/// </summary>
/// <remarks>
/// <para><b>Der Anlass.</b> Tesseract bekam ohne weitere Angabe die Vorgabe
/// <c>--psm 3</c>: Seitenaufteilung ja, Ausrichtungserkennung ausdrücklich nein. Ein Blatt,
/// das auf dem Kopf im Scanner lag, wurde deshalb klaglos gelesen — und lieferte Kauderwelsch,
/// das wie Text aussieht. Der Beleg bekam Text und war über seinen Inhalt trotzdem nie wieder
/// zu finden.</para>
/// <para><b>Warum der vorhandene Nachlauf nicht reicht.</b> Er nimmt nur Belege, deren Text
/// leer ist. Ein verdreht gelesenes Blatt trägt aber Text, nur falschen — es fällt durch jedes
/// Raster, das auf „nichts da“ prüft. Ohne einen eigenen Weg bliebe so ein Beleg für immer bei
/// seinem Kauderwelsch, auch nachdem die Erkennung gelernt hat, ihn zu drehen.</para>
/// <para><b>Und die Grenze.</b> Ein Lauf, der nichts mitbringt, darf den alten Text nicht
/// wegnehmen. Sonst machte ein Fehlschlag — Datei gesperrt, Erkennung nicht eingerichtet, Bild
/// ohne lesbare Stelle — aus einem Beleg mit falschem Text einen ohne jeden. Das ist der Fall,
/// den die Regel in <see cref="DocumentService.EnsureTextAsync"/> allgemein verbietet; hier
/// wird sie ausdrücklich durchbrochen, und dann muss genau diese eine Schranke stehen.</para>
/// </remarks>
public sealed class BelegNeuErkennenTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 29);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private readonly SteuerbarerLeser leser = new();

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────────

    /// <summary>Ein Leser, dessen Fang die Prüfung selbst bestimmt.</summary>
    /// <remarks>
    /// Der echte Leser liest eine Datei. Hier geht es nicht darum, was er herausholt, sondern
    /// darum, was der Dienst mit dem Herausgeholten macht — und das ist nur zu sehen, wenn
    /// zweimal hintereinander verschiedenes herauskommt.
    /// </remarks>
    private sealed class SteuerbarerLeser : IPdfTextReader
    {
        public PdfContent Fang { get; set; } = Inhalt(TextSource.Recognition, "erster Fang");

        public PdfContent Read(Stream stream) => Fang;
    }

    private static PdfContent Inhalt(TextSource quelle, params string[] zeilen) => new()
    {
        PageCount = zeilen.Length == 0 ? 0 : 1,
        Lines = zeilen.Select(z => new PdfLine(1, [z])).ToList(),
        TextIsInvisible = false,
        ImageCount = 0,
        Source = quelle,
    };

    private DocumentService Dienst()
    {
        var context = database.Context();

        return new DocumentService(
            context,
            TestDatabase.PathService(root),
            new ObjectLabelService(context),
            clock,
            leser,
            NullLogger<DocumentService>.Instance);
    }

    /// <summary>Legt eine Datei ab und trägt einen Beleg dazu ein — mit dem Text, der dasteht.</summary>
    private async Task<int> AbgelegtAsync(string text)
    {
        var relativ = Path.Combine("Sonstiges", $"{Guid.NewGuid():N}.pdf");
        var ganz = Path.Combine(root, relativ);

        Directory.CreateDirectory(Path.GetDirectoryName(ganz)!);
        await File.WriteAllTextAsync(ganz, "%PDF-1.4", Encoding.UTF8);

        await using var context = database.Context();

        var beleg = new FinanzApp.Api.Data.Entities.Document
        {
            FileName = Path.GetFileName(relativ),
            RelativePath = relativ,
            Title = "Ein Blatt",
            Extension = ".pdf",
            ContentText = text,
            TextSource = TextSource.Recognition,
            DocumentDate = new DateOnly(2026, 12, 1),
            Status = DocumentStatus.Active,
            CreatedAt = clock.Now,
            UpdatedAt = clock.Now,
        };

        context.Documents.Add(beleg);
        await context.SaveChangesAsync();

        return beleg.Id;
    }

    // ── Dass der falsche Text weichen kann ────────────────────────────────────────────────

    [Fact]
    public async Task Ein_zweiter_Lauf_ersetzt_den_falschen_Text()
    {
        var beleg = await AbgelegtAsync("09 9292 9910 LOSS LLIQ NvgI");

        leser.Fang = Inhalt(TextSource.Recognition, "Sehr geehrte Damen und Herren");

        var ergebnis = await Dienst().RereadTextAsync(beleg);

        Assert.NotNull(ergebnis);
        Assert.True(ergebnis.Uebernommen);

        await using var context = database.Context();
        var text = context.Documents.Single(d => d.Id == beleg).ContentText;

        Assert.Equal("Sehr geehrte Damen und Herren", text);
    }

    /// <summary>
    /// Dass der Nachlauf über den Bestand genau diesen Beleg nicht anfasst.
    /// </summary>
    /// <remarks>
    /// <para>Die Gegenprobe zur ganzen Datei: Gäbe es den Weg oben schon, bräuchte es den
    /// hier geprüften nicht.</para>
    /// <para><b>Was sie fängt, und was nicht — nachgemessen.</b> Zwei Schranken halten den
    /// Nachlauf von einem Beleg mit Text fern: die Auswahl in
    /// <see cref="DocumentService.BackfillTextAsync"/> und die Regel in
    /// <see cref="DocumentService.EnsureTextAsync"/>. Beim Eichen fiel auf, dass diese Prüfung
    /// erst rot wird, wenn <em>beide</em> fallen — jede hält allein. Sie bewacht also die
    /// Aussage „der Bestandslauf fasst einen Beleg mit Text nicht an“, nicht eine einzelne
    /// Zeile. Wer eine der beiden umbaut, bekommt von hier keine Warnung.</para>
    /// </remarks>
    [Fact]
    public async Task Der_Nachlauf_ueber_den_Bestand_laesst_ihn_in_Ruhe()
    {
        var beleg = await AbgelegtAsync("09 9292 9910 LOSS LLIQ NvgI");

        leser.Fang = Inhalt(TextSource.Recognition, "Sehr geehrte Damen und Herren");

        var gelesen = await Dienst().BackfillTextAsync();

        Assert.Equal(0, gelesen);

        await using var context = database.Context();
        var text = context.Documents.Single(d => d.Id == beleg).ContentText;

        Assert.Equal("09 9292 9910 LOSS LLIQ NvgI", text);
    }

    // ── Und der zweite Text dazu ──────────────────────────────────────────────────────────

    /// <summary>
    /// Der aufgehobene Spaltentext geht mit.
    /// </summary>
    /// <remarks>
    /// <para><b>Es gibt zwei Texte je Beleg</b>, und dieser Knopf schrieb nur einen neu. Den
    /// anderen — den Spaltentext, aus dem der Prüfschirm seine Werte liest — ließ er stehen,
    /// weil der an Größe und Änderungszeit der Datei hängt und die sich hier nicht ändert.</para>
    /// <para><b>Was das anrichtete</b>, ist an einer fotografierten Gehaltsabrechnung gemessen:
    /// Der Prüfschirm las weiter die verworfene Lesung, fand darin nichts, holte die Werte
    /// über die zweite Lesung herein und stempelte sie als unsicher. Richtig gelesen waren sie
    /// längst — nur sagte das niemand.</para>
    /// <para>Der Knopf heißt „Text neu erkennen“ und nicht „einen der beiden Texte neu
    /// erkennen“. Wer ihn drückt, hat die alte Lesung verworfen; sie darf danach nirgends
    /// mehr gelten.</para>
    /// </remarks>
    [Fact]
    public async Task Der_aufgehobene_Spaltentext_wird_verworfen()
    {
        var beleg = await AbgelegtAsync("09 9292 9910 LOSS LLIQ NvgI");

        await using (var vorher = database.Context())
        {
            vorher.DocumentTextCaches.Add(new FinanzApp.Api.Data.Entities.DocumentTextCache
            {
                DocumentId = beleg,
                Content = "{\"Seiten\":1,\"Zeilen\":[]}",
                FileSize = 8,
                FileWrittenAt = clock.Now,
                CreatedAt = clock.Now,
            });

            await vorher.SaveChangesAsync();
        }

        leser.Fang = Inhalt(TextSource.Recognition, "Sehr geehrte Damen und Herren");

        Assert.True((await Dienst().RereadTextAsync(beleg))?.Uebernommen);

        await using var context = database.Context();
        Assert.Empty(context.DocumentTextCaches.Where(t => t.DocumentId == beleg));
    }

    /// <summary>
    /// Ein Fehlschlag lässt auch den Spaltentext stehen.
    /// </summary>
    /// <remarks>
    /// Dieselbe Schranke wie beim Text daneben, aus demselben Grund: Ein Lauf, der nichts
    /// mitbringt, hat nichts verworfen. Nähme er den Spaltentext trotzdem mit, köstete eine
    /// gesperrte Datei den Prüfschirm seine Werte — und der nächste Lauf über dieselbe
    /// unlesbare Datei brächte sie nicht zurück.
    /// </remarks>
    [Fact]
    public async Task Ein_leerer_Fang_laesst_auch_den_Spaltentext_stehen()
    {
        var beleg = await AbgelegtAsync("09 9292 9910 LOSS LLIQ NvgI");

        await using (var vorher = database.Context())
        {
            vorher.DocumentTextCaches.Add(new FinanzApp.Api.Data.Entities.DocumentTextCache
            {
                DocumentId = beleg,
                Content = "{\"Seiten\":1,\"Zeilen\":[]}",
                FileSize = 8,
                FileWrittenAt = clock.Now,
                CreatedAt = clock.Now,
            });

            await vorher.SaveChangesAsync();
        }

        leser.Fang = Inhalt(TextSource.Recognition);

        Assert.False((await Dienst().RereadTextAsync(beleg))?.Uebernommen);

        await using var context = database.Context();
        Assert.Single(context.DocumentTextCaches.Where(t => t.DocumentId == beleg));
    }

    // ── Und was er nicht darf ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Ein_leerer_Fang_laesst_den_alten_Text_stehen()
    {
        var beleg = await AbgelegtAsync("09 9292 9910 LOSS LLIQ NvgI");

        leser.Fang = Inhalt(TextSource.Recognition);

        var ergebnis = await Dienst().RereadTextAsync(beleg);

        Assert.NotNull(ergebnis);
        Assert.False(ergebnis.Uebernommen);

        await using var context = database.Context();
        var text = context.Documents.Single(d => d.Id == beleg).ContentText;

        Assert.Equal("09 9292 9910 LOSS LLIQ NvgI", text);
    }

    /// <summary>Ein Fang aus lauter Leerzeichen ist auch keiner.</summary>
    /// <remarks>
    /// Eine Erkennung, die ein leeres Blatt vor sich hat, gibt nicht nichts zurück, sondern
    /// Zeilenumbrüche. Eine Prüfung auf <c>Length == 0</c> ließe die durchgehen und löschte
    /// den alten Text gegen Weißraum.
    /// </remarks>
    [Fact]
    public async Task Ein_Fang_aus_Weissraum_zaehlt_als_leer()
    {
        var beleg = await AbgelegtAsync("09 9292 9910 LOSS LLIQ NvgI");

        leser.Fang = Inhalt(TextSource.Recognition, "   ", "\t");

        var ergebnis = await Dienst().RereadTextAsync(beleg);

        Assert.NotNull(ergebnis);
        Assert.False(ergebnis.Uebernommen);

        await using var context = database.Context();
        Assert.Equal(
            "09 9292 9910 LOSS LLIQ NvgI",
            context.Documents.Single(d => d.Id == beleg).ContentText);
    }

    /// <summary>Ohne Datei gibt es kein Ergebnis — und keinen leeren Eintrag.</summary>
    [Fact]
    public async Task Ohne_Datei_antwortet_der_Dienst_mit_nichts()
    {
        var beleg = await AbgelegtAsync("09 9292 9910 LOSS LLIQ NvgI");

        File.Delete(Path.Combine(
            root,
            database.Context().Documents.Single(d => d.Id == beleg).RelativePath));

        Assert.Null(await Dienst().RereadTextAsync(beleg));
    }

    [Fact]
    public async Task Einen_Beleg_ohne_Nummer_gibt_es_nicht()
        => Assert.Null(await Dienst().RereadTextAsync(999_999));

    // ── Dass beide Zahlen etwas sagen ─────────────────────────────────────────────────────

    /// <summary>
    /// Vorher und nachher stehen beide im Ergebnis.
    /// </summary>
    /// <remarks>
    /// Ob ein Lauf etwas gebracht hat, sieht man erst am Vergleich: Ein verdreht gelesenes
    /// Blatt trug vorher auch Text, nur falschen und ungefähr gleich viel. Die neue Zahl
    /// allein sagte darüber nichts.
    /// </remarks>
    [Fact]
    public async Task Das_Ergebnis_traegt_beide_Zeichenzahlen()
    {
        var beleg = await AbgelegtAsync("kurz");

        leser.Fang = Inhalt(TextSource.Recognition, "deutlich mehr Text als vorher");

        var ergebnis = await Dienst().RereadTextAsync(beleg);

        Assert.NotNull(ergebnis);
        Assert.Equal(4, ergebnis.ZeichenVorher);
        Assert.Equal("deutlich mehr Text als vorher".Length, ergebnis.ZeichenNachher);
    }

    /// <summary>
    /// Ein übernommener Fang schreibt den Änderungszeitpunkt fort.
    /// </summary>
    /// <remarks>
    /// <see cref="DocumentService.EnsureTextAsync"/> tut das nicht, und das ist dort richtig:
    /// Es füllt eine Lücke, am Beleg selbst ändert sich nichts. Hier wird ersetzt — was vorher
    /// dastand, ist weg. Wer später fragt, seit wann der Beleg so aussieht, bekäme sonst den
    /// Tag seiner Ablage genannt.
    /// </remarks>
    [Fact]
    public async Task Ein_uebernommener_Fang_schreibt_den_Aenderungszeitpunkt_fort()
    {
        var beleg = await AbgelegtAsync("09 9292 9910 LOSS LLIQ NvgI");

        await using (var vorher = database.Context())
        {
            var alt = vorher.Documents.Single(d => d.Id == beleg);
            alt.UpdatedAt = clock.Now.AddDays(-30);
            await vorher.SaveChangesAsync();
        }

        leser.Fang = Inhalt(TextSource.Recognition, "Sehr geehrte Damen und Herren");

        await Dienst().RereadTextAsync(beleg);

        await using var context = database.Context();

        Assert.Equal(clock.Now, context.Documents.Single(d => d.Id == beleg).UpdatedAt);
    }

    /// <summary>Ein Lauf, der nichts mitbringt, rührt auch den Zeitpunkt nicht an.</summary>
    /// <remarks>
    /// Sonst sähe ein Beleg nach jedem vergeblichen Druck frisch geändert aus, ohne dass sich
    /// je etwas geändert hätte.
    /// </remarks>
    [Fact]
    public async Task Ein_leerer_Fang_laesst_auch_den_Zeitpunkt_stehen()
    {
        var beleg = await AbgelegtAsync("09 9292 9910 LOSS LLIQ NvgI");
        var frueher = clock.Now.AddDays(-30);

        await using (var vorher = database.Context())
        {
            var alt = vorher.Documents.Single(d => d.Id == beleg);
            alt.UpdatedAt = frueher;
            await vorher.SaveChangesAsync();
        }

        leser.Fang = Inhalt(TextSource.Recognition);

        await Dienst().RereadTextAsync(beleg);

        await using var context = database.Context();

        Assert.Equal(frueher, context.Documents.Single(d => d.Id == beleg).UpdatedAt);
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
