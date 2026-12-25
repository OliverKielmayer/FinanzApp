using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Der Weg zurück für einen Beleg, aus dem beim Einliefern nichts herauskam.
/// </summary>
/// <remarks>
/// <para>Der leere Text ist eine Antwort und keine Lücke: „gelesen, nichts gefunden“. Deshalb
/// greift ihn kein beiläufiger Weg noch einmal an — sonst liefe dieselbe aussichtslose Datei
/// bei jedem Aufruf durch die Erkennung.</para>
/// <para><b>Nur fror das den Bestand ein.</b> Wird der Leser besser, ändert das an den Belegen
/// nichts, die vor ihm hereinkamen: Die Zahl auf dem Schirm zählte sie nicht, der Nachlauf
/// suchte sie nicht, und der Knopf am Beleg verlangt Text, den sie gerade nicht haben. Drei
/// Wände um dieselbe Sackgasse.</para>
/// <para>Geprüft wird deshalb beides — dass der Nachlauf sie erreicht, <em>und</em> dass der
/// beiläufige Weg sie weiterhin in Ruhe lässt. Ohne die zweite Prüfung wäre die erste mit einer
/// Zeile zu haben, die jeden Belegaufruf Sekunden kostete.</para>
/// </remarks>
public sealed class StummeBelegeTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 25);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    /// <summary>Ein Leser, der jetzt kann, was er beim Einliefern noch nicht konnte.</summary>
    private sealed class BesserGewordenerLeser : IPdfTextReader
    {
        public PdfContent Read(Stream stream) => new()
        {
            PageCount = 1,
            Lines = [new PdfLine(1, ["Musterversicherung AG"]), new PdfLine(1, ["Versicherungsschein"])],
            TextIsInvisible = false,
            ImageCount = 1,
            Source = TextSource.Recognition,
        };
    }

    private DocumentService Dienst()
    {
        var context = database.Context();

        return new DocumentService(
            context,
            TestDatabase.PathService(root),
            new ObjectLabelService(context),
            clock,
            new BesserGewordenerLeser(),
            NullLogger<DocumentService>.Instance);
    }

    /// <summary>
    /// Ein abgelegter Beleg samt Datei — der Text steht so da, wie das Einliefern ihn hinterließ.
    /// </summary>
    /// <remarks>
    /// <c>null</c> heißt „noch nie gelesen“, die leere Zeichenkette „gelesen, nichts gefunden“.
    /// Genau dieser Unterschied ist hier der Gegenstand, also steht er im Aufruf und nicht in
    /// einer Vorgabe.
    /// </remarks>
    private int Beleg(string titel, string? text)
    {
        var ziel = Path.Combine(root, titel + ".pdf");
        Directory.CreateDirectory(root);
        File.WriteAllText(ziel, "%PDF-1.7 ein Blatt");

        using var context = database.Context();

        var beleg = new Document
        {
            Title = titel,
            FileName = titel + ".pdf",
            RelativePath = titel + ".pdf",
            DocumentDate = new DateOnly(2026, 6, 1),
            ContentHash = Guid.NewGuid().ToString("N"),
            ContentText = text,
        };

        context.Documents.Add(beleg);
        context.SaveChanges();

        return beleg.Id;
    }

    private async Task<string?> TextAsync(int id)
    {
        using var context = database.Context();
        return (await context.Documents.FindAsync(id))!.ContentText;
    }

    [Fact]
    public async Task Der_Nachlauf_erreicht_einen_stummen_Beleg()
    {
        var id = Beleg("Stumm", text: string.Empty);

        Assert.Equal(1, await Dienst().BackfillTextAsync());
        Assert.Contains("Versicherungsschein", await TextAsync(id));
    }

    /// <summary>
    /// Der beiläufige Weg lässt ihn in Ruhe.
    /// </summary>
    /// <remarks>
    /// <c>EnsureTextAsync</c> hängt an Wegen, die bei jedem Aufruf vorbeikommen — der
    /// Rechnungsvorbelegung etwa. Griffe es den leeren Text von selbst an, liefe eine Datei,
    /// aus der nichts zu holen ist, bei jedem Blick erneut durch die Texterkennung.
    /// </remarks>
    [Fact]
    public async Task Ohne_Verlangen_bleibt_der_stumme_Beleg_stumm()
    {
        var id = Beleg("Stumm", text: string.Empty);

        Assert.False(await Dienst().EnsureTextAsync(id));
        Assert.Equal(string.Empty, await TextAsync(id));
    }

    /// <summary>Ein Beleg mit Text wird auch auf Verlangen nicht überschrieben.</summary>
    /// <remarks>
    /// <para>Die andere Hälfte derselben Regel, und sie hängt an einem eigenen Riegel: Der
    /// Nachlauf ruft mit <c>retryEmpty</c>. Ohne ihn führe er einem Beleg, der seinen Text aus
    /// der Textebene hat, eine Abschrift der Erkennung darüber — Sicheres gegen
    /// Wahrscheinliches.</para>
    /// <para><b>Gerufen wird hier geradeheraus</b> und nicht über den Nachlauf. Über ihn sähe
    /// die Prüfung gründlicher aus und bewachte weniger: Seine Auswahl nimmt einen Beleg mit
    /// Text ohnehin nicht mit, also bliebe sie auch dann grün, wenn der Riegel fiele. Sie
    /// prüfte dann die Auswahl, die anderswo schon steht, und nicht den Riegel.</para>
    /// </remarks>
    [Fact]
    public async Task Vorhandener_Text_bleibt_auch_auf_Verlangen_stehen()
    {
        var id = Beleg("Gelesen", text: "Was hier steht, stammt vom Blatt.");

        Assert.False(await Dienst().EnsureTextAsync(id, retryEmpty: true));
        Assert.Equal("Was hier steht, stammt vom Blatt.", await TextAsync(id));
    }

    /// <summary>
    /// Die Zahl auf dem Schirm zählt die stummen mit.
    /// </summary>
    /// <remarks>
    /// Sie steht über dem Knopf, der den Nachlauf auslöst. Zählte sie weniger, als der Nachlauf
    /// anfasst, bliebe der Knopf bei genau den Belegen aus, für die es ihn gibt — und die
    /// Meldung „noch nicht durchsuchbar“ wäre für jeden stummen Beleg falsch, denn gefunden
    /// wird er so wenig wie einer, der nie gelesen wurde.
    /// </remarks>
    [Fact]
    public async Task Die_Zahl_ueber_dem_Knopf_zaehlt_beide_Faelle()
    {
        Beleg("Nie gelesen", text: null);
        Beleg("Stumm", text: string.Empty);
        Beleg("Gelesen", text: "Steht etwas drauf.");

        Assert.Equal(2, (await Dienst().GetPageAsync()).WithoutTextCount);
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
