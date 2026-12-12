using System.Text.Json;
using System.Text.Json.Serialization;

using Anthropic;
using Anthropic.Models.Messages;

namespace FinanzApp.Api.Infrastructure;

/// <summary>
/// Fragt Claude, was auf einem Blatt steht.
/// </summary>
/// <remarks>
/// <para><b>Das Blatt geht so hinaus, wie es ist</b> — als Bild oder als PDF, nicht als
/// vorher gelesener Text. Genau darin liegt der Zweck: Für ein abfotografiertes Blatt gibt es
/// hier keinen Text, aus dem sich etwas lesen ließe.</para>
/// <para><b>Die Antwort kommt als festes Schema zurück</b> und nicht als Fließtext. Ein
/// Modell, das in Prosa antwortet, zwingt die aufrufende Seite zum Raten, und geraten wird
/// dann bei jedem Beleg ein bisschen anders.</para>
/// <para><b>Fehler sind kein Fehler.</b> Kein Schlüssel, kein Netz, zu lange gedauert — dann
/// kommt <c>null</c> zurück, und das ist der Zustand ohne diese Schicht. Ein Beleg, der
/// deswegen nicht abgelegt werden könnte, machte die Ablage von einem fremden Rechner
/// abhängig.</para>
/// </remarks>
public sealed class ClaudeDocumentReader(
    ClaudeOptions options, ILogger<ClaudeDocumentReader> log) : IDocumentReader
{
    public bool Available => options.Enabled && options.ApiKey.Length > 0;

    public string ModelName => options.Model;

    /// <summary>
    /// Die Frage.
    /// </summary>
    /// <remarks>
    /// <para><b>„Was nicht dasteht, bleibt leer."</b> Ohne diesen Satz füllt ein Modell die
    /// Felder, weil sie da sind — ein erfundener Betrag ist schlimmer als ein leeres Feld,
    /// denn er sieht aus wie ein gelesener.</para>
    /// <para><b>Der Text zuerst, die Felder danach.</b> Wer erst abschreibt und dann
    /// heraussucht, hat beim Heraussuchen etwas vor sich; wer erst die Felder füllt, rät sie
    /// aus dem Gesamteindruck.</para>
    /// </remarks>
    private const string Frage = """
        Dies ist ein Beleg aus einer privaten Ablage — eine Rechnung, ein Schreiben einer
        Behörde, einer Versicherung oder eines Anbieters.

        Schreibe zuerst den gesamten sichtbaren Text ab, Zeile für Zeile, so wie er dasteht.
        Lies danach die Felder aus diesem abgeschriebenen Text heraus.

        Was nicht dasteht, bleibt leer. Rate nichts, leite nichts her und rechne nichts aus.
        Ein leeres Feld ist richtig; ein erfundenes sieht aus wie ein gelesenes.

        Datumsangaben im Format JJJJ-MM-TT. Der Betrag als Zahl mit Punkt als Trennzeichen,
        ohne Währungszeichen — und nur, wenn das Schreiben wirklich Geld verlangt. Ein
        aufgeführter Preis ohne Zahlungsaufforderung ist keine Forderung.
        """;

    private static readonly JsonSerializerOptions Lesart = new(JsonSerializerDefaults.Web);

    public async Task<DocumentFacts?> ReadAsync(
        byte[] inhalt, string medientyp, CancellationToken ct = default)
    {
        if (!Available)
        {
            return null;
        }

        if (!DarfHinaus(inhalt.Length, medientyp, options))
        {
            log.LogWarning(
                "Beleg nicht gelesen: {Groesse} Byte, {Typ}.", inhalt.Length, medientyp);

            return null;
        }

        if (Block(inhalt, medientyp) is not { } blatt)
        {
            return null;
        }

        try
        {
            AnthropicClient client = new() { ApiKey = options.ApiKey };

            using var frist = CancellationTokenSource.CreateLinkedTokenSource(ct);
            frist.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));

            var antwort = await client.Messages.Create(
                new MessageCreateParams
                {
                    Model = options.Model,
                    MaxTokens = 8000,

                    // Niedrig: Abschreiben und Heraussuchen ist keine Denkaufgabe. Höher
                    // kostet mehr und liest nicht besser.
                    OutputConfig = new OutputConfig { Effort = Effort.Low, Format = Schema() },
                    Messages =
                    [
                        new UserMessageParam
                        {
                            Content = new List<ContentBlockParam>
                            {
                                blatt,
                                new TextBlockParam { Text = Frage },
                            },
                        },
                    ],
                },
                cancellationToken: frist.Token);

            var text = string.Concat(
                antwort.Content.Select(b => b.Value).OfType<TextBlock>().Select(t => t.Text));

            return text.Length == 0 ? null : Lesen(text);
        }
        catch (Exception fehler) when (fehler is not OperationCanceledException
                                       || !ct.IsCancellationRequested)
        {
            // Ohne Ausnahmetext kein Schlüssel im Protokoll: Die Meldung der Schnittstelle
            // trägt die Anfrage nicht, aber darauf verlassen wir uns nicht.
            log.LogWarning("Claude hat nicht geantwortet: {Art}.", fehler.GetType().Name);
            return null;
        }
    }

    /// <summary>
    /// Ob dieses Blatt überhaupt hinausgehen darf.
    /// </summary>
    /// <remarks>
    /// <para><b>Steht eigens hier und nicht im Ablauf</b>, damit es prüfbar ist, ohne dass
    /// ein Aufruf hinausgeht. Im Ablauf eingebettet wäre die Schranke nicht nachweisbar: Ein
    /// Aufruf mit erfundenem Schlüssel scheitert ohnehin und gibt dasselbe zurück wie eine
    /// greifende Schranke. Eine Prüfung, die so bestünde, bestünde auch ohne die
    /// Schranke.</para>
    /// <para>Zwei Gründe, etwas dazubehalten: zu groß, oder gar kein Blatt. XML und CSV aus
    /// dem Bankabruf haben ihren Text schon; sie hinauszuschicken kostete Geld und brächte
    /// nichts.</para>
    /// </remarks>
    public static bool DarfHinaus(int groesse, string medientyp, ClaudeOptions optionen)
        => groesse <= optionen.MaxBytes && Erlaubt.Contains(medientyp.ToLowerInvariant());

    /// <summary>Was die Schnittstelle als Blatt annimmt.</summary>
    private static readonly HashSet<string> Erlaubt =
    [
        "application/pdf",
        "image/jpeg", "image/jpg", "image/png", "image/gif", "image/webp",
    ];

    /// <summary>Das Blatt als Block — Bild oder PDF, sonst nichts.</summary>
    private static ContentBlockParam? Block(byte[] inhalt, string medientyp)
    {
        var daten = Convert.ToBase64String(inhalt);

        return medientyp.ToLowerInvariant() switch
        {
            "application/pdf" =>
                new DocumentBlockParam { Source = new Base64PdfSource { Data = daten } },
            "image/jpeg" or "image/jpg" => Bild(daten, MediaType.ImageJpeg),
            "image/png" => Bild(daten, MediaType.ImagePng),
            "image/gif" => Bild(daten, MediaType.ImageGif),
            "image/webp" => Bild(daten, MediaType.ImageWebP),
            _ => null,
        };

        static ContentBlockParam Bild(string daten, MediaType typ)
            => new ImageBlockParam { Source = new Base64ImageSource { Data = daten, MediaType = typ } };
    }

    /// <summary>Die Form der Antwort.</summary>
    private static JsonOutputFormat Schema() => new()
    {
        Schema = new Dictionary<string, JsonElement>
        {
            ["type"] = JsonSerializer.SerializeToElement("object"),
            ["properties"] = JsonSerializer.SerializeToElement(new
            {
                text = new { type = "string" },
                datum = new { type = new[] { "string", "null" } },
                betrag = new { type = new[] { "number", "null" } },
                faellig = new { type = new[] { "string", "null" } },
                absender = new { type = new[] { "string", "null" } },
                nummer = new { type = new[] { "string", "null" } },
                art = new { type = new[] { "string", "null" } },
                titel = new { type = new[] { "string", "null" } },
            }),
            ["required"] = JsonSerializer.SerializeToElement(
                new[] { "text", "datum", "betrag", "faellig", "absender", "nummer", "art", "titel" }),
            ["additionalProperties"] = JsonSerializer.SerializeToElement(false),
        },
    };

    /// <summary>Die Antwort in Felder — was nicht passt, bleibt leer.</summary>
    private DocumentFacts? Lesen(string json)
    {
        try
        {
            if (JsonSerializer.Deserialize<Antwort>(json, Lesart) is not { } gelesen)
            {
                return null;
            }

            return new DocumentFacts
            {
                Text = gelesen.Text ?? string.Empty,
                DocumentDate = Tag(gelesen.Datum),
                Amount = gelesen.Betrag is > 0m ? gelesen.Betrag : null,
                DueDate = Tag(gelesen.Faellig),
                Sender = Wort(gelesen.Absender),
                Number = Wort(gelesen.Nummer),
                Kind = Wort(gelesen.Art),
                Title = Wort(gelesen.Titel),
                Model = options.Model,
            };
        }
        catch (JsonException)
        {
            log.LogWarning("Die Antwort liess sich nicht lesen.");
            return null;
        }

        static DateOnly? Tag(string? roh)
            => DateOnly.TryParse(roh, System.Globalization.CultureInfo.InvariantCulture, out var tag)
                ? tag
                : null;

        static string? Wort(string? roh)
            => string.IsNullOrWhiteSpace(roh) ? null : roh.Trim();
    }

    private sealed record Antwort
    {
        [JsonPropertyName("text")] public string? Text { get; init; }
        [JsonPropertyName("datum")] public string? Datum { get; init; }
        [JsonPropertyName("betrag")] public decimal? Betrag { get; init; }
        [JsonPropertyName("faellig")] public string? Faellig { get; init; }
        [JsonPropertyName("absender")] public string? Absender { get; init; }
        [JsonPropertyName("nummer")] public string? Nummer { get; init; }
        [JsonPropertyName("art")] public string? Art { get; init; }
        [JsonPropertyName("titel")] public string? Titel { get; init; }
    }
}
