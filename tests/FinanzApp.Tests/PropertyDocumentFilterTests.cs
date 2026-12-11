using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Die Objektseite und <c>/dokumente?objekt=…</c> zeigen dieselben Belege.
/// </summary>
/// <remarks>
/// Dieselbe Zusicherung wie bei den Buchungen, und aus demselben Grund: Die Objektseite
/// zeigt eine Probe und nennt die Gesamtzahl, der Weg „alle ansehen“ fuehrt in die Ablage.
/// Zwei Herleitungen fuer „die Belege dieses Hauses“ liefen auseinander, und auffallen
/// wuerde es an der selteneren.
/// </remarks>
public sealed class PropertyDocumentFilterTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 11, 11);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private readonly int objekt;
    private readonly int zweitesObjekt;
    private readonly int typ;

    public PropertyDocumentFilterTests()
    {
        using var context = database.Context();

        var haus = new Property { Name = "Haus Musterweg 3", MarketValue = 420_000m };
        var huette = new Property { Name = "Huette am Musterberg", MarketValue = 95_000m };
        context.Properties.AddRange(haus, huette);

        var art = new DocumentType { Name = "Gebuehrenbescheid", Area = DocumentArea.Housing };
        context.DocumentTypes.Add(art);
        context.SaveChanges();

        objekt = haus.Id;
        zweitesObjekt = huette.Id;
        typ = art.Id;
    }

    public void Dispose()
    {
        database.Dispose();

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // ── Das Gerüst ─────────────────────────────────────────────────────────────────────

    private DocumentService Ablage()
    {
        var context = database.Context();

        return new DocumentService(
            context, TestDatabase.PathService(root), new ObjectLabelService(context), clock,
            new PdfPigTextReader(), NullLogger<DocumentService>.Instance);
    }

    private PropertyService Objekte()
    {
        var context = database.Context();

        return new PropertyService(
            context,
            new DocumentService(
                context, TestDatabase.PathService(root), new ObjectLabelService(context), clock,
                new PdfPigTextReader(), NullLogger<DocumentService>.Instance),
            clock,
            new ParticipationService(context, TestDatabase.SignedIn(null)));
    }

    /// <summary>Legt einen Beleg ab — angehaengt an ein Objekt, oder an nichts.</summary>
    private int Beleg(string titel, int? anObjekt = null, DocumentArea bereich = DocumentArea.Housing)
    {
        using var context = database.Context();

        var beleg = new Document
        {
            Title = titel,
            RelativePath = $"Wohnen/{titel}.pdf",
            FileName = $"{titel}.pdf",
            Extension = ".pdf",
            Area = bereich,
            DocumentTypeId = typ,
            DocumentDate = new DateOnly(2026, 3, 11),
            CreatedAt = clock.Now,
            UpdatedAt = clock.Now,
        };

        context.Documents.Add(beleg);
        context.SaveChanges();

        if (anObjekt is { } ziel)
        {
            context.DocumentLinks.Add(new DocumentLink
            {
                DocumentId = beleg.Id,
                TargetType = LinkTargetType.Property,
                TargetId = ziel,
                CreatedAt = clock.Now,
            });
            context.SaveChanges();
        }

        return beleg.Id;
    }

    private void EinHausMitBelegen()
    {
        Beleg("Grundsteuerbescheid", objekt);
        Beleg("Gebaeudeversicherung", objekt);
        Beleg("Abfallgebuehren", objekt);
        Beleg("Pachtvertrag Huette", zweitesObjekt);
        Beleg("Handyrechnung", bereich: DocumentArea.Insurance);
        Beleg("Beleg ohne Objekt");
    }

    private async Task<int[]> AmObjektAsync()
        => [.. (await Objekte().GetAsync(objekt))!.Documents.Select(d => d.Id)];

    private async Task<int[]> InDerAblageAsync()
        => [.. (await Ablage().GetPageAsync(propertyId: objekt)).Items.Select(d => d.Id)];

    // ── Die Zusicherung ────────────────────────────────────────────────────────────────

    /// <summary>Beide Wege zeigen dieselben Belege, in derselben Reihenfolge.</summary>
    [Fact]
    public async Task Beide_Wege_zeigen_dieselben_Belege()
    {
        EinHausMitBelegen();

        var amObjekt = await AmObjektAsync();
        var inDerAblage = await InDerAblageAsync();

        Assert.Equal(3, amObjekt.Length);
        Assert.Equal(amObjekt, inDerAblage);
    }

    /// <summary>
    /// Belege eines anderen Objekts und Belege ohne Objekt fehlen auf beiden Wegen.
    /// </summary>
    /// <remarks>
    /// Ein Filter, der zu viel durchlaesst, faellt nicht auf: Die Ablage waere laenger als
    /// die Zahl im Link verspricht, und ein Beleg mehr sieht nach einem Beleg mehr aus,
    /// nicht nach einem Fehler.
    /// </remarks>
    [Fact]
    public async Task Fremde_Belege_fehlen_auf_beiden_Wegen()
    {
        EinHausMitBelegen();

        var inDerAblage = await InDerAblageAsync();
        var alle = await Ablage().GetPageAsync();

        var fremd = alle.Items.Single(d => d.Title == "Pachtvertrag Huette").Id;
        var ohne = alle.Items.Single(d => d.Title == "Beleg ohne Objekt").Id;

        Assert.DoesNotContain(fremd, inDerAblage);
        Assert.DoesNotContain(ohne, inDerAblage);
        Assert.DoesNotContain(fremd, await AmObjektAsync());
        Assert.DoesNotContain(ohne, await AmObjektAsync());
    }

    /// <summary>Ohne Objektfilter bleibt die Ablage, was sie war.</summary>
    [Fact]
    public async Task Ohne_Objekt_filtert_nichts()
    {
        EinHausMitBelegen();

        var seite = await Ablage().GetPageAsync();

        Assert.Equal(6, seite.Items.Count);
        Assert.Null(seite.PropertyName);
    }

    /// <summary>Der Filter traegt den Namen des Objekts bei sich.</summary>
    /// <remarks>
    /// Ohne ihn staende in der Maske „Objekt 7“, und das ist fuer einen Leser kein Filter.
    /// Er kommt mit derselben Antwort wie die Liste — zwei Abrufe koennten auseinander
    /// laufen, und der Chip zeigte dann den Namen eines Objekts, nach dem nicht gefiltert
    /// wurde.
    /// </remarks>
    [Fact]
    public async Task Der_Filter_nennt_das_Objekt_beim_Namen()
    {
        EinHausMitBelegen();

        var seite = await Ablage().GetPageAsync(propertyId: objekt);

        Assert.Equal("Haus Musterweg 3", seite.PropertyName);
    }

    /// <summary>Ein Objekt, das es nicht gibt, zeigt nichts — und wirft nicht.</summary>
    /// <remarks>
    /// Der Wert kommt aus einer Adresszeile: aus einem Lesezeichen, einem Tippfehler, einem
    /// Objekt, das geloescht wurde. Eine leere Ablage ist die richtige Antwort; eine
    /// Ausnahme setzte die ganze Seite auf „Es ist ein Fehler aufgetreten“.
    /// </remarks>
    [Fact]
    public async Task Ein_Objekt_das_es_nicht_gibt_zeigt_nichts()
    {
        EinHausMitBelegen();

        var seite = await Ablage().GetPageAsync(propertyId: objekt + 9999);

        Assert.Empty(seite.Items);
        Assert.Null(seite.PropertyName);
    }

    /// <summary>Der Objektfilter steht neben den anderen, nicht ueber ihnen.</summary>
    /// <remarks>
    /// Wer im gefilterten Ausschnitt noch nach Bereich filtert, erwartet den Schnitt aus
    /// beidem. Ein Filter, der die anderen aushebelt, zeigte mehr an, als man verlangt hat.
    /// </remarks>
    [Fact]
    public async Task Der_Objektfilter_vertraegt_sich_mit_dem_Bereich()
    {
        EinHausMitBelegen();

        var wohnen = await Ablage().GetPageAsync(DocumentArea.Housing, propertyId: objekt);
        var vertraege = await Ablage().GetPageAsync(DocumentArea.Insurance, propertyId: objekt);

        Assert.Equal(3, wohnen.Items.Count);
        Assert.Empty(vertraege.Items);
    }

    /// <summary>
    /// Die Gesamtzahlen am Kopf zaehlen den Bestand und nicht den Ausschnitt.
    /// </summary>
    /// <remarks>
    /// Die Zahl neben „ohne Objekt“ sagt, wie viel in der ganzen Ablage noch unverknuepft
    /// ist. Liesse der Objektfilter sie mitschrumpfen, stuende dort beim gefilterten Blick
    /// eine Null — und wer sie liest, hielte die Ablage fuer aufgeraeumt.
    /// </remarks>
    [Fact]
    public async Task Die_Zahlen_am_Kopf_zaehlen_den_ganzen_Bestand()
    {
        EinHausMitBelegen();

        var seite = await Ablage().GetPageAsync(propertyId: objekt);

        Assert.Equal(6, seite.TotalCount);
        Assert.Equal(2, seite.WithoutLinkCount);
    }
}
