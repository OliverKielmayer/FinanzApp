using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;

using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Der Filter auf Belege ohne Art — und dass er eine andere Lücke zeigt als der ohne Objekt.
/// </summary>
/// <remarks>
/// <para><b>Der Anlass.</b> Ein Durchgang über den ganzen Bestand suchte genau diese Belege,
/// und die Ablage hatte keinen Weg, sie zu zeigen. Gearbeitet wurde über Suchbegriffe und
/// Bereichsfilter — also über alles, was zufällig danebenlag.</para>
/// <para><b>Warum zwei Zahlen und nicht eine.</b> Ohne Objekt und ohne Art sind verschiedene
/// Lücken: Ein Beleg kann an einem Haus hängen und trotzdem keine Art tragen, und einer mit
/// Art an nichts hängen. Zusammengezählt wäre keine von beiden mehr zu sehen — und genau das
/// prüft die Datei, nicht nur, dass der Filter filtert.</para>
/// </remarks>
public sealed class OhneArtFilterTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 29);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private readonly int objekt;
    private readonly int art;

    public OhneArtFilterTests()
    {
        using var context = database.Context();

        var haus = new Property { Name = "Haus Musterweg 3", MarketValue = 420_000m };
        context.Properties.Add(haus);

        var typ = new DocumentType { Name = "Gebuehrenbescheid", Area = DocumentArea.Housing };
        context.DocumentTypes.Add(typ);
        context.SaveChanges();

        objekt = haus.Id;
        art = typ.Id;
    }

    private DocumentService Ablage()
    {
        var context = database.Context();

        return new DocumentService(
            context, TestDatabase.PathService(root), new ObjectLabelService(context),
            clock, new PdfPigTextReader(), NullLogger<DocumentService>.Instance);
    }

    /// <summary>Ein Beleg, der eine Art tragen kann und an einem Objekt hängen kann — oder nicht.</summary>
    private int Beleg(string titel, bool mitArt, bool amObjekt)
    {
        using var context = database.Context();

        var beleg = new Document
        {
            Title = titel,
            RelativePath = $"Wohnen/{titel}.pdf",
            FileName = $"{titel}.pdf",
            Extension = ".pdf",
            Area = DocumentArea.Housing,
            DocumentTypeId = mitArt ? art : null,
            DocumentDate = new DateOnly(2026, 3, 11),
            CreatedAt = clock.Now,
            UpdatedAt = clock.Now,
        };

        context.Documents.Add(beleg);
        context.SaveChanges();

        if (amObjekt)
        {
            context.DocumentLinks.Add(new DocumentLink
            {
                DocumentId = beleg.Id,
                TargetType = LinkTargetType.Property,
                TargetId = objekt,
                CreatedAt = clock.Now,
            });
            context.SaveChanges();
        }

        return beleg.Id;
    }

    /// <summary>
    /// Vier Belege, die alle vier Kombinationen abdecken.
    /// </summary>
    /// <remarks>
    /// Die beiden gemischten tragen die ganze Datei: Ohne sie sähen beide Filter gleich aus,
    /// und ein vertauschter wäre nicht zu bemerken.
    /// </remarks>
    private void VierBelege()
    {
        Beleg("Beides", mitArt: true, amObjekt: true);
        Beleg("NurArt", mitArt: true, amObjekt: false);
        Beleg("NurObjekt", mitArt: false, amObjekt: true);
        Beleg("Nichts", mitArt: false, amObjekt: false);
    }

    private static string[] Titel(DocumentPageDto seite)
        => [.. seite.Items.Select(d => d.Title).Order()];

    // ── Dass er filtert ───────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Der_Filter_zeigt_nur_Belege_ohne_Art()
    {
        VierBelege();

        var seite = await Ablage().GetPageAsync(withoutType: true);

        Assert.Equal(["Nichts", "NurObjekt"], Titel(seite));
    }

    [Fact]
    public async Task Ohne_den_Filter_stehen_alle_da()
    {
        VierBelege();

        Assert.Equal(4, (await Ablage().GetPageAsync()).Items.Count);
    }

    // ── Dass es zwei verschiedene Lücken sind ─────────────────────────────────────────────

    /// <summary>
    /// Die beiden Filter zeigen Verschiedenes.
    /// </summary>
    /// <remarks>
    /// Der Beleg mit Art und ohne Objekt steht in der einen Liste, der mit Objekt und ohne Art
    /// in der anderen. Wären die beiden Filter vertauscht oder zusammengelegt, stünde hier
    /// zweimal dasselbe — und am Schirm sähe es aus wie zwei Sichten auf eine Lücke.
    /// </remarks>
    [Fact]
    public async Task Ohne_Art_und_ohne_Objekt_sind_verschiedene_Listen()
    {
        VierBelege();

        var ohneArt = Titel(await Ablage().GetPageAsync(withoutType: true));
        var ohneObjekt = Titel(await Ablage().GetPageAsync(withoutLink: true));

        Assert.Equal(["Nichts", "NurObjekt"], ohneArt);
        Assert.Equal(["Nichts", "NurArt"], ohneObjekt);
        Assert.NotEqual(ohneArt, ohneObjekt);
    }

    [Fact]
    public async Task Beide_Filter_zugleich_lassen_nur_den_nackten_Beleg_stehen()
    {
        VierBelege();

        var seite = await Ablage().GetPageAsync(withoutLink: true, withoutType: true);

        Assert.Equal(["Nichts"], Titel(seite));
    }

    // ── Dass die Zahl am Kopf stimmt ──────────────────────────────────────────────────────

    /// <summary>
    /// Die Zahl am Chip zählt den ganzen Bestand, nicht die gefilterte Liste.
    /// </summary>
    /// <remarks>
    /// Sonst stünde am eingeschalteten Filter die Zahl seiner eigenen Treffer und am
    /// ausgeschalteten eine andere — und wer ihn anklickt, sähe eine Zahl springen, die
    /// nichts getan hat.
    /// </remarks>
    [Fact]
    public async Task Die_Zahl_am_Chip_zaehlt_unabhaengig_vom_Filter()
    {
        VierBelege();

        Assert.Equal(2, (await Ablage().GetPageAsync()).WithoutTypeCount);
        Assert.Equal(2, (await Ablage().GetPageAsync(withoutType: true)).WithoutTypeCount);
        Assert.Equal(2, (await Ablage().GetPageAsync(withoutLink: true)).WithoutTypeCount);
    }

    /// <summary>Die beiden Zahlen am Kopf zählen Verschiedenes.</summary>
    [Fact]
    public async Task Die_beiden_Zahlen_am_Kopf_sind_nicht_dieselbe()
    {
        Beleg("NurArt", mitArt: true, amObjekt: false);
        Beleg("NurArt_2", mitArt: true, amObjekt: false);
        Beleg("NurObjekt", mitArt: false, amObjekt: true);

        var seite = await Ablage().GetPageAsync();

        Assert.Equal(1, seite.WithoutTypeCount);
        Assert.Equal(2, seite.WithoutLinkCount);
    }

    // ── Und dass er sich mit dem Bereich verträgt ─────────────────────────────────────────

    [Fact]
    public async Task Der_Filter_vertraegt_sich_mit_dem_Bereich()
    {
        VierBelege();

        Assert.Equal(
            ["Nichts", "NurObjekt"],
            Titel(await Ablage().GetPageAsync(area: DocumentArea.Housing, withoutType: true)));

        Assert.Empty((await Ablage().GetPageAsync(
            area: DocumentArea.Health, withoutType: true)).Items);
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
