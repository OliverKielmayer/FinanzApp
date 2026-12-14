using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Die Reihenfolge der Treffer in der Belegsuche.
/// </summary>
/// <remarks>
/// <para>Bisher gab es keine: Ein Treffer war ein Treffer, sortiert wurde nach Belegdatum.
/// Wer den Titel eines Belegs tippte, bekam ihn hinter neueren, die das Wort nur im Text
/// führen. Zum Durchblättern einer Liste geht das; zum Herausgreifen eines bestimmten Belegs
/// — und genau dafür steht die Suche jetzt an der Vorgangszeile — nicht.</para>
/// <para>Der Griff in den gelesenen Text bleibt. Ein Scan heißt „Scannen0002“ und ist nur
/// über seinen Inhalt zu finden; er steht nur nicht mehr vor dem Titel.</para>
/// </remarks>
public sealed class BelegsucheRangTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 14);
    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private DocumentService Dienst()
    {
        var context = database.Context();

        return new DocumentService(
            context,
            TestDatabase.PathService(root),
            new ObjectLabelService(context),
            clock,
            new PdfPigTextReader(),
            NullLogger<DocumentService>.Instance);
    }

    private void Beleg(string titel, string datei, DateOnly datum, string? text = null)
    {
        using var context = database.Context();

        context.Documents.Add(new Document
        {
            Title = titel,
            FileName = datei,
            RelativePath = datei,
            DocumentDate = datum,
            ContentText = text,
            ContentHash = Guid.NewGuid().ToString("N"),
        });

        context.SaveChanges();
    }

    private async Task<IReadOnlyList<string>> SuchenAsync(string wort)
        => (await Dienst().SearchAsync(wort)).Documents.Select(d => d.Title).ToList();

    /// <summary>Der Beleg, der so heißt, steht vorn — auch wenn ein neuerer das Wort führt.</summary>
    /// <remarks>
    /// Der gemessene Fall: „Beitragsrechnung“ brachte den gleichnamigen Beleg an dritter
    /// Stelle, hinter zwei neueren, in deren Text das Wort vorkam.
    /// </remarks>
    [Fact]
    public async Task Der_Titel_steht_vor_dem_Text()
    {
        Beleg("Beitragsrechnung", "Beitragsrechnung.pdf", new DateOnly(2026, 11, 10));
        Beleg("Musterpolice", "Musterpolice.pdf", new DateOnly(2026, 12, 1),
            text: "Anbei die Beitragsrechnung für das laufende Jahr.");

        var treffer = await SuchenAsync("Beitragsrechnung");

        Assert.Equal("Beitragsrechnung", treffer[0]);
    }

    /// <summary>Was nur im Text steht, wird weiter gefunden.</summary>
    /// <remarks>
    /// Die Rangfolge sortiert, sie siebt nicht. Ein Scan heißt „Scannen0002“, und
    /// wiederzufinden ist er nur über das, was drinsteht.
    /// </remarks>
    [Fact]
    public async Task Was_nur_im_Text_steht_wird_weiter_gefunden()
    {
        Beleg("Scannen0002", "Scannen0002.pdf", new DateOnly(2026, 10, 2),
            text: "Zählerstand und Jahresabrechnung Fernwärme.");

        var treffer = await SuchenAsync("Jahresabrechnung");

        Assert.Contains("Scannen0002", treffer);
    }

    /// <summary>Der Titel steht vor dem Dateinamen.</summary>
    /// <remarks>
    /// Was jemand selbst benannt hat, wiegt schwerer als das, was ein Scanner vergeben hat.
    /// </remarks>
    [Fact]
    public async Task Der_Titel_steht_vor_dem_Dateinamen()
    {
        // Ein Wort und nicht zwei: Ein Dateiname traegt Unterstriche statt Leerzeichen, also
        // enthaelt er ein zweiwoertiges Suchwort nie. Die erste Fassung dieser Pruefung
        // verglich deshalb gar nicht Titel gegen Dateiname -- die Eichung blieb gruen.
        Beleg("Hausrat", "irgendwas.pdf", new DateOnly(2026, 1, 1));
        Beleg("Scannen0007", "Hausrat_2026.pdf", new DateOnly(2026, 12, 1));

        var treffer = await SuchenAsync("Hausrat");

        Assert.Equal("Hausrat", treffer[0]);
    }

    /// <summary>Innerhalb derselben Stufe gilt weiter: der neuere zuerst.</summary>
    /// <remarks>
    /// Die Rangfolge ersetzt die alte Ordnung nicht, sie steht davor. Sonst käme bei zwei
    /// gleich guten Treffern der ältere nach vorn, und das wäre ein Rückschritt.
    /// </remarks>
    [Fact]
    public async Task Bei_gleichem_Rang_bleibt_der_neuere_vorn()
    {
        Beleg("Stromrechnung alt", "alt.pdf", new DateOnly(2025, 3, 1));
        Beleg("Stromrechnung neu", "neu.pdf", new DateOnly(2026, 3, 1));

        var treffer = await SuchenAsync("Stromrechnung");

        Assert.Equal("Stromrechnung neu", treffer[0]);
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
