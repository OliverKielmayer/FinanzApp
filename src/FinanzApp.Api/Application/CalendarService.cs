using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Application;

/// <summary>
/// Was in einem Zeitraum ansteht — Termine und die Fristen der Vorgänge.
/// </summary>
/// <remarks>
/// <para><b>Der Dienst liest aus zwei Tabellen und sonst keiner.</b> Dass Verträge, Rechnungen
/// und Arztrechnungen auch Daten tragen, ist richtig — aber aus ihnen entstehen bereits
/// Vorgänge. Sie hier noch einmal zu lesen hieße, jede Kündigungsfrist zweimal anzuzeigen.</para>
/// <para><b>Der Zeitraum ist der sichtbare, nicht der Monat.</b> Ein Monatsgitter zeigt vorn und
/// hinten Tage der Nachbarmonate. Fragte die Ansicht nur den Monat ab, blieben diese Tage immer
/// leer — und ein Termin am ersten Dezember wäre im Novembergitter unsichtbar, obwohl sein
/// Kästchen danebensteht.</para>
/// </remarks>
public sealed class CalendarService(FinanzAppDbContext db, IClock clock)
{
    /// <summary>Was zwischen zwei Tagen ansteht, beide eingeschlossen.</summary>
    public async Task<CalendarRangeDto> GetRangeAsync(
        DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (to < from)
        {
            throw new ArgumentException("Das Ende liegt vor dem Anfang.");
        }

        var heute = DateOnly.FromDateTime(clock.Now);

        var eintraege = new List<CalendarEntryDto>();
        eintraege.AddRange(await TermineAsync(from, to, ct));
        eintraege.AddRange(await FristenAsync(from, to, heute, ct));

        return new CalendarRangeDto
        {
            From = from,
            To = to,

            // Ganztägiges zuerst: Es gilt für den Tag als Ganzes und wäre zwischen zwei
            // Uhrzeiten einsortiert eine Behauptung über seine Lage im Tag.
            Entries = eintraege
                .OrderBy(e => e.Day)
                .ThenBy(e => e.At ?? TimeOnly.MinValue)
                .ThenBy(e => e.Kind)
                .ThenBy(e => e.Title)
                .ToList(),
        };
    }

    /// <summary>Einen Termin anlegen.</summary>
    public async Task<CalendarEntryDto> CreateAsync(
        CreateAppointmentRequest request, CancellationToken ct = default)
    {
        var titel = request.Title?.Trim();

        if (string.IsNullOrWhiteSpace(titel))
        {
            throw new ArgumentException("Ein Termin braucht einen Titel.");
        }

        if (request.Until is not null && request.At is null)
        {
            throw new ArgumentException(
                "Eine Endzeit ohne Anfangszeit ergibt keinen Termin.");
        }

        if (request.At is { } anfang && request.Until is { } ende && ende <= anfang)
        {
            throw new ArgumentException(
                "Der Termin endet, bevor er beginnt.");
        }

        if (request.UntilDay is { } letzter && letzter < request.Day)
        {
            throw new ArgumentException(
                "Der letzte Tag liegt vor dem ersten.");
        }

        // **Privat ohne Sitzung ginge nicht auf.** Der Eigentümer trägt die ganze Zusage: Ohne
        // ihn wäre „nur für mich“ ein Termin, den niemand mehr sieht — auch der nicht, der ihn
        // eintrug. Und eine Null in den Fremdschlüssel zu schreiben hieße, auf einen Benutzer
        // zu zeigen, den es nicht gibt.
        if (request.IsPrivate && db.CurrentUserId == 0)
        {
            throw new ArgumentException(
                "Ein privater Termin braucht einen angemeldeten Benutzer.");
        }

        var ganztags = request.At is null;

        var termin = new Appointment
        {
            Title = titel,
            Detail = Leer(request.Detail),
            Location = Leer(request.Location),
            StartsAt = request.Day.ToDateTime(request.At ?? TimeOnly.MinValue),
            AllDay = ganztags,

            // **Der Eigentümer wird nur bei „privat“ gesetzt.** Bei einem Termin des Haushalts
            // wäre er eine Angabe ohne Wirkung — und eine, die beim nächsten Lesen aussieht wie
            // eine Einschränkung, die es nicht gibt.
            PrivateToOwner = request.IsPrivate,
            OwnerUserId = request.IsPrivate ? db.CurrentUserId : null,

            CreatedAt = clock.Now,
        };

        termin.EndsAt = (request.UntilDay, request.Until) switch
        {
            ({ } tag, { } zeit) => tag.ToDateTime(zeit),
            ({ } tag, null) => tag.ToDateTime(TimeOnly.MinValue),
            (null, { } zeit) => request.Day.ToDateTime(zeit),
            _ => null,
        };

        db.Appointments.Add(termin);
        await db.SaveChangesAsync(ct);

        return Zeile(termin, request.Day);
    }

    /// <summary>Einen Termin löschen. Gibt zurück, ob einer da war.</summary>
    public async Task<bool> DeleteAsync(int id, CancellationToken ct = default)
    {
        var termin = await db.Appointments.FirstOrDefaultAsync(a => a.Id == id, ct);

        if (termin is null)
        {
            return false;
        }

        db.Appointments.Remove(termin);
        await db.SaveChangesAsync(ct);

        return true;
    }

    // ── Termine ────────────────────────────────────────────────────────────────────────────

    private async Task<List<CalendarEntryDto>> TermineAsync(
        DateOnly from, DateOnly to, CancellationToken ct)
    {
        var vonZeit = from.ToDateTime(TimeOnly.MinValue);
        var bisZeit = to.ToDateTime(TimeOnly.MaxValue);

        // **Die Bedingung ist Überschneidung, nicht Beginn.** Ein Urlaub, der im November
        // anfängt und im Dezember endet, steht im Dezembergitter — gefragt nach „beginnt im
        // Dezember“ fiele er heraus, und die ersten Tage sähen frei aus.
        var termine = await db.Appointments
            .Where(a => a.StartsAt <= bisZeit && (a.EndsAt ?? a.StartsAt) >= vonZeit)
            .AsNoTracking()
            .ToListAsync(ct);

        var zeilen = new List<CalendarEntryDto>();

        foreach (var termin in termine)
        {
            var erster = DateOnly.FromDateTime(termin.StartsAt);
            var letzter = termin.EndsAt is { } ende ? DateOnly.FromDateTime(ende) : erster;

            // Jeder Tag der Spanne bekommt eine Zeile, aber nur die sichtbaren.
            var tag = erster > from ? erster : from;
            var schluss = letzter < to ? letzter : to;

            for (; tag <= schluss; tag = tag.AddDays(1))
            {
                zeilen.Add(Zeile(termin, tag));
            }
        }

        return zeilen;
    }

    private static CalendarEntryDto Zeile(Appointment termin, DateOnly tag)
    {
        var erster = DateOnly.FromDateTime(termin.StartsAt);
        var letzter = termin.EndsAt is { } e ? DateOnly.FromDateTime(e) : erster;
        var fortsetzung = tag > erster;

        return new CalendarEntryDto
        {
            Kind = CalendarEntryKind.Appointment,
            Id = termin.Id,
            Title = termin.Title,
            Detail = termin.Detail,
            Location = termin.Location,
            Day = tag,

            // Die Uhrzeit gilt für den ersten Tag. An einem Folgetag wäre sie falsch: Der Termin
            // läuft dort schon.
            At = termin.AllDay || fortsetzung
                ? null
                : TimeOnly.FromDateTime(termin.StartsAt),

            Until = termin.AllDay || letzter != tag || termin.EndsAt is not { } ende
                ? null
                : TimeOnly.FromDateTime(ende) == TimeOnly.MinValue
                    ? null
                    : TimeOnly.FromDateTime(ende),

            Continuation = fortsetzung,
            IsPrivate = termin.PrivateToOwner,
        };
    }

    // ── Fristen ────────────────────────────────────────────────────────────────────────────

    private async Task<List<CalendarEntryDto>> FristenAsync(
        DateOnly from, DateOnly to, DateOnly heute, CancellationToken ct)
    {
        // Erledigte kommen mit. Sie sind die Antwort auf „wann war die letzte Wartung?“ — und
        // genau dafür bleibt der abgehakte Vorgang nach einer Wiederholung stehen.
        var vorgaenge = await db.TaskItems
            .Where(t => t.DueOn != null && t.DueOn >= from && t.DueOn <= to)
            .AsNoTracking()
            .ToListAsync(ct);

        return vorgaenge.ConvertAll(t => new CalendarEntryDto
        {
            Kind = CalendarEntryKind.Task,
            Id = t.Id,
            Title = t.Title,
            Detail = t.Detail,
            Day = t.DueOn!.Value,

            // Eine Frist ist ein Tag, keine Stunde.
            At = null,

            State = t.State,
            Priority = t.Priority,
            IsOverdue = t.State != TaskState.Done && t.DueOn!.Value < heute,
        });
    }

    private static string? Leer(string? wert)
        => string.IsNullOrWhiteSpace(wert) ? null : wert.Trim();
}
