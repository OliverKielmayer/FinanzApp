namespace FinanzApp.Shared.Contracts;

/// <summary>
/// Was ein Durchgang durch die gewachsene Ablage bewirkt hat.
/// </summary>
/// <remarks>
/// Ein Durchgang nimmt sich eine begrenzte Zahl Belege vor und hört dann auf. Nicht aus
/// Vorsicht, sondern weil ein Aufruf, der eine Viertelstunde läuft, niemandem sagt, wie weit
/// er ist — und weil ein Abbruch in der Mitte dann aussieht wie „nichts passiert“. Wiederholt
/// aufgerufen setzt er fort: Was schon abgelegt ist, erkennt die Dublettenprüfung am Abdruck
/// der Datei, lange bevor sie gelesen wird.
/// </remarks>
public sealed record ArchiveImportResultDto
{
    /// <summary>Dateien, die dieser Durchgang angefasst hat.</summary>
    public required int Seen { get; init; }

    /// <summary>Neu in der Ablage.</summary>
    public required int Added { get; init; }

    /// <summary>Lag schon da — gleicher Abdruck, gleiche Datei.</summary>
    public required int Duplicates { get; init; }

    /// <summary>Übergangen: zu alt, zu groß, nicht zu lesen.</summary>
    public required int Skipped { get; init; }

    /// <summary>Beim Einlesen gescheitert.</summary>
    public required int Failed { get; init; }

    /// <summary>Es liegt noch etwas da — ein weiterer Durchgang lohnt.</summary>
    public required bool More { get; init; }

    /// <summary>Ein Satz für den Menschen davor.</summary>
    public required string Note { get; init; }

    /// <summary>Die ersten Fälle, die nicht glattgingen — nicht alle, nur zum Ansehen.</summary>
    public IReadOnlyList<ArchiveImportProblemDto> Problems { get; init; } = [];
}

/// <summary>Eine Datei, die nicht durchging, und warum.</summary>
public sealed record ArchiveImportProblemDto
{
    public required string Path { get; init; }
    public required string Reason { get; init; }
}
