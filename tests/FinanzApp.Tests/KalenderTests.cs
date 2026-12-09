using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Tests;

/// <summary>
/// Der Kalender: was in einem Zeitraum steht, und was darin nicht stehen darf.
/// </summary>
/// <remarks>
/// Drei Fallen tragen diese Prüfungen. Ein mehrtägiger Termin muss an jedem Tag erscheinen,
/// nicht nur am ersten. Ein Termin, der vor dem Zeitraum beginnt, muss trotzdem auftauchen.
/// Und ein privater Termin eines anderen darf unter keinen Umständen durchkommen.
/// </remarks>
public sealed class KalenderTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 9);
    private readonly int haushalt;

    public KalenderTests() => haushalt = database.AddHousehold("Pruefhaushalt");

    // ── Was im Zeitraum steht ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Ein Termin erscheint an seinem Tag, mit Uhrzeit.
    /// </summary>
    [Fact]
    public async Task Ein_Termin_erscheint_mit_Uhrzeit()
    {
        await AnlegenAsync("Zahnarzt", new DateOnly(2026, 12, 15), new TimeOnly(14, 30));

        var eintrag = Assert.Single(await LesenAsync(Dezember, DezemberEnde));

        Assert.Equal(CalendarEntryKind.Appointment, eintrag.Kind);
        Assert.Equal("Zahnarzt", eintrag.Title);
        Assert.Equal(new DateOnly(2026, 12, 15), eintrag.Day);
        Assert.Equal(new TimeOnly(14, 30), eintrag.At);
        Assert.False(eintrag.Continuation);
    }

    /// <summary>
    /// Ein ganztägiger Termin trägt keine Uhrzeit.
    /// </summary>
    /// <remarks>
    /// Mitternacht einzutragen wäre eine erfundene Angabe — und stünde als „00:00“ im Kalender,
    /// als hätte jemand sie gemacht.
    /// </remarks>
    [Fact]
    public async Task Ein_ganztaegiger_Termin_traegt_keine_Uhrzeit()
    {
        await AnlegenAsync("Feiertag", new DateOnly(2026, 12, 25));

        var eintrag = Assert.Single(await LesenAsync(Dezember, DezemberEnde));

        Assert.Null(eintrag.At);
        Assert.Null(eintrag.Until);
    }

    /// <summary>
    /// Ein mehrtägiger Termin steht an jedem seiner Tage.
    /// </summary>
    /// <remarks>
    /// <b>Sonst stünde ein Urlaub nur am Abreisetag im Kalender</b> — und die Woche davor sähe
    /// frei aus, in der man am wenigsten Zeit hat.
    /// </remarks>
    [Fact]
    public async Task Ein_mehrtaegiger_Termin_steht_an_jedem_Tag()
    {
        await AnlegenAsync(
            "Urlaub", new DateOnly(2026, 12, 20), bisTag: new DateOnly(2026, 12, 23));

        var eintraege = await LesenAsync(Dezember, DezemberEnde);

        Assert.Equal(4, eintraege.Count);
        Assert.Equal(
            [new(2026, 12, 20), new(2026, 12, 21), new(2026, 12, 22), new(2026, 12, 23)],
            eintraege.Select(e => e.Day));

        // Nur der erste Tag ist ein Anfang.
        Assert.False(eintraege[0].Continuation);
        Assert.All(eintraege.Skip(1), e => Assert.True(e.Continuation));
    }

    /// <summary>
    /// Ein Termin, der vor dem Zeitraum beginnt, erscheint trotzdem.
    /// </summary>
    /// <remarks>
    /// <b>Die Falle, an der ein naiver Filter zerbricht.</b> Gefragt nach „beginnt im Dezember“
    /// fiele ein Urlaub vom 28. November bis zum 3. Dezember heraus — und die ersten Tage des
    /// Monats sähen frei aus, obwohl man verreist ist.
    /// </remarks>
    [Fact]
    public async Task Ein_Termin_von_vorher_reicht_herein()
    {
        await AnlegenAsync(
            "Urlaub", new DateOnly(2026, 11, 28), bisTag: new DateOnly(2026, 12, 3));

        var eintraege = await LesenAsync(Dezember, DezemberEnde);

        Assert.Equal(3, eintraege.Count);
        Assert.Equal(new DateOnly(2026, 12, 1), eintraege[0].Day);
        Assert.Equal(new DateOnly(2026, 12, 3), eintraege[^1].Day);

        // Auch der erste sichtbare Tag ist eine Fortsetzung: Angefangen hat es im November.
        Assert.True(eintraege[0].Continuation);
        Assert.Null(eintraege[0].At);
    }

    /// <summary>
    /// Was ganz außerhalb liegt, bleibt draußen.
    /// </summary>
    [Fact]
    public async Task Was_ausserhalb_liegt_bleibt_draussen()
    {
        await AnlegenAsync("Vorher", new DateOnly(2026, 11, 30));
        await AnlegenAsync("Nachher", new DateOnly(2027, 1, 1));
        await AnlegenAsync("Mittendrin", new DateOnly(2026, 12, 15));

        var eintrag = Assert.Single(await LesenAsync(Dezember, DezemberEnde));

        Assert.Equal("Mittendrin", eintrag.Title);
    }

    // ── Die Fristen der Vorgänge ───────────────────────────────────────────────────────────

    /// <summary>
    /// Die Frist eines Vorgangs steht im Kalender.
    /// </summary>
    /// <remarks>
    /// Ohne sie stünde der Kalender am ersten Tag leer, während die Anwendung die Fristen
    /// längst kennt — und wer eine sucht, müsste raten, an welcher der beiden Stellen sie steht.
    /// </remarks>
    [Fact]
    public async Task Die_Frist_eines_Vorgangs_steht_im_Kalender()
    {
        await VorgangAsync("Heizung warten", new DateOnly(2026, 12, 12));

        var eintrag = Assert.Single(await LesenAsync(Dezember, DezemberEnde));

        Assert.Equal(CalendarEntryKind.Task, eintrag.Kind);
        Assert.Equal("Heizung warten", eintrag.Title);
        Assert.Null(eintrag.At);
        Assert.Equal(TaskState.Open, eintrag.State);
    }

    /// <summary>
    /// Eine verstrichene Frist ist als überfällig gekennzeichnet.
    /// </summary>
    [Fact]
    public async Task Eine_verstrichene_Frist_ist_ueberfaellig()
    {
        await VorgangAsync("Lange faellig", new DateOnly(2026, 12, 1));
        await VorgangAsync("Kommt noch", new DateOnly(2026, 12, 20));

        var eintraege = await LesenAsync(Dezember, DezemberEnde);

        Assert.True(eintraege.Single(e => e.Title == "Lange faellig").IsOverdue);
        Assert.False(eintraege.Single(e => e.Title == "Kommt noch").IsOverdue);
    }

    /// <summary>
    /// Ein erledigter Vorgang ist nicht überfällig, steht aber weiter da.
    /// </summary>
    /// <remarks>
    /// Er ist die Antwort auf „wann war die letzte Wartung?“ — genau dafür bleibt er nach einer
    /// Wiederholung stehen. Ihn aus dem Kalender zu nehmen hieße, diese Antwort zu verstecken.
    /// </remarks>
    [Fact]
    public async Task Ein_erledigter_Vorgang_bleibt_sichtbar_und_ist_nicht_ueberfaellig()
    {
        await VorgangAsync("Schon erledigt", new DateOnly(2026, 12, 1), TaskState.Done);

        var eintrag = Assert.Single(await LesenAsync(Dezember, DezemberEnde));

        Assert.Equal(TaskState.Done, eintrag.State);
        Assert.False(eintrag.IsOverdue);
    }

    /// <summary>
    /// Ein Vorgang ohne Frist steht nirgends.
    /// </summary>
    /// <remarks>
    /// Es gäbe keinen Tag, an den er gehörte. Ihn auf heute zu setzen wäre eine Behauptung.
    /// </remarks>
    [Fact]
    public async Task Ein_Vorgang_ohne_Frist_steht_nirgends()
    {
        await VorgangAsync("Irgendwann", null);

        Assert.Empty(await LesenAsync(Dezember, DezemberEnde));
    }

    // ── Privat und gemeinsam ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Ein privater Termin eines anderen ist unsichtbar.
    /// </summary>
    /// <remarks>
    /// <b>Die Prüfung, an der alles hängt.</b> Der Schalter „nur für mich“ ist die einzige
    /// Zusage, die der Kalender macht. Hielte sie nicht, wäre sie schlimmer als keine: Man
    /// trüge in dem Glauben ein, es sehe niemand.
    /// </remarks>
    [Fact]
    public async Task Ein_privater_Termin_eines_anderen_ist_unsichtbar()
    {
        var ich = await BenutzerAsync("ich@example.de");
        var anderer = await BenutzerAsync("anderer@example.de");

        await AnlegenAsync(
            "Geheim", new DateOnly(2026, 12, 15), privat: true, als: anderer);
        await AnlegenAsync(
            "Offen", new DateOnly(2026, 12, 16), als: anderer);

        var eintrag = Assert.Single(await LesenAsync(Dezember, DezemberEnde, als: ich));

        Assert.Equal("Offen", eintrag.Title);
    }

    /// <summary>
    /// Den eigenen privaten Termin sieht man.
    /// </summary>
    [Fact]
    public async Task Den_eigenen_privaten_Termin_sieht_man()
    {
        var ich = await BenutzerAsync("ich@example.de");

        await AnlegenAsync("Geheim", new DateOnly(2026, 12, 15), privat: true, als: ich);

        var eintrag = Assert.Single(await LesenAsync(Dezember, DezemberEnde, als: ich));

        Assert.Equal("Geheim", eintrag.Title);
        Assert.True(eintrag.IsPrivate);
    }

    /// <summary>
    /// Ohne Sitzung bleiben private Termine fort.
    /// </summary>
    /// <remarks>
    /// Ein Hintergrundlauf hat keinen angemeldeten Benutzer. Dann soll er weniger sehen, nie
    /// mehr — die Richtung, in die ein Filter im Zweifel irren darf.
    /// </remarks>
    [Fact]
    public async Task Ohne_Sitzung_bleiben_private_Termine_fort()
    {
        var jemand = await BenutzerAsync("jemand@example.de");

        await AnlegenAsync("Geheim", new DateOnly(2026, 12, 15), privat: true, als: jemand);
        await AnlegenAsync("Offen", new DateOnly(2026, 12, 16), als: jemand);

        var eintrag = Assert.Single(await LesenAsync(Dezember, DezemberEnde));

        Assert.Equal("Offen", eintrag.Title);
    }

    /// <summary>
    /// Ein privater Termin ohne Sitzung wird abgewiesen.
    /// </summary>
    /// <remarks>
    /// <b>Beim Lesen des eigenen Codes gefunden.</b> Der Eigentümer trägt die ganze Zusage von
    /// „nur für mich“. Ohne ihn entstünde ein Termin, den niemand mehr sieht — auch der nicht,
    /// der ihn eintrug — und im Fremdschlüssel stünde eine Null, die auf keinen Benutzer zeigt.
    /// </remarks>
    [Fact]
    public async Task Ein_privater_Termin_ohne_Sitzung_wird_abgewiesen()
        => Assert.Contains("angemeldeten", (await Assert.ThrowsAsync<ArgumentException>(
            () => Dienst().CreateAsync(new CreateAppointmentRequest
            {
                Title = "Heimlich",
                Day = new DateOnly(2026, 12, 15),
                IsPrivate = true,
            }))).Message);

    /// <summary>
    /// Den privaten Termin eines anderen kann man auch nicht löschen.
    /// </summary>
    /// <remarks>
    /// <b>Die Begründung dafür, dass der Wächter den Termin nicht kennt</b>, lautet: Was der
    /// Lesefilter nicht herausgibt, kann niemand ändern. Das ist eine Behauptung über den
    /// Schreibweg, und sie gehört nachgemessen — ein <c>Delete</c> ohne vorheriges Laden wäre
    /// genau die Lücke, die sie übersähe.
    /// </remarks>
    [Fact]
    public async Task Einen_fremden_privaten_Termin_kann_man_nicht_loeschen()
    {
        var ich = await BenutzerAsync("ich@example.de");
        var anderer = await BenutzerAsync("anderer@example.de");

        var fremd = await Dienst(anderer).CreateAsync(new CreateAppointmentRequest
        {
            Title = "Geheim",
            Day = new DateOnly(2026, 12, 15),
            IsPrivate = true,
        });

        Assert.False(await Dienst(ich).DeleteAsync(fremd.Id));

        // Beim Eigentümer steht er noch.
        Assert.Single(await LesenAsync(Dezember, DezemberEnde, als: anderer));

        // Und er selbst darf ihn löschen.
        Assert.True(await Dienst(anderer).DeleteAsync(fremd.Id));
        Assert.Empty(await LesenAsync(Dezember, DezemberEnde, als: anderer));
    }

    // ── Was abgewiesen wird ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Ein Termin ohne Titel wird abgewiesen.
    /// </summary>
    [Fact]
    public async Task Ein_Termin_ohne_Titel_wird_abgewiesen()
        => Assert.Contains("Titel", (await Assert.ThrowsAsync<ArgumentException>(
            () => Dienst().CreateAsync(new CreateAppointmentRequest
            {
                Title = "   ",
                Day = new DateOnly(2026, 12, 15),
            }))).Message);

    /// <summary>
    /// Eine Endzeit vor der Anfangszeit wird abgewiesen.
    /// </summary>
    [Fact]
    public async Task Eine_Endzeit_vor_dem_Anfang_wird_abgewiesen()
        => Assert.Contains("beginnt", (await Assert.ThrowsAsync<ArgumentException>(
            () => Dienst().CreateAsync(new CreateAppointmentRequest
            {
                Title = "Rueckwaerts",
                Day = new DateOnly(2026, 12, 15),
                At = new TimeOnly(16, 0),
                Until = new TimeOnly(15, 0),
            }))).Message);

    /// <summary>
    /// Eine Endzeit ohne Anfangszeit wird abgewiesen.
    /// </summary>
    /// <remarks>
    /// Sie ergäbe einen ganztägigen Termin, der um 15 Uhr endet — eine Angabe, die sich selbst
    /// widerspricht.
    /// </remarks>
    [Fact]
    public async Task Eine_Endzeit_ohne_Anfang_wird_abgewiesen()
        => Assert.Contains("Anfangszeit", (await Assert.ThrowsAsync<ArgumentException>(
            () => Dienst().CreateAsync(new CreateAppointmentRequest
            {
                Title = "Halb",
                Day = new DateOnly(2026, 12, 15),
                Until = new TimeOnly(15, 0),
            }))).Message);

    /// <summary>
    /// Ein letzter Tag vor dem ersten wird abgewiesen.
    /// </summary>
    [Fact]
    public async Task Ein_letzter_Tag_vor_dem_ersten_wird_abgewiesen()
        => Assert.Contains("vor dem ersten", (await Assert.ThrowsAsync<ArgumentException>(
            () => Dienst().CreateAsync(new CreateAppointmentRequest
            {
                Title = "Rueckwaerts",
                Day = new DateOnly(2026, 12, 15),
                UntilDay = new DateOnly(2026, 12, 10),
            }))).Message);

    /// <summary>
    /// Ein Zeitraum, dessen Ende vor dem Anfang liegt, wird abgewiesen.
    /// </summary>
    [Fact]
    public async Task Ein_rueckwaertiger_Zeitraum_wird_abgewiesen()
        => await Assert.ThrowsAsync<ArgumentException>(
            () => Dienst().GetRangeAsync(DezemberEnde, Dezember));

    // ── Reihenfolge ────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Ganztägiges steht vor den Uhrzeiten desselben Tages.
    /// </summary>
    /// <remarks>
    /// Es gilt für den Tag als Ganzes. Zwischen zwei Uhrzeiten einsortiert wäre es eine
    /// Behauptung über seine Lage im Tag.
    /// </remarks>
    [Fact]
    public async Task Ganztaegiges_steht_vor_den_Uhrzeiten()
    {
        var tag = new DateOnly(2026, 12, 15);

        await AnlegenAsync("Nachmittags", tag, new TimeOnly(15, 0));
        await AnlegenAsync("Morgens", tag, new TimeOnly(9, 0));
        await AnlegenAsync("Ganztaegig", tag);
        await VorgangAsync("Frist", tag);

        var titel = (await LesenAsync(Dezember, DezemberEnde)).Select(e => e.Title).ToList();

        // Ganztägiges zuerst — darunter die Frist, die nie eine Uhrzeit hat.
        Assert.Equal(["Ganztaegig", "Frist", "Morgens", "Nachmittags"], titel);
    }

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────────

    private static readonly DateOnly Dezember = new(2026, 12, 1);
    private static readonly DateOnly DezemberEnde = new(2026, 12, 31);

    private CalendarService Dienst(int? als = null)
        => new(database.Context(haushalt, als ?? 0), clock);

    private async Task<IReadOnlyList<CalendarEntryDto>> LesenAsync(
        DateOnly von, DateOnly bis, int? als = null)
        => (await Dienst(als).GetRangeAsync(von, bis)).Entries;

    private async Task AnlegenAsync(
        string titel, DateOnly tag, TimeOnly? zeit = null, TimeOnly? bisZeit = null,
        DateOnly? bisTag = null, bool privat = false, int? als = null)
        => await Dienst(als).CreateAsync(new CreateAppointmentRequest
        {
            Title = titel,
            Day = tag,
            At = zeit,
            Until = bisZeit,
            UntilDay = bisTag,
            IsPrivate = privat,
        });

    private async Task VorgangAsync(
        string titel, DateOnly? frist, TaskState zustand = TaskState.Open)
    {
        using var context = database.Context(haushalt);

        context.TaskItems.Add(new TaskItem
        {
            HouseholdId = haushalt,
            Title = titel,
            DueOn = frist,
            State = zustand,
            Source = TaskSource.Manual,
        });

        await context.SaveChangesAsync();
    }

    private async Task<int> BenutzerAsync(string email)
    {
        using var context = database.Context(haushalt);

        var user = new User
        {
            HouseholdId = haushalt,
            Name = email.Split('@')[0],
            Email = email,
            PasswordHash = "egal",
            Role = HouseholdRole.Owner,
            CreatedAt = clock.Now,
        };

        context.Users.Add(user);
        await context.SaveChangesAsync();

        return user.Id;
    }

    public void Dispose() => database.Dispose();
}
