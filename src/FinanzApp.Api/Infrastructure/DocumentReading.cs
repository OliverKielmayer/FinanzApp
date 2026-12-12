namespace FinanzApp.Api.Infrastructure;

/// <summary>
/// Der Zugang zur Claude-Schnittstelle.
/// </summary>
/// <remarks>
/// <para><b>Dies ist die eine Stelle, an der ein Beleg das Haus verlässt.</b> Überall sonst
/// gilt in dieser Anwendung das Gegenteil: Die Texterkennung läuft örtlich, das Sprachmodell
/// zeigt ab Werk auf den eigenen Rechner. Hier geht ein Blatt an einen fremden Rechner — mit
/// allem, was darauf steht.</para>
/// <para>Deshalb <see cref="Enabled"/> ab Werk aus, deshalb kein Schlüssel in dieser Datei,
/// und deshalb geht nie ein Beleg von selbst hinaus: Es gibt keinen Nachlauf über den
/// Bestand, sondern nur einen Knopf an einem einzelnen Beleg.</para>
/// <para><b>Der Schlüssel gehört nicht in die Konfigurationsdatei.</b> Sie liegt in einem
/// öffentlichen Verzeichnis. Er gehört in <c>dotnet user-secrets</c> oder in die
/// Umgebungsvariable <c>Claude__ApiKey</c> — dieselbe Regel wie bei der
/// Registrierungsnummer des Bankzugangs.</para>
/// </remarks>
public sealed class ClaudeOptions
{
    public const string SectionName = "Claude";

    /// <summary>Ob der Knopf überhaupt erscheint.</summary>
    public bool Enabled { get; set; }

    /// <summary>Der Zugangsschlüssel. Niemals hier eingetragen — siehe oben.</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Welches Modell liest.
    /// </summary>
    /// <remarks>
    /// Das günstigste der laufenden Reihe, und es liest Bilder. Für Rechnungen und Schreiben
    /// reicht das meist; wer es an den eigenen Belegen danebenliegen sieht, stellt hier um,
    /// statt der Anwendung zu glauben.
    /// </remarks>
    public string Model { get; set; } = "claude-haiku-5-5";

    /// <summary>
    /// Wie groß eine Datei höchstens sein darf, die hinausgeht.
    /// </summary>
    /// <remarks>
    /// Die Schnittstelle nimmt rund zweiunddreißig Megabyte je Anfrage. Hier steht weniger:
    /// Ein Beleg, der größer ist, ist kein Beleg, sondern ein Stapel — und ein Stapel, der
    /// versehentlich hinausgeht, ist genau das, was diese Schranke verhindern soll.
    /// </remarks>
    public int MaxBytes { get; set; } = 8 * 1024 * 1024;

    /// <summary>Wie lange auf eine Antwort gewartet wird.</summary>
    public int TimeoutSeconds { get; set; } = 180;
}

/// <summary>
/// Was von einem Blatt gelesen wurde — als <em>Vorschlag</em>, nicht als Befund.
/// </summary>
/// <remarks>
/// <para><b>Nichts hiervon wird von selbst gespeichert.</b> Das ist keine Vorsicht um ihrer
/// selbst willen: Ein Modell erfindet Beträge und Daten überzeugend, und ein erfundener
/// Betrag, der still in der Ablage landet, sieht genauso aus wie ein richtiger. Der
/// Posteingang zeigt diese Felder ausgefüllt an; abgelegt wird, was ein Mensch bestätigt.</para>
/// <para><b><see cref="Text"/> ist der eigentliche Gewinn.</b> Für ein abfotografiertes Blatt
/// gibt es im Linux-Container keine Texterkennung — das mitgelieferte Programm läuft nur unter
/// Windows. Ohne Text greift keine Leseregel, keine Suche und keine Zuordnung. Claude liefert
/// ihn mit und tritt damit an die Stelle, die sonst leer bleibt. Erst dadurch lässt sich die
/// Forderungszeile auch prüfen: Sie muss in diesem Text stehen.</para>
/// </remarks>
public sealed record DocumentFacts
{
    /// <summary>Der gelesene Text des Blattes, so vollständig wie möglich.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>Das Datum des Schreibens.</summary>
    public DateOnly? DocumentDate { get; init; }

    /// <summary>Der geforderte Betrag in Euro.</summary>
    public decimal? Amount { get; init; }

    /// <summary>Bis wann gezahlt werden soll.</summary>
    public DateOnly? DueDate { get; init; }

    /// <summary>Wer schreibt.</summary>
    public string? Sender { get; init; }

    /// <summary>Rechnungs-, Vertrags- oder Kundennummer, so wie sie dasteht.</summary>
    public string? Number { get; init; }

    /// <summary>Was für ein Schreiben es ist, in einem Wort.</summary>
    public string? Kind { get; init; }

    /// <summary>Ein Vorschlag für die Überschrift des Belegs.</summary>
    public string? Title { get; init; }

    /// <summary>Welches Modell geantwortet hat — zum Vermerk am Beleg.</summary>
    public string Model { get; init; } = string.Empty;
}

/// <summary>
/// Liest ein ganzes Blatt — Bild oder PDF — und sagt, was darauf steht.
/// </summary>
/// <remarks>
/// Dieselbe Bauart wie <see cref="IDocumentActionFinder"/> und die Texterkennung: eine
/// Schnittstelle, abschaltbar, ab Werk aus. Was nicht eingerichtet ist, läuft nicht und
/// behauptet auch nicht, es liefe.
/// </remarks>
public interface IDocumentReader
{
    /// <summary>Ob dahinter etwas steht, an das sich eine Frage richten ließe.</summary>
    bool Available { get; }

    /// <summary>Welches Modell antwortet.</summary>
    string ModelName { get; }

    /// <summary>
    /// Was auf diesem Blatt steht — oder <c>null</c>, wenn niemand geantwortet hat.
    /// </summary>
    /// <remarks>
    /// <c>null</c> heißt <em>es hat nicht geklappt</em>, nicht <em>das Blatt ist leer</em>.
    /// Dieselbe Trennung wie bei der Forderungssuche, und aus demselben Grund: Ein Fehllauf,
    /// der aussieht wie ein Befund, wird nie wieder angefasst.
    /// </remarks>
    Task<DocumentFacts?> ReadAsync(byte[] inhalt, string medientyp, CancellationToken ct = default);
}

/// <summary>Liest nichts und sagt das auch. Der eingebaute Stand ohne Zugang.</summary>
public sealed class NoDocumentReader : IDocumentReader
{
    public bool Available => false;

    public string ModelName => string.Empty;

    public Task<DocumentFacts?> ReadAsync(
        byte[] inhalt, string medientyp, CancellationToken ct = default)
        => Task.FromResult<DocumentFacts?>(null);
}
