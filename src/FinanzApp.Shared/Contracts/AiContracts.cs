namespace FinanzApp.Shared.Contracts;

/// <summary>
/// Die Anbindung an ein Sprachmodell, so wie die Anwendung sie gerade benutzt.
/// </summary>
/// <remarks>
/// <para><b>Der Schlüssel steht hier nicht.</b> Es gibt kein Feld dafür und keinen Endpunkt,
/// der ihn herausgäbe — nur <see cref="ClaudeKeySet"/>, also die Frage, ob einer hinterlegt
/// ist. Dieselbe Trennung wie beim Postfach-Kennwort, und aus demselben Grund: Ein Feld, das
/// den Wert zurückliefert, landet im Zwischenspeicher des Browsers, im Protokoll und im
/// Fehlerbericht, ohne dass jemand es beschließt.</para>
/// <para><b>Die drei Leser-Angaben sind abgeleitet, nicht eingestellt.</b> Sie sagen, wer
/// gerade antwortet, und kommen aus derselben Schnittstelle wie der Leseknopf am Beleg. Stünde
/// hier stattdessen die Einstellung noch einmal, zeigte der Schirm die Absicht statt des
/// Zustands — und bliebe stehen, wenn eine Angabe nicht reicht.</para>
/// </remarks>
public sealed record AiSettingsDto
{
    /// <summary>
    /// Ob die Werte aus der Anwendung kommen oder noch aus der Betriebsdatei.
    /// </summary>
    /// <remarks>
    /// Solange hier nichts gespeichert wurde, gilt, was in der Umgebung steht. Nach dem ersten
    /// Speichern gilt die Anwendung — und eine spätere Änderung der Datei bewirkt nichts mehr.
    /// Ohne diese Angabe wäre genau das nicht zu sehen.
    /// </remarks>
    public required bool FromApp { get; init; }

    public required bool LocalEnabled { get; init; }
    public required string LocalUrl { get; init; }
    public required string LocalModel { get; init; }
    public required bool LocalReadsDocuments { get; init; }
    public required string LocalReaderModel { get; init; }

    public required bool ClaudeEnabled { get; init; }
    public required string ClaudeModel { get; init; }

    /// <summary>Ob ein Schlüssel hinterlegt ist. Der Schlüssel selbst nie.</summary>
    public required bool ClaudeKeySet { get; init; }

    /// <summary>Ob überhaupt jemand antwortet.</summary>
    public required bool ReaderAvailable { get; init; }

    /// <summary>Welches Modell antwortet — leer, wenn keines.</summary>
    public required string ReaderModel { get; init; }

    /// <summary>Ob der Beleg dabei auf diesem Rechner bleibt.</summary>
    public required bool ReaderLocal { get; init; }

    public DateTime? ChangedAt { get; init; }
}

/// <summary>
/// Was von einem Schirm hereinkommt.
/// </summary>
/// <remarks>
/// <b>Leer heißt behalten.</b> <see cref="ClaudeKey"/> leer zu lassen ändert den hinterlegten
/// Schlüssel nicht — anders ließe sich keine andere Angabe speichern, ohne ihn neu zu tippen.
/// Wegnehmen ist deshalb eine eigene Angabe und kein leeres Feld: Ein Formular, das beim
/// Absenden stillschweigend etwas löscht, tut es irgendwann versehentlich.
/// </remarks>
public sealed record SaveAiSettingsRequest
{
    public required bool LocalEnabled { get; init; }
    public required string LocalUrl { get; init; }
    public required string LocalModel { get; init; }
    public required bool LocalReadsDocuments { get; init; }
    public required string LocalReaderModel { get; init; }

    public required bool ClaudeEnabled { get; init; }
    public required string ClaudeModel { get; init; }

    /// <summary>Ein neuer Schlüssel. Leer: der hinterlegte bleibt.</summary>
    public string? ClaudeKey { get; init; }

    /// <summary>Nimmt den hinterlegten Schlüssel weg.</summary>
    public bool ClearClaudeKey { get; init; }
}

/// <summary>Was eine Probe beim auswärtigen Modell ergeben hat.</summary>
/// <remarks>
/// <para>Ob ein Schlüssel gilt, sagt nur der, der ihn ausgestellt hat. Eine Anwendung kann
/// ihn ansehen, zählen und verschlüsseln — angenommen oder abgewiesen wird er anderswo.
/// Darum dieselbe Form wie beim Postfach: ein Knopf, der einmal anklopft.</para>
/// <para>Die Probe schickt keinen Beleg mit. Sie fragt nach einem einzigen Wort und wirft
/// die Antwort weg; geprüft wird allein, ob die Gegenseite den Schlüssel gelten lässt.</para>
/// </remarks>
public sealed record AiProbeDto
{
    public required bool Ok { get; init; }

    /// <summary>Welches Modell gefragt wurde.</summary>
    public required string Model { get; init; }

    /// <summary>Warum nicht — in Worten der Gegenseite, ohne den Schlüssel.</summary>
    public string? Problem { get; init; }
}
