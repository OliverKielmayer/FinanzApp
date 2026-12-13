using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Mehrere Wörter in der Suche grenzen ein, statt ins Leere zu laufen.
/// </summary>
/// <remarks>
/// <para>Wer regelmäßig Post von derselben Stelle bekommt, hat deren Namen in vielen
/// Belegen. Ein einzelnes Wort traf deshalb einen großen Teil der Ablage. Die Jahreszahl
/// daneben hätte daraus eine Antwort gemacht — nur fand die Suche mit beiden Wörtern gar
/// nichts, weil sie die ganze Eingabe als eine Zeichenfolge suchte, und die steht so in
/// keinem Feld.</para>
/// <para>Gar nichts ist dabei schlimmer als zu viel: Zu viele Treffer sieht man an und
/// tippt weiter. Kein Treffer sieht aus wie „das Dokument ist nicht in der Anwendung“.</para>
/// </remarks>
public sealed class DokumentSucheTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 13);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private DocumentService Documents(FinanzAppDbContext context)
        => new(context, TestDatabase.PathService(root), new ObjectLabelService(context), clock,
            new PdfPigTextReader(), NullLogger<DocumentService>.Instance);

    private void Beleg(string titel, DateOnly datum, string? text = null)
    {
        using var context = database.Context();

        context.Documents.Add(new Document
        {
            Title = titel,
            DocumentDate = datum,
            RelativePath = $"Versicherungen/{Guid.NewGuid():N}.pdf",
            FileName = "beleg.pdf",
            ContentText = text,
        });

        context.SaveChanges();
    }

    [Fact]
    public async Task Das_zweite_Wort_grenzt_ein()
    {
        Beleg("Statusreport fondsgebundene Lebensversicherung", new DateOnly(2025, 4, 2));
        Beleg("Statusreport fondsgebundene Lebensversicherung", new DateOnly(2026, 4, 2));

        using var context = database.Context();

        Assert.Equal(2, (await Documents(context).SearchAsync("Statusreport")).Documents.Count);

        var eng = await Documents(context).SearchAsync("Statusreport 2025");

        var treffer = Assert.Single(eng.Documents);
        Assert.Equal(new DateOnly(2025, 4, 2), treffer.DocumentDate);
    }

    /// <summary>Die Wörter dürfen in verschiedenen Feldern stehen.</summary>
    /// <remarks>
    /// Der Name steht im Titel, das Jahr nur im Datum, die Versicherung nur im Text. Eine
    /// Suche, die alle Wörter im selben Feld verlangte, fände diesen Beleg nie — und genau
    /// so tippt ein Mensch: woran er sich erinnert, in beliebiger Reihenfolge.
    /// </remarks>
    [Fact]
    public async Task Die_Woerter_duerfen_in_verschiedenen_Feldern_stehen()
    {
        Beleg("Statusreport fondsgebundene Lebensversicherung", new DateOnly(2025, 4, 2),
            text: "Musterleben Lebensversicherung AG, Vertrag 4711-1");

        using var context = database.Context();
        var treffer = await Documents(context).SearchAsync("Statusreport Musterleben 2025");

        Assert.Single(treffer.Documents);
    }

    [Fact]
    public async Task Ein_Wort_ohne_Treffer_schliesst_alles_aus()
    {
        Beleg("Statusreport fondsgebundene Lebensversicherung", new DateOnly(2025, 4, 2));

        using var context = database.Context();

        Assert.Empty((await Documents(context).SearchAsync("Statusreport 2019")).Documents);
    }

    /// <summary>Ein einzelnes Wort sucht wie bisher.</summary>
    [Fact]
    public async Task Ein_einzelnes_Wort_sucht_unveraendert()
    {
        Beleg("Gehaltsabrechnung 11/2025", new DateOnly(2025, 11, 28));

        using var context = database.Context();

        Assert.Single((await Documents(context).SearchAsync("Gehaltsabrechnung")).Documents);
        Assert.Single((await Documents(context).SearchAsync("11/2025")).Documents);
        Assert.Single((await Documents(context).SearchAsync("November 2025")).Documents);
    }

    /// <summary>Überzählige Leerzeichen sind keine leeren Wörter.</summary>
    /// <remarks>
    /// Ein leeres Wort passt auf alles. Bliebe es in der Zerlegung stehen, wäre es harmlos —
    /// aber eine Eingabe aus lauter Leerzeichen ergäbe dann eine Suche ganz ohne Bedingung,
    /// also den ganzen Bestand als „Treffer“.
    /// </remarks>
    [Fact]
    public async Task Ueberzaehlige_Leerzeichen_aendern_nichts()
    {
        Beleg("Statusreport fondsgebundene Lebensversicherung", new DateOnly(2025, 4, 2));

        using var context = database.Context();

        Assert.Single((await Documents(context).SearchAsync("  Statusreport   2025  ")).Documents);
        Assert.Empty((await Documents(context).SearchAsync("     ")).Documents);
    }

    /// <summary>Auch ein Fachobjekt wird mit mehreren Wörtern gefunden.</summary>
    [Fact]
    public async Task Ein_Objekt_wird_mit_mehreren_Woertern_gefunden()
    {
        using (var context = database.Context())
        {
            context.Contracts.Add(new Contract { Name = "Internet", Provider = "Musterfunk" });

            context.SaveChanges();
        }

        using var lesend = database.Context();

        Assert.Single((await Documents(lesend).SearchAsync("Internet Musterfunk")).Objects,
            o => o.TargetType == LinkTargetType.Contract);

        Assert.Empty((await Documents(lesend).SearchAsync("Internet Nachbarfunk")).Objects);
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
