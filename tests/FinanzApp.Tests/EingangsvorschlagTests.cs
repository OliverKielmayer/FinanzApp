using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Der Typvorschlag im Posteingang — und ob er sich von dort aus eintragen lässt.
/// </summary>
/// <remarks>
/// <para>Den Vorschlag gab es lange; eintragen ließ er sich nicht. Die Zeile kannte den Typ nur
/// als <em>Namen</em>, und das Zuordnen verlangt eine Kennung — also stand dort „beim Zuordnen
/// auswählen“, und der Benutzer suchte auf dem nächsten Schirm aus einer Liste genau den Typ
/// heraus, den die Anwendung ihm gerade genannt hatte.</para>
/// <para><b>Warum die Kennung vom Server kommt.</b> Sie ließe sich auch vorn über den Namen
/// suchen. Dann stünde dieselbe Frage an zwei Stellen, und die eine liefe der anderen davon,
/// sobald jemand einen Typ umbenennt oder stilllegt.</para>
/// </remarks>
public sealed class EingangsvorschlagTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 11, 1);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private DocumentService Documents(FinanzAppDbContext context)
        => new(context, TestDatabase.PathService(root), new ObjectLabelService(context), clock,
            new PdfPigTextReader(), NullLogger<DocumentService>.Instance);

    private ScanInboxService Inbox(FinanzAppDbContext context)
        => new(context, Documents(context), clock);

    /// <summary>
    /// Text, den die Leseregeln <em>nicht</em> erkennen, der Vorschlag aber schon.
    /// </summary>
    /// <remarks>
    /// „Lieferstelle“ ist ein starkes Wort der Regel <c>Stromvertrag</c> und allein die
    /// Schwelle wert; vorgeschlagen wird daraufhin der Typ <c>Vertrag</c> im Bereich
    /// <see cref="DocumentArea.Housing"/>. Ein einzelnes Wort ist Absicht: Die Prüfung soll am
    /// Weg des Vorschlags hängen und nicht an der Feinheit der Regel.
    /// </remarks>
    private const string Stromtext = "Ihre Lieferstelle, Abrechnung fuer das Jahr 2026.";

    /// <summary>Eine Art, wie sie der Haushalt pflegt.</summary>
    private static int Art(
        FinanzAppDbContext context, string name, DocumentArea bereich, bool stillgelegt = false)
    {
        var typ = new DocumentType { Name = name, Area = bereich, IsRetired = stillgelegt };
        context.DocumentTypes.Add(typ);
        context.SaveChanges();
        return typ.Id;
    }

    /// <summary>
    /// Ein zweiter gepflegter Typ, der <em>nicht</em> gemeint ist.
    /// </summary>
    /// <remarks>
    /// <para>Ohne ihn prüft hier nichts. Steht nur ein einziger Typ in der Liste, trifft auch
    /// „nimm irgendeinen“ den richtigen, und die Prüfung bliebe grün, während die Anwendung
    /// jeden Beleg unter derselben Art ablegte.</para>
    /// <para>Er wird <b>vor</b> dem gemeinten angelegt: Ein Griff, der die Liste nicht
    /// befragt, sondern vorn zugreift, soll danebengreifen.</para>
    /// </remarks>
    private int Ablenkung(FinanzAppDbContext context)
        => Art(context, "Arztrechnung", DocumentArea.Health);

    /// <summary>Ein wartender Beleg mit gelesenem Text und ohne erkannte Art.</summary>
    private int Wartend(FinanzAppDbContext context, string? text)
    {
        const string dateiname = "Scannen0042.pdf";
        var relativ = $"Sonstiges/{dateiname}";
        var absolut = Path.Combine(root, relativ.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(absolut)!);
        File.WriteAllText(absolut, "Beleg");

        var dokument = new Document
        {
            Title = Path.GetFileNameWithoutExtension(dateiname),
            RelativePath = relativ,
            FileName = dateiname,
            Extension = Path.GetExtension(dateiname),
            Area = DocumentArea.Other,
            ContentText = text,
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

    private static ScanInboxItemDto Zeile(ScanInboxDto eingang, int id)
        => eingang.Items.Single(i => i.Id == id);

    // ── Die Kennung ────────────────────────────────────────────────────────────────────────

    /// <summary>Gibt es den vorgeschlagenen Typ, nennt der Eingang seine Kennung.</summary>
    [Fact]
    public async Task Der_Eingang_nennt_die_Kennung_des_vorgeschlagenen_Typs()
    {
        using var context = database.Context();
        var daneben = Ablenkung(context);
        var art = Art(context, "Vertrag", DocumentArea.Housing);
        var id = Wartend(context, Stromtext);

        var zeile = Zeile(await Inbox(context).GetAsync(), id);

        Assert.Equal("Vertrag", zeile.SuggestedType);
        Assert.Equal(art, zeile.SuggestedTypeId);
        Assert.NotEqual(daneben, zeile.SuggestedTypeId);
        Assert.True(zeile.SuggestedTypeExists);
    }

    /// <summary>
    /// Ohne gepflegten Typ bleibt die Kennung leer — der Name steht trotzdem da.
    /// </summary>
    /// <remarks>
    /// Die Zeile soll weiter sagen können, <em>was</em> sie vermutet, und anbieten, den Typ
    /// anzulegen. Nur eintragen lässt sich nichts.
    /// </remarks>
    [Fact]
    public async Task Ohne_gepflegten_Typ_bleibt_die_Kennung_leer()
    {
        using var context = database.Context();

        // Gepflegte Typen gibt es, nur nicht den vorgeschlagenen.
        Ablenkung(context);
        var id = Wartend(context, Stromtext);

        var zeile = Zeile(await Inbox(context).GetAsync(), id);

        Assert.Equal("Vertrag", zeile.SuggestedType);
        Assert.Null(zeile.SuggestedTypeId);
        Assert.False(zeile.SuggestedTypeExists);
    }

    /// <summary>
    /// Ein stillgelegter Typ zählt nicht.
    /// </summary>
    /// <remarks>
    /// Das Zuordnen weist ihn ab. Stünde seine Kennung an der Zeile, böte der Posteingang einen
    /// Knopf an, der verlässlich scheitert — und zwar erst, nachdem jemand ihn gedrückt hat.
    /// </remarks>
    [Fact]
    public async Task Ein_stillgelegter_Typ_zaehlt_nicht()
    {
        using var context = database.Context();
        Ablenkung(context);
        Art(context, "Vertrag", DocumentArea.Housing, stillgelegt: true);
        var id = Wartend(context, Stromtext);

        var zeile = Zeile(await Inbox(context).GetAsync(), id);

        Assert.Equal("Vertrag", zeile.SuggestedType);
        Assert.Null(zeile.SuggestedTypeId);
    }

    /// <summary>Gibt der Text nichts her, steht weder Name noch Kennung da.</summary>
    [Fact]
    public async Task Ohne_Anhaltspunkt_im_Text_gibt_es_keinen_Vorschlag()
    {
        using var context = database.Context();
        Art(context, "Vertrag", DocumentArea.Housing);
        var id = Wartend(context, "Guten Tag, anbei die Unterlagen. Mit freundlichen Gruessen.");

        var zeile = Zeile(await Inbox(context).GetAsync(), id);

        Assert.Null(zeile.SuggestedType);
        Assert.Null(zeile.SuggestedTypeId);
        Assert.False(zeile.SuggestedTypeExists);
    }

    // ── Der genannte Bereich ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Der genannte Bereich ist der des gepflegten Typs, nicht der der Regel.
    /// </summary>
    /// <remarks>
    /// <para>„Ablage unter Wohnen“ steht neben einem Knopf und ist damit eine Zusage darüber,
    /// wo der Beleg gleich liegt. Gelegt wird er nach dem Bereich des <em>Typs</em> — und die
    /// beiden können auseinandergehen: Die Regel <c>Stromvertrag</c> sagt Wohnen, ein Haushalt
    /// darf seinen Typ <c>Vertrag</c> trotzdem unter Sonstiges führen.</para>
    /// <para>Genau so ist es im echten Bestand passiert: Der Schirm versprach Wohnen, der Beleg
    /// landete unter Sonstiges.</para>
    /// </remarks>
    [Fact]
    public async Task Der_genannte_Bereich_folgt_dem_gepflegten_Typ()
    {
        using var context = database.Context();

        // Der Haushalt führt „Vertrag“ unter Sonstiges — die Regel schlüge Wohnen vor.
        Art(context, "Vertrag", DocumentArea.Other);
        var id = Wartend(context, Stromtext);

        var zeile = Zeile(await Inbox(context).GetAsync(), id);

        Assert.Equal(DocumentPathService.FolderFor(DocumentArea.Other), zeile.SuggestedArea);
        Assert.NotEqual(DocumentPathService.FolderFor(DocumentArea.Housing), zeile.SuggestedArea);
    }

    /// <summary>
    /// Ohne gepflegten Typ bleibt der Bereich der Regel stehen.
    /// </summary>
    /// <remarks>
    /// Dann ist er keine Zusage mehr, sondern der Vorschlag für den Typ, den es erst anzulegen
    /// gilt — und ohne ihn stünde die Zeile ganz ohne Hinweis da.
    /// </remarks>
    [Fact]
    public async Task Ohne_gepflegten_Typ_nennt_der_Vorschlag_den_Bereich_der_Regel()
    {
        using var context = database.Context();
        Ablenkung(context);
        var id = Wartend(context, Stromtext);

        var zeile = Zeile(await Inbox(context).GetAsync(), id);

        Assert.Null(zeile.SuggestedTypeId);
        Assert.Equal(DocumentPathService.FolderFor(DocumentArea.Housing), zeile.SuggestedArea);
    }

    /// <summary>
    /// Der genannte Bereich ist der, in dem der Beleg danach wirklich liegt.
    /// </summary>
    /// <remarks>
    /// Die beiden Prüfungen darüber vergleichen eine Zusage mit einem Feld. Diese vergleicht
    /// sie mit dem <em>Ergebnis</em> — und nur das war versprochen.
    /// </remarks>
    [Fact]
    public async Task Der_genannte_Bereich_haelt_was_er_verspricht()
    {
        using var context = database.Context();
        Ablenkung(context);
        Art(context, "Vertrag", DocumentArea.Other);
        var id = Wartend(context, Stromtext);

        var dienst = Inbox(context);
        var zeile = Zeile(await dienst.GetAsync(), id);

        await dienst.AssignAsync(
            id, new AssignScanInboxRequest { DocumentTypeId = zeile.SuggestedTypeId!.Value });

        var eingang = context.ScanInbox.Single(x => x.Id == id);
        var dokument = context.Documents.Single(d => d.Id == eingang.DocumentId);

        Assert.Equal(zeile.SuggestedArea, DocumentPathService.FolderFor(dokument.Area));
    }

    // ── Der Weg, den der Knopf nimmt ───────────────────────────────────────────────────────

    /// <summary>
    /// Die genannte Kennung lässt sich eintragen — ohne Objekt, in einem Zug.
    /// </summary>
    /// <remarks>
    /// <para>Die eigentliche Prüfung dieser Datei. Dass eine Kennung <em>dasteht</em>, ist die
    /// halbe Auskunft; dass sie <em>trägt</em>, ist die ganze. Beides getrennt zu prüfen hieße,
    /// sich auf den Gleichlauf zweier Listen zu verlassen.</para>
    /// <para>Gegangen wird derselbe Weg wie am Knopf: Kennung aus dem Eingang lesen, damit
    /// zuordnen, ohne Objekt.</para>
    /// </remarks>
    [Fact]
    public async Task Die_genannte_Kennung_laesst_sich_eintragen()
    {
        using var context = database.Context();
        var daneben = Ablenkung(context);
        var art = Art(context, "Vertrag", DocumentArea.Housing);
        var id = Wartend(context, Stromtext);

        var dienst = Inbox(context);
        var zeile = Zeile(await dienst.GetAsync(), id);
        Assert.Equal(art, zeile.SuggestedTypeId);
        Assert.NotEqual(daneben, zeile.SuggestedTypeId);

        var abgelegt = await dienst.AssignAsync(
            id, new AssignScanInboxRequest { DocumentTypeId = zeile.SuggestedTypeId!.Value });

        Assert.True(abgelegt);

        var eingang = context.ScanInbox.Single(x => x.Id == id);
        Assert.NotNull(eingang.FiledAt);

        var dokument = context.Documents.Single(d => d.Id == eingang.DocumentId);
        Assert.Equal(zeile.SuggestedTypeId, dokument.DocumentTypeId);

        // Der Bereich folgt dem Typ und nicht dem, worunter der Beleg vorher lag.
        Assert.Equal(DocumentArea.Housing, dokument.Area);
    }

    /// <summary>
    /// Danach ist der Beleg aus dem Posteingang verschwunden.
    /// </summary>
    /// <remarks>
    /// Eine eigene Prüfung, weil der Knopf in einer Liste sitzt: Bliebe die Zeile stehen,
    /// drückte der Benutzer sie ein zweites Mal.
    /// </remarks>
    [Fact]
    public async Task Nach_dem_Eintragen_steht_die_Zeile_nicht_mehr_im_Eingang()
    {
        using var context = database.Context();
        var art = Art(context, "Vertrag", DocumentArea.Housing);
        var id = Wartend(context, Stromtext);

        var dienst = Inbox(context);
        Assert.Single((await dienst.GetAsync()).Items);

        await dienst.AssignAsync(id, new AssignScanInboxRequest { DocumentTypeId = art });

        var danach = await dienst.GetAsync();
        Assert.Empty(danach.Items);
        Assert.Equal(0, danach.WaitingCount);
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
