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
/// Eine Belegart muss keinen Bereich nennen.
/// </summary>
/// <remarks>
/// <para>Manche Arten gehören wirklich nur zu einem Bereich: eine Grundbuchsache zum Wohnen,
/// ein Laborbefund zur Gesundheit. Andere beschreiben nur die Form des Blattes und sagen über
/// seinen Bereich gar nichts. Bis zum 02.01.2027 zwang ein Pflichtfeld auch die in einen
/// Bereich, und der stand dann bei jedem Ablegen als Vorschlag da.</para>
/// <para><b>Warum das schlimmer ist als gar kein Vorschlag.</b> Ein Vorschlag, der meistens
/// stimmt, wird geprüft. Einer, der meistens falsch ist, wird übersehen und übernommen — und
/// hinterher sieht die Ablage aus, als hätte jemand entschieden.</para>
/// <para>Die Vorgängerprüfung ist <see cref="BereichWahlTests"/>: Dort wird gewählt statt
/// geerbt. Hier verschwindet der Vorschlag selbst, wo er nichts zu sagen hat.</para>
/// </remarks>
public sealed class ArtOhneBereichTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 11, 1);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private DocumentService Documents(FinanzAppDbContext context)
        => new(context, TestDatabase.PathService(root), new ObjectLabelService(context), clock,
            new PdfPigTextReader(), NullLogger<DocumentService>.Instance);

    private DocumentTypeService Arten(FinanzAppDbContext context)
        => new(context, Documents(context));

    private ScanInboxService Inbox(FinanzAppDbContext context)
        => new(context, Documents(context), clock);

    private static int Art(FinanzAppDbContext context, string name, DocumentArea? bereich)
    {
        var typ = new DocumentType { Name = name, Area = bereich };
        context.DocumentTypes.Add(typ);
        context.SaveChanges();
        return typ.Id;
    }

    /// <summary>
    /// Ein wartender Beleg, flach im Bereichsordner — so liefert die Einlieferung ab.
    /// </summary>
    /// <remarks>
    /// <b>Der Bereich ist wählbar, und das ist kein Schmuck.</b> Die erste Fassung legte jeden
    /// Probebeleg nach „Sonstiges“. Damit bestand
    /// <see cref="Stapelweise_eine_Art_ohne_Bereich_laesst_die_Belege_liegen"/> auch dann, wenn
    /// der Dienst den Belegen „Sonstiges“ aufzwang — der Ausgangszustand war der Fehlerzustand,
    /// und die Prüfung maß nichts. Gefunden hat das der Eichlauf: zwei Mutationen, null Fehler.
    /// </remarks>
    private int Wartend(FinanzAppDbContext context, DocumentArea bereich = DocumentArea.Other)
    {
        var relativ = $"{DocumentPathService.FolderFor(bereich)}/Scannen0042.pdf";
        var absolut = Path.Combine(root, relativ.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(absolut)!);
        File.WriteAllText(absolut, "Beleg");

        var dokument = new Document
        {
            Title = "Scannen0042",
            RelativePath = relativ,
            FileName = "Scannen0042.pdf",
            Extension = ".pdf",
            Area = bereich,
            DocumentDate = new DateOnly(2026, 10, 20),
            CreatedAt = clock.Now,
            UpdatedAt = clock.Now,
        };

        context.Documents.Add(dokument);
        context.SaveChanges();

        var eingang = new ScanInboxItem { DocumentId = dokument.Id, CreatedAt = clock.Now };
        context.ScanInbox.Add(eingang);
        context.SaveChanges();
        return eingang.Id;
    }

    private static Document Dokument(FinanzAppDbContext context, int eingangId)
    {
        var eingang = context.ScanInbox.Single(x => x.Id == eingangId);
        return context.Documents.Single(d => d.Id == eingang.DocumentId);
    }

    private static string Schirm(params string[] weg)
        => File.ReadAllText(Path.Combine([AppContext.BaseDirectory, "Bildschirme", .. weg]));

    // ── Anlegen und abgeben ────────────────────────────────────────────────────────────────

    /// <summary>Ohne Angabe bekommt eine neue Art keinen Bereich.</summary>
    /// <remarks>
    /// Die Vorgabe war „Sonstiges“ — der schlechteste der neun möglichen Werte. Er stand bei
    /// jedem Ablegen da und stimmte fast nie.
    /// </remarks>
    [Fact]
    public async Task Ohne_Angabe_bekommt_eine_neue_Art_keinen_Bereich()
    {
        using var context = database.Context();

        var neu = await Arten(context).CreateAsync(new DocumentTypeNameRequest("Musterart"));

        Assert.Null(neu.Area);
        Assert.Null(context.DocumentTypes.AsNoTracking().Single(t => t.Id == neu.Id).Area);
    }

    /// <summary>Eine Art kann ihren Bereich wieder abgeben — und kein Beleg rührt sich.</summary>
    /// <remarks>
    /// Sonst trüge eine Art für immer den Bereich, unter dem sie zufällig angelegt wurde. Und
    /// mitzunehmen gibt es dabei nichts: Es gibt keinen Ordner, in den zu schieben wäre.
    /// </remarks>
    [Fact]
    public async Task Eine_Art_kann_ihren_Bereich_wieder_abgeben()
    {
        using var context = database.Context();
        var id = Art(context, "Musterart", DocumentArea.Housing);
        var eingang = Wartend(context, DocumentArea.Housing);

        var beleg = Dokument(context, eingang);
        beleg.DocumentTypeId = id;
        context.SaveChanges();

        var ergebnis = await Arten(context).MoveAsync(id, null, true);

        Assert.Equal(0, ergebnis.DocumentCount);

        using var nachher = database.Context();
        Assert.Null(nachher.DocumentTypes.AsNoTracking().Single(t => t.Id == id).Area);
        Assert.Equal(DocumentArea.Housing,
            nachher.Documents.AsNoTracking().Single(d => d.Id == beleg.Id).Area);
    }

    // ── Ablegen ────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Nennt weder die Art noch die Wahl einen Bereich, wird nicht abgelegt.
    /// </summary>
    /// <remarks>
    /// Der Beleg dann nach „Sonstiges“ zu legen wäre genau die stille Entscheidung, gegen die
    /// die Wahl gebaut ist: Er läge irgendwo, und niemand hätte es gesagt.
    /// </remarks>
    [Fact]
    public async Task Ohne_Bereich_und_ohne_Wahl_wird_nicht_abgelegt()
    {
        using var context = database.Context();
        var id = Art(context, "Musterart", null);
        var eingang = Wartend(context);

        await Assert.ThrowsAsync<RuleViolationException>(
            () => Inbox(context).AssignAsync(
                eingang, new AssignScanInboxRequest { DocumentTypeId = id }));

        using var nachher = database.Context();
        var beleg = Dokument(nachher, eingang);
        Assert.Null(beleg.DocumentTypeId);
        Assert.Equal("Sonstiges/Scannen0042.pdf", beleg.RelativePath);
    }

    /// <summary>Mit Wahl legt auch eine Art ohne Bereich ab.</summary>
    [Fact]
    public async Task Mit_Wahl_legt_auch_eine_Art_ohne_Bereich_ab()
    {
        using var context = database.Context();
        var id = Art(context, "Musterart", null);
        var eingang = Wartend(context);

        await Inbox(context).AssignAsync(eingang, new AssignScanInboxRequest
        {
            DocumentTypeId = id,
            Area = DocumentArea.Insurance,
        });

        using var nachher = database.Context();
        var beleg = Dokument(nachher, eingang);
        Assert.Equal(DocumentArea.Insurance, beleg.Area);
        Assert.StartsWith("Versicherungen/", beleg.RelativePath, StringComparison.Ordinal);
    }

    /// <summary>
    /// Stapelweise eine Art ohne Bereich zu setzen lässt jeden Beleg liegen.
    /// </summary>
    /// <remarks>
    /// Vor dem 02.01.2027 konnte das nicht vorkommen: Eine Art zu setzen hieß, den Beleg zu
    /// verschieben. Nennt sie keinen Bereich, ist auch keiner zu ändern.
    /// </remarks>
    [Fact]
    public async Task Stapelweise_eine_Art_ohne_Bereich_laesst_die_Belege_liegen()
    {
        using var context = database.Context();
        var id = Art(context, "Musterart", null);

        // Nicht „Sonstiges“: Das ist der Wert, auf den ein Fehler zurückfiele. Stünde der
        // Beleg schon dort, bestünde diese Prüfung auch mit dem Fehler.
        var eingang = Wartend(context, DocumentArea.Housing);
        var beleg = Dokument(context, eingang);

        await Documents(context).SetTypeBatchAsync(new BatchTypeDocumentsRequest
        {
            DocumentIds = [beleg.Id],
            DocumentTypeId = id,
        });

        using var nachher = database.Context();
        var danach = nachher.Documents.AsNoTracking().Single(d => d.Id == beleg.Id);
        Assert.Equal(id, danach.DocumentTypeId);
        Assert.Equal(DocumentArea.Housing, danach.Area);
        Assert.Equal("Wohnen/Scannen0042.pdf", danach.RelativePath);
    }

    // ── Was die Schirme daraus machen ──────────────────────────────────────────────────────

    /// <summary>Die Zeile im Eingang verspricht keinen Ort, den niemand gewählt hat.</summary>
    [Fact]
    public async Task Die_Eingangszeile_nennt_keinen_Bereich_wo_die_Art_keinen_nennt()
    {
        using var context = database.Context();
        Art(context, "Musterart", null);

        var eingang = Wartend(context);
        var beleg = Dokument(context, eingang);
        beleg.ContentText = "Musterart";
        context.ScanInbox.Single(x => x.Id == eingang).ReadType = "Musterart";
        context.SaveChanges();

        var zeile = (await Inbox(context).GetAsync()).Items.Single(x => x.Id == eingang);

        Assert.NotNull(zeile.SuggestedTypeId);
        Assert.Null(zeile.SuggestedArea);
    }

    /// <summary>
    /// Der Einklick wird nicht angeboten, wo die Art keinen Bereich nennt.
    /// </summary>
    /// <remarks>
    /// Er liefe in den Fehler aus <see cref="Ohne_Bereich_und_ohne_Wahl_wird_nicht_abgelegt"/>.
    /// Ein Knopf, der sicher in einen Fehler führt, ist schlechter als keiner.
    /// </remarks>
    [Fact]
    public void Der_Einklick_fehlt_wo_die_Art_keinen_Bereich_nennt()
    {
        var maske = Schirm("Pages", "ScanInbox.razor");

        Assert.Contains(
            "item.SuggestedTypeExists && item.SuggestedArea is { Length: > 0 }",
            maske, StringComparison.Ordinal);
    }

    /// <summary>Der Hauptschalter verlangt Art <em>und</em> Bereich.</summary>
    /// <remarks>
    /// Und sagt, welches von beiden fehlt. „Typ fehlt“ an einem gesetzten Typ schickte den
    /// Nutzer an die falsche Stelle; wer den Fehler dort suchte, fände ihn nie.
    /// </remarks>
    [Fact]
    public void Der_Hauptschalter_verlangt_auch_den_Bereich()
    {
        var maske = Schirm("Pages", "ScanTriage.razor");

        Assert.Contains(
            "typeId is not null && (bereich ?? VorschlagBereich) is not null",
            maske, StringComparison.Ordinal);
        Assert.Contains(">Bereich fehlt<", maske, StringComparison.Ordinal);
    }

    // ── Die Filterreihe ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// „Alle“ und „ohne Bereich“ sind zwei Kästchen, nicht eines.
    /// </summary>
    /// <remarks>
    /// Beide tragen <c>null</c> als Bereich. Ohne ein zweites Merkmal täte das eine, was das
    /// andere sagt — ein Filter, der auf einen Klick die ganze Liste zeigt.
    /// </remarks>
    [Fact]
    public async Task Alle_und_ohne_Bereich_sind_zwei_Kaestchen()
    {
        using var context = database.Context();
        Art(context, "Musterart", null);
        Art(context, "Zweite Musterart", DocumentArea.Housing);

        var uebersicht = await Arten(context).GetAsync();

        var alle = uebersicht.Areas.Single(a => a.Area is null && !a.Unassigned);
        var ohne = uebersicht.Areas.Single(a => a.Area is null && a.Unassigned);

        Assert.Equal(2, alle.Count);
        Assert.Equal(1, ohne.Count);
    }

    /// <summary>Gibt es keine solche Art, steht das Kästchen auf null.</summary>
    /// <remarks>
    /// Der Dienst meldet die Zahl und entscheidet nicht über die Anzeige — ob ein leeres
    /// Kästchen erscheint, weiss nur die Maske, denn dort steht, worauf gerade gefiltert wird.
    /// </remarks>
    [Fact]
    public async Task Ohne_solche_Arten_steht_das_Kaestchen_auf_null()
    {
        using var context = database.Context();
        Art(context, "Musterart", DocumentArea.Housing);

        var uebersicht = await Arten(context).GetAsync();

        Assert.Equal(0, uebersicht.Areas.Single(a => a.Unassigned).Count);
    }

    // ── Welche Kästchen die Filterreihe zeigt ──────────────────────────────────────────────

    /// <summary>
    /// Ein Kästchen mit leerer Zahl erscheint nicht.
    /// </summary>
    /// <remarks>
    /// Es führt zuverlässig auf eine leere Liste. Wer darauf tippt, hat die Arbeit eines
    /// Griffs gehabt und nichts dafür bekommen — das ist schlimmer als kein Kästchen.
    /// </remarks>
    [Fact]
    public async Task Ein_leeres_Kaestchen_erscheint_nicht()
    {
        using var context = database.Context();
        Art(context, "Musterart", DocumentArea.Housing);

        var uebersicht = await Arten(context).GetAsync();
        var gezeigt = DocumentTypes.Kaestchen(uebersicht, null, false).ToList();

        Assert.Contains(gezeigt, k => k.Area == DocumentArea.Housing);
        Assert.DoesNotContain(gezeigt, k => k.Area == DocumentArea.Work);
        Assert.DoesNotContain(gezeigt, k => k.Unassigned);
    }

    /// <summary>
    /// Das gewählte Kästchen bleibt stehen, auch leer.
    /// </summary>
    /// <remarks>
    /// Wer auf einem Bereich steht und die letzte Art daraus wegnimmt, sieht sonst eine leere
    /// Liste, während das Kästchen unter dem Daumen verschwindet — und dann ist nicht mehr
    /// zu erkennen, warum nichts dasteht. Die Null ist hier die Antwort und kein toter Knopf.
    /// </remarks>
    [Fact]
    public async Task Das_gewaehlte_Kaestchen_bleibt_stehen()
    {
        using var context = database.Context();
        Art(context, "Musterart", DocumentArea.Housing);

        var uebersicht = await Arten(context).GetAsync();

        Assert.Contains(
            DocumentTypes.Kaestchen(uebersicht, DocumentArea.Work, false),
            k => k.Area == DocumentArea.Work);

        Assert.Contains(
            DocumentTypes.Kaestchen(uebersicht, null, true),
            k => k.Unassigned);
    }

    /// <summary>
    /// „Alle“ bleibt immer, auch wenn es nichts gibt.
    /// </summary>
    /// <remarks>
    /// <para>Es ist der Weg zurück, und ein Weg zurück, der verschwindet, sobald man ihn
    /// braucht, ist keiner.</para>
    /// <para><b>Gefragt wird aus einem anderen Kästchen heraus.</b> Bis zum 02.01.2027
    /// fragte diese Prüfung ohne Filter — da ist „Alle“ selbst das gewählte Kästchen und
    /// bleibt schon deshalb stehen. Ein Eichlauf, der die Regel für „Alle“ herausnahm, lief
    /// grün durch. Eine Prüfung muss in dem Zustand fragen, in dem die Regel das Einzige
    /// ist, was trägt.</para>
    /// </remarks>
    [Fact]
    public async Task Alle_bleibt_auch_ohne_eine_einzige_Art()
    {
        using var context = database.Context();

        var uebersicht = await Arten(context).GetAsync();
        var gezeigt = DocumentTypes.Kaestchen(uebersicht, DocumentArea.Housing, false).ToList();

        var alle = Assert.Single(gezeigt, k => k.Area is null && !k.Unassigned);
        Assert.Equal("Alle", alle.Label);
        Assert.Equal(0, alle.Count);
    }

    /// <summary>Die Filterreihe nimmt die gefilterten Kästchen und nicht die rohe Liste.</summary>
    /// <remarks>
    /// <b>Gefragt ist die Rufstelle.</b> Eine Regel, die nur in einer Methode steht, die
    /// niemand ruft, belegt nichts — und über Typen fällt das nicht auf, weil beide Listen
    /// denselben Typ haben und fehlerfrei übersetzen.
    /// </remarks>
    [Fact]
    public void Die_Filterreihe_nimmt_die_gefilterten_Kaestchen()
    {
        var maske = File.ReadAllText(Path.Combine("Bildschirme", "Pages", "DocumentTypes.razor"));

        Assert.Contains(
            "@foreach (var bereich in Kaestchen(overview))", maske, StringComparison.Ordinal);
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
