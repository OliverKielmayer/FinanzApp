using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Tests;

/// <summary>
/// Anlagen, ihr Lebenslauf und der Vorgang, der daraus entsteht.
/// </summary>
/// <remarks>
/// Die Rechte stehen daneben, in <see cref="WartungsrechteTests"/>. Hier geht es um die
/// Entscheidungen, die der Dienst trifft: welcher Termin gilt, wann der Kilometerstand mitzieht
/// und wann aus einer Frist ein Vorgang wird.
/// </remarks>
public sealed class AnlagenTests : IDisposable
{
    private readonly TestDatabase db = new();
    private readonly int haushalt;
    private readonly int objekt;
    private readonly int anlage;
    private readonly int wagen;

    public AnlagenTests()
    {
        haushalt = db.AddHousehold("Eigener Haushalt");

        using var c = db.Context(haushalt);

        var haus = new Property { HouseholdId = haushalt, Name = "Musterhaus", Kind = PropertyKind.House };
        c.Properties.Add(haus);
        c.SaveChanges();
        objekt = haus.Id;

        var heizung = new BuildingComponent
        {
            HouseholdId = haushalt,
            PropertyId = objekt,
            Name = "Musterheizung",
            Kind = BuildingComponentKind.Heating,
        };

        var fahrzeug = new Vehicle
        {
            HouseholdId = haushalt,
            Name = "Musterwagen",
            Plate = "XX-YY 1",
            Mileage = 1000,
        };

        c.BuildingComponents.Add(heizung);
        c.Vehicles.Add(fahrzeug);
        c.SaveChanges();

        anlage = heizung.Id;
        wagen = fahrzeug.Id;
    }

    // ── Welcher Termin gilt ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Der Termin kommt aus dem jüngsten Eintrag, der einen nennt.
    /// </summary>
    /// <remarks>
    /// <para>Nicht der früheste aller Termine, und auch nicht der des allerjüngsten Eintrags.
    /// Beide wären falsch, und beide sind naheliegend:</para>
    /// <para>Der früheste stünde für immer da. Wer im Jahr darauf die Wartung einträgt, hätte
    /// weiterhin den alten Termin vor sich, obwohl er ihn gerade erledigt hat.</para>
    /// <para>Der des allerjüngsten Eintrags verschwände, sobald jemand etwas ohne Frist einträgt
    /// — eine Reparatur im April widerriefe den Wartungstermin, den die März-Zeile nennt.</para>
    /// </remarks>
    [Fact]
    public async Task Es_gilt_der_Termin_aus_dem_juengsten_Eintrag_der_einen_nennt()
    {
        using var c = db.Context(haushalt);
        var dienst = Dienst(c);

        await dienst.AddMaintenanceAsync(Eintrag("Wartung 2025", new(2025, 3, 10), new(2026, 3, 10)));
        await dienst.AddMaintenanceAsync(Eintrag("Wartung 2026", new(2026, 3, 12), new(2027, 3, 12)));

        // Jünger als beide, nennt aber keinen Termin — und widerruft darum auch keinen.
        await dienst.AddMaintenanceAsync(Eintrag("Pumpe getauscht", new(2026, 4, 2), null));

        var liste = await dienst.GetListAsync(objekt);

        Assert.Equal(new DateOnly(2027, 3, 12), Assert.Single(liste).NextDueOn);
        Assert.Equal(new DateOnly(2026, 4, 2), liste[0].LastMaintenanceOn);
        Assert.Equal(3, liste[0].MaintenanceCount);
    }

    /// <summary>Ohne Lebenslauf steht an der Anlage kein Termin und kein Datum.</summary>
    [Fact]
    public async Task Eine_Anlage_ohne_Lebenslauf_nennt_keinen_Termin()
    {
        using var c = db.Context(haushalt);
        var liste = await Dienst(c).GetListAsync(objekt);

        var a = Assert.Single(liste);
        Assert.Equal(0, a.MaintenanceCount);
        Assert.Null(a.NextDueOn);
        Assert.Null(a.LastMaintenanceOn);
    }

    // ── Der Kilometerstand ─────────────────────────────────────────────────────────────────

    /// <summary>Ein höherer Stand aus der Werkstatt zieht am Fahrzeug mit.</summary>
    [Fact]
    public async Task Ein_hoeherer_Kilometerstand_zieht_am_Fahrzeug_mit()
    {
        using var c = db.Context(haushalt);

        await Dienst(c).AddMaintenanceAsync(Eintrag(
            "Inspektion", new(2026, 5, 1), null, LinkTargetType.Vehicle, wagen, stand: 40000));

        Assert.Equal(40000, c.Vehicles.Single(f => f.Id == wagen).Mileage);
    }

    /// <summary>
    /// Ein niedrigerer Stand setzt das Fahrzeug nicht zurück.
    /// </summary>
    /// <remarks>
    /// Wer den Lebenslauf nachträgt — die Inspektion von vor drei Jahren —, nennt den Stand von
    /// damals. Ein Auto fährt nicht rückwärts in seine Historie, und der heutige Stand ist eine
    /// Tatsache, die ein alter Beleg nicht widerlegt.
    /// </remarks>
    [Fact]
    public async Task Ein_nachgetragener_alter_Stand_setzt_das_Fahrzeug_nicht_zurueck()
    {
        using var c = db.Context(haushalt);
        var dienst = Dienst(c);

        await dienst.AddMaintenanceAsync(Eintrag(
            "Inspektion", new(2026, 5, 1), null, LinkTargetType.Vehicle, wagen, stand: 40000));

        await dienst.AddMaintenanceAsync(Eintrag(
            "Alte Inspektion", new(2023, 5, 1), null, LinkTargetType.Vehicle, wagen, stand: 12000));

        Assert.Equal(40000, c.Vehicles.Single(f => f.Id == wagen).Mileage);

        // Die Zeile selbst behält ihren Stand — er gehört zu ihr und nicht zum Fahrzeug.
        var lauf = await dienst.GetMaintenanceAsync(LinkTargetType.Vehicle, wagen);
        Assert.Equal(12000, lauf.Single(w => w.Title == "Alte Inspektion").Mileage);
    }

    /// <summary>Ein Eintrag ohne Stand lässt den am Fahrzeug stehen.</summary>
    [Fact]
    public async Task Ein_Eintrag_ohne_Stand_laesst_das_Fahrzeug_in_Ruhe()
    {
        using var c = db.Context(haushalt);

        await Dienst(c).AddMaintenanceAsync(Eintrag(
            "Reifen", new(2026, 5, 1), null, LinkTargetType.Vehicle, wagen, stand: null));

        Assert.Equal(1000, c.Vehicles.Single(f => f.Id == wagen).Mileage);
    }

    // ── Was beim Löschen mitgeht ───────────────────────────────────────────────────────────

    /// <summary>
    /// Mit der Anlage geht ihr Lebenslauf.
    /// </summary>
    /// <remarks>
    /// Keine Datenbank nimmt sie mit: Die Zeile zeigt über Artgrenzen, und dafür gibt es keinen
    /// Verweis. Bliebe sie stehen, bekäme irgendwann eine neue Anlage dieselbe Nummer — und
    /// erbte den Lebenslauf einer Heizung, die längst ausgebaut ist.
    /// </remarks>
    [Fact]
    public async Task Mit_der_Anlage_geht_ihr_Lebenslauf()
    {
        using var c = db.Context(haushalt);
        var dienst = Dienst(c);

        await dienst.AddMaintenanceAsync(Eintrag("Wartung", new(2026, 3, 1), null));
        await dienst.AddMaintenanceAsync(Eintrag(
            "Am Wagen", new(2026, 3, 1), null, LinkTargetType.Vehicle, wagen));

        Assert.True(await dienst.DeleteAsync(anlage));

        // **Am Filter vorbei gezählt, und das ist hier der ganze Punkt.** Durch den Filter
        // gesehen verschwindet eine verwaiste Wartung von selbst: Ihr Zweig fragt, ob es die
        // Anlage gibt, und die gibt es nicht mehr. Eine Prüfung, die nur durch den Filter
        // zählt, bliebe grün, während die Zeile als Leiche in der Tabelle steht — gemessen,
        // als die Mutation „die Wartungen bleiben stehen“ zuerst nichts auslöste.
        //
        // Der Haushalt steht von Hand da, weil IgnoreQueryFilters auch den Mandantenfilter
        // wegnimmt.
        var uebrig = c.MaintenanceRecords.IgnoreQueryFilters()
            .Where(w => w.HouseholdId == haushalt)
            .ToList();

        // Die Wartung am Fahrzeug bleibt — sie gehört einer anderen Sache.
        Assert.Equal("Am Wagen", Assert.Single(uebrig).Title);
    }

    // ── Woran gewartet wird ────────────────────────────────────────────────────────────────

    /// <summary>An einer Art, die nicht vorgesehen ist, wird nichts gewartet.</summary>
    /// <remarks>
    /// Ohne diese Schranke entstünde eine Zeile, die danach für niemanden sichtbar ist: Der
    /// Lesefilter kennt genau drei Arten, und was durch alle fällt, fällt ins Nichts. Eine
    /// stille Ablage, und der Nutzer sucht seinen Eintrag.
    /// </remarks>
    [Fact]
    public async Task An_einer_fremden_Art_wird_nichts_gewartet()
    {
        using var c = db.Context(haushalt);

        var fehler = await Assert.ThrowsAsync<ArgumentException>(() =>
            Dienst(c).AddMaintenanceAsync(Eintrag(
                "Beleg warten", new(2026, 3, 1), null, LinkTargetType.Document, 1)));

        Assert.Contains("Anlage, Fahrzeug und Objekt", fehler.Message, StringComparison.Ordinal);
    }

    /// <summary>Eine Sache, die es nicht gibt, bekommt keinen Eintrag.</summary>
    [Fact]
    public async Task An_einer_Sache_die_es_nicht_gibt_entsteht_nichts()
    {
        using var c = db.Context(haushalt);

        Assert.Null(await Dienst(c).AddMaintenanceAsync(Eintrag(
            "Ins Leere", new(2026, 3, 1), null, LinkTargetType.BuildingComponent, 9999)));

        Assert.Empty(c.MaintenanceRecords);
    }

    /// <summary>Beim Anlegen einer Anlage zählt dieselbe Schranke für das Gebäude.</summary>
    [Fact]
    public async Task In_einem_Gebaeude_das_es_nicht_gibt_entsteht_keine_Anlage()
    {
        using var c = db.Context(haushalt);

        Assert.Null(await Dienst(c).CreateAsync(9999, new SaveBuildingComponentRequest
        {
            Name = "Heizung im Nichts",
            Kind = BuildingComponentKind.Heating,
        }));
    }

    // ── Der Vorgang aus der Frist ──────────────────────────────────────────────────────────

    /// <summary>
    /// Aus einer genannten Frist wird ein Vorgang.
    /// </summary>
    /// <remarks>
    /// Die Brücke zwischen den Abschnitten 2.4 und 2.5. Ohne sie stünde die Frist in einer
    /// Zeile, die niemand mehr aufschlägt — und das ist genau die Frage, die keine Ablage
    /// beantwortet.
    /// </remarks>
    [Fact]
    public async Task Aus_einer_genannten_Frist_wird_ein_Vorgang()
    {
        using var c = db.Context(haushalt);

        await Dienst(c).AddMaintenanceAsync(Eintrag("Jahreswartung", new(2026, 3, 10), new(2027, 3, 10)));

        var vorgang = Assert.Single(await Vorgaenge(c), v => v.Source == TaskSource.MaintenanceDue);

        Assert.Equal("Wartung fällig: Musterheizung", vorgang.Title);
        Assert.Equal(new DateOnly(2027, 3, 10), vorgang.DueOn);
        Assert.Contains("10.03.2026", vorgang.Detail, StringComparison.Ordinal);
    }

    /// <summary>Ohne genannte Frist entsteht kein Vorgang.</summary>
    [Fact]
    public async Task Ohne_Frist_entsteht_kein_Vorgang()
    {
        using var c = db.Context(haushalt);

        await Dienst(c).AddMaintenanceAsync(Eintrag("Pumpe getauscht", new(2026, 3, 10), null));

        Assert.DoesNotContain(await Vorgaenge(c), v => v.Source == TaskSource.MaintenanceDue);
    }

    /// <summary>
    /// Eine neue Wartung schiebt den Vorgang weiter, statt einen zweiten zu machen.
    /// </summary>
    /// <remarks>
    /// Der Vorgang hängt an der Anlage und nicht an der Wartungszeile. Hinge er an der Zeile,
    /// stünden nach drei Jahren drei Vorgänge nebeneinander, von denen zwei längst erledigt
    /// sind — und keiner wüsste, welcher gilt.
    /// </remarks>
    [Fact]
    public async Task Eine_neue_Wartung_schiebt_den_Vorgang_weiter()
    {
        using var c = db.Context(haushalt);
        var dienst = Dienst(c);

        await dienst.AddMaintenanceAsync(Eintrag("Wartung 2026", new(2026, 3, 10), new(2027, 3, 10)));
        await Vorgaenge(c);

        await dienst.AddMaintenanceAsync(Eintrag("Wartung 2027", new(2027, 3, 8), new(2028, 3, 8)));

        var vorgang = Assert.Single(await Vorgaenge(c), v => v.Source == TaskSource.MaintenanceDue);
        Assert.Equal(new DateOnly(2028, 3, 8), vorgang.DueOn);
    }

    /// <summary>
    /// Ein abgehakter Vorgang sperrt den nächsten Termin nicht.
    /// </summary>
    /// <remarks>
    /// <para><b>Die Falle, die beim Lesen von Upsert auffiel.</b> Upsert sucht die Zeile ohne
    /// Rücksicht auf ihren Zustand und lässt eine erledigte stehen — „eine erledigte Aufgabe
    /// wird nicht wiederbelebt“. Überall sonst ist das richtig; hier nicht, weil der Vorgang an
    /// der Anlage hängt und die ein Leben lang dieselbe bleibt.</para>
    /// <para>Wer den März-Termin abhakt, am selben Tag die Wartung einträgt und dabei den
    /// nächsten März nennt, bekäme über Upsert nie wieder einen Vorgang. Still, ohne Meldung,
    /// und erst in einem Jahr zu merken.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_abgehakter_Vorgang_sperrt_den_naechsten_Termin_nicht()
    {
        using var c = db.Context(haushalt);
        var dienst = Dienst(c);

        await dienst.AddMaintenanceAsync(Eintrag("Wartung 2026", new(2026, 3, 10), new(2027, 3, 10)));

        var erster = Assert.Single(await Vorgaenge(c), v => v.Source == TaskSource.MaintenanceDue);
        await new TaskService(c, TestDatabase.ClockAt(2027, 3, 8), new ObjectLabelService(c))
            .SetStateAsync(erster.Id, TaskState.Done);

        await dienst.AddMaintenanceAsync(Eintrag("Wartung 2027", new(2027, 3, 8), new(2028, 3, 8)));

        var offen = (await Vorgaenge(c))
            .Where(v => v.Source == TaskSource.MaintenanceDue && v.State != TaskState.Done)
            .ToList();

        Assert.Equal(new DateOnly(2028, 3, 8), Assert.Single(offen).DueOn);
    }

    /// <summary>
    /// Ein abgehakter Vorgang zu demselben Termin kommt nicht wieder.
    /// </summary>
    /// <remarks>
    /// Die Gegenprobe zur Prüfung darüber. Wer einen Termin abhakt, der noch aussteht, hat eine
    /// Entscheidung getroffen — vielleicht ist die Anlage stillgelegt. Eine Regel, die jeden
    /// abgehakten Vorgang wiederbelebt, wäre genauso falsch wie eine, die keinen wiederbelebt.
    /// </remarks>
    [Fact]
    public async Task Derselbe_abgehakte_Termin_kommt_nicht_wieder()
    {
        using var c = db.Context(haushalt);

        await Dienst(c).AddMaintenanceAsync(Eintrag("Wartung", new(2026, 3, 10), new(2027, 3, 10)));

        var vorgang = Assert.Single(await Vorgaenge(c), v => v.Source == TaskSource.MaintenanceDue);
        await new TaskService(c, TestDatabase.ClockAt(2026, 12, 9), new ObjectLabelService(c))
            .SetStateAsync(vorgang.Id, TaskState.Done);

        var danach = (await Vorgaenge(c))
            .Where(v => v.Source == TaskSource.MaintenanceDue)
            .ToList();

        Assert.Equal(TaskState.Done, Assert.Single(danach).State);
    }

    /// <summary>
    /// Mit der gelöschten Wartung geht ihr Vorgang.
    /// </summary>
    /// <remarks>
    /// Sonst stünde „Wartung fällig“ für eine Frist, die niemand mehr nennt — ein Vorgang, der
    /// zu nichts mehr führt und sich nur von Hand schließen lässt.
    /// </remarks>
    [Fact]
    public async Task Mit_der_geloeschten_Wartung_geht_ihr_Vorgang()
    {
        using var c = db.Context(haushalt);
        var dienst = Dienst(c);

        var zeile = await dienst.AddMaintenanceAsync(
            Eintrag("Wartung", new(2026, 3, 10), new(2027, 3, 10)));

        await Vorgaenge(c);
        Assert.True(await dienst.DeleteMaintenanceAsync(zeile!.Id));

        var offen = (await Vorgaenge(c))
            .Where(v => v.Source == TaskSource.MaintenanceDue && v.State != TaskState.Done);

        Assert.Empty(offen);
    }

    /// <summary>Auch am Fahrzeug wird aus einer Frist ein Vorgang.</summary>
    /// <remarks>
    /// Die Hauptuntersuchung ist der Fall, für den die meisten eine Erinnerung suchen. Eine
    /// Brücke, die nur am Haus trüge, hätte die Hälfte vergessen.
    /// </remarks>
    [Fact]
    public async Task Auch_am_Fahrzeug_wird_aus_einer_Frist_ein_Vorgang()
    {
        using var c = db.Context(haushalt);

        await Dienst(c).AddMaintenanceAsync(Eintrag(
            "Hauptuntersuchung", new(2026, 5, 1), new(2028, 5, 31),
            LinkTargetType.Vehicle, wagen));

        var vorgang = Assert.Single(await Vorgaenge(c), v => v.Source == TaskSource.MaintenanceDue);

        Assert.Equal("Wartung fällig: Musterwagen", vorgang.Title);
        Assert.Equal(new DateOnly(2028, 5, 31), vorgang.DueOn);
    }

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────────

    private AnlagenService Dienst(FinanzAppDbContext c)
        => new(c, TestDatabase.ClockAt(2026, 12, 9), new ObjectLabelService(c));

    private static async Task<IReadOnlyList<TaskItemDto>> Vorgaenge(FinanzAppDbContext c)
        => (await new TaskService(c, TestDatabase.ClockAt(2026, 12, 9), new ObjectLabelService(c))
            .GetListAsync()).Items;

    private SaveMaintenanceRequest Eintrag(
        string titel, DateOnly am, DateOnly? naechste,
        LinkTargetType? art = null, int? ziel = null, int? stand = null) => new()
    {
        TargetType = art ?? LinkTargetType.BuildingComponent,
        TargetId = ziel ?? anlage,
        PerformedOn = am,
        Kind = MaintenanceKind.Service,
        Title = titel,
        NextDueOn = naechste,
        Mileage = stand,
    };

    public void Dispose() => db.Dispose();
}
