using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Die Stapelvergabe an Belegen: viele Zeilen, ein Ziel.
/// </summary>
/// <remarks>
/// <para><b>Warum es sie gibt.</b> In einer gewachsenen Ablage hängen hunderte Belege an
/// keinem Objekt, und ein großer Teil davon gehört an dasselbe — alle Handwerkerrechnungen
/// ans Haus, alle Werkstattbelege ans Auto. Einzeln wären das ebenso viele Male öffnen,
/// suchen, anhängen, zurück.</para>
/// <para><b>Die Regel, um die es hier geht.</b> Ein Stapel darf nicht halb durchgehen. Ein
/// Lauf, der dreißig Belege anfasst und bei Nummer siebzehn aufgibt, hinterlässt einen Zustand,
/// den niemand mehr auseinandersortiert — man weiß weder, welche schon hängen, noch welche
/// nicht. Deshalb: Was die ganze Vergabe unmöglich macht (ein Ziel, das es nicht gibt), bricht
/// ab, <em>bevor</em> die erste Zeile geschrieben wird. Was nur eine einzelne Zeile betrifft
/// (falscher Bereich, hängt schon dran), übergeht sie und zählt sie.</para>
/// <para>Die zweite Zahl ist deshalb kein Beiwerk: Wer zwanzig wählt und „18“ liest, muss die
/// zwei finden können.</para>
/// </remarks>
public sealed class StapelvergabeTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 25);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private DocumentService Ablage(FinanzAppDbContext context) => new(
        context,
        TestDatabase.PathService(root),
        new ObjectLabelService(context),
        clock,
        new PdfPigTextReader(),
        NullLogger<DocumentService>.Instance);

    private DocumentFolderService Faecher(FinanzAppDbContext context) => new(context, clock);

    // Auf HouseholdId und RelativePath liegt ein eindeutiger Index: Zwei Belege mit demselben
    // Pfad waeren dieselbe Datei.
    private static int naechster;

    private static int Beleg(
        FinanzAppDbContext context, DocumentArea bereich = DocumentArea.Housing,
        int? ordner = null)
    {
        var lauf = Interlocked.Increment(ref naechster);

        var beleg = new Document
        {
            Title = $"Scannen_{lauf:0000}",
            FileName = $"Scannen_{lauf:0000}.pdf",
            RelativePath = $"Sonstiges/Scannen_{lauf:0000}.pdf",
            Area = bereich,
            FolderId = ordner,
            ContentHash = Guid.NewGuid().ToString("N"),
        };

        context.Documents.Add(beleg);
        context.SaveChanges();
        return beleg.Id;
    }

    private static int Ziel(FinanzAppDbContext context, string name = "Musterwerke Strom")
    {
        var vertrag = new Contract { Name = name, Provider = "Musterhaendler" };
        context.Contracts.Add(vertrag);
        context.SaveChanges();
        return vertrag.Id;
    }

    private static int Fach(
        FinanzAppDbContext context, string name, DocumentArea bereich = DocumentArea.Housing)
    {
        var ordner = new DocumentFolder { Name = name, Area = bereich };
        context.DocumentFolders.Add(ordner);
        context.SaveChanges();
        return ordner.Id;
    }

    private static BatchLinkDocumentsRequest AnObjekt(IReadOnlyList<int> belege, int ziel)
        => new()
        {
            DocumentIds = belege,
            TargetType = LinkTargetType.Contract,
            TargetId = ziel,
        };

    private int Haengt(int beleg, int ziel)
    {
        using var context = database.Context();

        return context.DocumentLinks.Count(
            l => l.DocumentId == beleg
                && l.TargetType == LinkTargetType.Contract && l.TargetId == ziel);
    }

    private int LinksGesamt()
    {
        using var context = database.Context();
        return context.DocumentLinks.Count();
    }

    private int? LiegtIn(int beleg)
    {
        using var context = database.Context();
        return context.Documents.Single(d => d.Id == beleg).FolderId;
    }

    // ── Belege an ein Objekt ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task Mehrere_Belege_haengen_danach_am_selben_Objekt()
    {
        int a, b, c, ziel;

        using (var context = database.Context())
        {
            (a, b, c, ziel) = (Beleg(context), Beleg(context), Beleg(context), Ziel(context));
        }

        BatchDocumentResultDto fund;

        using (var context = database.Context())
        {
            fund = await Ablage(context).LinkBatchAsync(AnObjekt([a, b, c], ziel));
        }

        Assert.Equal(3, fund.Changed);
        Assert.Equal(0, fund.Skipped);
        Assert.Equal(1, Haengt(a, ziel));
        Assert.Equal(1, Haengt(b, ziel));
        Assert.Equal(1, Haengt(c, ziel));
    }

    /// <summary>
    /// Ein Beleg, der schon daran hängt, bekommt keinen zweiten Eintrag.
    /// </summary>
    /// <remarks>
    /// Zwei gleiche Verknüpfungen wären keine Verknüpfung mehr, sondern eine Doppelzeile am
    /// Objekt, die später niemand erklären kann. Und sie zählt als übergangen, nicht als
    /// erledigt: Die Meldung soll nicht mehr versprechen, als geschehen ist.
    /// </remarks>
    [Fact]
    public async Task Was_schon_daran_haengt_bekommt_keinen_zweiten_Eintrag()
    {
        int a, b, ziel;

        using (var context = database.Context())
        {
            (a, b, ziel) = (Beleg(context), Beleg(context), Ziel(context));
            await Ablage(context).LinkAsync(a, LinkTargetType.Contract, ziel);
        }

        BatchDocumentResultDto fund;

        using (var context = database.Context())
        {
            fund = await Ablage(context).LinkBatchAsync(AnObjekt([a, b], ziel));
        }

        Assert.Equal(1, fund.Changed);
        Assert.Equal(1, fund.Skipped);
        Assert.Equal(1, Haengt(a, ziel));
        Assert.Equal(1, Haengt(b, ziel));
        Assert.Contains("hing schon daran", fund.Message);
    }

    /// <summary>
    /// Ein Ziel, das es nicht gibt, schreibt keine einzige Zeile.
    /// </summary>
    /// <remarks>
    /// Die teuerste Stelle. Ein Lauf, der die Hälfte anhängt und dann abbricht, ist schlimmer
    /// als einer, der gar nichts tut — beim zweiten weiß man, wo man steht.
    /// </remarks>
    [Fact]
    public async Task Ein_Ziel_das_es_nicht_gibt_schreibt_gar_nichts()
    {
        int a, b;

        using (var context = database.Context())
        {
            (a, b) = (Beleg(context), Beleg(context));
        }

        using (var context = database.Context())
        {
            await Assert.ThrowsAsync<ArgumentException>(
                () => Ablage(context).LinkBatchAsync(AnObjekt([a, b], 9999)));
        }

        Assert.Equal(0, LinksGesamt());
    }

    [Fact]
    public async Task Eine_Nummer_ohne_Beleg_zaehlt_als_nicht_gefunden()
    {
        int a, ziel;

        using (var context = database.Context())
        {
            (a, ziel) = (Beleg(context), Ziel(context));
        }

        BatchDocumentResultDto fund;

        using (var context = database.Context())
        {
            fund = await Ablage(context).LinkBatchAsync(AnObjekt([a, 9999], ziel));
        }

        Assert.Equal(1, fund.Changed);
        Assert.Equal(1, fund.Skipped);
        Assert.Contains("nicht gefunden", fund.Message);
        Assert.Equal(1, LinksGesamt());
    }

    /// <summary>
    /// Dieselbe Nummer zweimal in der Auswahl hängt einmal — und meldet keinen Verlust.
    /// </summary>
    /// <remarks>
    /// Die Verknüpfung allein verträgt die Doppelung: Die Abfrage liefert jeden Beleg ohnehin
    /// nur einmal. Die <em>Meldung</em> verträgt sie nicht. Sie rechnet „gewählt minus
    /// gefunden“, und ohne Entdopplung stünde bei drei gleichen Nummern „2 nicht gefunden“ —
    /// eine Zahl, die jemanden auf die Suche nach zwei Belegen schickt, die es nie gab.
    /// Darum sieht diese Prüfung auf beides.
    /// </remarks>
    [Fact]
    public async Task Dieselbe_Nummer_zweimal_haengt_nur_einmal()
    {
        int a, ziel;

        using (var context = database.Context())
        {
            (a, ziel) = (Beleg(context), Ziel(context));
        }

        BatchDocumentResultDto fund;

        using (var context = database.Context())
        {
            fund = await Ablage(context).LinkBatchAsync(AnObjekt([a, a, a], ziel));
        }

        Assert.Equal(1, fund.Changed);
        Assert.Equal(0, fund.Skipped);
        Assert.DoesNotContain("nicht gefunden", fund.Message);
        Assert.Equal(1, Haengt(a, ziel));
    }

    /// <summary>
    /// Ein Beleg, der nicht gewählt war, bleibt unberührt.
    /// </summary>
    /// <remarks>
    /// Die Gegenprobe zur Vergabe selbst. Eine Bedingung, die versehentlich alle Belege trifft,
    /// liefert für die gewählten dasselbe richtige Ergebnis — nur eben auch für alle anderen.
    /// Ohne diese Zeile fiele das in keiner der Prüfungen darüber auf.
    /// </remarks>
    [Fact]
    public async Task Ein_nicht_gewaehlter_Beleg_bleibt_unberuehrt()
    {
        int a, daneben, ziel;

        using (var context = database.Context())
        {
            (a, daneben, ziel) = (Beleg(context), Beleg(context), Ziel(context));
        }

        using (var context = database.Context())
        {
            await Ablage(context).LinkBatchAsync(AnObjekt([a], ziel));
        }

        Assert.Equal(1, Haengt(a, ziel));
        Assert.Equal(0, Haengt(daneben, ziel));
        Assert.Equal(1, LinksGesamt());
    }

    [Fact]
    public async Task Die_Meldung_nennt_das_Objekt_beim_Namen()
    {
        int a, ziel;

        using (var context = database.Context())
        {
            a = Beleg(context);
            ziel = Ziel(context, "Musterwerke Waerme");
        }

        BatchDocumentResultDto fund;

        using (var context = database.Context())
        {
            fund = await Ablage(context).LinkBatchAsync(AnObjekt([a], ziel));
        }

        Assert.Contains("Musterwerke Waerme", fund.Message);
    }

    // ── Belege in einen Ordner ────────────────────────────────────────────────────────────

    [Fact]
    public async Task Mehrere_Belege_liegen_danach_im_selben_Ordner()
    {
        int a, b, fach;

        using (var context = database.Context())
        {
            (a, b, fach) = (Beleg(context), Beleg(context), Fach(context, "Nebenkosten"));
        }

        BatchDocumentResultDto fund;

        using (var context = database.Context())
        {
            fund = await Faecher(context).SetDocumentFolderBatchAsync(
                new BatchFolderDocumentsRequest { DocumentIds = [a, b], FolderId = fach });
        }

        Assert.Equal(2, fund.Changed);
        Assert.Equal(fach, LiegtIn(a));
        Assert.Equal(fach, LiegtIn(b));
        Assert.Contains("Nebenkosten", fund.Message);
    }

    /// <summary>
    /// Ein Beleg aus einem anderen Bereich bleibt liegen — die anderen gehen trotzdem durch.
    /// </summary>
    /// <remarks>
    /// Am einzelnen Beleg wirft dieselbe Regel; hier darf sie das nicht. Bei dreißig gewählten
    /// Zeilen soll nicht eine einzige aus einem fremden Bereich die neunundzwanzig anderen
    /// verhindern. Der Bereich steht in der Meldung, sonst sucht man die Übergangenen blind.
    /// </remarks>
    [Fact]
    public async Task Ein_Beleg_aus_einem_fremden_Bereich_haelt_die_anderen_nicht_auf()
    {
        int wohnen, gesundheit, fach;

        using (var context = database.Context())
        {
            wohnen = Beleg(context, DocumentArea.Housing);
            gesundheit = Beleg(context, DocumentArea.Health);
            fach = Fach(context, "Nebenkosten", DocumentArea.Housing);
        }

        BatchDocumentResultDto fund;

        using (var context = database.Context())
        {
            fund = await Faecher(context).SetDocumentFolderBatchAsync(
                new BatchFolderDocumentsRequest
                {
                    DocumentIds = [wohnen, gesundheit],
                    FolderId = fach,
                });
        }

        Assert.Equal(1, fund.Changed);
        Assert.Equal(1, fund.Skipped);
        Assert.Equal(fach, LiegtIn(wohnen));
        Assert.Null(LiegtIn(gesundheit));
        Assert.Contains("anderen Bereich", fund.Message);
    }

    [Fact]
    public async Task Ohne_Ordner_kommen_sie_in_den_Bereich_zurueck()
    {
        int a, b, fach;

        using (var context = database.Context())
        {
            fach = Fach(context, "Nebenkosten");
            a = Beleg(context, DocumentArea.Housing, fach);
            b = Beleg(context, DocumentArea.Housing, fach);
        }

        BatchDocumentResultDto fund;

        using (var context = database.Context())
        {
            fund = await Faecher(context).SetDocumentFolderBatchAsync(
                new BatchFolderDocumentsRequest { DocumentIds = [a, b], FolderId = null });
        }

        Assert.Equal(2, fund.Changed);
        Assert.Null(LiegtIn(a));
        Assert.Null(LiegtIn(b));
        Assert.Contains("herausgenommen", fund.Message);
    }

    /// <summary>
    /// Ein Ordner, den es nicht gibt, bewegt keinen einzigen Beleg.
    /// </summary>
    [Fact]
    public async Task Einen_Ordner_den_es_nicht_gibt_weist_er_ab()
    {
        int a, b;

        using (var context = database.Context())
        {
            (a, b) = (Beleg(context), Beleg(context));
        }

        using (var context = database.Context())
        {
            await Assert.ThrowsAsync<RuleViolationException>(
                () => Faecher(context).SetDocumentFolderBatchAsync(
                    new BatchFolderDocumentsRequest { DocumentIds = [a, b], FolderId = 9999 }));
        }

        Assert.Null(LiegtIn(a));
        Assert.Null(LiegtIn(b));
    }

    [Fact]
    public async Task Was_schon_darin_liegt_zaehlt_nicht_als_bewegt()
    {
        int drin, draussen, fach;

        using (var context = database.Context())
        {
            fach = Fach(context, "Nebenkosten");
            drin = Beleg(context, DocumentArea.Housing, fach);
            draussen = Beleg(context, DocumentArea.Housing);
        }

        BatchDocumentResultDto fund;

        using (var context = database.Context())
        {
            fund = await Faecher(context).SetDocumentFolderBatchAsync(
                new BatchFolderDocumentsRequest
                {
                    DocumentIds = [drin, draussen],
                    FolderId = fach,
                });
        }

        Assert.Equal(1, fund.Changed);
        Assert.Equal(fach, LiegtIn(drin));
        Assert.Equal(fach, LiegtIn(draussen));
    }

    [Fact]
    public async Task Ein_nicht_gewaehlter_Beleg_bleibt_auch_hier_liegen()
    {
        int a, daneben, fach;

        using (var context = database.Context())
        {
            fach = Fach(context, "Nebenkosten");
            a = Beleg(context, DocumentArea.Housing);
            daneben = Beleg(context, DocumentArea.Housing);
        }

        using (var context = database.Context())
        {
            await Faecher(context).SetDocumentFolderBatchAsync(
                new BatchFolderDocumentsRequest { DocumentIds = [a], FolderId = fach });
        }

        Assert.Equal(fach, LiegtIn(a));
        Assert.Null(LiegtIn(daneben));
    }

    // ── Belege wegwerfen ──────────────────────────────────────────────────────────────────

    /// <summary>Was gewählt war, ist weg. Was nicht gewählt war, liegt noch da.</summary>
    [Fact]
    public async Task Die_gewaehlten_Belege_sind_danach_weg_und_die_uebrigen_nicht()
    {
        int a, b, daneben;

        using (var context = database.Context())
        {
            (a, b, daneben) = (Beleg(context), Beleg(context), Beleg(context));
        }

        BatchDocumentResultDto fund;

        using (var context = database.Context())
        {
            fund = await Ablage(context).DeleteBatchAsync(
                new BatchDeleteDocumentsRequest { DocumentIds = [a, b] });
        }

        Assert.Equal(2, fund.Changed);
        Assert.Equal(0, fund.Skipped);

        using (var context = database.Context())
        {
            Assert.False(context.Documents.Any(d => d.Id == a));
            Assert.False(context.Documents.Any(d => d.Id == b));
            Assert.True(context.Documents.Any(d => d.Id == daneben));
        }
    }

    /// <summary>
    /// Die Datei bleibt liegen — und das ist nicht nebensächlich.
    /// </summary>
    /// <remarks>
    /// <para>Genau das verspricht die Maske vor dem zweiten Tipp: „Nur die Einträge
    /// verschwinden — die Dateien bleiben im Dokumentordner liegen.“ Beim einzelnen Löschen
    /// stimmt das seit jeher; beim Stapel wäre der Bruch dieses Versprechens der teuerste
    /// Fehlgriff der ganzen Anwendung, weil er auf einen Schlag Dutzende Blätter nähme.</para>
    /// <para>Ein Dienst, der die Datei mitnähme, ist eine Zeile Arbeit. Diese Prüfung ist
    /// das, was zwischen ihr und dem Bestand steht.</para>
    /// </remarks>
    [Fact]
    public async Task Die_Datei_bleibt_liegen()
    {
        int beleg;
        string pfad;

        using (var context = database.Context())
        {
            beleg = Beleg(context);
            pfad = Path.Combine(
                root, context.Documents.Single(d => d.Id == beleg).RelativePath);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(pfad)!);
        await File.WriteAllTextAsync(pfad, "Ein Blatt.");

        using (var context = database.Context())
        {
            await Ablage(context).DeleteBatchAsync(
                new BatchDeleteDocumentsRequest { DocumentIds = [beleg] });
        }

        Assert.True(File.Exists(pfad), $"Die Datei ist weg: {pfad}");
    }

    /// <summary>
    /// Die Verknüpfungen fallen mit — und die Meldung sagt, wie viele.
    /// </summary>
    /// <remarks>
    /// Das Löschen fasst damit etwas an, das <em>außerhalb</em> der Belegliste steht: Am
    /// Vertrag hängt hinterher ein Beleg weniger. Wer das erst Wochen später bemerkt, sucht
    /// an der falschen Stelle.
    /// </remarks>
    [Fact]
    public async Task Die_Verknuepfungen_fallen_mit_und_stehen_in_der_Meldung()
    {
        int a, b, ziel;

        using (var context = database.Context())
        {
            (a, b, ziel) = (Beleg(context), Beleg(context), Ziel(context));
            await Ablage(context).LinkAsync(a, LinkTargetType.Contract, ziel);
            await Ablage(context).LinkAsync(b, LinkTargetType.Contract, ziel);
        }

        Assert.Equal(2, LinksGesamt());

        BatchDocumentResultDto fund;

        using (var context = database.Context())
        {
            fund = await Ablage(context).DeleteBatchAsync(
                new BatchDeleteDocumentsRequest { DocumentIds = [a, b] });
        }

        Assert.Equal(0, LinksGesamt());
        Assert.Contains("2 Verknüpfungen", fund.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Eine Nummer ohne Beleg zählt als nicht gefunden und hält den Lauf nicht auf.
    /// </summary>
    /// <remarks>
    /// Die Maske schickt, was gewählt war; zwischen Wählen und Drücken kann anderswo etwas
    /// gelöscht worden sein. Ein Abbruch darüber ließe den ganzen Stapel stehen — und die
    /// zweite Zahl ist dafür da, dass niemand die Lücke übersieht.
    /// </remarks>
    [Fact]
    public async Task Eine_Nummer_ohne_Beleg_haelt_das_Wegwerfen_nicht_auf()
    {
        int a;

        using (var context = database.Context())
        {
            a = Beleg(context);
        }

        BatchDocumentResultDto fund;

        using (var context = database.Context())
        {
            fund = await Ablage(context).DeleteBatchAsync(
                new BatchDeleteDocumentsRequest { DocumentIds = [a, 9999] });
        }

        Assert.Equal(1, fund.Changed);
        Assert.Equal(1, fund.Skipped);
        Assert.Contains("nicht gefunden", fund.Message, StringComparison.Ordinal);
    }

    /// <summary>Dieselbe Nummer zweimal löscht einmal und zählt einmal.</summary>
    /// <remarks>
    /// Sonst meldete der Lauf mehr Belege, als es je gab — und die zweite Nummer fiele
    /// obendrein als „nicht gefunden“ an, weil der Eintrag beim zweiten Blick schon weg ist.
    /// </remarks>
    [Fact]
    public async Task Dieselbe_Nummer_zweimal_zaehlt_einmal()
    {
        int a;

        using (var context = database.Context())
        {
            a = Beleg(context);
        }

        BatchDocumentResultDto fund;

        using (var context = database.Context())
        {
            fund = await Ablage(context).DeleteBatchAsync(
                new BatchDeleteDocumentsRequest { DocumentIds = [a, a] });
        }

        Assert.Equal(1, fund.Changed);
        Assert.Equal(0, fund.Skipped);
    }

    // ── Die Art im Stapel ─────────────────────────────────────────────────────

    /// <summary>Eine Art im Stapel setzt zugleich den Bereich.</summary>
    /// <remarks>
    /// Die Art bestimmt, wo ein Beleg liegt. Bliebe der Bereich stehen, säße der Eintrag
    /// unter der neuen Art und die Datei weiter im alten Ordner — wer im Dateimanager
    /// sucht, süchte am falschen Platz.
    /// </remarks>
    [Fact]
    public async Task Eine_Art_im_Stapel_zieht_den_Bereich_nach()
    {
        int a, b, art;
        using (var context = database.Context())
        {
            a = Beleg(context, DocumentArea.Other);
            b = Beleg(context, DocumentArea.Other);
            art = Art(context, "Stromrechnung", DocumentArea.Housing);
        }

        using (var context = database.Context())
        {
            var fund = await Ablage(context).SetTypeBatchAsync(MitArt([a, b], art));
            Assert.Equal(2, fund.Changed);
        }

        using (var context = database.Context())
        {
            foreach (var id in new[] { a, b })
            {
                var beleg = context.Documents.Single(d => d.Id == id);
                Assert.Equal(art, beleg.DocumentTypeId);
                Assert.Equal(DocumentArea.Housing, beleg.Area);
            }
        }
    }

    /// <summary>Die Meldung nennt, wie viele vorher eine andere Art trugen.</summary>
    /// <remarks>
    /// Das ist die Folge, und sie lässt sich nur hinterher sagen: Wer zwanzig Zeilen
    /// ankreuzt, weiß nicht, welche davon schon beschriftet waren.
    /// </remarks>
    [Fact]
    public async Task Die_Meldung_nennt_die_ueberschriebenen()
    {
        int a, b, alt, neu;
        using (var context = database.Context())
        {
            a = Beleg(context);
            b = Beleg(context);
            alt = Art(context, "Lieferschein", DocumentArea.Housing);
            neu = Art(context, "Rechnung", DocumentArea.Housing);
            context.Documents.Single(d => d.Id == a).DocumentTypeId = alt;
            context.SaveChanges();
        }

        using var ctx = database.Context();
        var fund = await Ablage(ctx).SetTypeBatchAsync(MitArt([a, b], neu));

        Assert.Equal(2, fund.Changed);
        Assert.Contains("trug vorher eine andere Art", fund.Message, StringComparison.Ordinal);
    }

    /// <summary>Wer die Art schon trägt, wird nicht noch einmal angefasst.</summary>
    [Fact]
    public async Task Wer_die_Art_schon_traegt_bleibt_unberuehrt()
    {
        int a, art;
        using (var context = database.Context())
        {
            a = Beleg(context);
            art = Art(context, "Rechnung", DocumentArea.Housing);
            context.Documents.Single(d => d.Id == a).DocumentTypeId = art;
            context.SaveChanges();
        }

        using var ctx = database.Context();
        var fund = await Ablage(ctx).SetTypeBatchAsync(MitArt([a], art));

        Assert.Equal(0, fund.Changed);
        Assert.Equal(1, fund.Skipped);
    }

    /// <summary>
    /// Eine Art, die es nicht gibt, bricht ab — bevor die erste Zeile geschrieben ist.
    /// </summary>
    /// <remarks>
    /// Dieselbe Regel wie beim Objekt: Was die ganze Vergabe unmöglich macht, scheitert
    /// vorn. Ein Lauf, der auf halber Strecke aufgibt, hinterlässt einen Zustand, den
    /// niemand mehr auseinandersortiert.
    /// </remarks>
    [Fact]
    public async Task Eine_unbekannte_Art_bricht_vorn_ab()
    {
        int a;
        using (var context = database.Context()) { a = Beleg(context); }

        using var ctx = database.Context();
        await Assert.ThrowsAsync<ArgumentException>(
            () => Ablage(ctx).SetTypeBatchAsync(MitArt([a], 99_999)));

        Assert.Null(ctx.Documents.Single(d => d.Id == a).DocumentTypeId);
    }

    /// <summary>Eine Nummer, die es nicht gibt, zählt als nicht gefunden.</summary>
    [Fact]
    public async Task Eine_fremde_Nummer_zaehlt_als_nicht_gefunden()
    {
        int a, art;
        using (var context = database.Context())
        {
            a = Beleg(context);
            art = Art(context, "Rechnung", DocumentArea.Housing);
        }

        using var ctx = database.Context();
        var fund = await Ablage(ctx).SetTypeBatchAsync(MitArt([a, 99_999], art));

        Assert.Equal(1, fund.Changed);
        Assert.Contains("nicht gefunden", fund.Message, StringComparison.Ordinal);
    }

    /// <summary>Dieselbe Nummer zweimal ist ein Beleg — auch bei der Art.</summary>
    [Fact]
    public async Task Dieselbe_Nummer_zweimal_bekommt_die_Art_einmal()
    {
        int a, art;
        using (var context = database.Context())
        {
            a = Beleg(context);
            art = Art(context, "Rechnung", DocumentArea.Housing);
        }

        using var ctx = database.Context();
        var fund = await Ablage(ctx).SetTypeBatchAsync(MitArt([a, a], art));

        Assert.Equal(1, fund.Changed);
        Assert.Equal(0, fund.Skipped);
    }

    private static int Art(FinanzAppDbContext context, string name, DocumentArea bereich)
    {
        var art = new DocumentType { Name = name, Area = bereich };
        context.DocumentTypes.Add(art);
        context.SaveChanges();
        return art.Id;
    }

    private static BatchTypeDocumentsRequest MitArt(IReadOnlyList<int> belege, int art)
        => new() { DocumentIds = belege, DocumentTypeId = art };

    public void Dispose()
    {
        database.Dispose();

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
