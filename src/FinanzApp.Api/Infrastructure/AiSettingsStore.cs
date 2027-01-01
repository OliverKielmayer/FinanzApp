using FinanzApp.Api.Data.Entities;

namespace FinanzApp.Api.Infrastructure;

/// <summary>
/// Der Stand, mit dem gerade gearbeitet wird.
/// </summary>
/// <param name="Sprachmodell">Das örtliche Modell.</param>
/// <param name="Claude">Der Weg nach draußen.</param>
/// <param name="AusApp">Ob die Werte aus der Anwendung kommen oder aus der Betriebsdatei.</param>
/// <param name="Geaendert">Wann zuletzt gespeichert wurde — leer, solange die Datei gilt.</param>
public sealed record AiStand(
    LanguageModelOptions Sprachmodell,
    ClaudeOptions Claude,
    bool AusApp,
    DateTime? Geaendert);

/// <summary>
/// Hält den geltenden Stand der KI-Anbindung und gibt ihn jedem Aufruf frisch heraus.
/// </summary>
/// <remarks>
/// <para><b>Warum es ihn gibt.</b> Bis zum 23.12.2026 entschied <c>Program.cs</c> beim Start,
/// welche Leserklasse überhaupt registriert wird. Ein Schalter in einer Maske hätte daran
/// nichts geändert — er hätte eine Zeile gespeichert, und der Beleg wäre weiter zum selben
/// Leser gegangen wie vorher. Die Entscheidung musste deshalb vom Start in den Aufruf.</para>
/// <para><b>Ein Stand, nicht sechs Felder.</b> Getauscht wird das ganze Bündel auf einmal.
/// Würden die Felder einzeln geschrieben, träfe ein Aufruf mitten im Speichern eine neue
/// Adresse mit dem alten Modellnamen — ein Zustand, den nie jemand eingestellt hat und der
/// sich nicht nachstellen lässt.</para>
/// <para><b>Was aus der Datei bleibt:</b> Wartezeit, Zeichengrenze, Byte-Grenze. Die gehören
/// zur Abstimmung und nicht zur Einrichtung; wer sie ändert, hat vorher gemessen. Sie werden
/// beim Übernehmen aus dem Dateistand mitgeführt.</para>
/// </remarks>
public sealed class AiSettingsStore(LanguageModelOptions ausDatei, ClaudeOptions claudeAusDatei)
{
    private AiStand jetzt = new(ausDatei, claudeAusDatei, AusApp: false, Geaendert: null);

    /// <summary>Was gerade gilt.</summary>
    public AiStand Jetzt => Volatile.Read(ref jetzt);

    /// <summary>Der Stand, wie er ohne gespeicherte Zeile gälte.</summary>
    /// <remarks>
    /// Wird gebraucht, wenn die Zeile wieder verschwindet — und als Quelle der Werte, die
    /// nicht in der Zeile stehen.
    /// </remarks>
    public AiStand AusDerDatei => new(ausDatei, claudeAusDatei, AusApp: false, Geaendert: null);

    /// <summary>
    /// Übernimmt eine gespeicherte Zeile samt entschlüsseltem Schlüssel.
    /// </summary>
    /// <remarks>
    /// Der Schlüssel kommt im Klartext herein und nicht als Verschlüsseltes: Entschlüsseln darf
    /// nur, wer den Schlüsselbund hat, und das ist der Dienst — nicht diese Ablage. Hier liegt
    /// er für die Dauer des Betriebs im Speicher, wie er es vorher aus der Umgebung auch tat.
    /// </remarks>
    public void Uebernehmen(AiSettings zeile, string schluessel)
        => Volatile.Write(ref jetzt, new AiStand(
            new LanguageModelOptions
            {
                Enabled = zeile.LocalEnabled,
                Url = zeile.LocalUrl,
                Model = zeile.LocalModel,
                ReadsDocuments = zeile.LocalReadsDocuments,
                ReaderModel = zeile.LocalReaderModel,
                TimeoutSeconds = ausDatei.TimeoutSeconds,
                MaxCharacters = ausDatei.MaxCharacters,
            },
            new ClaudeOptions
            {
                Enabled = zeile.ClaudeEnabled,
                ApiKey = schluessel,
                Model = zeile.ClaudeModel,
                MaxBytes = claudeAusDatei.MaxBytes,
                TimeoutSeconds = claudeAusDatei.TimeoutSeconds,
            },
            AusApp: true,
            zeile.ChangedAt));
}

/// <summary>
/// Der Leser, den der eingestellte Stand gerade vorsieht.
/// </summary>
/// <remarks>
/// <para>Dieselbe Reihenfolge, die vorher in <c>Program.cs</c> stand, nur je Aufruf statt
/// einmal beim Start: <b>das Örtliche zuerst.</b> Wer beides eingerichtet hat, will nicht,
/// dass der Beleg trotzdem hinausgeht — und hätte es andersherum nie bemerkt, denn beide Wege
/// liefern dieselbe Art Antwort.</para>
/// <para>Die drei Leser werden alle gebaut, auch der, der nicht gefragt wird. Das kostet
/// nichts: Keiner von ihnen nimmt beim Bauen eine Verbindung auf.</para>
/// </remarks>
public sealed class SettingsDocumentReader(
    AiSettingsStore stand,
    OllamaDocumentReader oertlich,
    ClaudeDocumentReader auswaerts,
    NoDocumentReader keiner) : IDocumentReader, IDocumentReaderChoice
{
    /// <inheritdoc />
    /// <remarks>
    /// <para><b>Das Oertliche zuerst — aber nur, wo es etwas zu lesen hat.</b> Wer beides
    /// eingerichtet hat, will nicht, dass ein Beleg hinausgeht, den dieser Rechner selbst
    /// lesen kann. Er will aber auch nicht, dass ein abfotografiertes Blatt an den geht, der
    /// nur Text verarbeitet — dann liest es niemand, obwohl einer koennte.</para>
    /// <para><b>Bleibt keiner uebrig, faellt der Knopf weg.</b> Ohne Claude und ohne Text
    /// antwortet <see cref="NoDocumentReader"/>, und <c>Available</c> wird falsch. Ein Knopf,
    /// der sicher scheitert, ist schlimmer als keiner — dieselbe Regel wie am Endpunkt.</para>
    /// </remarks>
    public IDocumentReader For(string? text)
    {
        var gilt = stand.Jetzt;

        var auswaertig = gilt.Claude is { Enabled: true, ApiKey.Length: > 0 }
            ? (IDocumentReader)auswaerts
            : keiner;

        if (!gilt.Sprachmodell.ReadsDocuments)
        {
            return auswaertig;
        }

        return oertlich.CanRead(text) ? oertlich : auswaertig;
    }

    /// <summary>
    /// Wer eingerichtet ist, ohne Ansehen eines Belegs.
    /// </summary>
    /// <remarks>
    /// Fuer die Einstellungsseite und fuer die Frage, ob ueberhaupt jemand liest. Welchen
    /// Leser ein bestimmtes Blatt bekommt, sagt <see cref="For"/> — und das kann ein anderer
    /// sein.
    /// </remarks>
    private IDocumentReader Zustaendig
    {
        get
        {
            var gilt = stand.Jetzt;

            if (gilt.Sprachmodell.ReadsDocuments)
            {
                return oertlich;
            }

            return gilt.Claude is { Enabled: true, ApiKey.Length: > 0 } ? auswaerts : keiner;
        }
    }

    public bool Available => Zustaendig.Available;

    public string ModelName => Zustaendig.ModelName;

    public bool Local => Zustaendig.Local;

    /// <summary>Legt das Blatt dem vor, der es lesen kann.</summary>
    public Task<DocumentFacts?> ReadAsync(
        byte[] inhalt, string medientyp, string? text = null,
        IReadOnlyList<string>? arten = null, CancellationToken ct = default)
        => For(text).ReadAsync(inhalt, medientyp, text, arten, ct);
}

/// <summary>
/// Die Forderungssuche, die der eingestellte Stand gerade vorsieht.
/// </summary>
/// <remarks>
/// Ohne eingeschaltetes Modell antwortet der, der nichts findet — und sagt das auch
/// (<see cref="IDocumentActionFinder.Available"/>). Das ist etwas anderes als „nichts
/// gefunden“ und genau der Unterschied, an dem der Bestand sonst stillschweigend den Vermerk
/// „geprüft“ bekäme.
/// </remarks>
public sealed class SettingsActionFinder(
    AiSettingsStore stand,
    OllamaActionFinder oertlich,
    NoDocumentActionFinder keiner) : IDocumentActionFinder
{
    private IDocumentActionFinder Zustaendig
        => stand.Jetzt.Sprachmodell.Enabled ? oertlich : keiner;

    public bool Available => Zustaendig.Available;

    public string ModelName => Zustaendig.ModelName;

    public Task<ActionFinding> FindActionLineAsync(string text, CancellationToken ct = default)
        => Zustaendig.FindActionLineAsync(text, ct);
}
