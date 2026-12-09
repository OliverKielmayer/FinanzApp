using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Tests;

/// <summary>
/// Ein Vorgang, der wiederkehrt.
/// </summary>
/// <remarks>
/// <para>Die Heizung wird jedes Jahr gewartet, der TÜV alle zwei Jahre fällig, der Zählerstand
/// am Monatsletzten abgelesen. Bisher musste man jeden dieser Vorgänge nach dem Abhaken von
/// Hand neu anlegen — und wer das einmal vergisst, erfährt es erst, wenn die Frist vorbei
/// ist.</para>
/// <para><b>Es entsteht eine neue Zeile, die Frist wird nicht verschoben.</b> Die Alternative
/// wäre schlanker, nähme aber die Antwort auf genau die Frage mit, wegen der man so etwas
/// führt: <em>Wann war die letzte Wartung?</em></para>
/// <para><b>Nur von Hand angelegte Vorgänge wiederholen sich.</b> Was aus einer Rechnung oder
/// einer Frist am Beleg entsteht, entsteht beim nächsten Abgleich ohnehin neu — ein Nachfolger
/// wäre eine Zeile, hinter der nichts steht.</para>
/// </remarks>
public sealed class TaskRepeatTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 11, 7);

    // ── Dass überhaupt einer nachrückt ─────────────────────────────────────────────────────

    [Fact]
    public async Task Ein_wiederkehrender_Vorgang_legt_beim_Abhaken_den_naechsten_an()
    {
        var erster = await AnlegenAsync(
            "Heizung warten", new DateOnly(2026, 11, 20), RecurrenceUnit.Year);

        Assert.True(await AbhakenAsync(erster.Id));

        var naechster = await EinzigerOffenerAsync();

        Assert.NotEqual(erster.Id, naechster.Id);
        Assert.Equal(new DateOnly(2027, 11, 20), naechster.DueOn);
        Assert.Equal("Heizung warten", naechster.Title);
    }

    /// <summary>
    /// Der abgehakte bleibt abgehakt und steht weiter da.
    /// </summary>
    /// <remarks>
    /// Er ist die Antwort auf „wann war die letzte Wartung“. Ginge er verloren, wäre die
    /// Wiederholung nur eine Frist, die sich selbst verschiebt.
    /// </remarks>
    [Fact]
    public async Task Der_erledigte_Vorgaenger_bleibt_als_Nachweis_stehen()
    {
        var erster = await AnlegenAsync(
            "Heizung warten", new DateOnly(2026, 11, 20), RecurrenceUnit.Year);

        await AbhakenAsync(erster.Id);

        var erledigt = Assert.Single(await MitZustandAsync(TaskState.Done));

        Assert.Equal(erster.Id, erledigt.Id);
        Assert.Equal(new DateOnly(2026, 11, 20), erledigt.DueOn);
    }

    /// <summary>Ohne Wiederholung rückt nichts nach — der Haken bleibt, was er war.</summary>
    [Fact]
    public async Task Ein_einmaliger_Vorgang_laesst_nichts_zurueck()
    {
        var einmalig = await AnlegenAsync("Zum Amt gehen", new DateOnly(2026, 11, 20));

        await AbhakenAsync(einmalig.Id);

        Assert.Empty(await MitZustandAsync(TaskState.Open));
    }

    // ── Wann der nächste fällig wird ───────────────────────────────────────────────────────

    /// <summary>
    /// Ein Termin am Monatsletzten wandert nicht nach vorn.
    /// </summary>
    /// <remarks>
    /// <para><b>Die Falle.</b> Der 31. Januar plus ein Monat ist der 28. Februar — kürzer geht
    /// der Monat nicht. Wer von dort weiterrechnet, landet am 28. März und bleibt für immer
    /// dort: Aus dem Monatsletzten wird nach einem Jahr der Achtundzwanzigste.</para>
    /// <para>Gerechnet wird deshalb vom <see cref="TaskItem.RepeatAnchor"/>, der ersten Frist
    /// der Reihe, und nicht von der Frist des Vorgängers.</para>
    /// <para><b>Warum bis zum vierten Glied gezählt wird.</b> Der Anker muss zweierlei
    /// aushalten: dass von ihm gerechnet wird, und dass er unverändert weitergereicht wird.
    /// Das Erste zeigt sich am dritten Glied. Das Zweite erst am vierten — reichte der
    /// Nachfolger statt des Ankers seine eigene Frist weiter, bliebe das bis dahin verdeckt,
    /// weil die erste Frist der Reihe und der Anker dasselbe Datum sind.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_Termin_am_Monatsletzten_wandert_nicht_nach_vorn()
    {
        var erster = await AnlegenAsync(
            "Zählerstand ablesen", new DateOnly(2027, 1, 31), RecurrenceUnit.Month);

        await AbhakenAsync(erster.Id);
        var zweiter = await EinzigerOffenerAsync();
        Assert.Equal(new DateOnly(2027, 2, 28), zweiter.DueOn);

        await AbhakenAsync(zweiter.Id);
        var dritter = await EinzigerOffenerAsync();
        Assert.Equal(new DateOnly(2027, 3, 31), dritter.DueOn);

        await AbhakenAsync(dritter.Id);
        var vierter = await EinzigerOffenerAsync();
        Assert.Equal(new DateOnly(2027, 4, 30), vierter.DueOn);
    }

    /// <summary>
    /// Wer zu spät abhakt, bekommt keinen Termin in der Vergangenheit.
    /// </summary>
    /// <remarks>
    /// Ein monatlicher Vorgang, der seit zehn Monaten liegt, hätte sonst eine Frist, die beim
    /// Anlegen schon überfällig ist — und beim nächsten Abhaken wieder.
    /// </remarks>
    [Fact]
    public async Task Ein_spaet_abgehakter_Vorgang_rueckt_bis_hinter_heute()
    {
        var alt = await AnlegenAsync(
            "Zählerstand ablesen", new DateOnly(2026, 1, 20), RecurrenceUnit.Month);

        await AbhakenAsync(alt.Id);

        var naechster = await EinzigerOffenerAsync();

        Assert.Equal(new DateOnly(2026, 11, 20), naechster.DueOn);
        Assert.True(naechster.DueOn > clock.Today);
    }

    /// <summary>
    /// Wer früh abhakt, überspringt den eigenen Termin nicht.
    /// </summary>
    /// <remarks>
    /// <para>Gerechnet wird ab der späteren der beiden Marken — der eigenen Frist und heute.
    /// Wäre es immer heute, käme bei einem pünktlich erledigten Vorgang der Termin heraus, den
    /// man gerade abgehakt hat.</para>
    /// <para><b>Warum zweimal abgehakt wird.</b> Beim ersten Durchgang stellt sich die Frage
    /// nicht: Anker und Frist sind dasselbe Datum, und gerechnet wird ohnehin ab einem vollen
    /// Schritt. Ob ab heute oder ab der Frist gerechnet wird, trennt sich erst, wenn der
    /// Vorgang eine Frist hat, die der Anker nicht mehr ist.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_frueh_abgehakter_Vorgang_bekommt_den_naechsten_regulaeren_Termin()
    {
        var erster = await AnlegenAsync(
            "Heizung warten", new DateOnly(2026, 12, 1), RecurrenceUnit.Year);

        await AbhakenAsync(erster.Id);
        var zweiter = await EinzigerOffenerAsync();
        Assert.Equal(new DateOnly(2027, 12, 1), zweiter.DueOn);

        // Ein volles Jahr vor seiner Frist abgehakt.
        await AbhakenAsync(zweiter.Id);

        Assert.Equal(new DateOnly(2028, 12, 1), (await EinzigerOffenerAsync()).DueOn);
    }

    /// <summary>Alle zwei Jahre heißt alle zwei Jahre, nicht jedes.</summary>
    [Fact]
    public async Task Ein_Abstand_groesser_als_eins_wird_eingehalten()
    {
        var erster = await AnlegenAsync(
            "TÜV", new DateOnly(2026, 11, 20), RecurrenceUnit.Year, alle: 2);

        await AbhakenAsync(erster.Id);

        Assert.Equal(new DateOnly(2028, 11, 20), (await EinzigerOffenerAsync()).DueOn);
    }

    // ── Was der Nachfolger mitbekommt ──────────────────────────────────────────────────────

    /// <summary>
    /// Der Nachfolger erbt die Regel, sonst wäre die Reihe nach einem Durchgang zu Ende.
    /// </summary>
    [Fact]
    public async Task Der_Nachfolger_wiederholt_sich_selbst_weiter()
    {
        var erster = await AnlegenAsync(
            "Heizung warten", new DateOnly(2026, 11, 20), RecurrenceUnit.Year);

        await AbhakenAsync(erster.Id);
        var zweiter = await EinzigerOffenerAsync();

        await AbhakenAsync(zweiter.Id);

        Assert.Equal(new DateOnly(2028, 11, 20), (await EinzigerOffenerAsync()).DueOn);
    }

    /// <summary>Beschreibung und Ziel wandern mit: Sie gehören zur Sache, nicht zum Termin.</summary>
    [Fact]
    public async Task Der_Nachfolger_erbt_Beschreibung_und_Ziel()
    {
        var haus = Haus();

        var erster = await AnlegenAsync(
            "Heizung warten", new DateOnly(2026, 11, 20), RecurrenceUnit.Year,
            beschreibung: "Brennerwartung durch den Kundendienst",
            art: LinkTargetType.Property, ziel: haus);

        await AbhakenAsync(erster.Id);

        var naechster = await EinzigerOffenerAsync();

        Assert.Equal("Brennerwartung durch den Kundendienst", naechster.Detail);
        Assert.Equal(LinkTargetType.Property, naechster.SourceType);
        Assert.Equal(haus, naechster.SourceId);
    }

    /// <summary>
    /// Ein wiederkehrender Vorgang mit Ziel bekommt seinen Nachfolger.
    /// </summary>
    /// <remarks>
    /// <para><b>Die Falle.</b> Über Haushalt, Quelle, Zielart und Ziel liegt ein eindeutiger
    /// Index — er sorgt dafür, dass ein abgeleiteter Vorgang nicht bei jedem Lauf erneut
    /// entsteht. Gefiltert war er allein darauf, dass ein Ziel gesetzt ist. Der erledigte
    /// Vorgänger belegte die Stelle damit weiter, und das Anlegen des Nachfolgers scheiterte
    /// an der Datenbank.</para>
    /// <para>Dass dabei nichts wiederbelebt wird, hält weiter der Dienst fest: Er sieht den
    /// erledigten und rührt ihn nicht an. Der Index ist der zweite Riegel, und er hängt jetzt
    /// nur noch vor den offenen.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_wiederkehrender_Vorgang_am_Haus_bekommt_seinen_Nachfolger()
    {
        var haus = Haus();

        var erster = await AnlegenAsync(
            "Heizung warten", new DateOnly(2026, 11, 20), RecurrenceUnit.Year,
            art: LinkTargetType.Property, ziel: haus);

        await AbhakenAsync(erster.Id);

        using var context = database.Context();

        Assert.Equal(2, context.TaskItems.Count(t => t.SourceId == haus));
    }

    // ── Wo die Wiederholung nicht hingehört ────────────────────────────────────────────────

    /// <summary>
    /// Eine Wiederholung ohne Frist hat keinen Anker.
    /// </summary>
    /// <remarks>
    /// Abgewiesen statt stillschweigend ignoriert: Wer „jeden Monat“ einstellt und keine erste
    /// Frist nennt, bekäme sonst einen Vorgang, der sich nie wiederholt, und erführe es nie.
    /// </remarks>
    [Fact]
    public async Task Ohne_erste_Frist_gibt_es_keine_Wiederholung()
    {
        var fehler = await Assert.ThrowsAsync<ArgumentException>(
            () => AnlegenAsync("Heizung warten", frist: null, RecurrenceUnit.Year));

        Assert.Contains("Frist", fehler.Message);
    }

    /// <summary>Ein Abstand von null Monaten wäre eine Endlosschleife mit Termin.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Ein_Abstand_unter_eins_wird_abgewiesen(int alle)
        => await Assert.ThrowsAsync<ArgumentException>(
            () => AnlegenAsync("Heizung warten", new DateOnly(2026, 11, 20),
                RecurrenceUnit.Month, alle));

    /// <summary>
    /// Ein Abstand unter eins hält die Rechnung nicht an.
    /// </summary>
    /// <remarks>
    /// <para>Das Anlegen weist ihn ab, und auf dem gewöhnlichen Weg kommt er nicht in die
    /// Datenbank. Aber die Spalte stand in der Wanderung beinahe mit der Vorgabe null da, und
    /// mit ihr wäre jeder vorhandene Vorgang eine Zeile gewesen, die den Dienst anhält, sobald
    /// jemand an ihr eine Wiederholung einschaltet.</para>
    /// <para>Geprüft wird die Rechnung selbst, nicht der Weg dorthin: Eine Schleife, die nie
    /// endet, lässt sich über den Dienst nicht beobachten, sondern nur abwarten.</para>
    /// </remarks>
    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void Ein_Abstand_unter_eins_zaehlt_als_einer(int alle)
        => Assert.Equal(
            new DateOnly(2026, 12, 20),
            TaskService.NaechsteFrist(
                new DateOnly(2026, 11, 20), RecurrenceUnit.Month, alle, new DateOnly(2026, 11, 20)));

    /// <summary>
    /// Ein abgeleiteter Vorgang wiederholt sich nicht.
    /// </summary>
    /// <remarks>
    /// Er spiegelt den Stand einer Sache und entsteht beim nächsten Abgleich von selbst neu,
    /// solange die Sache offen ist. Ein Nachfolger wäre eine zweite Zeile zu derselben
    /// Rechnung — und wenn die Rechnung bezahlt ist, eine Zeile hinter der nichts steht.
    /// </remarks>
    [Fact]
    public async Task Ein_abgeleiteter_Vorgang_laesst_keinen_Nachfolger_zurueck()
    {
        int id;

        using (var context = database.Context())
        {
            context.TaskItems.Add(new TaskItem
            {
                Title = "Rechnung prüfen",
                DueOn = new DateOnly(2026, 11, 20),
                State = TaskState.Open,
                Source = TaskSource.DocumentAction,
                RepeatUnit = RecurrenceUnit.Year,
                RepeatEvery = 1,
                RepeatAnchor = new DateOnly(2026, 11, 20),
                CreatedAt = clock.Now,
            });

            context.SaveChanges();
            id = context.TaskItems.Single().Id;
        }

        await AbhakenAsync(id);

        Assert.Empty(await MitZustandAsync(TaskState.Open));
    }

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────────

    private int Haus()
    {
        using var context = database.Context();

        var haus = new Property
        {
            Name = "Musterhaus",
            Kind = PropertyKind.House,
        };

        context.Properties.Add(haus);
        context.SaveChanges();
        return haus.Id;
    }

    private async Task<TaskItemDto> AnlegenAsync(
        string titel,
        DateOnly? frist,
        RecurrenceUnit? einheit = null,
        int alle = 1,
        string? beschreibung = null,
        LinkTargetType? art = null,
        int? ziel = null,
        TaskPriority rang = TaskPriority.Normal,
        int? vorlauf = null)
    {
        using var context = database.Context();

        return await Vorgaenge(context).CreateAsync(new CreateTaskRequest
        {
            Title = titel,
            Detail = beschreibung,
            DueOn = frist,
            RepeatUnit = einheit,
            RepeatEvery = alle,
            SourceType = art,
            SourceId = ziel,
            Priority = rang,
            RemindDaysBefore = vorlauf,
        });
    }

    // ── Einstufung und Erinnerung ─────────────────────────────────────────

    /// <summary>
    /// Eine wichtige Sache ohne Frist steht vor einer normalen mit Frist.
    /// </summary>
    /// <remarks>
    /// <b>Der Mangel, wegen dem es die Einstufung gibt.</b> Sortiert wurde allein nach Frist,
    /// und wer keine hat, landete hinter allen, die eine haben — <c>DateOnly.MaxValue</c>.
    /// Die wichtigste Sache war damit die unsichtbarste.
    /// </remarks>
    [Fact]
    public async Task Wichtig_ohne_Frist_steht_vor_normal_mit_Frist()
    {
        await AnlegenAsync("Mit Frist", new DateOnly(2026, 11, 20));
        await AnlegenAsync("Wichtig, ohne Frist", frist: null, rang: TaskPriority.High);

        var offen = await MitZustandAsync(TaskState.Open);

        Assert.Equal("Wichtig, ohne Frist", offen[0].Title);
        Assert.Equal("Mit Frist", offen[1].Title);
    }

    /// <summary>
    /// Überfällig schlägt wichtig.
    /// </summary>
    /// <remarks>
    /// Die Gegenprobe: Die Einstufung darf die verpasste Frist nicht verdecken. Eine Mahnung
    /// von gestern ist dringender als etwas, das jemand irgendwann als wichtig angehakt hat.
    /// </remarks>
    [Fact]
    public async Task Ueberfaellig_steht_vor_wichtig()
    {
        await AnlegenAsync("Wichtig", frist: null, rang: TaskPriority.High);
        await AnlegenAsync("Überfällig", new DateOnly(2026, 11, 1));

        var offen = await MitZustandAsync(TaskState.Open);

        Assert.Equal("Überfällig", offen[0].Title);
    }

    /// <summary>
    /// Der Vorlauf holt einen Vorgang nach vorn, sobald er greift.
    /// </summary>
    /// <remarks>
    /// Der Zweck des ganzen Feldes. Ohne diese Wirkung wäre der Vorlauf eine Angabe, die
    /// gespeichert wird und nichts tut — an der Liste sähe niemand einen Unterschied.
    /// </remarks>
    [Fact]
    public async Task Was_heute_erinnert_rueckt_nach_vorn()
    {
        // Heute ist der 07.11.2026. Der erste ist frueher faellig, erinnert aber noch nicht.
        await AnlegenAsync("Fällig bald", new DateOnly(2026, 11, 20));
        await AnlegenAsync("Erinnert heute", new DateOnly(2026, 11, 30), vorlauf: 23);

        var offen = await MitZustandAsync(TaskState.Open);

        Assert.Equal("Erinnert heute", offen[0].Title);
        Assert.True(offen[0].RemindsNow);
        Assert.False(offen[1].RemindsNow);
    }

    /// <summary>
    /// Vor dem Vorlauf erinnert nichts.
    /// </summary>
    /// <remarks>
    /// Die Eichung in der Prüfung selbst: Ein <c>RemindsNow</c>, das immer wahr ist, bestünde
    /// die vorige Prüfung genauso — und wäre wertlos.
    /// </remarks>
    [Fact]
    public async Task Vor_dem_Vorlauf_erinnert_nichts()
    {
        var vorgang = await AnlegenAsync(
            "Noch lange hin", new DateOnly(2026, 12, 31), vorlauf: 7);

        Assert.False(vorgang.RemindsNow);
        Assert.Equal(7, vorgang.RemindDaysBefore);
    }

    /// <summary>
    /// Ein erledigter Vorgang erinnert nicht mehr.
    /// </summary>
    /// <remarks>
    /// Sonst stünde er nach dem Abhaken weiter oben, und das Abhaken wäre folgenlos.
    /// </remarks>
    [Fact]
    public async Task Ein_erledigter_erinnert_nicht_mehr()
    {
        var vorgang = await AnlegenAsync(
            "Erinnert heute", new DateOnly(2026, 11, 30), vorlauf: 23);

        Assert.True(vorgang.RemindsNow);
        Assert.True(await AbhakenAsync(vorgang.Id));

        var erledigt = Assert.Single(await MitZustandAsync(TaskState.Done));
        Assert.False(erledigt.RemindsNow);
    }

    /// <summary>
    /// Eine Erinnerung ohne Frist wird abgewiesen.
    /// </summary>
    /// <remarks>
    /// Aus demselben Grund wie die Wiederholung ohne Frist: Es gibt keinen Tag, von dem aus zu
    /// rechnen wäre. Stillschweigend anzunehmen hieße, ein Feld zu füllen, das nie greift.
    /// </remarks>
    [Fact]
    public async Task Eine_Erinnerung_ohne_Frist_wird_abgewiesen()
    {
        var fehler = await Assert.ThrowsAsync<ArgumentException>(
            () => AnlegenAsync("Ohne Frist", frist: null, vorlauf: 14));

        Assert.Contains("Frist", fehler.Message);
    }

    /// <summary>
    /// Der Nachfolger einer Reihe erbt Einstufung und Vorlauf.
    /// </summary>
    /// <remarks>
    /// <b>Ohne das verfällt beides beim ersten Abhaken.</b> Die Reihe liefe weiter, aber der
    /// Nachfolger wäre auf normal zurückgefallen und ohne Erinnerung — lautlos, denn er sieht
    /// aus wie ein ordentlicher Vorgang. Genau die Art Verlust, die niemandem auffällt, weil
    /// nichts fehlt, das man sehen könnte.
    /// </remarks>
    [Fact]
    public async Task Der_Nachfolger_erbt_Einstufung_und_Vorlauf()
    {
        var erster = await AnlegenAsync(
            "Wartung", new DateOnly(2026, 11, 20), RecurrenceUnit.Month, alle: 3,
            rang: TaskPriority.High, vorlauf: 10);

        Assert.True(await AbhakenAsync(erster.Id));

        var nachfolger = await EinzigerOffenerAsync();

        Assert.Equal(TaskPriority.High, nachfolger.Priority);
        Assert.Equal(10, nachfolger.RemindDaysBefore);
    }

    private async Task<bool> AbhakenAsync(int id)
    {
        using var context = database.Context();
        return await Vorgaenge(context).SetStateAsync(id, TaskState.Done);
    }

    private async Task<IReadOnlyList<TaskItemDto>> MitZustandAsync(TaskState zustand)
    {
        using var context = database.Context();
        return (await Vorgaenge(context).GetListAsync(zustand)).Items;
    }

    private async Task<TaskItemDto> EinzigerOffenerAsync()
        => Assert.Single(await MitZustandAsync(TaskState.Open));

    private TaskService Vorgaenge(FinanzAppDbContext context)
        => new(context, clock, new ObjectLabelService(context));

    public void Dispose() => database.Dispose();
}
