using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace FinanzApp.Api.Infrastructure;

/// <summary>
/// Liest die Werte eines Belegs aus seinem Text — auf diesem Rechner.
/// </summary>
/// <remarks>
/// <para><b>Der Unterschied zu Claude ist nicht das Modell, sondern das Blatt.</b> Claude
/// bekommt die Seite und schreibt sie ab; dieser Leser bekommt den Text, der schon vorliegt,
/// und sucht nur noch die Werte heraus. Das kostet die Fähigkeit, ein Foto zu lesen — und
/// spart, dass irgendetwas den Rechner verlässt.</para>
/// <para><b>Ohne Text liest er nicht.</b> Ein Blatt ohne Textebene ist für ihn leer, und er
/// sagt das, statt aus dem Dateinamen zu raten. Für solche Belege bleibt die Texterkennung
/// oder der Weg nach draußen; welcher das ist, entscheidet der Mensch und nicht dieser
/// Quelltext.</para>
/// </remarks>
public sealed class OllamaDocumentReader(
    HttpClient client, AiSettingsStore ablage, ILogger<OllamaDocumentReader> log)
    : IDocumentReader, ILocalDateReader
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

    public bool Available => options.ReadsDocuments;

    public string ModelName => options.ReaderModel.Length > 0 ? options.ReaderModel : options.Model;

    /// <summary>Ja — darum gibt es ihn.</summary>
    public bool Local => true;

    /// <summary>
    /// Wie viele Token die Antwort haben darf.
    /// </summary>
    /// <remarks>
    /// <para>Acht Felder brauchen keine zweitausend Token. Diese Grenze ist eine Obergrenze
    /// und kein Ziel: Ein Modell, das fertig ist, hört von selbst auf, und für die kurzen
    /// kostet der hohe Wert nichts.</para>
    /// <para><b>Die vierhundert, die hier bis zum 19.12.2026 standen, reichten nicht.</b>
    /// Manche Modelle denken erst und antworten dann, und das Denken zählt mit. An einem
    /// erfundenen Beleg gemessen: Ein zwölf Milliarden schweres Modell verbrauchte die
    /// vierhundert vollständig fürs Überlegen und gab danach eine leere Antwort zurück —
    /// neunundneunzig Sekunden für nichts. Das sah aus wie „der Beleg gibt nichts her".</para>
    /// </remarks>
    private const int Antwortlaenge = 2000;

    /// <summary>Wie viel das Modell auf einmal lesen darf — siehe <c>num_ctx</c> unten.</summary>
    private const int Gedaechtnis = 16384;

    /// <summary>
    /// Wohin die Frage geht.
    /// </summary>
    /// <remarks>
    /// Die vollständige Adresse je Aufruf, nicht eine feste am Client: Seit die Adresse in der
    /// Anwendung einstellbar ist, könnte eine beim Start gesetzte veraltet sein, während alles
    /// danach richtig aussieht — der Aufruf ginge stumm an das alte Ollama.
    /// </remarks>
    private Uri Ziel() => new(new Uri(options.Url), "/api/generate");

    /// <summary>
    /// Die Frist für diesen einen Aufruf.
    /// </summary>
    /// <remarks>
    /// Aus demselben Grund hier und nicht am Client: <c>HttpClient.Timeout</c> gilt für den
    /// Client und lässt sich nach dem ersten Aufruf nicht mehr ändern. Der Client wartet
    /// deshalb unbegrenzt, und diese Marke entscheidet.
    /// </remarks>
    private CancellationTokenSource Frist(CancellationToken ct)
    {
        var frist = CancellationTokenSource.CreateLinkedTokenSource(ct);
        frist.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));

        return frist;
    }

    /// <inheritdoc />
    public async Task<DocumentFacts?> ReadAsync(
        byte[] inhalt, string medientyp, string? text = null,
        IReadOnlyList<string>? arten = null, CancellationToken ct = default)
    {
        if (!Available)
        {
            return null;
        }

        if (Vorlage(text, options.MaxCharacters) is not { } beleg)
        {
            log.LogInformation(
                "Beleg ohne Text — {Modell} hat nichts zu lesen.", ModelName);

            return null;
        }

        using var frist = Frist(ct);

        try
        {
            var antwort = await client.PostAsJsonAsync(
                Ziel(),
                new OllamaRequest
                {
                    Model = ModelName,
                    Prompt = Frage(beleg, arten),
                    Format = "json",
                    Stream = false,
                    Think = false,
                    Options = new OllamaSettings
                    {
                        Temperature = 0, NumPredict = Antwortlaenge, NumCtx = Gedaechtnis,
                    },
                },
                frist.Token);

            if (!antwort.IsSuccessStatusCode)
            {
                log.LogWarning(
                    "Sprachmodell {Modell} antwortete mit {Code}. Der Beleg bleibt ungelesen.",
                    ModelName, (int)antwort.StatusCode);

                return null;
            }

            var inhalte = await antwort.Content.ReadFromJsonAsync<OllamaResponse>(frist.Token);

            return DocumentFactsJson.Lesen(inhalte?.Response, ModelName, log);
        }
        catch (Exception fehler)
            when (fehler is HttpRequestException or TaskCanceledException or UriFormatException)
        {
            // Kein laufendes Ollama, kein offener Port, zu lange gewartet. Alle drei heißen
            // dasselbe: Diesen Beleg hat niemand gelesen. Dieselbe Trennung wie bei der
            // Forderungssuche, und aus demselben Grund — siehe dort.
            log.LogWarning(
                "Sprachmodell unter {Adresse} nicht erreichbar ({Grund}). Der Beleg bleibt "
                + "ungelesen.",
                options.Url, fehler.Message);

            return null;
        }
    }

    /// <summary>Der Text, auf so viel gekürzt, wie das Modell ansehen soll.</summary>
    /// <remarks>
    /// Die Kürzung steht eigens hier, damit sie prüfbar ist, ohne dass ein Aufruf hinausgeht —
    /// dieselbe Überlegung wie bei Claudes Schranke. Ein Beleg kann weit über die Grenze
    /// hinausgehen: ein Kontoauszug über ein ganzes Jahr etwa.
    /// </remarks>
    /// <summary>
    /// Ob dieser Leser mit dem, was vorliegt, ueberhaupt etwas anfangen kann.
    /// </summary>
    /// <remarks>
    /// Dieselbe Entscheidung, die <see cref="ReadAsync"/> gleich darauf trifft, und bewusst
    /// ueber denselben Aufruf: Stuende hier eine zweite, eigene Pruefung, koennte der Knopf
    /// „liest hier“ versprechen und der Leser gleich darauf aufgeben. Zwei Wege zu derselben
    /// Zeile gehen irgendwann auseinander.
    /// </remarks>
    public bool CanRead(string? text) => Vorlage(text, options.MaxCharacters) is not null;

    public static string? Vorlage(string? text, int grenze = 0)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var sauber = text.Trim();

        return grenze > 0 && sauber.Length > grenze ? sauber[..grenze] : sauber;
    }

    /// <summary>
    /// Nur den Tag, an dem der Beleg ausgestellt wurde — sonst nichts.
    /// </summary>
    /// <remarks>
    /// <para><b>Warum eine zweite, engere Frage.</b> Wer ein einziges Feld nachtragen will,
    /// braucht nicht acht. Am 28.12.2026 an echten Belegen gemessen: die große Frage rund
    /// dreiunddreißig Sekunden, diese rund sieben — bei demselben Tag. Über einen Bestand
    /// gerechnet ist das der Unterschied zwischen einer Stunde und einer Viertelstunde.</para>
    /// <para><b>Und sie ist die geeichte.</b> Acht Belege mit geprüftem Briefdatum: acht
    /// richtig — an einer Form, deren <em>Dateiname einen anderen Tag nennt</em>, sodass
    /// Nachplappern aufgefallen wäre. Dazu sechs erfundene Gegenproben: Ein Beleg ohne Datum
    /// bleibt stumm, und weder Geburtsdatum noch Frist noch Zeitraumgrenze werden dafür
    /// gehalten. Die große Frage wurde einmal gegengeprüft, diese vierzehnmal.</para>
    /// <para><b>Stumm ist eine Antwort.</b> Steht kein Ausstellungsdatum auf dem Blatt, ist
    /// <c>null</c> richtig — und besser als der Tag der Einlieferung, den der Beleg sonst
    /// trägt. Geraten wird hier nichts.</para>
    /// </remarks>
    public async Task<DateOnly?> DatumAsync(string? text, CancellationToken ct = default)
    {
        if (Vorlage(text, Datumszeichen) is not { } beleg)
        {
            return null;
        }

        using var frist = Frist(ct);

        try
        {
            var antwort = await client.PostAsJsonAsync(
                Ziel(),
                new OllamaRequest
                {
                    Model = ModelName,
                    Prompt = Datumsfrage(beleg),
                    Format = "json",
                    Stream = false,
                    Think = false,

                    // Ein Feld, ein kurzer Satz. Die große Frage darf zweitausend Zeichen
                    // antworten; hier waere das eine Einladung zum Weiterreden.
                    Options = new OllamaSettings
                    {
                        Temperature = 0, NumPredict = 60, NumCtx = Gedaechtnis,
                    },
                },
                frist.Token);

            if (!antwort.IsSuccessStatusCode)
            {
                log.LogWarning(
                    "Sprachmodell {Modell} antwortete mit {Code}. Der Beleg bleibt undatiert.",
                    ModelName, (int)antwort.StatusCode);

                return null;
            }

            var inhalte = await antwort.Content.ReadFromJsonAsync<OllamaResponse>(frist.Token);

            if (Datum(inhalte?.Response) is not { } tag)
            {
                return null;
            }

            if (!StehtImText(tag, beleg))
            {
                log.LogWarning(
                    "Sprachmodell {Modell} nannte einen Tag, der auf dem Blatt nicht steht. "
                    + "Der Beleg bleibt undatiert.", ModelName);

                return null;
            }

            return tag;
        }
        catch (Exception fehler)
            when (fehler is HttpRequestException or TaskCanceledException or UriFormatException)
        {
            log.LogWarning(
                "Sprachmodell unter {Ziel} nicht erreichbar ({Grund}). Der Beleg bleibt undatiert.",
                options.Url, fehler.Message);

            return null;
        }
    }

    /// <summary>
    /// Wie viel Text die enge Frage zu sehen bekommt.
    /// </summary>
    /// <remarks>
    /// <para><b>Weniger als bei der großen Frage, und das ist kein Sparen.</b> Am 28.12.2026
    /// über die datierten Belege des Bestandes gemessen: Die weitaus meisten Briefdaten
    /// stehen im ersten Tausend, aber nicht alle — die späteste Fundstelle lag bei gut
    /// achttausend Zeichen. Hier steht reichlich mehr, denn ein abgeschnittener Beleg ist
    /// nicht stumm, sondern ungelesen, und das sieht gleich aus.</para>
    /// <para><b>Die erste Fassung stand bei sechstausend, und das war zu eng.</b> Die Zahl
    /// kam aus einer Messung über die Belege eines einzigen Laufs — und die waren alle kurz.
    /// Vier Belege lagen darüber. Eine Stichprobe, die nur das enthält, was ohnehin passt,
    /// misst nichts.</para>
    /// <para><b>Die große Zahl ging gar nicht.</b> Mit den zwanzigtausend Zeichen der
    /// großen Frage antwortet das Modell <c>400</c> und sagt dazu, warum: Die Anfrage ist
    /// länger als sein Gedächtnis. Nachgemessen: zwölftausend geht, zwanzigtausend nicht.
    /// Ein Beleg über dieser Grenze blieb damit stumm, und zwar nicht, weil kein Datum
    /// daraufsteht, sondern weil niemand hingesehen hat.</para>
    /// <para><b>Die große Frage schneidet weiter auf <c>MaxCharacters</c> zu.</b> Das bleibt
    /// so: Acht Felder stehen nicht alle im Briefkopf, und welche Zahl dort richtig wäre,
    /// müsste eigens gemessen werden. In die 400 läuft sie seit <c>num_ctx</c> aber nicht
    /// mehr — das war nie eine Frage der Felder, sondern eine der Werkseinstellung.</para>
    /// </remarks>
    private const int Datumszeichen = 12000;

    /// <summary>Die enge Frage, Wort für Wort so geeicht.</summary>
    public static string Datumsfrage(string beleg) => $$"""
        Dies ist der Text eines Belegs aus einer privaten Ablage.

        Suche das Datum heraus, an dem der Beleg ausgestellt wurde — das Briefdatum,
        also der Tag, an dem das Schreiben verfasst wurde.
        Nicht ein Stichtag, nicht eine Frist, nicht ein Geburtsdatum,
        nicht der Beginn oder das Ende eines Zeitraums.

        Antworte mit einem JSON-Objekt und sonst nichts: {"datum": "JJJJ-MM-TT"}
        oder {"datum": null}, wenn kein Ausstellungsdatum dasteht.

        Der Beleg:
        ---
        {{beleg}}
        ---
        """;

    /// <summary>Für die Gegenprobe: dieselbe Sprache, in der die Blätter geschrieben sind.</summary>
    private static readonly CultureInfo Deutsch = CultureInfo.GetCultureInfo("de-DE");

    /// <summary>
    /// Steht dieser Tag wirklich auf dem Blatt?
    /// </summary>
    /// <remarks>
    /// <para><b>Weil das Modell Tage erfindet.</b> Nicht als Fehlfunktion, sondern als
    /// Eigenart: Wo kein Briefdatum steht, nennt es trotzdem eines — plausibel aussehend und
    /// aus nichts. Am 28.12.2026 über den Bestand gemessen: Von den gesetzten Tagen war
    /// ungefähr jeder siebte im Text nirgends wiederzufinden, auch nicht in einer anderen
    /// Schreibweise. Für einen stummen Beleg ist das die schlechteste aller Antworten, denn
    /// ein falsches Datum sieht aus wie ein gelesenes.</para>
    /// <para><b>Dasselbe Mittel wie bei der Forderungssuche</b>, siehe
    /// <see cref="ActionEvidence"/>: Was das Modell behauptet, muss im Text stehen. Geprüft
    /// wird gegen den Ausschnitt, den es gesehen hat, und nicht gegen das ganze Blatt — ein
    /// Tag hinter dem Schnitt wäre nicht gelesen, sondern geraten und zufällig richtig.</para>
    /// <para><b>Es bleibt eine Gegenprobe und keine Prüfung.</b> Sie fängt den erfundenen
    /// Tag; sie kann nicht sagen, ob von mehreren Tagen auf dem Blatt der richtige gewählt
    /// wurde. Das sieht ein Mensch oder niemand.</para>
    /// </remarks>
    internal static bool StehtImText(DateOnly tag, string beleg)
    {
        var monate = new List<string>
        {
            Deutsch.DateTimeFormat.GetMonthName(tag.Month),
            Deutsch.DateTimeFormat.GetAbbreviatedMonthName(tag.Month).TrimEnd('.'),
        };

        // Scanner schreiben "Maerz" und "Marz", wo "März" steht. Ein Umlaut darf eine
        // richtige Lesung nicht zur erfundenen machen.
        foreach (var name in monate.ToList())
        {
            var ohne = name.Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue");

            if (ohne != name) { monate.Add(ohne); monate.Add(name.Replace("ä", "a")); }
        }

        var monat = string.Join("|", monate.Select(Regex.Escape));

        var jahr = $"(?:{tag.Year}|{tag.Year % 100:00})";

        // Zwei Formen und nicht eine. Bei Ziffern muss ein Trennzeichen stehen -- sonst
        // bewiese die Zahlenfolge 20324 den zwanzigsten Dritten vierundzwanzig, und eine
        // Belegnummer wuerde zum Datum. Beim Monatsnamen darf es fehlen: Aus der
        // Texterkennung kommt "14.September2013" genauso wie "26 November 2026".
        var inZiffern =
            $@"(?<![0-9])0?{tag.Day}\s*[.\-/ ]\s*0?{tag.Month}\s*[.\-/ ]\s*{jahr}(?![0-9])";

        var mitNamen =
            $@"(?<![0-9])0?{tag.Day}\s*[.\-/ ]?\s*(?:{monat})\.?\s*[.\-/ ,]?\s*{jahr}(?![0-9])";

        return Regex.IsMatch(beleg, $"{inZiffern}|{mitNamen}",
                   RegexOptions.IgnoreCase, TimeSpan.FromSeconds(2))
            || beleg.Contains(tag.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                   StringComparison.Ordinal);
    }

    /// <summary>Was das Modell geantwortet hat — oder <c>null</c>, wenn nichts Brauchbares.</summary>
    /// <remarks>
    /// Ein Tag in weiter Zukunft ist kein gelesener Tag, sondern ein verlesener. Die Schranke
    /// steht hier und nicht beim Aufrufer: Wer das Modell fragt, bekommt eine Antwort, die
    /// schon geprüft ist.
    /// </remarks>
    private static DateOnly? Datum(string? antwort)
    {
        if (string.IsNullOrWhiteSpace(antwort))
        {
            return null;
        }

        try
        {
            using var papier = JsonDocument.Parse(antwort);

            if (!papier.RootElement.TryGetProperty("datum", out var feld)
                || feld.ValueKind is not JsonValueKind.String
                || !DateOnly.TryParseExact(feld.GetString(), "yyyy-MM-dd",
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out var tag))
            {
                return null;
            }

            return tag.Year is >= 1950 and <= 2100 ? tag : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Die Frage — dieselben Feldregeln wie draußen, anderer Anfang.</summary>
    public static string Frage(string beleg, IReadOnlyList<string>? arten = null) => $"""
        Dies ist der Text eines Belegs aus einer privaten Ablage — eine Rechnung, ein Schreiben
        einer Behörde, einer Versicherung oder eines Anbieters.

        Suche die Felder aus diesem Text heraus. Schreibe nichts ab: Das Feld "text" bleibt
        leer, der Text liegt ja bereits vor.

        {DocumentFactsJson.Felderregeln}

        Antworte mit einem JSON-Objekt und sonst nichts. Die Felder:
        {DocumentFactsJson.FelderMit(arten)}

        Der Beleg:
        ---
        {beleg}
        ---
        """;

    private sealed class OllamaRequest
    {
        [JsonPropertyName("model")]
        public required string Model { get; init; }

        [JsonPropertyName("prompt")]
        public required string Prompt { get; init; }

        [JsonPropertyName("format")]
        public required string Format { get; init; }

        [JsonPropertyName("stream")]
        public required bool Stream { get; init; }

        /// <summary>
        /// Ob das Modell vor der Antwort überlegen soll.
        /// </summary>
        /// <remarks>
        /// <para>Nein — hier nicht. Die acht Felder stehen im Text; sie zu finden braucht kein
        /// Überlegen, sondern Hinsehen.</para>
        /// <para>Am 19.12.2026 an einem erfundenen Beleg gemessen: Ein zwölf Milliarden
        /// schweres Modell brauchte mit Überlegen über zwei Minuten und ohne zwölf Sekunden —
        /// bei Wort für Wort denselben Werten. Für einen Knopf, vor dem jemand wartet, ist
        /// das der Unterschied zwischen benutzbar und nicht.</para>
        /// <para>Modelle, die gar nicht überlegen, stört das Feld nicht: nachgemessen, gleiche
        /// Zeit und gleiche Antwort.</para>
        /// </remarks>
        [JsonPropertyName("think")]
        public required bool Think { get; init; }

        [JsonPropertyName("options")]
        public required OllamaSettings Options { get; init; }
    }

    private sealed class OllamaSettings
    {
        [JsonPropertyName("temperature")]
        public required double Temperature { get; init; }

        /// <summary>
        /// Wie viel das Modell auf einmal im Kopf behalten darf.
        /// </summary>
        /// <remarks>
        /// <para><b>Ohne diese Angabe nimmt Ollama seine eigene, kleine.</b> Ein Beleg
        /// darüber wird nicht etwa gekürzt gelesen, sondern abgewiesen: <c>400</c>, mit dem
        /// Hinweis, die Anfrage sei länger als das Gedächtnis. In der Anwendung sah das aus
        /// wie „auf dem Blatt steht kein Datum" — und das ist etwas anderes.</para>
        /// <para>Am 28.12.2026 gemessen: Mit der Werkseinstellung wurde ein Beleg von
        /// zwanzigtausend Zeichen abgewiesen und einer von zwölftausend je nach Dichte des
        /// Textes auch. Mit dieser Angabe ging beides — und das lange sogar schneller, weil
        /// nichts erst scheitern musste.</para>
        /// <para>Die Zahl ist bewusst nicht größer: Das Gedächtnis belegt Grafikspeicher, und
        /// ein Modell, das dafür auf den Hauptspeicher ausweicht, wird um ein Vielfaches
        /// langsamer. Nachgemessen hat es das hier nicht getan.</para>
        /// </remarks>
        [JsonPropertyName("num_ctx")]
        public required int NumCtx { get; init; }

        [JsonPropertyName("num_predict")]
        public required int NumPredict { get; init; }
    }

    private sealed class OllamaResponse
    {
        [JsonPropertyName("response")]
        public string? Response { get; init; }
    }
}
