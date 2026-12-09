namespace FinanzApp.Shared.Contracts;

/// <summary>Woher ein Eintrag im Kalender stammt.</summary>
public enum CalendarEntryKind
{
    /// <summary>Ein Termin, den jemand eingetragen hat. Kann eine Uhrzeit tragen.</summary>
    Appointment = 0,

    /// <summary>Die Frist eines Vorgangs. Immer ein ganzer Tag.</summary>
    Task = 1,
}

/// <summary>
/// Ein Eintrag im Kalender — ein Termin oder die Frist eines Vorgangs.
/// </summary>
/// <remarks>
/// <para><b>Ein Satz für beides.</b> Entschieden am 09.12.2026. Ein Kalender, der nur eigens
/// eingetragene Termine zeigte, stünde am ersten Tag leer, während die Anwendung sechzehn
/// Fristen kennt. Und wer eine Frist sucht, soll nicht raten müssen, ob sie im Kalender oder in
/// der Vorgangsliste steht.</para>
/// <para>Umgekehrt schaut der Kalender <em>nicht</em> selbst auf Verträge, Rechnungen und
/// Arztrechnungen: Daraus entstehen bereits Vorgänge. Täte er es doch, stünde jede
/// Kündigungsfrist zweimal da — einmal als Vertrag, einmal als der Vorgang daraus.</para>
/// </remarks>
public sealed record CalendarEntryDto
{
    public required CalendarEntryKind Kind { get; init; }

    /// <summary>Id in der jeweiligen Tabelle — Termin oder Vorgang.</summary>
    public required int Id { get; init; }

    public required string Title { get; init; }
    public string? Detail { get; init; }
    public string? Location { get; init; }

    /// <summary>Der Tag, an dem der Eintrag steht.</summary>
    public required DateOnly Day { get; init; }

    /// <summary>
    /// Die Uhrzeit, oder <c>null</c> bei einem ganztägigen Eintrag.
    /// </summary>
    /// <remarks>
    /// Eine Frist hat nie eine. Sie auf Mitternacht zu setzen hieße, eine Angabe zu erfinden,
    /// die niemand gemacht hat — und sie stünde dann als „00:00“ im Kalender.
    /// </remarks>
    public TimeOnly? At { get; init; }

    /// <summary>Ende, wenn eines gesetzt ist.</summary>
    public TimeOnly? Until { get; init; }

    /// <summary>
    /// Ob dieser Tag nur ein Zwischentag eines längeren Termins ist.
    /// </summary>
    /// <remarks>
    /// Ein Urlaub vom dritten bis zum zehnten steht an acht Tagen. Nur am ersten ist er ein
    /// Anfang; an den übrigen soll die Ansicht ihn leiser zeigen, statt achtmal dasselbe zu
    /// rufen.
    /// </remarks>
    public bool Continuation { get; init; }

    /// <summary>Nur der Eigentümer sieht ihn.</summary>
    public bool IsPrivate { get; init; }

    // ── Nur bei einem Vorgang gesetzt ──────────────────────────────────────────────────────

    public TaskState? State { get; init; }
    public TaskPriority? Priority { get; init; }

    /// <summary>Ob die Frist verstrichen ist, ohne dass der Vorgang geschlossen wurde.</summary>
    public bool IsOverdue { get; init; }
}

/// <summary>Was in einem Zeitraum ansteht.</summary>
public sealed record CalendarRangeDto
{
    public required DateOnly From { get; init; }
    public required DateOnly To { get; init; }

    /// <summary>Alle Einträge, nach Tag und Uhrzeit geordnet.</summary>
    public required IReadOnlyList<CalendarEntryDto> Entries { get; init; }
}

/// <summary>Einen Termin anlegen.</summary>
public sealed record CreateAppointmentRequest
{
    public required string Title { get; init; }
    public string? Detail { get; init; }
    public string? Location { get; init; }

    /// <summary>Der Tag, an dem er beginnt.</summary>
    public required DateOnly Day { get; init; }

    /// <summary>Beginn. Leer heißt ganztägig.</summary>
    public TimeOnly? At { get; init; }

    /// <summary>Ende am selben Tag. Nur zusammen mit einer Anfangszeit.</summary>
    public TimeOnly? Until { get; init; }

    /// <summary>Letzter Tag bei einem mehrtägigen Termin.</summary>
    public DateOnly? UntilDay { get; init; }

    /// <summary>Nur für mich — sonst sieht ihn der Haushalt.</summary>
    public bool IsPrivate { get; init; }
}
