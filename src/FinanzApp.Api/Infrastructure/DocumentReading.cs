using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;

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
    /// Ob der Beleg dabei auf diesem Rechner bleibt.
    /// </summary>
    /// <remarks>
    /// Gehört an die Schnittstelle und nicht an die Anzeige: Ob ein Blatt das Haus verlässt,
    /// weiss nur der, der es verschickt. Stünde es an der Anzeige, hinge die Warnung an einer
    /// Annahme — und bliebe stehen, wenn der Leser wechselt.
    /// </remarks>
    bool Local { get; }

    /// <summary>
    /// Was auf diesem Blatt steht — oder <c>null</c>, wenn niemand geantwortet hat.
    /// </summary>
    /// <remarks>
    /// <c>null</c> heißt <em>es hat nicht geklappt</em>, nicht <em>das Blatt ist leer</em>.
    /// Dieselbe Trennung wie bei der Forderungssuche, und aus demselben Grund: Ein Fehllauf,
    /// der aussieht wie ein Befund, wird nie wieder angefasst.
    /// </remarks>
    /// <param name="text">
    /// Was aus dem Beleg schon an Text vorliegt, falls überhaupt. Ein Leser, der das Blatt
    /// selbst ansieht, braucht ihn nicht; einer, der nur Text verarbeitet, hat ohne ihn nichts
    /// zu lesen.
    /// </param>
    /// <param name="arten">
    /// Wie der Haushalt seine Belegarten nennt.
    /// </param>
    Task<DocumentFacts?> ReadAsync(
        byte[] inhalt, string medientyp, string? text = null,
        IReadOnlyList<string>? arten = null, CancellationToken ct = default);
}

/// <summary>
/// Welcher Leser einen bestimmten Beleg bekommt.
/// </summary>
/// <remarks>
/// <para><b>Das haengt am Blatt, nicht nur an der Einstellung.</b> Ein Leser, der nur Text
/// verarbeitet, kann mit einem abfotografierten Blatt nichts anfangen — er bekaeme die
/// Bilddaten uebergeben und wuerde sie liegen lassen. Eine Weiche, die einmal fuer alle
/// Belege entscheidet, schickt ihm genau diese Blaetter und fragt den, der sie lesen
/// koennte, nie.</para>
/// <para><b>Die Entscheidung steht hier und nur hier.</b> Stuende dieselbe Regel auch in der
/// Anzeige, um den Knopf zu beschriften, sagte der Knopf irgendwann etwas anderes, als dann
/// geschieht. Darum beschriftet sich die Anzeige aus derselben Antwort, die auch liest.</para>
/// </remarks>
/// <summary>
/// Liest den Tag, an dem ein Beleg ausgestellt wurde — ohne dass der Beleg das Haus verlässt.
/// </summary>
/// <remarks>
/// <para><b>Eine eigene Schnittstelle und nicht <see cref="IDocumentReader"/>.</b> Wer diese
/// hier verlangt, kann gar keinen Leser bekommen, der einen Beleg verschickt. Das ist der
/// Unterschied zu einer Bedingung, die dasselbe prüft: Eine Bedingung kann jemand später
/// umdrehen, ohne es zu merken.</para>
/// <para>Darum steht hier auch kein <c>Local</c>-Merkmal wie drüben. Es gäbe etwas zu prüfen,
/// und geprüft wird, was auch falsch sein kann.</para>
/// </remarks>
public interface ILocalDateReader
{
    /// <summary>Ob an diesem Text überhaupt etwas zu lesen ist.</summary>
    bool CanRead(string? text);

    /// <summary>Der Tag vom Blatt — oder <c>null</c>, wenn keiner daraufsteht.</summary>
    Task<DateOnly?> DatumAsync(string? text, CancellationToken ct = default);
}

public interface IDocumentReaderChoice
{
    /// <summary>Wer dieses eine Blatt liest — mit dem, was an Text schon vorliegt.</summary>
    IDocumentReader For(string? text);
}

/// <summary>Liest nichts und sagt das auch. Der eingebaute Stand ohne Zugang.</summary>
public sealed class NoDocumentReader : IDocumentReader
{
    public bool Available => false;

    public string ModelName => string.Empty;

    /// <summary>Nichts geht hinaus, weil nichts geht.</summary>
    public bool Local => true;

    public Task<DocumentFacts?> ReadAsync(
        byte[] inhalt, string medientyp, string? text = null,
        IReadOnlyList<string>? arten = null, CancellationToken ct = default)
        => Task.FromResult<DocumentFacts?>(null);
}

/// <summary>
/// Die Form, in der beide Leser antworten.
/// </summary>
/// <remarks>
/// <para>Zwei Leser, eine Antwortform. Stünde das Auswerten zweimal da, liefe es auseinander:
/// Jemand benennt ein Feld um, der eine Leser folgt, der andere nicht — und auffallen würde es
/// nur bei dem, den gerade jemand benutzt.</para>
/// <para>Die Fragen selbst sind verschieden, und das muss so sein: Wer das Blatt vor sich hat,
/// schreibt zuerst ab; wer nur Text bekommt, sucht gleich heraus. Gleich bleiben muss, was in
/// welchem Feld zu stehen hat — und genau das steht hier.</para>
/// </remarks>
public static class DocumentFactsJson
{
    /// <summary>Die Regeln, die für jedes Feld gelten — wortgleich für beide Leser.</summary>
    public const string Felderregeln = """
        Was nicht dasteht, bleibt leer. Rate nichts, leite nichts her und rechne nichts aus.
        Ein leeres Feld ist richtig; ein erfundenes sieht aus wie ein gelesenes.

        Datumsangaben im Format JJJJ-MM-TT. Der Betrag als Zahl mit Punkt als Trennzeichen,
        ohne Währungszeichen — und nur, wenn das Schreiben wirklich Geld verlangt. Ein
        aufgeführter Preis ohne Zahlungsaufforderung ist keine Forderung.

        Der Betrag ist, was unterm Strich noch zu zahlen ist — nach Abzug dessen, was schon
        geleistet wurde. Steht am Ende eine Nachzahlung, ein Restbetrag oder ein offener
        Betrag, dann ist das der Betrag und nicht die größere Summe darüber.

        Ein Vorzeichen auf dem Blatt sagt nicht, wer zahlt. Entscheide nach dem Satz daneben:
        Wird der Betrag eingezogen, abgebucht, ist er fällig oder zu überweisen, dann gehört
        er ins Feld — als Zahl ohne Minus. Wird er erstattet, ausgezahlt oder gutgeschrieben,
        bleibt das Feld leer.
        """;

    /// <summary>
    /// Wie die Felder heißen und was in jedes gehört.
    /// </summary>
    /// <remarks>
    /// Für einen Leser, der die Form nicht erzwingen kann, sondern sie erfragen muss. Steht
    /// hier und nicht dort, weil sonst die Namen zweimal dastünden: Benennt jemand ein Feld
    /// um, folgt der eine Leser und der andere nicht — und auffallen würde es nur bei dem,
    /// den gerade jemand benutzt.
    /// </remarks>
    /// <summary>
    /// Die Feldliste — mit den Artnamen des Haushalts, wenn es welche gibt.
    /// </summary>
    /// <remarks>
    /// <para>Ohne sie antwortet das Modell mit einem eigenen Wort, und das ist oft dasselbe
    /// in anderen Worten: „Versicherungsschein“, wo der Haushalt „Versicherungspolice“
    /// führt, „Abrechnung“ für eine Gehaltsabrechnung, „Arztbericht“ für einen Arztbrief.
    /// Nicht falsch — nur anders benannt, und damit unbrauchbar für einen Vergleich.</para>
    /// <para>Am 01.01.2027 an Belegen gemessen, deren Art ein Mensch selbst gesetzt hatte:
    /// Mit der Liste trifft das Modell gut dreimal so oft genau diese Art, und es antwortet
    /// dann <em>immer</em> mit einem Namen, den der Haushalt auch führt. Die Zahl der
    /// Fehlgriffe blieb dabei gleich — es nennt nicht mehr Falsches, sondern weniger
    /// Unbrauchbares.</para>
    /// <para><b>Ein Vorschlag bleibt es trotzdem.</b> Die Liste sagt, wie der Haushalt
    /// spricht, nicht was auf dem Blatt steht. Passt keiner der Namen, soll das Modell
    /// seinen eigenen schreiben — ein hineingezwungener Name wäre eine Erfindung, und die
    /// sieht aus wie eine Lesung.</para>
    /// </remarks>
    /// <summary>
    /// Die Artnamen als eigener Absatz — für einen Leser, dem die Feldliste nicht vorliegt.
    /// </summary>
    /// <remarks>
    /// Claude bekommt die Felder über ein Schema und nicht über <see cref="Felder"/>; der
    /// Hinweis muss dort also anders andocken. <b>Gemessen wurde nur die andere Form</b>, die
    /// in der Feldliste. Dass derselbe Satz auch hier wirkt, ist naheliegend und ungeprüft
    /// — wer es wissen will, misst es.
    /// </remarks>
    public static string Artenwahl(IReadOnlyList<string>? arten)
        => arten is not { Count: > 0 }
            ? string.Empty
            : "\n\nFür \"art\": Passt eines dieser Wörter, nimm genau dieses: "
              + string.Join(", ", arten)
              + ". Passt keines, schreibe ein eigenes Wort.";

    public static string FelderMit(IReadOnlyList<string>? arten)
        => arten is not { Count: > 0 }
            ? Felder
            : Felder.Replace(
                "\"art\" — was für ein Schreiben es ist, in einem Wort",
                "\"art\" — was für ein Schreiben es ist, in einem Wort. Passt eines dieser\n"
                + "        Wörter, nimm genau dieses: " + string.Join(", ", arten) + ".\n"
                + "        Passt keines, schreibe ein eigenes Wort",
                StringComparison.Ordinal);

    public const string Felder = """
        "datum" — das Datum des Schreibens
        "betrag" — der geforderte Betrag als Zahl
        "faellig" — bis wann gezahlt werden soll
        "absender" — wer schreibt
        "nummer" — Rechnungs-, Vertrags- oder Kundennummer, so wie sie dasteht
        "art" — was für ein Schreiben es ist, in einem Wort
        "titel" — ein Vorschlag für die Überschrift des Belegs
        "text" — bleibt leer
        """;

    /// <summary>
    /// Der Betrag, sofern er wirklich etwas fordert.
    /// </summary>
    /// <remarks>
    /// <para>Null und alles darunter sind keine Forderung. Die Null kommt vor und ist
    /// richtig: Eine Rechnung über null ist ein Beleg ohne Zahlung, und das Feld gehört dann
    /// leer. Ein Minus ist seltener und heißt meistens Gutschrift.</para>
    /// <para><b>Es heißt nicht immer Gutschrift.</b> Am 28.12.2026 trug ein echter Beleg
    /// eine Nachzahlung mit Minus davor und daneben den Satz, dass genau dieser Betrag zur
    /// Fälligkeit eingezogen wird. Das Modell gab die Zahl samt Vorzeichen zurück, und diese
    /// Zeile warf sie weg — <b>wortlos</b>. Auf dem Schirm stand danach eine Fälligkeit ohne
    /// Betrag, und nichts sagte, dass einer dagewesen war. Wer die Werte übernahm, bekam
    /// einen Vorgang mit Termin und ohne Summe.</para>
    /// <para>Behoben ist das an der Frage: Sie sagt dem Modell jetzt, dass ein Vorzeichen
    /// nichts über die Richtung aussagt, und lässt es nach dem Satz daneben entscheiden.
    /// Diese Zeile bleibt als letzte Schranke — aber sie schweigt nicht mehr. Was hier
    /// wegfällt, steht im Protokoll, denn ein stiller Verlust sieht aus wie ein leeres Feld,
    /// und das ist etwas anderes.</para>
    /// <para>Der Betrag selbst steht nicht im Protokoll. Er geht niemanden an, der es liest.</para>
    /// </remarks>
    private static decimal? Fordernd(decimal? betrag, string modell, ILogger log)
    {
        if (betrag is not { } gelesen || gelesen > 0m)
        {
            return betrag;
        }

        if (gelesen < 0m)
        {
            log.LogInformation(
                "Sprachmodell {Modell} nannte einen Betrag mit Minus. Gewertet als Gutschrift, "
                + "das Feld bleibt leer.", modell);
        }

        return null;
    }

    private static readonly JsonSerializerOptions Lesart = new(JsonSerializerDefaults.Web);

    /// <summary>Die Antwort als Befund — oder <c>null</c>, wenn sie sich nicht lesen lässt.</summary>
    public static DocumentFacts? Lesen(string? json, string modell, ILogger log)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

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
                Amount = Fordernd(gelesen.Betrag, modell, log),
                DueDate = Tag(gelesen.Faellig),
                Sender = Wort(gelesen.Absender),
                Number = Wort(gelesen.Nummer),
                Kind = Wort(gelesen.Art),
                Title = Wort(gelesen.Titel),
                Model = modell,
            };
        }
        catch (JsonException)
        {
            log.LogWarning("Die Antwort von {Modell} liess sich nicht lesen.", modell);

            return null;
        }

        static DateOnly? Tag(string? roh)
            => DateOnly.TryParse(roh, CultureInfo.InvariantCulture, out var tag) ? tag : null;

        static string? Wort(string? roh)
            => string.IsNullOrWhiteSpace(roh) ? null : roh.Trim();
    }

    private sealed record Antwort
    {
        [JsonPropertyName("text")] public string? Text { get; init; }

        [JsonPropertyName("datum")] public string? Datum { get; init; }

        [JsonPropertyName("betrag")]
        [JsonConverter(typeof(ZahlOderNichts))]
        public decimal? Betrag { get; init; }

        [JsonPropertyName("faellig")] public string? Faellig { get; init; }

        [JsonPropertyName("absender")] public string? Absender { get; init; }

        [JsonPropertyName("nummer")] public string? Nummer { get; init; }

        [JsonPropertyName("art")] public string? Art { get; init; }

        [JsonPropertyName("titel")] public string? Titel { get; init; }
    }

    /// <summary>Eine Zahl, die auch als Zeichenkette und auch leer ankommen darf.</summary>
    /// <remarks>
    /// <para>Ein Sprachmodell antwortet nicht in Typen, sondern in Zeichen. Gefragt ist eine
    /// Zahl, und die Feldregeln sagen daneben „Was nicht dasteht, bleibt leer“ — das
    /// Modell nimmt das wörtlich und schreibt <c>""</c>.</para>
    /// <para>Ohne diesen Umwandler wirft der Auswerter daran, und mit ihm fällt die ganze
    /// Lesung weg: Absender, Datum, Nummer, Art und Titelvorschlag sind gelesen und landen
    /// trotzdem im Papierkorb. Am 01.01.2027 an einem echten Beleg gemessen — auf dem
    /// Schirm stand „Der Beleg ließ sich nicht lesen“, und richtig gelesen war alles
    /// außer diesem einen Feld.</para>
    /// <para>Er ersetzt die Nachsicht, die <see cref="JsonSerializerDefaults.Web"/>
    /// mitbringt: Eine Zahl in Anführungszeichen wurde auch bisher gelesen, und das muss
    /// so bleiben.</para>
    /// </remarks>
    private sealed class ZahlOderNichts : JsonConverter<decimal?>
    {
        public override decimal? Read(
            ref Utf8JsonReader leser, Type typ, JsonSerializerOptions einstellungen)
            => leser.TokenType switch
            {
                JsonTokenType.Null => null,
                JsonTokenType.Number => leser.GetDecimal(),
                JsonTokenType.String => Zahl(leser.GetString()),

                // Ein Objekt oder eine Liste heißt, dass das Modell die Frage nicht
                // verstanden hat. Dann ist die Antwort als Ganzes fraglich, und der alte
                // Weg — verwerfen — ist der richtige.
                _ => throw new JsonException(
                    $"Ein Betrag kam als {leser.TokenType} und nicht als Zahl."),
            };

        public override void Write(
            Utf8JsonWriter schreiber, decimal? wert, JsonSerializerOptions einstellungen)
        {
            if (wert is { } zahl) { schreiber.WriteNumberValue(zahl); }
            else { schreiber.WriteNullValue(); }
        }

        /// <summary>Was in der Zeichenkette steht — oder nichts.</summary>
        private static decimal? Zahl(string? roh)
        {
            if (string.IsNullOrWhiteSpace(roh)) { return null; }

            // Das Komma wird zum Punkt, weil das Modell beides schreibt, obwohl der Punkt
            // verlangt war. Ein zweites Trennzeichen überlebt das nicht: Aus "1.234,56"
            // wird "1.234.56", und daran scheitert die Umwandlung. Das ist hier richtig
            // herum — stehen Punkt und Komma nebeneinander, ist gar nicht zu entscheiden,
            // welches die Nachkommastellen abtrennt, und ein falscher Betrag sieht aus wie
            // ein gelesener, während ein fehlender auffällt.
            var text = roh.Trim().Replace(',', '.');

            // Ohne AllowThousands, und nicht aus Umständlichkeit: Wer hier NumberStyles.Number
            // einsetzt und dabei den Tausch oben weglässt, liest "249,60" als 24960. Die
            // Laufzeit zählt beim Lesen nicht nach, ob eine Gruppe drei Ziffern hat.
            const NumberStyles art =
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;

            return decimal.TryParse(text, art, CultureInfo.InvariantCulture, out var zahl)
                ? zahl
                : null;
        }
    }
}
