using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace FinanzApp.Api.Infrastructure;

/// <summary>
/// Fragt ein lokal laufendes Modell über HTTP.
/// </summary>
/// <remarks>
/// <para>Ollama spricht eine schlichte Schnittstelle: ein POST auf <c>/api/generate</c>, die
/// Antwort als ein Feld. Mehr braucht es nicht — es wird keine Unterhaltung geführt, sondern
/// einmal eine Frage gestellt.</para>
/// <para><b>Temperatur null.</b> Dieselbe Frage zum selben Beleg soll dieselbe Antwort geben.
/// Ein Nachlauf, dessen Ergebnis bei jedem Druck anders ausfällt, wäre nicht nachvollziehbar,
/// und niemand könnte sagen, ob eine Änderung am Programm etwas verbessert hat.</para>
/// <para><b>Fehler sind kein Fehler.</b> Läuft kein Modell, ist der Port zu, dauert es zu
/// lange — dann findet dieser Weg nichts, und das ist genau der Zustand ohne Modell. Ein
/// Beleg, der deswegen nicht eingeliefert werden könnte, machte die Ablage von etwas
/// abhängig, das standardmäßig gar nicht da ist.</para>
/// </remarks>
public sealed class OllamaActionFinder(
    HttpClient client,
    AiSettingsStore ablage,
    ILogger<OllamaActionFinder> log) : IDocumentActionFinder
{
    /// <summary>
    /// Die geltenden Werte — bei jedem Zugriff frisch aus der Ablage.
    /// </summary>
    /// <remarks>
    /// Eine Eigenschaft und kein Konstruktorwert. Das sieht nach Umstand aus und ist der
    /// Unterschied zwischen einem Schalter, der wirkt, und einem, der nur so aussieht: Ein
    /// beim Bauen mitgegebener Satz Werte friert ein. Wer danach speichert, bekommt einen
    /// Leser, der weiter das alte Modell nennt — und die Maske zeigte genau das an,
    /// unmittelbar nach dem Speichern.
    /// </remarks>
    private LanguageModelOptions options => ablage.Jetzt.Sprachmodell;

    public bool Available => true;

    /// <summary>Der eingestellte Modellname, so wie er am Beleg vermerkt wird.</summary>
    public string ModelName => options.Model;

    /// <summary>
    /// Wohin die Frage geht — vollständig und je Aufruf, nicht fest am Client.
    /// </summary>
    /// <remarks>
    /// Seit die Adresse in der Anwendung einstellbar ist, wäre eine beim Start gesetzte
    /// veraltet, während alles danach richtig aussieht: Der Aufruf ginge stumm an das alte
    /// Ollama. Dieselbe Überlegung steht am Leser.
    /// </remarks>
    private Uri Ziel() => new(new Uri(options.Url), "/api/generate");

    /// <summary>Die Frist für diesen einen Aufruf.</summary>
    /// <remarks>
    /// <c>HttpClient.Timeout</c> gilt für den Client und lässt sich nach dem ersten Aufruf
    /// nicht mehr ändern. Der Client wartet deshalb unbegrenzt, und diese Marke entscheidet.
    /// </remarks>
    private CancellationTokenSource Frist(CancellationToken ct)
    {
        var frist = CancellationTokenSource.CreateLinkedTokenSource(ct);
        frist.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));

        return frist;
    }

    public async Task<ActionFinding> FindActionLineAsync(
        string text, CancellationToken ct = default)
    {
        var kandidaten = ActionEvidence.Candidates(text, options.MaxCharacters);

        // Kein Kandidat heißt: In diesem Text steht keine Zeile, die wie eine Forderung
        // aussieht. Der Beleg ist damit erledigt — aber gefragt wurde niemand, und darum
        // gehört auch kein Modellname an ihn.
        if (kandidaten.Count == 0)
        {
            return ActionFinding.NotAsked();
        }

        var frage = ActionEvidence.PromptFor(kandidaten);

        using var frist = Frist(ct);

        try
        {
            var antwort = await client.PostAsJsonAsync(
                Ziel(),
                new OllamaRequest
                {
                    Model = options.Model,
                    Prompt = frage,
                    Stream = false,
                    Options = new OllamaSettings { Temperature = 0, NumPredict = 6 },
                },
                frist.Token);

            if (!antwort.IsSuccessStatusCode)
            {
                log.LogWarning(
                    "Sprachmodell {Modell} antwortete mit {Code}. Der Beleg bleibt ungesehen.",
                    options.Model, (int)antwort.StatusCode);

                return ActionFinding.Unreachable($"HTTP {(int)antwort.StatusCode}");
            }

            var inhalt = await antwort.Content.ReadFromJsonAsync<OllamaResponse>(frist.Token);

            return ActionEvidence.LineFrom(inhalt?.Response, kandidaten) is { } zeile
                ? ActionFinding.Found(zeile)
                : ActionFinding.Nothing();
        }
        catch (Exception fehler)
            when (fehler is HttpRequestException or TaskCanceledException or UriFormatException)
        {
            // Kein laufendes Modell, kein offener Port, zu lange gewartet. Alles drei heißt
            // dasselbe: Diesen Beleg hat niemand angesehen.
            //
            // Bis zum 09.12.2026 stand hier „es wird nur gelesen, was die Leseregeln finden",
            // und der Beleg bekam den Vermerk „nachgesehen, nichts dabei". Damit war er
            // abgehakt, obwohl kein Modell ihn je gesehen hatte — und ein Ollama, das eine
            // Woche lang aus war, hinterließ einen Bestand, der vollständig geprüft aussah.
            log.LogWarning(
                "Sprachmodell unter {Adresse} nicht erreichbar ({Grund}). Der Beleg bleibt "
                    + "ungesehen und kommt beim nächsten Durchlauf wieder dran.",
                options.Url, fehler.Message);

            return ActionFinding.Unreachable(fehler.Message);
        }
    }

    private sealed class OllamaRequest
    {
        [JsonPropertyName("model")]
        public required string Model { get; init; }

        [JsonPropertyName("prompt")]
        public required string Prompt { get; init; }

        [JsonPropertyName("stream")]
        public bool Stream { get; init; }

        [JsonPropertyName("options")]
        public OllamaSettings? Options { get; init; }
    }

    private sealed class OllamaSettings
    {
        [JsonPropertyName("temperature")]
        public double Temperature { get; init; }

        [JsonPropertyName("num_predict")]
        public int NumPredict { get; init; }
    }

    private sealed class OllamaResponse
    {
        [JsonPropertyName("response")]
        public string? Response { get; init; }
    }
}
