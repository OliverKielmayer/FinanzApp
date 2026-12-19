using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Client.Components;
using FinanzApp.Client.Pages;
using Microsoft.Extensions.Logging.Abstractions;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Tests;

/// <summary>
/// Ordner, die jemand selbst anlegt — und was dabei nicht passieren darf.
/// </summary>
/// <remarks>
/// <para>Die Anwendung kennt acht Bereiche, und auf der Platte liegen die Dateien in Ordnern,
/// die so heißen. Eine Ebene tiefer gab es schon etwas, aber nur, weil eine Regel es beim
/// Ablegen anlegte. Wem die acht Fächer nicht reichten, der hatte keine Antwort.</para>
/// <para><b>Kein Blatt wird bewegt.</b> Ein Ordner ist eine Sortierung in der Anwendung; die
/// Datei bleibt auf der Platte liegen. Darum prüft hier nichts einen Pfad — es gibt keinen,
/// der sich ändern dürfte.</para>
/// </remarks>
public sealed class AblageordnerTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 19);

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private DocumentFolderService Dienst(FinanzAppDbContext context) => new(context, clock);

    private DocumentService Ablage(FinanzAppDbContext context) => new(
        context,
        TestDatabase.PathService(root),
        new ObjectLabelService(context),
        clock,
        new PdfPigTextReader(),
        NullLogger<DocumentService>.Instance);

    // Jeder Beleg bekommt seinen eigenen Pfad: Auf HouseholdId und RelativePath liegt ein
    // eindeutiger Index -- zwei Belege mit demselben Pfad waeren dieselbe Datei.
    private static int naechster;

    private static int Beleg(FinanzAppDbContext context, DocumentArea bereich, int? ordner = null)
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

    // ── Anlegen ───────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Ein_Ordner_entsteht_im_Bereich()
    {
        using var context = database.Context();

        var ordner = await Dienst(context).CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing,
            Name = "Nebenkosten",
        });

        Assert.Equal("Nebenkosten", ordner.Name);
        Assert.Equal(DocumentArea.Housing, ordner.Area);
        Assert.Null(ordner.ParentId);
        Assert.Equal(0, ordner.DocumentCount);
        Assert.False(ordner.HasChildren);
    }

    /// <summary>Der Name verliert seinen Leerraum, bevor er in die Ablage geht.</summary>
    [Theory]
    [InlineData("  Nebenkosten  ", "Nebenkosten")]
    [InlineData("\tStrom\n", "Strom")]
    public async Task Der_Name_wird_geglaettet(string getippt, string erwartet)
    {
        using var context = database.Context();

        var ordner = await Dienst(context).CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing,
            Name = getippt,
        });

        Assert.Equal(erwartet, ordner.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Ohne_Namen_entsteht_kein_Ordner(string leer)
    {
        using var context = database.Context();

        await Assert.ThrowsAsync<RuleViolationException>(
            () => Dienst(context).CreateAsync(new CreateDocumentFolderRequest
            {
                Area = DocumentArea.Housing,
                Name = leer,
            }));
    }

    /// <summary>Ein Schrägstrich sieht nach zwei Ebenen aus und ist keine.</summary>
    [Theory]
    [InlineData("Wohnen/Strom")]
    [InlineData("Wohnen\\Strom")]
    public async Task Ein_Trennzeichen_im_Namen_wird_abgewiesen(string name)
    {
        using var context = database.Context();

        await Assert.ThrowsAsync<RuleViolationException>(
            () => Dienst(context).CreateAsync(new CreateDocumentFolderRequest
            {
                Area = DocumentArea.Housing,
                Name = name,
            }));
    }

    [Fact]
    public async Task Ein_zu_langer_Name_wird_abgewiesen()
    {
        using var context = database.Context();

        await Assert.ThrowsAsync<RuleViolationException>(
            () => Dienst(context).CreateAsync(new CreateDocumentFolderRequest
            {
                Area = DocumentArea.Housing,
                Name = new string('x', DocumentFolderService.MaximaleNamenslaenge + 1),
            }));
    }

    /// <summary>Zwei gleichnamige Geschwister wären zwei Schilder mit demselben Wort.</summary>
    [Fact]
    public async Task Derselbe_Name_daneben_wird_abgewiesen()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing,
            Name = "Nebenkosten",
        });

        await Assert.ThrowsAsync<RuleViolationException>(
            () => dienst.CreateAsync(new CreateDocumentFolderRequest
            {
                Area = DocumentArea.Housing,
                Name = "Nebenkosten",
            }));
    }

    /// <summary>Groß und klein ist dasselbe Fach.</summary>
    [Fact]
    public async Task Gross_und_klein_sind_dasselbe_Fach()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing,
            Name = "Nebenkosten",
        });

        await Assert.ThrowsAsync<RuleViolationException>(
            () => dienst.CreateAsync(new CreateDocumentFolderRequest
            {
                Area = DocumentArea.Housing,
                Name = "nebenkosten",
            }));
    }

    /// <summary>Derselbe Name in einem anderen Bereich ist eine andere Sache.</summary>
    /// <remarks>
    /// „Verträge" unter Wohnen und „Verträge" unter Arbeit sind zwei Fächer, keine Dublette.
    /// Wer hier zu streng prüft, macht aus einer Ablage eine einzige Namensliste.
    /// </remarks>
    [Fact]
    public async Task Derselbe_Name_in_einem_anderen_Bereich_geht()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing,
            Name = "Verträge",
        });

        var zweiter = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Work,
            Name = "Verträge",
        });

        Assert.Equal(DocumentArea.Work, zweiter.Area);
    }

    /// <summary>Derselbe Name unter einem anderen Ordner ist ebenfalls eine andere Sache.</summary>
    [Fact]
    public async Task Derselbe_Name_unter_anderen_Eltern_geht()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        var a = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Finance,
            Name = "Sparkasse",
        });

        var b = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Finance,
            Name = "Raiffeisenbank",
        });

        await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Finance, ParentId = a.Id, Name = "Auszüge",
        });

        var zweiter = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Finance, ParentId = b.Id, Name = "Auszüge",
        });

        Assert.Equal(b.Id, zweiter.ParentId);
    }

    // ── Der Bereich ───────────────────────────────────────────────────────────────────────

    /// <summary>Der Bereich kommt vom Ordner darüber und nicht aus dem Antrag.</summary>
    [Fact]
    public async Task Ein_Unterordner_wechselt_den_Bereich_nicht()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        var oben = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing,
            Name = "Nebenkosten",
        });

        await Assert.ThrowsAsync<RuleViolationException>(
            () => dienst.CreateAsync(new CreateDocumentFolderRequest
            {
                Area = DocumentArea.Work, ParentId = oben.Id, Name = "Strom",
            }));
    }

    [Fact]
    public async Task Ohne_den_Ordner_darueber_entsteht_nichts()
    {
        using var context = database.Context();

        await Assert.ThrowsAsync<RuleViolationException>(
            () => Dienst(context).CreateAsync(new CreateDocumentFolderRequest
            {
                Area = DocumentArea.Housing, ParentId = 4711, Name = "Strom",
            }));
    }

    // ── Die Tiefe ─────────────────────────────────────────────────────────────────────────

    /// <summary>So tief wie erlaubt geht noch.</summary>
    [Fact]
    public async Task Bis_zur_Grenze_geht_es()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        int? oben = null;

        for (var ebene = 1; ebene <= DocumentFolderService.MaximaleTiefe; ebene++)
        {
            var ordner = await dienst.CreateAsync(new CreateDocumentFolderRequest
            {
                Area = DocumentArea.Housing, ParentId = oben, Name = $"Ebene {ebene}",
            });

            oben = ordner.Id;
        }

        Assert.Equal(
            DocumentFolderService.MaximaleTiefe,
            (await dienst.ListAsync(DocumentArea.Housing)).Count);
    }

    /// <summary>Eine Ebene weiter nicht mehr.</summary>
    [Fact]
    public async Task Eine_Ebene_zu_tief_wird_abgewiesen()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        int? oben = null;

        for (var ebene = 1; ebene <= DocumentFolderService.MaximaleTiefe; ebene++)
        {
            var ordner = await dienst.CreateAsync(new CreateDocumentFolderRequest
            {
                Area = DocumentArea.Housing, ParentId = oben, Name = $"Ebene {ebene}",
            });

            oben = ordner.Id;
        }

        await Assert.ThrowsAsync<RuleViolationException>(
            () => dienst.CreateAsync(new CreateDocumentFolderRequest
            {
                Area = DocumentArea.Housing, ParentId = oben, Name = "Zu tief",
            }));
    }

    // ── Umbenennen ────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Ein_Ordner_laesst_sich_umbenennen()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        var ordner = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Nebenkosten",
        });

        Assert.True(await dienst.RenameAsync(ordner.Id, "  Betriebskosten "));

        Assert.Equal(
            "Betriebskosten",
            (await dienst.ListAsync(DocumentArea.Housing)).Single().Name);
    }

    /// <summary>Beim Umbenennen stört der eigene Name nicht.</summary>
    /// <remarks>
    /// Ohne die Ausnahme fände die Prüfung den Ordner selbst und wiese ab — wer nur die
    /// Großschreibung ändern will, käme nie durch.
    /// </remarks>
    [Fact]
    public async Task Der_eigene_Name_steht_dem_Umbenennen_nicht_im_Weg()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        var ordner = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "nebenkosten",
        });

        Assert.True(await dienst.RenameAsync(ordner.Id, "Nebenkosten"));
    }

    [Fact]
    public async Task Ein_belegter_Name_wird_beim_Umbenennen_abgewiesen()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Nebenkosten",
        });

        var zweiter = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Strom",
        });

        await Assert.ThrowsAsync<RuleViolationException>(
            () => dienst.RenameAsync(zweiter.Id, "Nebenkosten"));
    }

    [Fact]
    public async Task Ohne_Ordner_wird_nichts_umbenannt()
    {
        using var context = database.Context();
        Assert.False(await Dienst(context).RenameAsync(4711, "Egal"));
    }

    // ── Verschieben ───────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Ein_Ordner_laesst_sich_einhaengen()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        var oben = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Nebenkosten",
        });

        var unten = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Strom",
        });

        Assert.True(await dienst.MoveAsync(unten.Id, oben.Id));

        var liste = await dienst.ListAsync(DocumentArea.Housing);
        Assert.Equal(oben.Id, liste.Single(f => f.Id == unten.Id).ParentId);
        Assert.True(liste.Single(f => f.Id == oben.Id).HasChildren);
    }

    /// <summary>Ein Ordner kann nicht in sich selbst liegen.</summary>
    [Fact]
    public async Task In_sich_selbst_geht_nicht()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        var ordner = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Nebenkosten",
        });

        await Assert.ThrowsAsync<RuleViolationException>(
            () => dienst.MoveAsync(ordner.Id, ordner.Id));
    }

    /// <summary>Und auch nicht in etwas, das in ihm liegt.</summary>
    /// <remarks>
    /// Der Ring. Ohne diese Probe hinge ein Ast an sich selbst: Er verschwände aus jeder
    /// Ansicht, die beim Bereich beginnt, und keine Abfrage meldete einen Fehler.
    /// </remarks>
    [Fact]
    public async Task In_den_eigenen_Unterordner_geht_nicht()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        var oben = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Nebenkosten",
        });

        var unten = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, ParentId = oben.Id, Name = "Strom",
        });

        await Assert.ThrowsAsync<RuleViolationException>(
            () => dienst.MoveAsync(oben.Id, unten.Id));
    }

    [Fact]
    public async Task In_einen_anderen_Bereich_geht_nicht()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        var wohnen = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Nebenkosten",
        });

        var arbeit = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Work, Name = "Gehalt",
        });

        await Assert.ThrowsAsync<RuleViolationException>(
            () => dienst.MoveAsync(wohnen.Id, arbeit.Id));
    }

    /// <summary>Beim Verschieben zählt, was am Ordner hängt — nicht nur er selbst.</summary>
    /// <remarks>
    /// Ein Ordner mit zwei Ebenen darunter passt nicht mehr in die vorletzte. Wer nur den
    /// Ordner misst, lässt die Ablage tiefer werden, als sie sein darf.
    /// </remarks>
    [Fact]
    public async Task Was_darunter_haengt_zaehlt_mit()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        // Ein Ast mit der vollen Hoehe.
        int? lauf = null;
        var ast = new List<int>();

        for (var ebene = 1; ebene <= DocumentFolderService.MaximaleTiefe - 1; ebene++)
        {
            var o = await dienst.CreateAsync(new CreateDocumentFolderRequest
            {
                Area = DocumentArea.Housing, ParentId = lauf, Name = $"Ast {ebene}",
            });

            ast.Add(o.Id);
            lauf = o.Id;
        }

        // Und ein Ziel auf der zweiten Ebene.
        var ziel = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Ziel",
        });

        var tiefer = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, ParentId = ziel.Id, Name = "Tiefer",
        });

        await Assert.ThrowsAsync<RuleViolationException>(() => dienst.MoveAsync(ast[0], tiefer.Id));
    }

    [Fact]
    public async Task Ohne_Ordner_wird_nichts_verschoben()
    {
        using var context = database.Context();
        Assert.False(await Dienst(context).MoveAsync(4711, null));
    }

    // ── Wegnehmen ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Ein_leerer_Ordner_laesst_sich_wegnehmen()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        var ordner = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Nebenkosten",
        });

        Assert.True(await dienst.DeleteAsync(ordner.Id));
        Assert.Empty(await dienst.ListAsync(DocumentArea.Housing));
    }

    /// <summary>Einer mit Belegen nicht.</summary>
    /// <remarks>
    /// Abweisen und nicht mitnehmen: Wer „weg mit dem Ordner" meint, bekäme sonst „und auch
    /// mit der Ordnung darin".
    /// </remarks>
    [Fact]
    public async Task Ein_Ordner_mit_Belegen_bleibt_stehen()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        var ordner = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Nebenkosten",
        });

        Beleg(context, DocumentArea.Housing, ordner.Id);

        await Assert.ThrowsAsync<RuleViolationException>(() => dienst.DeleteAsync(ordner.Id));
        Assert.Single(await dienst.ListAsync(DocumentArea.Housing));
    }

    [Fact]
    public async Task Ein_Ordner_mit_Unterordnern_bleibt_stehen()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        var oben = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Nebenkosten",
        });

        await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, ParentId = oben.Id, Name = "Strom",
        });

        await Assert.ThrowsAsync<RuleViolationException>(() => dienst.DeleteAsync(oben.Id));
    }

    [Fact]
    public async Task Ohne_Ordner_wird_nichts_weggenommen()
    {
        using var context = database.Context();
        Assert.False(await Dienst(context).DeleteAsync(4711));
    }

    /// <summary>Die Beanstandung sagt, was drinliegt.</summary>
    [Theory]
    [InlineData(1, 0, "darin ein Beleg")]
    [InlineData(3, 0, "darin 3 Belege")]
    [InlineData(0, 1, "darin ein Ordner")]
    [InlineData(0, 2, "darin 2 Ordner")]
    [InlineData(2, 1, "darin 2 Belege und ein Ordner")]
    [InlineData(0, 0, "er ist leer")]
    public void Der_Inhalt_steht_in_Worten(int belege, int kinder, string erwartet)
        => Assert.Equal(erwartet, DocumentFolderService.Inhalt(belege, kinder));

    // ── Ein Beleg in einen Ordner ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Ein_Beleg_landet_im_Ordner()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        var ordner = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Nebenkosten",
        });

        var beleg = Beleg(context, DocumentArea.Housing);

        Assert.True(await dienst.SetDocumentFolderAsync(beleg, ordner.Id));

        Assert.Equal(ordner.Id, context.Documents.Single(d => d.Id == beleg).FolderId);
        Assert.Equal(1, (await dienst.ListAsync(DocumentArea.Housing)).Single().DocumentCount);
    }

    [Fact]
    public async Task Ein_Beleg_laesst_sich_in_den_Bereich_zuruecklegen()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        var ordner = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Nebenkosten",
        });

        var beleg = Beleg(context, DocumentArea.Housing, ordner.Id);

        Assert.True(await dienst.SetDocumentFolderAsync(beleg, null));
        Assert.Null(context.Documents.Single(d => d.Id == beleg).FolderId);
    }

    /// <summary>Der Ordner muss im Bereich des Belegs stehen.</summary>
    /// <remarks>
    /// Sonst zeigte die Zeile einen Weg, den kein Schirm geht: Wer den Bereich des Belegs
    /// wählt, sieht den Ordner gar nicht.
    /// </remarks>
    [Fact]
    public async Task Ein_Ordner_aus_einem_anderen_Bereich_wird_abgewiesen()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        var ordner = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Work, Name = "Gehalt",
        });

        var beleg = Beleg(context, DocumentArea.Housing);

        await Assert.ThrowsAsync<RuleViolationException>(
            () => dienst.SetDocumentFolderAsync(beleg, ordner.Id));
    }

    [Fact]
    public async Task Ohne_Ordner_wird_der_Beleg_nicht_zugeordnet()
    {
        using var context = database.Context();
        var beleg = Beleg(context, DocumentArea.Housing);

        await Assert.ThrowsAsync<RuleViolationException>(
            () => Dienst(context).SetDocumentFolderAsync(beleg, 4711));
    }

    [Fact]
    public async Task Ohne_Beleg_wird_nichts_zugeordnet()
    {
        using var context = database.Context();
        Assert.False(await Dienst(context).SetDocumentFolderAsync(4711, null));
    }

    // ── Die Liste ─────────────────────────────────────────────────────────────────────────

    /// <summary>Ohne Bereich kommen alle.</summary>
    [Fact]
    public async Task Ohne_Bereich_kommen_alle_Ordner()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Nebenkosten",
        });

        await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Work, Name = "Gehalt",
        });

        Assert.Equal(2, (await dienst.ListAsync()).Count);
        Assert.Single(await dienst.ListAsync(DocumentArea.Housing));
    }

    /// <summary>Die Zahl am Ordner zählt nur, was unmittelbar darin liegt.</summary>
    /// <remarks>
    /// Sonst trüge ein Ordner, der selbst nichts enthält, eine Zahl — und beim Öffnen wäre er
    /// leer. Eine Zahl, die etwas anderes verspricht als der Klick dahinter, ist schlechter
    /// als keine.
    /// </remarks>
    [Fact]
    public async Task Die_Zahl_zaehlt_nur_was_unmittelbar_darin_liegt()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        var oben = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Nebenkosten",
        });

        var unten = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, ParentId = oben.Id, Name = "Strom",
        });

        Beleg(context, DocumentArea.Housing, unten.Id);
        Beleg(context, DocumentArea.Housing, unten.Id);

        var liste = await dienst.ListAsync(DocumentArea.Housing);

        Assert.Equal(0, liste.Single(f => f.Id == oben.Id).DocumentCount);
        Assert.Equal(2, liste.Single(f => f.Id == unten.Id).DocumentCount);
    }

    [Fact]
    public async Task Ohne_Ordner_kommt_eine_leere_Liste()
    {
        using var context = database.Context();
        Assert.Empty(await Dienst(context).ListAsync());
    }

    // ── Die Liste in der Ordnersicht ──────────────────────────────────────────────────────

    /// <summary>In der Ordnersicht kommen nur die Belege der offenen Ebene.</summary>
    /// <remarks>
    /// <para><b>Die Lücke, die eine Eichung zeigte.</b> Am 19.12.2026 machte die Mutation
    /// „Der Belegfilter der Ordnersicht fällt weg" keine einzige Prüfung rot: Die Regeln des
    /// Ordnerdienstes waren gedeckt, der Weg von dort in die Liste nicht. Ein Dienst, den
    /// keine Prüfung aufruft, ist ungeprüft, auch wenn alles um ihn herum grün ist.</para>
    /// <para>Ohne Ordner und mit Sicht sind die Belege gemeint, die unmittelbar im Bereich
    /// liegen — nicht alle. Das ist der Unterschied zwischen einer Ablage und einer Reihe.</para>
    /// </remarks>
    [Fact]
    public async Task In_der_Ordnersicht_kommen_nur_die_Belege_der_Ebene()
    {
        using var context = database.Context();

        var fach = await Dienst(context).CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Nebenkosten",
        });

        Beleg(context, DocumentArea.Housing);
        Beleg(context, DocumentArea.Housing, fach.Id);
        Beleg(context, DocumentArea.Housing, fach.Id);

        var ablage = Ablage(context);

        var oben = await ablage.GetPageAsync(
            DocumentArea.Housing, folderId: null, folderView: true);
        Assert.Single(oben.Items);

        var drin = await ablage.GetPageAsync(
            DocumentArea.Housing, folderId: fach.Id, folderView: true);
        Assert.Equal(2, drin.Items.Count);
        Assert.All(drin.Items, i => Assert.Equal(fach.Id, i.FolderId));
    }

    /// <summary>Ohne Ordnersicht spielt der Ordner keine Rolle.</summary>
    /// <remarks>
    /// So sieht die Suche aus, die über alle Fächer gehen soll — und so sah die Liste aus,
    /// bevor es Ordner gab. Wer hier filterte, nähme der Suche ihren Zweck.
    /// </remarks>
    [Fact]
    public async Task Ohne_Ordnersicht_kommen_alle_Belege_des_Bereichs()
    {
        using var context = database.Context();

        var fach = await Dienst(context).CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Nebenkosten",
        });

        Beleg(context, DocumentArea.Housing);
        Beleg(context, DocumentArea.Housing, fach.Id);

        var seite = await Ablage(context).GetPageAsync(DocumentArea.Housing);

        Assert.Equal(2, seite.Items.Count);
        Assert.Empty(seite.Folders);
        Assert.Empty(seite.FolderPath);
    }

    /// <summary>Die Ebene zeigt die Fächer, die unmittelbar darin hängen.</summary>
    [Fact]
    public async Task Die_Ebene_zeigt_ihre_eigenen_Faecher()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        var oben = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Nebenkosten",
        });

        await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, ParentId = oben.Id, Name = "Strom",
        });

        await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Miete",
        });

        var ablage = Ablage(context);

        var wurzel = await ablage.GetPageAsync(
            DocumentArea.Housing, folderId: null, folderView: true);
        Assert.Equal(["Miete", "Nebenkosten"], wurzel.Folders.Select(f => f.Name));

        var drin = await ablage.GetPageAsync(
            DocumentArea.Housing, folderId: oben.Id, folderView: true);
        Assert.Equal(["Strom"], drin.Folders.Select(f => f.Name));
    }

    /// <summary>Der Weg zurück läuft vom Bereich zum offenen Ordner.</summary>
    /// <remarks>
    /// Die Reihenfolge ist die Aussage: Eine Brotkrumenzeile, die von innen nach außen läuft,
    /// liest sich wie ein Weg in die falsche Richtung. Auch das deckte bis zur Eichung keine
    /// Prüfung — die Mutation „Der Weg zurück wird nicht umgedreht" blieb stumm.
    /// </remarks>
    [Fact]
    public async Task Der_Weg_zurueck_laeuft_von_aussen_nach_innen()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        var a = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Nebenkosten",
        });

        var b = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, ParentId = a.Id, Name = "Strom",
        });

        var c = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, ParentId = b.Id, Name = "Abrechnungen",
        });

        var seite = await Ablage(context).GetPageAsync(
            DocumentArea.Housing, folderId: c.Id, folderView: true);

        Assert.Equal(
            ["Nebenkosten", "Strom", "Abrechnungen"],
            seite.FolderPath.Select(f => f.Name));
    }

    /// <summary>Ohne Bereich gibt es keine Fächer.</summary>
    /// <remarks>
    /// Ein Ordner hängt in einem Bereich. „Alle" zeigte sonst Fächer, die unter verschiedenen
    /// Schildern hängen und zufällig gleich heißen.
    /// </remarks>
    [Fact]
    public async Task Ohne_Bereich_gibt_es_keine_Faecher()
    {
        using var context = database.Context();

        await Dienst(context).CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Nebenkosten",
        });

        var seite = await Ablage(context).GetPageAsync(area: null, folderView: true);

        Assert.Empty(seite.Folders);
    }

    // ── Der Schirm ────────────────────────────────────────────────────────────────────────

    /// <summary>Jeder Bereich hat einen Knopf — auch der letzte.</summary>
    /// <remarks>
    /// <para><b>Gemessen, nicht vermutet.</b> „Sonstiges" stand jahrelang nicht in der
    /// Chipreihe, obwohl Belege darin lagen: Sie waren über keinen Filter zu erreichen, nur
    /// über „Alle" oder die Suche. Aufgefallen ist es erst beim Nachzählen der Ablage.</para>
    /// <para>Die Prüfung hängt an der Aufzählung und nicht an einer Zahl. Kommt ein neuer
    /// Bereich dazu, fällt sie — und das ist der Zweck: Ein Fach ohne Tür entsteht so nicht
    /// wieder.</para>
    /// </remarks>
    [Fact]
    public void Jeder_Bereich_hat_einen_Knopf()
    {
        var inDerReihe = Documents.Areas.Where(a => a.Area is not null)
            .Select(a => a.Area!.Value).ToHashSet();

        var fehlend = Enum.GetValues<DocumentArea>().Where(a => !inDerReihe.Contains(a)).ToList();

        Assert.Empty(fehlend);

        // Und „Alle" steht vorn, denn es ist der Zustand, in dem die Seite aufgeht.
        Assert.Null(Documents.Areas[0].Area);
    }

    /// <summary>Jeder Bereich trägt ein Wort.</summary>
    [Fact]
    public void Jeder_Bereich_traegt_ein_Wort()
    {
        foreach (var (bereich, name) in Documents.Areas)
        {
            Assert.False(string.IsNullOrWhiteSpace(name), $"{bereich} ohne Wort");
        }

        Assert.Equal(
            Documents.Areas.Length,
            Documents.Areas.Select(a => a.Label).Distinct().Count());
    }

    /// <summary>Die Ordnersicht ist aus, solange jemand sucht.</summary>
    /// <remarks>
    /// Wer etwas sucht, meint den ganzen Bereich und nicht das Fach, in dem er zufällig
    /// steht. Eine Suche, die im offenen Ordner bliebe, fände nichts und sähe aus wie ein
    /// Defekt — der Beleg liegt ja da, nur eine Ebene weiter.
    /// </remarks>
    [Theory]
    [InlineData(null, null, false)]
    [InlineData(null, "police", false)]
    [InlineData(DocumentArea.Housing, null, true)]
    [InlineData(DocumentArea.Housing, "", true)]
    [InlineData(DocumentArea.Housing, "   ", true)]
    [InlineData(DocumentArea.Housing, "police", false)]
    public void Die_Ordnersicht_haengt_an_Bereich_und_Suche(
        DocumentArea? bereich, string? suche, bool erwartet)
        => Assert.Equal(erwartet, Documents.Ordnersicht(bereich, suche));

    /// <summary>Am Fach steht, was darin liegt.</summary>
    [Theory]
    [InlineData(0, false, "Strom — noch leer")]
    [InlineData(1, false, "Strom — ein Beleg")]
    [InlineData(4, false, "Strom — 4 Belege")]
    [InlineData(0, true, "Strom — Unterordner")]
    [InlineData(2, true, "Strom — 2 Belege, Unterordner")]
    public void Am_Fach_steht_was_darin_liegt(int belege, bool kinder, string erwartet)
        => Assert.Equal(erwartet, Documents.Fachhinweis(new DocumentFolderDto
        {
            Id = 1, Area = DocumentArea.Housing, Name = "Strom",
            DocumentCount = belege, HasChildren = kinder,
        }));

    /// <summary>Unter dem Eingabefeld steht, wo der Ordner entsteht.</summary>
    /// <remarks>
    /// Aus dem Feld geht der Ort nicht hervor: Dasselbe Formular legt mal auf der obersten
    /// Ebene an und mal drei tiefer, je nachdem, wo jemand gerade steht.
    /// </remarks>
    [Fact]
    public void Der_Ortshinweis_nennt_den_ganzen_Weg()
    {
        Assert.Equal(
            "Entsteht unmittelbar in Wohnen.",
            Documents.Ortshinweis(DocumentArea.Housing, []));

        Assert.Equal(
            "Entsteht in Wohnen › Nebenkosten › Strom.",
            Documents.Ortshinweis(DocumentArea.Housing,
            [
                new DocumentFolderDto
                {
                    Id = 1, Area = DocumentArea.Housing, Name = "Nebenkosten",
                    DocumentCount = 0, HasChildren = true,
                },
                new DocumentFolderDto
                {
                    Id = 2, Area = DocumentArea.Housing, ParentId = 1, Name = "Strom",
                    DocumentCount = 0, HasChildren = false,
                },
            ]));
    }

    /// <summary>Auf der obersten Ebene gibt es keinen Rückweg.</summary>
    /// <remarks>
    /// Dort <em>ist</em> die Chipreihe darüber der Weg zurück. Im Labor standen am 19.12.2026
    /// zwei fast gleiche lila Knöpfe übereinander, beide mit „Wohnen" beschriftet und mit
    /// verschiedener Wirkung. Keine der damals grünen Prüfungen hat das gesehen — ein Schirm
    /// muss angesehen werden.
    /// </remarks>
    [Fact]
    public void Auf_der_obersten_Ebene_gibt_es_keinen_Rueckweg()
        => Assert.Empty(Documents.Rueckweg(DocumentArea.Housing, []));

    /// <summary>Im Fach fängt der Rückweg beim Bereich an.</summary>
    [Fact]
    public void Im_Fach_faengt_der_Rueckweg_beim_Bereich_an()
    {
        var weg = Documents.Rueckweg(DocumentArea.Housing,
        [
            new DocumentFolderDto
            {
                Id = 7, Area = DocumentArea.Housing, Name = "Nebenkosten",
                DocumentCount = 0, HasChildren = true,
            },
            new DocumentFolderDto
            {
                Id = 9, Area = DocumentArea.Housing, ParentId = 7, Name = "Strom",
                DocumentCount = 0, HasChildren = false,
            },
        ]);

        Assert.Equal(["Wohnen", "Nebenkosten", "Strom"], weg.Select(s => s.Name));

        // Die erste Stufe fuehrt in den Bereich selbst -- darum kein Ordner.
        Assert.Null(weg[0].Ordner);
        Assert.Equal([7, 9], weg.Skip(1).Select(s => s.Ordner));
    }

    /// <summary>Anlegen trägt nicht den Stil des Wegnehmens.</summary>
    /// <remarks>
    /// <para><b>Am Aussehen und nicht am Verhalten.</b> In diesem Haus ist
    /// <c>field-drop</c> der Stil zum Wegnehmen — so steht „entfernen" an den
    /// Name-Wert-Paaren. Ein Anlegen in derselben Gestalt las sich wie das Gegenteil, und
    /// keine Verhaltensprüfung kann das je sehen.</para>
    /// <para>Die Prüfung nennt beide Knöpfe: Fiele der Wegnehmen-Knopf weg, wäre die halbe
    /// Aussage still verschwunden.</para>
    /// </remarks>
    [Fact]
    public void Anlegen_traegt_nicht_den_Stil_des_Wegnehmens()
    {
        var seite = File.ReadAllText(Path.Combine("Bildschirme", "Pages", "Documents.razor"));

        var anlegen = seite.IndexOf("Ordner anlegen</button>", StringComparison.Ordinal);
        var wegnehmen = seite.IndexOf("Diesen Ordner wegnehmen</button>", StringComparison.Ordinal);

        Assert.True(anlegen > 0, "Der Knopf zum Anlegen steht nicht mehr auf der Seite.");
        Assert.True(wegnehmen > 0, "Der Knopf zum Wegnehmen steht nicht mehr auf der Seite.");

        // Rueckwaerts bis zum oeffnenden <button -- das ist die Gestalt dieses Knopfes.
        string Gestalt(int ende)
        {
            var anfang = seite.LastIndexOf("<button", ende, StringComparison.Ordinal);
            return seite[anfang..ende];
        }

        Assert.DoesNotContain("field-drop", Gestalt(anlegen));
        Assert.Contains("btn-secondary", Gestalt(anlegen));
        Assert.Contains("field-drop", Gestalt(wegnehmen));
    }

    // ── Das Fach am Beleg ─────────────────────────────────────────────────────────────────

    /// <summary>Der Beleg trägt seinen Fachweg mit.</summary>
    /// <remarks>
    /// Im Vertrag und nicht am Schirm zusammengesucht: Sonst müsste jede Maske, die den Beleg
    /// zeigt, die ganze Ordnerliste des Bereichs holen, nur um drei Wörter zu schreiben.
    /// </remarks>
    [Fact]
    public async Task Der_Beleg_traegt_seinen_Fachweg_mit()
    {
        using var context = database.Context();
        var dienst = Dienst(context);

        var oben = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Nebenkosten",
        });

        var unten = await dienst.CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, ParentId = oben.Id, Name = "Strom",
        });

        var beleg = Beleg(context, DocumentArea.Housing, unten.Id);
        var frei = Beleg(context, DocumentArea.Housing);

        var ablage = Ablage(context);

        var drin = await ablage.GetAsync(beleg);
        Assert.Equal(unten.Id, drin!.FolderId);
        Assert.Equal(["Nebenkosten", "Strom"], drin.FolderPath);

        var draussen = await ablage.GetAsync(frei);
        Assert.Null(draussen!.FolderId);
        Assert.Empty(draussen.FolderPath);
    }

    /// <summary>Am Beleg steht der Bereich immer davor.</summary>
    /// <remarks>
    /// „Nebenkosten" allein sagt nicht, in welchem der acht Bereiche es hängt — und denselben
    /// Namen darf es in jedem geben.
    /// </remarks>
    [Fact]
    public void Am_Beleg_steht_der_Bereich_immer_davor()
    {
        DocumentDetailDto Beleg(params string[] weg) => new()
        {
            Id = 1, Title = "x", FileName = "x.pdf", RelativePath = "Wohnen/x.pdf",
            Area = DocumentArea.Housing, Status = DocumentStatus.Active,
            Tags = [], FileExists = true, Links = [], FolderPath = weg,
        };

        Assert.Equal("unmittelbar in Wohnen", DocumentPane.Fachname(Beleg()));
        Assert.Equal("Wohnen › Nebenkosten", DocumentPane.Fachname(Beleg("Nebenkosten")));
        Assert.Equal(
            "Wohnen › Nebenkosten › Strom",
            DocumentPane.Fachname(Beleg("Nebenkosten", "Strom")));
    }

    /// <summary>Die Auswahlliste nennt jedes Fach mit seinem ganzen Weg.</summary>
    /// <remarks>
    /// <para><b>Sonst ist sie nicht zu entscheiden.</b> Derselbe Name darf unter verschiedenen
    /// Eltern mehrfach vorkommen — genau das ist der Sinn von Unterordnern. Eine flache Liste
    /// aus zweimal „Strom" zwänge zum Raten.</para>
    /// <para>Nach dem Weg sortiert, damit Geschwister beieinanderstehen und ein Kind unter
    /// seinem Elternteil.</para>
    /// </remarks>
    [Fact]
    public void Die_Auswahlliste_nennt_jedes_Fach_mit_seinem_Weg()
    {
        DocumentFolderDto F(int id, int? eltern, string name) => new()
        {
            Id = id, Area = DocumentArea.Housing, ParentId = eltern, Name = name,
            DocumentCount = 0, HasChildren = false,
        };

        var liste = DocumentPane.Faecherliste(
        [
            F(1, null, "Nebenkosten"),
            F(2, 1, "Strom"),
            F(3, null, "Miete"),
            F(4, 3, "Strom"),
        ]);

        Assert.Equal(
            ["Miete", "Miete › Strom", "Nebenkosten", "Nebenkosten › Strom"],
            liste.Select(x => x.Name));

        // Die beiden gleich benannten Faecher sind auseinanderzuhalten.
        Assert.Equal([3, 4, 1, 2], liste.Select(x => x.Id));
    }

    /// <summary>Der Endpunkt zum Einsortieren hat einen Weg auf dem Schirm.</summary>
    /// <remarks>
    /// <para><b>Zwei Tage lag er brach.</b> Dienst, Endpunkt und Clientmethode waren gebaut,
    /// eingecheckt und ausgerollt — und keine Maske rief sie. Ein Fach, in das nie etwas
    /// gelangt, ist Zierat.</para>
    /// <para>Die Prüfung sucht den Aufruf im Quelltext der Bildschirme und nicht im Vertrag:
    /// Genau dort fehlte er.</para>
    /// </remarks>
    [Fact]
    public void Der_Weg_ins_Fach_wird_von_einem_Schirm_gerufen()
    {
        var bildschirme = Directory.GetFiles("Bildschirme", "*.razor", SearchOption.AllDirectories);

        Assert.True(bildschirme.Length > 20,
            $"Nur {bildschirme.Length} Bildschirme angesehen — die Suche greift zu kurz.");

        var rufer = bildschirme
            .Where(d => File.ReadAllText(d).Contains("SetDocumentFolderAsync", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToList();

        Assert.NotEmpty(rufer);
    }

    // ── Die Fusszeile ─────────────────────────────────────────────────────────────────────

    /// <summary>Die Seite nennt den Ausschnitt neben dem Bestand.</summary>
    /// <remarks>
    /// <para><b>Beide Zahlen, denn beide werden gebraucht.</b> Die Bestandszahl trägt die
    /// Übersicht und die Zahl neben „ohne Objekt"; ließe der Filter sie mitschrumpfen, stünde
    /// dort beim gefilterten Blick eine Null und die Ablage sähe aufgeräumt aus.</para>
    /// <para>Die Fußzeile der Liste braucht die andere. Im Labor stand am 19.12.2026 unter
    /// einem Fach mit einem einzigen Beleg die volle Bestandszahl.</para>
    /// </remarks>
    [Fact]
    public async Task Die_Seite_nennt_den_Ausschnitt_neben_dem_Bestand()
    {
        using var context = database.Context();

        var fach = await Dienst(context).CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Nebenkosten",
        });

        Beleg(context, DocumentArea.Housing, fach.Id);
        Beleg(context, DocumentArea.Housing);
        Beleg(context, DocumentArea.Health);

        var seite = await Ablage(context).GetPageAsync(
            DocumentArea.Housing, folderId: fach.Id, folderView: true);

        Assert.Equal(1, seite.FilteredCount);
        Assert.Equal(3, seite.TotalCount);
    }

    /// <summary>Ohne Filter stehen beide Zahlen gleich.</summary>
    [Fact]
    public async Task Ohne_Filter_stehen_beide_Zahlen_gleich()
    {
        using var context = database.Context();

        Beleg(context, DocumentArea.Housing);
        Beleg(context, DocumentArea.Health);

        var seite = await Ablage(context).GetPageAsync();

        Assert.Equal(seite.TotalCount, seite.FilteredCount);
    }

    /// <summary>Unter der Liste steht die zweite Zahl nur, wenn sie etwas sagt.</summary>
    /// <remarks>
    /// Dieselbe Zahl zweimal, mit „von" dazwischen, sagt nichts und liest sich wie ein
    /// Fehler. Die Form „eins von vielen" ist dieselbe wie bei den Konten — ein zweiter
    /// Satzbau für dieselbe Aussage wäre eine Sprache mehr, die niemand gelernt hat.
    ///
    /// Die Zahlen hier sind erfunden und stammen nicht aus der Ablage des Nutzers: Dieses
    /// Verzeichnis ist öffentlich, und eine Bestandsgröße ist auch als Testwert eine
    /// Auskunft über ihn.
    /// </remarks>
    [Theory]
    [InlineData(42, 42, "42 Dokumente")]
    [InlineData(1, 1, "1 Dokument")]
    [InlineData(0, 0, "0 Dokumente")]
    [InlineData(1, 42, "1 von 42 Dokumenten")]
    [InlineData(7, 42, "7 von 42 Dokumenten")]
    [InlineData(0, 42, "0 von 42 Dokumenten")]
    public void Unter_der_Liste_steht_die_zweite_Zahl_nur_wenn_sie_etwas_sagt(
        int gezeigt, int bestand, string erwartet)
        => Assert.Equal(erwartet, Documents.Fusszeile(gezeigt, bestand));

    // ── Das Fach am Pruefschirm ───────────────────────────────────────────────────────────

    /// <summary>Eine Belegart, wie der Haushalt sie pflegt.</summary>
    private static int Art(FinanzAppDbContext context, string name, DocumentArea bereich)
    {
        var typ = new DocumentType { Name = name, Area = bereich };
        context.DocumentTypes.Add(typ);
        context.SaveChanges();
        return typ.Id;
    }

    /// <summary>Ein Beleg, der im Eingang wartet.</summary>
    private int Wartend(FinanzAppDbContext context)
    {
        var lauf = Interlocked.Increment(ref naechster);
        var dateiname = $"Scannen_{lauf:0000}.pdf";
        var relativ = $"Sonstiges/{dateiname}";
        var absolut = Path.Combine(root, relativ.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(absolut)!);
        File.WriteAllText(absolut, "Beleg");

        var dokument = new Document
        {
            Title = Path.GetFileNameWithoutExtension(dateiname),
            RelativePath = relativ,
            FileName = dateiname,
            Extension = ".pdf",
            Area = DocumentArea.Other,
            ContentHash = Guid.NewGuid().ToString("N"),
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

    private ScanInboxService Eingang(FinanzAppDbContext context)
        => new(context, Ablage(context), clock);

    /// <summary>Der Prüfschirm legt den Beleg gleich ins gewählte Fach.</summary>
    /// <remarks>
    /// Käme das Fach erst danach, landete jeder Beleg zuerst auf der obersten Ebene und
    /// müsste ein zweites Mal angefasst werden — und was zweimal angefasst werden muss, wird
    /// beim ersten Mal halb getan.
    /// </remarks>
    [Fact]
    public async Task Der_Pruefschirm_legt_den_Beleg_gleich_ins_Fach()
    {
        using var context = database.Context();

        var fach = await Dienst(context).CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Nebenkosten",
        });

        var art = Art(context, "Stromrechnung", DocumentArea.Housing);
        var eingangId = Wartend(context);

        Assert.True(await Eingang(context).AssignAsync(eingangId, new AssignScanInboxRequest
        {
            DocumentTypeId = art,
            FolderId = fach.Id,
        }));

        // Ueber die Nummer und nicht ueber den Namen: Der Dienst benennt die Datei beim
        // Ablegen um, und eine Suche nach dem Einliefernamen faende danach nichts.
        var belegId = context.ScanInbox.Single(e => e.Id == eingangId).DocumentId;
        var beleg = context.Documents.Single(d => d.Id == belegId);

        Assert.Equal(DocumentArea.Housing, beleg.Area);
        Assert.Equal(fach.Id, beleg.FolderId);
    }

    /// <summary>Ohne Fach bleibt der Beleg unmittelbar im Bereich.</summary>
    [Fact]
    public async Task Ohne_Fach_bleibt_der_Beleg_im_Bereich()
    {
        using var context = database.Context();

        await Dienst(context).CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Nebenkosten",
        });

        var art = Art(context, "Stromrechnung", DocumentArea.Housing);
        var eingangId = Wartend(context);

        await Eingang(context).AssignAsync(eingangId, new AssignScanInboxRequest
        {
            DocumentTypeId = art,
        });

        var belegId = context.ScanInbox.Single(e => e.Id == eingangId).DocumentId;
        Assert.Null(context.Documents.Single(d => d.Id == belegId).FolderId);
    }

    /// <summary>Ein Fach aus einem fremden Bereich wird abgewiesen.</summary>
    /// <remarks>
    /// <para><b>Die Falle, die der Schirm selbst baut.</b> Der Bereich wird nicht gewählt,
    /// sondern folgt aus der Belegart: beim Ablegen gilt <c>dokument.Area = typ.Area</c>. Wer
    /// erst ein Fach wählt und dann die Art wechselt, hätte sonst einen Beleg in einem Fach,
    /// das sein eigener Bereichsfilter nie zeigt — auffindbar nur über die Suche.</para>
    /// <para>Abgewiesen und nicht still verworfen: Wer ein Fach wählt und keines bekommt,
    /// erführe es nie. Der Schirm räumt die Wahl bei jedem Artwechsel selbst ab; diese
    /// Schranke fängt den Fall, dass er es einmal nicht tut.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_Fach_aus_einem_fremden_Bereich_wird_abgewiesen()
    {
        using var context = database.Context();

        var fach = await Dienst(context).CreateAsync(new CreateDocumentFolderRequest
        {
            Area = DocumentArea.Housing, Name = "Nebenkosten",
        });

        var art = Art(context, "Arztrechnung", DocumentArea.Health);
        var eingangId = Wartend(context);

        var klage = await Assert.ThrowsAsync<RuleViolationException>(
            () => Eingang(context).AssignAsync(eingangId, new AssignScanInboxRequest
            {
                DocumentTypeId = art,
                FolderId = fach.Id,
            }));

        Assert.Contains("Bereich", klage.Message);

        // Und der Beleg liegt noch im Eingang: Ein halb abgelegter waere schlimmer als einer,
        // der liegen bleibt.
        Assert.Null(context.ScanInbox.Single(e => e.Id == eingangId).FiledAt);
    }

    /// <summary>Ohne gewählte Art steht kein Bereichsname da.</summary>
    /// <remarks>
    /// Ein geratener Name wäre eine Zusage, die niemand eingelöst hat: Der Bereich steht erst
    /// fest, wenn die Art steht.
    /// </remarks>
    [Fact]
    public void Ohne_gewaehlte_Art_steht_kein_Bereichsname_da()
    {
        var arten = new List<DocumentTypeDto>
        {
            new() { Id = 7, Name = "Stromrechnung", Area = DocumentArea.Housing },
        };

        Assert.Equal("Ablage", ScanTriage.Bereichsname(arten, null));

        // Eine Nummer, die es nicht gibt. Bewusst keine, die einer Groesse aus der Ablage
        // des Nutzers gleicht: Dieses Verzeichnis ist oeffentlich, und eine Zahl, die man
        // dort wiederfindet, ist eine Auskunft, auch wenn sie hier nichts bedeutet.
        Assert.Equal("Ablage", ScanTriage.Bereichsname(arten, 31_337));
        Assert.Equal("Wohnen", ScanTriage.Bereichsname(arten, 7));
    }

    /// <summary>Wer die Belegart setzt, holt die Fächer dazu.</summary>
    /// <remarks>
    /// <para><b>Zwei Wege setzen dieselbe Zeile.</b> Die Art wird von Hand mit einem Chip
    /// gewählt — und beim Aufbau aus dem Vorschlag der Erkennung. Der zweite ist der
    /// häufigere, denn die App errät die Art meistens.</para>
    /// <para>Am 19.12.2026 lud nur der erste die Fächer. Eingecheckt, ausgerollt, und am
    /// Schirm erschien nichts: Der Typ stand schon, also kam der Fachblock bei fast jedem
    /// Beleg nie. Keine der damals grünen Prüfungen hat das gesehen — sie riefen den Weg,
    /// den ich gebaut hatte, nicht den, den die App geht.</para>
    /// <para><b>Darum sucht die Prüfung die Stellen selbst</b>, statt die zwei zu nennen, die
    /// ich kenne. Kommt ein dritter Weg dazu, fällt sie. Das ist ihr Zweck: Sie weiß nicht
    /// mehr als der Quelltext, aber sie vergisst auch nichts.</para>
    /// </remarks>
    [Fact]
    public void Wer_die_Belegart_setzt_holt_die_Faecher_dazu()
    {
        var maske = File.ReadAllText(Path.Combine("Bildschirme", "Pages", "ScanTriage.razor"));

        // Jede Zuweisung an typeId -- nicht die Vergleiche.
        var stellen = new List<int>();
        for (var i = maske.IndexOf("typeId =", StringComparison.Ordinal); i >= 0;
             i = maske.IndexOf("typeId =", i + 1, StringComparison.Ordinal))
        {
            if (!maske.AsSpan(i).StartsWith("typeId ==")) { stellen.Add(i); }
        }

        Assert.True(stellen.Count >= 3,
            $"Nur {stellen.Count} Zuweisungen gefunden — die Suche greift zu kurz.");

        // Zu jeder die umgebende Methode, und in deren Rumpf muss der Lader stehen.
        var klagen = new List<string>();

        foreach (var stelle in stellen)
        {
            var kopf = maske.LastIndexOf("\n    private ", stelle, StringComparison.Ordinal);
            Assert.True(kopf >= 0, "Zuweisung ausserhalb einer Methode.");

            var ende = maske.IndexOf("\n    }", stelle, StringComparison.Ordinal);
            var rumpf = maske[kopf..(ende < 0 ? maske.Length : ende)];
            var name = rumpf[..rumpf.IndexOf('(')].Split(' ')[^1];

            if (!rumpf.Contains("FaecherLadenAsync", StringComparison.Ordinal))
            {
                klagen.Add($"{name} setzt die Art, holt aber keine Faecher.");
            }
        }

        Assert.Empty(klagen);
    }

    /// <summary>Der Lader räumt die alte Wahl ab, bevor er holt.</summary>
    /// <remarks>
    /// Die Art zieht den Bereich nach sich. Bliebe die Wahl stehen, hinge am nächsten Druck
    /// ein Fach aus dem alten Bereich — der Dienst wiese es ab, aber erst nach dem Druck, und
    /// bis dahin sähe der Schirm aus, als wäre alles richtig gewählt.
    /// </remarks>
    [Fact]
    public void Der_Lader_raeumt_die_alte_Wahl_ab()
    {
        var maske = File.ReadAllText(Path.Combine("Bildschirme", "Pages", "ScanTriage.razor"));

        var anfang = maske.IndexOf(
            "private async Task FaecherLadenAsync()", StringComparison.Ordinal);
        Assert.True(anfang >= 0, "FaecherLadenAsync gibt es nicht mehr.");

        var ende = maske.IndexOf("\n    }", anfang, StringComparison.Ordinal);
        var rumpf = maske[anfang..ende];

        Assert.Contains("fach = null;", rumpf, StringComparison.Ordinal);
        Assert.Contains("faecher = [];", rumpf, StringComparison.Ordinal);

        // Und zwar davor: Scheitert das Holen, darf die alte Wahl nicht stehen bleiben.
        Assert.True(
            rumpf.IndexOf("fach = null;", StringComparison.Ordinal)
            < rumpf.IndexOf("GetDocumentFoldersAsync", StringComparison.Ordinal),
            "Die alte Wahl wird erst nach dem Holen abgeraeumt.");

        // Die Typzeile geht ueber die Methode und nicht an ihr vorbei.
        Assert.Contains("TypWaehlenAsync(type.Id)", maske, StringComparison.Ordinal);
    }

    public void Dispose() => database.Dispose();
}
