namespace FinanzApp.Shared.Contracts;

/// <summary>
/// Eine Zeile des Protokolls, wie sie angezeigt wird.
/// </summary>
/// <remarks>
/// Der Handelnde kommt als <b>Name</b> und nicht als Kennung — eine Protokollzeile, die man erst
/// nachschlagen muss, liest niemand. Steht dort nichts, war niemand angemeldet: Einrichtung,
/// Wanderung oder Hintergrunddienst.
/// </remarks>
public sealed class AuditEntryDto
{
    public int Id { get; init; }

    public DateTime At { get; init; }

    /// <summary>Wer — oder leer, wenn niemand angemeldet war.</summary>
    public string? Actor { get; init; }

    /// <summary>Was geschehen ist: angelegt, geändert, gelöscht.</summary>
    public required string Action { get; init; }

    /// <summary>Woran — in Worten, nicht als Tabellenname.</summary>
    public required string Subject { get; init; }

    /// <summary>Welche Zeile. Für die Rückverfolgung, nicht zum Anzeigen gedacht.</summary>
    public int SubjectId { get; init; }

    /// <summary>Die betroffenen Felder mit altem und neuem Wert.</summary>
    public string? Detail { get; init; }
}
