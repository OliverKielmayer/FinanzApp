using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Client.Pages;
using FinanzApp.Shared.Contracts;
using FinanzApp.Shared.Formatting;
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

    /// <summary>Ein Objekt zum Anhängen.</summary>
    private static int Police(FinanzAppDbContext context)
    {
        var police = new Policy
        {
            Name = "Musterversicherung",
            Provider = "Musterversicherung AG",
            Kind = PolicyKind.Liability,
        };

        context.Policies.Add(police);
        context.SaveChanges();
        return police.Id;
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
            "typeId is not null && BereichZumAblegen is not null",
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

    // ── Was den Bereich vorschlaegt, wenn die Art schweigt ─────────────────────────────────

    /// <summary>Ein Objekt, das seinen Bereich nennt, schlägt ihn vor.</summary>
    /// <remarks>
    /// Eine Police <i>ist</i> Versicherung, ein Arbeitgeber <i>ist</i> Arbeit. Das steht in
    /// der Sache und nicht in einer Statistik — deshalb darf es vorschlagen.
    /// </remarks>
    [Fact]
    public void Ein_Objekt_schlaegt_seinen_Bereich_vor()
    {
        Assert.Equal(DocumentArea.Insurance, TargetAreas.For(LinkTargetType.Policy));
        Assert.Equal(DocumentArea.Health, TargetAreas.For(LinkTargetType.MedicalBill));
        Assert.Equal(DocumentArea.Work, TargetAreas.For(LinkTargetType.Employer));
        Assert.Equal(DocumentArea.Work, TargetAreas.For(LinkTargetType.Payslip));
        Assert.Equal(DocumentArea.Finance, TargetAreas.For(LinkTargetType.Portfolio));
        Assert.Equal(DocumentArea.Housing, TargetAreas.For(LinkTargetType.Property));
        Assert.Equal(DocumentArea.Vehicle, TargetAreas.For(LinkTargetType.Vehicle));
    }

    /// <summary>Ein mehrdeutiges Objekt schlägt nichts vor.</summary>
    /// <remarks>
    /// Ein Darlehen kann am Haus hängen oder am Wagen, ein Vertrag an beidem. Ein falscher
    /// Vorschlag, der wie eine Wahl aussieht, kostet mehr als ein fehlender.
    /// </remarks>
    [Fact]
    public void Ein_mehrdeutiges_Objekt_schlaegt_nichts_vor()
    {
        LinkTargetType[] offen =
        [
            LinkTargetType.Loan,
            LinkTargetType.Contract,
            LinkTargetType.Transaction,
            LinkTargetType.Invoice,
            LinkTargetType.Purchase,
            LinkTargetType.Document,
        ];

        foreach (var ziel in offen)
        {
            Assert.Null(TargetAreas.For(ziel));
        }

        Assert.Null(TargetAreas.For(null));
    }

    /// <summary>Die Art geht dem Objekt vor.</summary>
    /// <remarks>
    /// Der Fall, an dem die Reihenfolge hängt: Eine Arztrechnung hängt an der Police, die sie
    /// erstattet. Gäbe das Objekt den Ausschlag, landete sie unter Versicherung — richtig
    /// liegt sie unter Gesundheit, und genau das sagt ihre Art.
    /// </remarks>
    [Fact]
    public void Die_Art_geht_dem_Objekt_vor()
    {
        var art = new DocumentTypeDto
        {
            Id = 1, Name = "Musterart", Area = DocumentArea.Health,
        };

        Assert.Equal(
            DocumentArea.Health,
            ScanTriage.BereichsVorschlag(art, LinkTargetType.Policy));
    }

    /// <summary>Nennt die Art keinen Bereich, springt das Objekt ein.</summary>
    [Fact]
    public void Ohne_Bereich_an_der_Art_springt_das_Objekt_ein()
    {
        var ohne = new DocumentTypeDto { Id = 1, Name = "Musterart", Area = null };

        Assert.Equal(
            DocumentArea.Insurance,
            ScanTriage.BereichsVorschlag(ohne, LinkTargetType.Policy));

        Assert.Null(ScanTriage.BereichsVorschlag(ohne, LinkTargetType.Loan));
        Assert.Null(ScanTriage.BereichsVorschlag(null, null));
    }

    /// <summary>Der Prüfschirm nimmt den Vorschlag und zeigt, woher er kommt.</summary>
    /// <remarks>
    /// <b>Gefragt ist die Rufstelle.</b> Eine Regel in einer Methode, die niemand ruft,
    /// belegt nichts — und der Typ der Felder fängt das nicht ab.
    /// </remarks>
    [Fact]
    public void Der_Pruefschirm_nimmt_den_Vorschlag_samt_Herkunft()
    {
        var maske = File.ReadAllText(Path.Combine("Bildschirme", "Pages", "ScanTriage.razor"));

        Assert.Contains(
            "BereichsVorschlag(types.FirstOrDefault(t => t.Id == typeId), picked?.TargetType)",
            maske, StringComparison.Ordinal);

        Assert.Contains(
            @"SuggestionNote=""@VorschlagHerkunft""", maske, StringComparison.Ordinal);
    }

    /// <summary>Ohne Bereich steht kein Trennzeichen hinter der Art.</summary>
    /// <remarks>
    /// „Kündigung ·“ stand auf dem Schirm, sobald die Art keinen Bereich mehr nannte. Ein
    /// Trennzeichen ohne etwas dahinter sieht aus wie ein verlorenes Wort.
    /// </remarks>
    [Fact]
    public void Ohne_Bereich_steht_kein_Trennzeichen()
    {
        Assert.Equal(" · Versicherung", ScanTriage.Bereichszusatz("Versicherung"));
        Assert.Equal(string.Empty, ScanTriage.Bereichszusatz(null));
        Assert.Equal(string.Empty, ScanTriage.Bereichszusatz(string.Empty));
    }

    // ── Was beim Ablegen wirklich gesendet wird ────────────────────────────────────────────

    /// <summary>Den Rückfall auf den Vorschlag gibt es genau einmal.</summary>
    /// <remarks>
    /// <para><b>Der Knopf war offen und die Sendung leer.</b> Der Knopf fragte nach
    /// <c>getippt ?? vorgeschlagen</c>, abgelegt wurde mit dem getippten allein. Solange der
    /// Vorschlag aus der Art kam, fiel das nicht auf — der Dienst setzte denselben Wert
    /// selbst ein. Seit er aus dem Objekt kommen kann, kennt ihn nur der Schirm, und wer
    /// ablegte, ohne zu tippen, bekam „Diese Art nennt keinen Bereich“ vom Dienst, obwohl
    /// das Kästchen grün dastand.</para>
    /// <para><b>Gezählt und nicht gesucht.</b> Ein <c>Contains</c> hätte hier geschwiegen:
    /// Drei der fünf Stellen waren ja richtig. Erst die Zählung zeigt, dass es die Regel
    /// nur einmal gibt — und sie fängt die sechste Stelle, die noch niemand geschrieben
    /// hat.</para>
    /// <para>Ob jede Ablagestelle sie auch nimmt, prüft
    /// <c>BereichWahlTests.Der_Pruefschirm_schickt_den_gewaehlten_Bereich_mit</c>: Die
    /// sucht die Rumpfe der Anfragen und nicht eine Zeichenfolge, und das ist dort die
    /// stärkere Form. Hier steht nur, dass es die Regel einmal gibt.</para>
    /// </remarks>
    [Fact]
    public void Der_Pruefschirm_sendet_den_angezeigten_Bereich()
    {
        var maske = File.ReadAllText(Path.Combine("Bildschirme", "Pages", "ScanTriage.razor"));

        Assert.Equal(1, Zaehle(maske, "bereich ?? VorschlagBereich"));
    }

    private static int Zaehle(string text, string teil)
    {
        var treffer = 0;

        for (var i = text.IndexOf(teil, StringComparison.Ordinal); i >= 0;
             i = text.IndexOf(teil, i + teil.Length, StringComparison.Ordinal))
        {
            treffer++;
        }

        return treffer;
    }

    // ── Ein Fehlschlag darf nichts hinterlassen ────────────────────────────────────────────

    /// <summary>
    /// Scheitert die Ablage am fehlenden Bereich, bleibt die Verknüpfung ungeschrieben.
    /// </summary>
    /// <remarks>
    /// <para>Am 02.01.2027 an einem echten Beleg aufgelaufen: Das Verknüpfen stand vor der
    /// Bereichsprüfung. Die Ablage scheiterte, die Verknüpfung aber war schon geschrieben.
    /// Danach hing der Beleg an seinem Vertrag, lag aber noch im Eingang — ohne Art, ohne
    /// Bereich, ohne Fach.</para>
    /// <para>Und der nächste Versuch war schwerer als der erste: Weil nun etwas an dem
    /// Beleg hing, nahm der Prüfschirm seinen Objektvorschlag zurück — wo eine Tatsache
    /// steht, gehört keine Vermutung daneben —, und ohne Objekt gab es auch keinen
    /// Bereichsvorschlag mehr. Ein gescheiterter Versuch hatte den nächsten verbaut.</para>
    /// </remarks>
    [Fact]
    public async Task Eine_gescheiterte_Ablage_verknuepft_nicht()
    {
        using var context = database.Context();
        var art = Art(context, "Musterart", null);
        var police = Police(context);
        var eingang = Wartend(context);

        await Assert.ThrowsAsync<RuleViolationException>(
            () => Inbox(context).AssignAsync(
                eingang,
                new AssignScanInboxRequest
                {
                    DocumentTypeId = art,
                    TargetType = LinkTargetType.Policy,
                    TargetId = police,
                }));

        Assert.Empty(await context.DocumentLinks.AsNoTracking().ToListAsync());

        var beleg = Dokument(context, eingang);

        Assert.Null(beleg.DocumentTypeId);
        Assert.Null(beleg.FolderId);
        Assert.Null(context.ScanInbox.Single(x => x.Id == eingang).FiledAt);
    }

    /// <summary>
    /// Auch das falsche Fach lässt nichts zurück.
    /// </summary>
    /// <remarks>
    /// Dieselbe Prüfung einen Schritt später: Sie stand ebenfalls hinter dem Verknüpfen.
    /// Zwei Prüfungen, ein Fehler — darum wird auch diese gefragt.
    /// </remarks>
    [Fact]
    public async Task Ein_fremdes_Fach_verknuepft_nicht()
    {
        using var context = database.Context();
        var art = Art(context, "Musterart", DocumentArea.Housing);
        var police = Police(context);
        var eingang = Wartend(context);

        var fach = new DocumentFolder
        {
            HouseholdId = 1, Name = "Musterfach", Area = DocumentArea.Finance,
        };

        context.DocumentFolders.Add(fach);
        context.SaveChanges();

        await Assert.ThrowsAsync<RuleViolationException>(
            () => Inbox(context).AssignAsync(
                eingang,
                new AssignScanInboxRequest
                {
                    DocumentTypeId = art,
                    FolderId = fach.Id,
                    TargetType = LinkTargetType.Policy,
                    TargetId = police,
                }));

        Assert.Empty(await context.DocumentLinks.AsNoTracking().ToListAsync());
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
