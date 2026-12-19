using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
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

    private DocumentFolderService Dienst(FinanzAppDbContext context) => new(context, clock);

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

    public void Dispose() => database.Dispose();
}
