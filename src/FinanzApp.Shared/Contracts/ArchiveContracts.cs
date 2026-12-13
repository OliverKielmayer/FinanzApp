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

    /// <summary>
    /// Wie weit dieser Durchgang gekommen ist — die Stelle, an der der nächste ansetzt.
    /// </summary>
    /// <remarks>
    /// Ohne sie finge jeder Durchgang vorn an und läse jede Datei noch einmal, nur um am
    /// Abdruck zu erkennen, dass sie schon da ist. Bei einer gewachsenen Ablage sind das
    /// Gigabytes je Durchgang — mehr, als in die Zeitgrenze passt. Dann käme kein Durchgang
    /// mehr bis ans Ende, jeder meldete „es kommt noch etwas", und der Schirm riefe ewig
    /// nach, ohne dass etwas vorangeht.
    /// </remarks>
    public required int Position { get; init; }

    /// <summary>Ein Satz für den Menschen davor.</summary>
    public required string Note { get; init; }

    /// <summary>Die ersten Fälle, die nicht glattgingen — nicht alle, nur zum Ansehen.</summary>
    public IReadOnlyList<ArchiveImportProblemDto> Problems { get; init; } = [];
}

/// <summary>
/// Ob und womit nachgezogen werden kann — bevor jemand drückt.
/// </summary>
/// <remarks>
/// Beides steht ausserhalb der Anwendung: der Ordner in der Einrichtung des Containers, die
/// Texterkennung im Abbild. Wer davorsteht und nur einen Knopf sieht, drückt ihn, bekommt
/// „nichts passiert“ und weiss nicht, woran es lag.
/// </remarks>
public sealed record ArchiveImportStateDto
{
    /// <summary>Ein Ordner ist eingetragen.</summary>
    public required bool Configured { get; init; }

    /// <summary>Der Ordner, wie der Container ihn sieht.</summary>
    public required string Folder { get; init; }

    /// <summary>Eine Texterkennung ist eingerichtet.</summary>
    public required bool RecognitionReady { get; init; }

    /// <summary>Nur Dateien, die seitdem geändert wurden.</summary>
    public DateOnly? From { get; init; }

    /// <summary>Welche Dateiarten geholt werden.</summary>
    public required string Extensions { get; init; }

    /// <summary>Was fehlt, in einem Satz — leer, wenn nichts fehlt.</summary>
    public required string Missing { get; init; }
}

/// <summary>Eine Datei, die nicht durchging, und warum.</summary>
public sealed record ArchiveImportProblemDto
{
    public required string Path { get; init; }
    public required string Reason { get; init; }
}
