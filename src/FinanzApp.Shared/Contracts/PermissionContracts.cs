namespace FinanzApp.Shared.Contracts;

/// <summary>
/// Was ein Zugang in einem Fachmodul darf — eine Zeile der Rechtetafel.
/// </summary>
/// <remarks>
/// <b><see cref="Level"/> ist freiwillig, und das ist der Kern.</b> <c>null</c> heißt „kein
/// Eintrag, es gilt die Rolle“ und ist etwas anderes als <see cref="AccessLevel.None"/>, was
/// „ausdrücklich nichts“ heißt. Die Tafel muss beides zeigen können, sonst ließe sich ein
/// einmal vergebenes Recht nie wieder herausnehmen, sondern nur auf Null stellen.
/// </remarks>
public sealed record ModuleRightDto
{
    public required AppModule Module { get; init; }

    /// <summary>Die eingetragene Stufe — <c>null</c>, wenn nichts eingetragen ist.</summary>
    public AccessLevel? Level { get; init; }

    /// <summary>
    /// Ob hinter dem Modul heute überhaupt eine Sache steht.
    /// </summary>
    /// <remarks>
    /// Fünf der zehn Module sind noch leer. Ein Recht darauf zu vergeben ändert nichts — wer
    /// das nicht sieht, hält den Haushalt für geschützt, wo nichts geschützt ist.
    /// </remarks>
    public bool InUse { get; init; }
}

/// <summary>
/// Die Rechtetafel eines Zugangs.
/// </summary>
public sealed record MemberRightsDto
{
    public required int UserId { get; init; }
    public required string Name { get; init; }
    public required HouseholdRole Role { get; init; }

    /// <summary>
    /// Was ohne Eintrag gilt — die Stufe, die sich allein aus der Rolle ergibt.
    /// </summary>
    /// <remarks>
    /// Kommt vom Server und wird nicht in der Oberfläche nachgerechnet: Die Zuordnung steht in
    /// der Kaskade, und zwei Stellen liefen auseinander.
    /// </remarks>
    public required AccessLevel RoleLevel { get; init; }

    /// <summary>Alle Module, auch die ohne Eintrag — die Tafel soll vollständig sein.</summary>
    public required IReadOnlyList<ModuleRightDto> Rights { get; init; }
}

/// <summary>
/// Ein Modulrecht setzen oder herausnehmen.
/// </summary>
/// <remarks>
/// Ein Modul je Aufruf, wie bei den Kontofreigaben ein Klick je Aufruf: Die Antwort trägt die
/// ganze Tafel zurück, und damit ist die Oberfläche nie im Ungewissen darüber, was jetzt gilt.
/// <c>Level = null</c> nimmt den Eintrag heraus; danach gilt wieder die Rolle.
/// </remarks>
public sealed record ModuleRightRequest
{
    public required AppModule Module { get; init; }
    public AccessLevel? Level { get; init; }
}
