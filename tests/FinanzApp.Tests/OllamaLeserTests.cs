using System.Net;
using System.Text.RegularExpressions;
using FinanzApp.Api.Infrastructure;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Der Leser, der auf diesem Rechner bleibt.
/// </summary>
/// <remarks>
/// Was ein Modell antwortet, prüft hier nichts — das ließe sich nur messen und nicht
/// behaupten. Geprüft wird, was ihn umgibt: wann er gar nicht erst fragt, was in der Frage
/// steht, und dass seine Felder dieselben sind wie die des auswärtigen Lesers.
/// </remarks>
public class OllamaLeserTests
{
    // ── Wann er gar nicht erst fragt ──────────────────────────────────────────────────────

    /// <summary>
    /// Ein Blatt ohne Text löst keinen Aufruf aus.
    /// </summary>
    /// <remarks>
    /// Die wichtigste Prüfung hier. Ein Aufruf mit leerem Beleg bekäme eine Antwort — das
    /// Modell füllt die Felder aus dem Nichts, und das Ergebnis sähe aus wie gelesen. Der
    /// Horcher schlägt an, wenn überhaupt gefragt wird: „null zurück" allein bewiese nichts,
    /// denn das kommt auch von einem gescheiterten Aufruf.
    /// </remarks>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \t \r\n  ")]
    public async Task Ohne_Text_geht_keine_Frage_hinaus(string? text)
    {
        var horcher = new Horcher();

        var fund = await Leser(horcher).ReadAsync([1, 2, 3], "application/pdf", text);

        Assert.Null(fund);
        Assert.Equal(0, horcher.Gefragt);
    }

    /// <summary>Ohne Einrichtung fragt er auch mit Text nicht.</summary>
    [Fact]
    public async Task Ohne_Einrichtung_geht_keine_Frage_hinaus()
    {
        var horcher = new Horcher();

        var fund = await Leser(horcher, aktiv: false)
            .ReadAsync([1, 2, 3], "application/pdf", "Rechnung über 10,00 Euro");

        Assert.Null(fund);
        Assert.Equal(0, horcher.Gefragt);
    }

    /// <summary>Er sagt von sich, dass der Beleg hierbleibt.</summary>
    /// <remarks>
    /// Daran hängt der Satz am Knopf. Stünde hier das Falsche, bekäme der Nutzer die Warnung
    /// „verlässt diesen Rechner" zu sehen, obwohl nichts hinausgeht — oder, schlimmer, keine
    /// Warnung, obwohl etwas hinausgeht.
    /// </remarks>
    [Fact]
    public void Der_lokale_Leser_sagt_dass_er_lokal_ist()
        => Assert.True(Leser(new Horcher()).Local);

    // ── Die Vorlage ───────────────────────────────────────────────────────────────────────

    /// <summary>Ein zu langer Beleg wird auf die Grenze gekürzt.</summary>
    /// <remarks>
    /// Die Kürzung steht eigens zum Prüfen da, damit sie sich nachweisen lässt, ohne dass ein
    /// Aufruf hinausgeht — dieselbe Überlegung wie bei der Schranke des auswärtigen Lesers.
    /// </remarks>
    [Fact]
    public void Ein_zu_langer_Beleg_wird_gekuerzt()
    {
        var lang = new string('x', 500);

        Assert.Equal(100, OllamaDocumentReader.Vorlage(lang, 100)!.Length);
        Assert.Equal(500, OllamaDocumentReader.Vorlage(lang, 900)!.Length);
        Assert.Equal(500, OllamaDocumentReader.Vorlage(lang)!.Length);
    }

    /// <summary>Was nur aus Leerraum besteht, ist kein Beleg.</summary>
    [Fact]
    public void Leerraum_ist_kein_Beleg()
    {
        Assert.Null(OllamaDocumentReader.Vorlage("  \r\n\t "));
        Assert.Equal("Rechnung", OllamaDocumentReader.Vorlage("  Rechnung \n"));
    }

    // ── Die Frage ─────────────────────────────────────────────────────────────────────────

    /// <summary>In der Frage stehen der Beleg, die Feldregeln und die Feldnamen.</summary>
    [Fact]
    public void Die_Frage_traegt_Beleg_Regeln_und_Felder()
    {
        var frage = OllamaDocumentReader.Frage("Rechnung Nr. 4711 über 10,00 Euro");

        Assert.Contains("Rechnung Nr. 4711", frage, StringComparison.Ordinal);
        Assert.Contains(DocumentFactsJson.Felderregeln, frage, StringComparison.Ordinal);
        Assert.Contains(DocumentFactsJson.Felder, frage, StringComparison.Ordinal);
    }

    /// <summary>
    /// Die Frage verlangt keine Abschrift.
    /// </summary>
    /// <remarks>
    /// Der auswärtige Leser schreibt zuerst ab, weil er die Seite vor sich hat. Dieser hat
    /// den Text schon — ihn abschreiben zu lassen hieße, dreihundert Zeilen zu erzeugen, die
    /// bereits dastehen, und zwar in einer Fassung, die das Modell verändert haben kann.
    /// </remarks>
    [Fact]
    public void Die_Frage_verlangt_keine_Abschrift()
    {
        var frage = OllamaDocumentReader.Frage("Beleg");

        Assert.Contains("Schreibe nichts ab", frage, StringComparison.Ordinal);
        Assert.DoesNotContain("Schreibe zuerst", frage, StringComparison.Ordinal);
    }

    /// <summary>
    /// Die Artnamen des Haushalts stehen in der Frage — bei der Art und nirgends sonst.
    /// </summary>
    /// <remarks>
    /// Ohne sie antwortet das Modell in eigenen Worten, und das ist oft dieselbe Sache anders
    /// benannt: „Versicherungsschein“, wo der Haushalt „Versicherungspolice“ führt. Nicht
    /// falsch — nur unbrauchbar für einen Vergleich.
    /// </remarks>
    [Fact]
    public void Die_Frage_traegt_die_Artnamen_des_Haushalts()
    {
        var frage = OllamaDocumentReader.Frage(
            "Beleg", ["Versicherungspolice", "Gehaltsabrechnung"]);

        Assert.Contains("Versicherungspolice, Gehaltsabrechnung", frage, StringComparison.Ordinal);
        Assert.Contains("nimm genau dieses", frage, StringComparison.Ordinal);

        // Bei der Art und nicht irgendwo: Sonst stuenden die Namen als Aufzaehlung im Raum,
        // und das Modell bezoege sie auf das naechstbeste Feld.
        var beiDerArt = frage.IndexOf("nimm genau dieses", StringComparison.Ordinal);
        var beiDerTitelzeile = frage.IndexOf("\"titel\"", StringComparison.Ordinal);

        Assert.True(beiDerArt > frage.IndexOf("\"art\"", StringComparison.Ordinal));
        Assert.True(beiDerArt < beiDerTitelzeile);
    }

    /// <summary>
    /// Ohne Artnamen bleibt die Feldliste, wie sie war.
    /// </summary>
    /// <remarks>
    /// Ein leerer Haushalt und eine leere Liste sind dasselbe: Es gibt nichts vorzuschlagen.
    /// Ein angehängtes „nimm genau dieses:“ ohne Namen dahinter wäre eine Anweisung ins
    /// Leere, und das Modell beantwortet sie trotzdem.
    /// </remarks>
    [Fact]
    public void Ohne_Artnamen_bleibt_die_Feldliste_unveraendert()
    {
        foreach (var arten in new[] { null, Array.Empty<string>() })
        {
            Assert.Equal(DocumentFactsJson.Felder, DocumentFactsJson.FelderMit(arten));
            Assert.Equal(string.Empty, DocumentFactsJson.Artenwahl(arten));
        }
    }

    /// <summary>
    /// Die Artnamen landen wirklich in der Feldliste.
    /// </summary>
    /// <remarks>
    /// <para><b>Die Prüfung gegen die stille Wirkungslosigkeit.</b> Die Namen werden in die
    /// Zeile der Art hineingesetzt, und gefunden wird diese Zeile an ihrem Wortlaut. Formuliert
    /// sie jemand um, findet das nichts mehr — und gibt klaglos die unveränderte Liste
    /// zurück. Der Bau bliebe grün, die Frage sähe richtig aus, und die ganze Sache wäre
    /// weg, ohne dass irgendwo etwas bricht.</para>
    /// </remarks>
    [Fact]
    public void Die_Artnamen_veraendern_die_Feldliste_wirklich()
    {
        var mit = DocumentFactsJson.FelderMit(["Musterart"]);

        Assert.NotEqual(DocumentFactsJson.Felder, mit);
        Assert.Contains("Musterart", mit, StringComparison.Ordinal);

        // Und die übrigen Felder stehen unversehrt daneben.
        foreach (var feld in new[] { "datum", "betrag", "faellig", "absender", "nummer", "titel" })
        {
            Assert.Contains($"\"{feld}\"", mit, StringComparison.Ordinal);
        }
    }

    /// <summary>Ohne eigenes Lesemodell nimmt er das der Forderungssuche.</summary>
    [Theory]
    [InlineData("", "qwen2.5:7b")]
    [InlineData("gemma4:12b", "gemma4:12b")]
    public void Das_Lesemodell_faellt_zurueck(string lesemodell, string erwartet)
        => Assert.Equal(erwartet, Leser(new Horcher(), lesemodell: lesemodell).ModelName);

    // ── Die Antwortform, die beide Leser teilen ───────────────────────────────────────────

    /// <summary>Aus einer vollständigen Antwort wird ein vollständiger Befund.</summary>
    [Fact]
    public void Eine_vollstaendige_Antwort_wird_vollstaendig_gelesen()
    {
        var fund = DocumentFactsJson.Lesen(Antwort(), "testmodell", NullLogger.Instance);

        Assert.NotNull(fund);
        Assert.Equal(new DateOnly(2027, 1, 15), fund.DocumentDate);
        Assert.Equal(44.90m, fund.Amount);
        Assert.Equal(new DateOnly(2027, 2, 1), fund.DueDate);
        Assert.Equal("Beispiel Versorgung", fund.Sender);
        Assert.Equal("480000111222", fund.Number);
        Assert.Equal("Rechnung", fund.Kind);
        Assert.Equal("Jahresabrechnung", fund.Title);
        Assert.Equal("testmodell", fund.Model);
    }

    /// <summary>
    /// Eine abgebrochene Antwort ist kein Befund.
    /// </summary>
    /// <remarks>
    /// Ein zu knapp bemessenes Antwortfenster schneidet das JSON mitten durch. Käme dabei ein
    /// halber Befund heraus, sähe ein Fehllauf aus wie ein Ergebnis — und ein Beleg, der so
    /// aussieht, wird nie wieder angefasst.
    /// </remarks>
    [Theory]
    [InlineData("{\"betrag\": 44.90, \"absen")]
    [InlineData("Hier ist das JSON: {}")]
    [InlineData("")]
    [InlineData(null)]
    public void Eine_abgebrochene_Antwort_ist_kein_Befund(string? roh)
        => Assert.Null(DocumentFactsJson.Lesen(roh, "testmodell", NullLogger.Instance));

    /// <summary>Ein Betrag von null ist keine Forderung.</summary>
    [Fact]
    public void Ein_Betrag_von_null_ist_keine_Forderung()
    {
        var fund = DocumentFactsJson.Lesen(
            "{\"betrag\": 0}", "testmodell", NullLogger.Instance);

        Assert.NotNull(fund);
        Assert.Null(fund.Amount);
    }

    /// <summary>
    /// Ein Betrag mit Minus wird verworfen — aber nicht lautlos.
    /// </summary>
    /// <remarks>
    /// <para>Am 28.12.2026 an einem echten Beleg gemessen: Das Modell gab eine Nachzahlung
    /// samt Minus zurück, die Auswertung warf sie weg, und auf dem Schirm stand eine
    /// Fälligkeit ohne Betrag. Nichts sagte, dass einer dagewesen war — ein stiller Verlust
    /// sieht aus wie ein leeres Feld.</para>
    /// <para>Verworfen wird weiter, das ist richtig: Ein Minus heißt meistens Gutschrift.
    /// Geprüft wird hier, dass es im Protokoll steht.</para>
    /// </remarks>
    [Fact]
    public void Ein_Betrag_mit_Minus_steht_im_Protokoll()
    {
        var protokoll = new Mitschrift();

        var fund = DocumentFactsJson.Lesen("{\"betrag\": -91.23}", "testmodell", protokoll);

        Assert.NotNull(fund);
        Assert.Null(fund.Amount);
        Assert.Single(protokoll.Zeilen);
        Assert.Contains("Gutschrift", protokoll.Zeilen[0], StringComparison.Ordinal);
    }

    /// <summary>Ein Betrag, der fordert, schweigt — und auch die Null.</summary>
    [Theory]
    [InlineData("{\"betrag\": 13.37}")]
    [InlineData("{\"betrag\": 0}")]
    [InlineData("{\"absender\": \"Musterwerke\"}")]
    public void Ohne_Minus_steht_nichts_im_Protokoll(string antwort)
    {
        var protokoll = new Mitschrift();

        DocumentFactsJson.Lesen(antwort, "testmodell", protokoll);

        Assert.Empty(protokoll.Zeilen);
    }

    /// <summary>
    /// Ein leeres Betragsfeld kostet nicht die ganze Lesung.
    /// </summary>
    /// <remarks>
    /// <para>Die Feldregeln sagen dem Modell „Was nicht dasteht, bleibt leer“. Es nimmt
    /// das wörtlich und schreibt <c>""</c> statt <c>null</c> — eine Zeichenkette, wo eine
    /// Zahl stehen sollte.</para>
    /// <para>Am 01.01.2027 an einem echten Beleg gemessen: sieben Felder richtig, dieses
    /// eine leer, und die Anwendung zeigte „Der Beleg ließ sich nicht lesen“. Der Satz
    /// stimmte sogar — nur war der Beleg lesbar gewesen.</para>
    /// </remarks>
    [Theory]
    [InlineData("\"\"")]
    [InlineData("\"   \"")]
    [InlineData("null")]
    public void Ein_leeres_Betragsfeld_kostet_nicht_die_Lesung(string betrag)
    {
        var fund = DocumentFactsJson.Lesen(
            $$"""
              {"betrag": {{betrag}}, "absender": "Musterwerke", "datum": "2027-01-15"}
              """,
            "testmodell", NullLogger.Instance);

        Assert.NotNull(fund);
        Assert.Null(fund.Amount);
        Assert.Equal("Musterwerke", fund.Sender);
        Assert.Equal(new DateOnly(2027, 1, 15), fund.DocumentDate);
    }

    /// <summary>
    /// Eine Zahl in Anführungszeichen bleibt eine Zahl.
    /// </summary>
    /// <remarks>
    /// Die Nachsicht kam bis zum 01.01.2027 von <c>JsonSerializerDefaults.Web</c>. Der
    /// eigene Umwandler tritt an deren Stelle, also muss er sie mitbringen — sonst
    /// repariert er das eine und zerbricht das andere.
    /// </remarks>
    [Theory]
    [InlineData("44.90")]
    [InlineData("44,90")]
    [InlineData("-44.90")]
    public void Eine_Zahl_in_Anfuehrungszeichen_wird_gelesen(string geschrieben)
    {
        var fund = DocumentFactsJson.Lesen(
            $$"""{"betrag": "{{geschrieben}}"}""", "testmodell", NullLogger.Instance);

        Assert.NotNull(fund);

        // Das Minus wird verworfen wie bei einer echten Zahl auch — geprüft wird hier,
        // dass die Schreibweise ankommt, nicht was danach mit ihr geschieht.
        Assert.Equal(geschrieben.StartsWith('-') ? null : 44.90m, fund.Amount);
    }

    /// <summary>
    /// Ein Komma trennt die Nachkommastellen und nicht die Tausender.
    /// </summary>
    /// <remarks>
    /// Die eigene Prüfung dieser Zeile: Mit <c>NumberStyles.Number</c> läse sich dieselbe
    /// Zeichenkette als das Hundertfache, weil die Laufzeit beim Lesen nicht nachzählt, ob
    /// eine Gruppe drei Ziffern hat. Das wäre kein Lesefehler, sondern ein stiller.
    /// </remarks>
    [Fact]
    public void Ein_Komma_ist_keine_Tausendertrennung()
    {
        var fund = DocumentFactsJson.Lesen(
            """{"betrag": "249,60"}""", "testmodell", NullLogger.Instance);

        Assert.NotNull(fund);
        Assert.Equal(249.60m, fund.Amount);
    }

    /// <summary>
    /// Was zweideutig geschrieben ist, wird kein Betrag.
    /// </summary>
    /// <remarks>
    /// Stehen Punkt und Komma nebeneinander, ist nicht zu entscheiden, welches die
    /// Nachkommastellen abtrennt. Ein fehlender Betrag fällt auf dem Schirm auf; ein
    /// falscher sieht aus wie ein gelesener. Die anderen Felder bleiben dabei stehen.
    /// </remarks>
    [Theory]
    [InlineData("1.234,56")]
    [InlineData("1,234.56")]
    [InlineData("44,90 EUR")]
    [InlineData("ungefaehr vierzig")]
    public void Ein_zweideutiger_Betrag_bleibt_leer(string geschrieben)
    {
        var fund = DocumentFactsJson.Lesen(
            $$"""{"betrag": "{{geschrieben}}", "absender": "Musterwerke"}""",
            "testmodell", NullLogger.Instance);

        Assert.NotNull(fund);
        Assert.Null(fund.Amount);
        Assert.Equal("Musterwerke", fund.Sender);
    }

    /// <summary>
    /// Ein Betrag, der gar keiner sein will, verwirft die Antwort — wie bisher.
    /// </summary>
    /// <remarks>
    /// Eine Liste oder ein Objekt an dieser Stelle heißt, dass das Modell die Frage nicht
    /// verstanden hat. Dann ist auch der Rest der Antwort fraglich, und den alten Weg zu
    /// gehen ist richtig. Der Unterschied zum leeren Feld ist genau der: Dort hat das Modell
    /// geantwortet, hier hat es etwas anderes getan.
    /// </remarks>
    [Theory]
    [InlineData("[44.90]")]
    [InlineData("{\"wert\": 44.90}")]
    public void Ein_Betrag_in_fremder_Form_ist_kein_Befund(string betrag)
    {
        var protokoll = new Mitschrift();

        var fund = DocumentFactsJson.Lesen(
            $$"""{"betrag": {{betrag}}, "absender": "Musterwerke"}""",
            "testmodell", protokoll);

        Assert.Null(fund);
        Assert.Single(protokoll.Zeilen);
    }

    /// <summary>
    /// Die Regeln sagen, dass ein Vorzeichen nichts über die Richtung aussagt.
    /// </summary>
    /// <remarks>
    /// Am 28.12.2026 an sechs Belägen gemessen, echten wie erfundenen: Ohne diesen Satz gab
    /// das Modell eine Nachzahlung mit dem Minus zurück, das auf dem Blatt steht, und sie
    /// ging darauf verloren. Mit dem Satz las dasselbe Modell sie als Forderung — und ließ
    /// eine echte Gutschrift, die erstattet wird, weiter leer.
    /// </remarks>
    [Fact]
    public void Die_Regeln_sagen_dass_das_Vorzeichen_nichts_sagt()
    {
        Assert.Contains("Vorzeichen", DocumentFactsJson.Felderregeln, StringComparison.Ordinal);
        Assert.Contains("eingezogen", DocumentFactsJson.Felderregeln, StringComparison.Ordinal);
        Assert.Contains("erstattet", DocumentFactsJson.Felderregeln, StringComparison.Ordinal);
    }

    // ── Der Vertrag zwischen den beiden Lesern ────────────────────────────────────────────

    /// <summary>
    /// Jedes Feld, das die Frage nennt, kommt beim Auswerten auch an.
    /// </summary>
    /// <remarks>
    /// Hier hängen zwei Dinge zusammen, die nebeneinander stehen: die Liste, die das Modell
    /// zu sehen bekommt, und die Form, in der die Antwort gelesen wird. Benennt jemand dort
    /// ein Feld um, arbeiten beide Seiten weiter einwandfrei — nur kommt das Feld nie an.
    /// Diese Prüfung baut die Antwort aus der Liste und sieht nach, ob etwas fehlt.
    /// </remarks>
    [Fact]
    public void Jedes_erfragte_Feld_kommt_beim_Auswerten_an()
    {
        var namen = Feldnamen();

        Assert.Equal(8, namen.Count);

        // Eine Antwort, die genau die erfragten Felder trägt.
        var antwort = "{" + string.Join(",", namen.Select(n => $"\"{n}\": {Beispiel(n)}")) + "}";

        var fund = DocumentFactsJson.Lesen(antwort, "testmodell", NullLogger.Instance);

        Assert.NotNull(fund);

        var leer = new List<string>();

        if (fund.DocumentDate is null) { leer.Add("datum"); }
        if (fund.Amount is null) { leer.Add("betrag"); }
        if (fund.DueDate is null) { leer.Add("faellig"); }
        if (fund.Sender is null) { leer.Add("absender"); }
        if (fund.Number is null) { leer.Add("nummer"); }
        if (fund.Kind is null) { leer.Add("art"); }
        if (fund.Title is null) { leer.Add("titel"); }
        if (fund.Text.Length == 0) { leer.Add("text"); }

        Assert.Empty(leer);
    }

    /// <summary>
    /// Der auswärtige Leser erfragt dieselben Felder.
    /// </summary>
    /// <remarks>
    /// Er erzwingt seine Antwortform über ein Schema statt über eine Liste im Fragetext —
    /// derselbe Vertrag, anderer Weg. Läuft das Schema von der Liste weg, liefert er Felder,
    /// die niemand liest, und beide Seiten bleiben dabei grün.
    /// </remarks>
    [Fact]
    public void Der_auswaertige_Leser_erfragt_dieselben_Felder()
    {
        var quelle = File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Dienste", "ClaudeDocumentReader.cs"));

        var fehlen = Feldnamen()
            .Where(n => !quelle.Contains($"\"{n}\"", StringComparison.Ordinal))
            .ToList();

        Assert.Empty(fehlen);
    }

    // Die Reihenfolge — das Örtliche vor dem Auswärtigen — stand hier bis zum 23.12.2026
    // als Quelltextprüfung: Sie las Program.cs und verglich zwei Fundstellen. Das war ein
    // Behelf, denn die Entscheidung fiel beim Start, und am Ablauf hätte sie sich nur mit
    // einem laufenden Modell prüfen lassen.
    //
    // Seit die Entscheidung in einer eigenen Klasse je Aufruf fällt, ist sie am Verhalten zu
    // prüfen, und genau das tut
    // <see cref="KiEinstellungenTests.Das_Oertliche_hat_Vorrang_vor_Claude"/> — ohne Modell,
    // ohne Quelltext, am wirklichen Ergebnis. Die Prüfung ist nicht weggefallen, sondern
    // umgezogen und dabei stärker geworden.

    // ── Was wirklich hinausgeht ───────────────────────────────────────────────────────────

    /// <summary>
    /// Die Frage geht ohne Überlegen hinaus.
    /// </summary>
    /// <remarks>
    /// <para>Am 19.12.2026 an einem erfundenen Beleg gemessen: dasselbe Modell, dieselbe
    /// Frage, dieselben Werte — über zwei Minuten mit Überlegen, zwölf Sekunden ohne. Vor
    /// einem Knopf, an dem jemand wartet, ist das der Unterschied zwischen benutzbar und
    /// nicht.</para>
    /// <para>Geprüft wird hier, was auf dem Draht steht, und nicht, was im Quelltext: Ein
    /// Feld, das falsch heißt, wird von der Gegenseite stillschweigend übergangen.</para>
    /// </remarks>
    [Fact]
    public async Task Die_Frage_geht_ohne_Ueberlegen_hinaus()
    {
        var horcher = new Horcher();

        await Leser(horcher).ReadAsync([1], "application/pdf", "Rechnung über 10,00 Euro");

        Assert.Equal(1, horcher.Gefragt);
        Assert.Contains("\"think\":false", horcher.Draht, StringComparison.Ordinal);
        Assert.Contains("\"format\":\"json\"", horcher.Draht, StringComparison.Ordinal);
        Assert.Contains("\"temperature\":0", horcher.Draht, StringComparison.Ordinal);
    }

    /// <summary>
    /// Die Antwort hat genug Platz, auch wenn das Modell erst überlegt.
    /// </summary>
    /// <remarks>
    /// Bis zum 19.12.2026 standen hier vierhundert Token. Ein überlegendes Modell verbrauchte
    /// sie vollständig fürs Überlegen und gab danach eine leere Antwort zurück — neunundneunzig
    /// Sekunden, und das Ergebnis sah aus wie „der Beleg gibt nichts her".
    /// </remarks>
    [Fact]
    public async Task Die_Antwort_hat_genug_Platz()
    {
        var horcher = new Horcher();

        await Leser(horcher).ReadAsync([1], "application/pdf", "Rechnung über 10,00 Euro");

        var platz = int.Parse(
            Regex.Match(horcher.Draht, "\"num_predict\":(\\d+)").Groups[1].Value);

        Assert.True(platz >= 1000, $"Nur {platz} Token Platz — ein überlegendes Modell "
                                   + "verbraucht die fürs Überlegen.");
    }

    /// <summary>
    /// Die Regeln sagen, welcher Betrag gemeint ist.
    /// </summary>
    /// <remarks>
    /// Am 19.12.2026 gemessen und daraufhin ergänzt: Ohne diesen Satz las ein Modell an einer
    /// Jahresabrechnung den Rechnungsbetrag statt der Nachzahlung — das Zehnfache, und zwar
    /// eine Zahl, die genauso dasteht wie die richtige. Mit dem Satz las dasselbe Modell alle
    /// sieben Werte richtig.
    /// </remarks>
    [Fact]
    public void Die_Regeln_sagen_welcher_Betrag_gemeint_ist()
    {
        Assert.Contains("Nachzahlung", DocumentFactsJson.Felderregeln, StringComparison.Ordinal);
        Assert.Contains(
            "nach Abzug", DocumentFactsJson.Felderregeln, StringComparison.Ordinal);
    }

    // ── Gerüst ────────────────────────────────────────────────────────────────────────────

    /// <summary>Ein Logger, der nur mitschreibt — für die Frage, ob etwas gesagt wurde.</summary>
    private sealed class Mitschrift : ILogger
    {
        public List<string> Zeilen { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
            => Zeilen.Add(formatter(state, exception));
    }

    /// <summary>Die Feldnamen, so wie sie in der Frage stehen.</summary>
    private static List<string> Feldnamen()
        => Regex.Matches(DocumentFactsJson.Felder, "\"([a-z]+)\"")
            .Select(m => m.Groups[1].Value)
            .ToList();

    /// <summary>Ein Beispielwert, der zum Feld passt.</summary>
    private static string Beispiel(string feld) => feld switch
    {
        "datum" or "faellig" => "\"2027-01-15\"",
        "betrag" => "44.90",
        _ => $"\"Wert fuer {feld}\"",
    };

    // ── Die enge Frage nach dem Tag ──────────────────────────────────────────────────────

    /// <summary>
    /// Die Datumsfrage schickt nur den Briefkopf hinaus, nicht das ganze Blatt.
    /// </summary>
    /// <remarks>
    /// <para>Nicht aus Sparsamkeit. Ein Beleg von zwanzigtausend Zeichen ist länger als das
    /// Gedächtnis des Modells; es antwortet dann <c>400</c>, und der Beleg bleibt stumm —
    /// nicht weil kein Datum daraufsteht, sondern weil niemand hingesehen hat. Am 28.12.2026
    /// traf das jeden längeren Beleg des Bestandes.</para>
    /// <para>Dass der Briefkopf reicht, ist gemessen und nicht vermutet: Über die datierten
    /// Belege nachgeschlagen, stand das Briefdatum in jedem einzelnen innerhalb der ersten
    /// tausend Zeichen.</para>
    /// </remarks>
    [Fact]
    public async Task Die_Datumsfrage_schickt_nur_den_Briefkopf()
    {
        var horcher = new Horcher();
        var langerBeleg = "Musterstadt, den 11.08.2025. " + new string('x', 100_000);

        await Leser(horcher).DatumAsync(langerBeleg);

        Assert.Equal(1, horcher.Gefragt);

        // Unter der Grenze, an der das Modell abweist. Gemessen: Bei zwanzigtausend Zeichen
        // antwortet es 400, bei zwoelftausend nicht. Der Beleg wird darauf zugeschnitten,
        // der Rahmen der Frage kommt dazu -- und der Briefkopf ist drin.
        Assert.True(horcher.Draht.Length < 14_000,
            $"Es gingen {horcher.Draht.Length} Zeichen hinaus.");
        Assert.Contains("Musterstadt, den 11.08.2025", horcher.Draht, StringComparison.Ordinal);
    }

    // ── Die Gegenprobe: steht der Tag wirklich da? ───────────────────────────────────────

    /// <summary>
    /// Jede Schreibweise, die auf einem eingelesenen Blatt wirklich vorkommt, gilt.
    /// </summary>
    /// <remarks>
    /// Die Formen sind nicht ausgedacht, sondern am 28.12.2026 im Bestand angetroffen. Die
    /// Texterkennung verschluckt Leerzeichen („13.Juni1987"), ersetzt sie durch nichts oder
    /// macht aus einem Punkt einen Schrägstrich („26/2.1991"). Wer nur die saubere Form
    /// gelten lässt, erklärt jede dieser Lesungen für erfunden — und wirft ein richtiges
    /// Datum weg.
    /// </remarks>
    [Theory]
    [InlineData("13.06.1987")]
    [InlineData("13.6.1987")]
    [InlineData("13.06.87")]
    [InlineData("1987-06-13")]
    [InlineData("13. Juni 1987")]
    [InlineData("13.Juni1987")]
    [InlineData("13.Juni.1987")]
    [InlineData("13 Juni 1987")]
    [InlineData("13. Jun 1987")]
    [InlineData("13/06.1987")]
    [InlineData("13 . 06 . 1987")]
    public void Eine_angetroffene_Schreibweise_gilt(string form)
        => Assert.True(
            OllamaDocumentReader.StehtImText(new DateOnly(1987, 6, 13),
                $"Musterstadt, den {form}\nSehr geehrte Damen und Herren,"),
            $"Die Form {form} wurde nicht wiedererkannt.");

    /// <summary>
    /// Was nicht dasteht, gilt nicht — auch wenn es fast dasteht.
    /// </summary>
    /// <remarks>
    /// <para>Der Kern: Ein Modell nennt bei einem Blatt ohne Briefdatum trotzdem einen Tag.
    /// Am 28.12.2026 über den Bestand gemessen war ungefähr jeder siebte gesetzte Tag im Text
    /// nirgends wiederzufinden.</para>
    /// <para>Die Zahlenfolge ist der zweite Fall und der heiklere: Ohne verlangtes
    /// Trennzeichen bewiese jede längere Ziffernkette irgendein Datum, und eine Belegnummer
    /// würde zum Beleg.</para>
    /// </remarks>
    [Theory]
    [InlineData("Ein Blatt ganz ohne Datum.", "gar nichts")]
    [InlineData("Musterstadt, den 14.06.1987", "ein Tag daneben")]
    [InlineData("Musterstadt, den 13.07.1987", "ein Monat daneben")]
    [InlineData("Musterstadt, den 13.06.1988", "ein Jahr daneben")]
    [InlineData("Kundennummer 13061987", "eine Ziffernkette ohne Trennzeichen")]
    [InlineData("Rechnungsnummer 1306871", "eine Ziffernkette mit Rest")]
    public void Was_nicht_dasteht_gilt_nicht(string text, string warum)
        => Assert.False(
            OllamaDocumentReader.StehtImText(new DateOnly(1987, 6, 13), text),
            $"Angenommen, obwohl dort {warum} steht.");

    /// <summary>Ein Umlaut aus der Texterkennung macht keine Lesung zur erfundenen.</summary>
    [Theory]
    [InlineData("7. März 1984")]
    [InlineData("7. Maerz 1984")]
    [InlineData("7. Marz 1984")]
    [InlineData("07.03.1984")]
    public void Der_Maerz_gilt_in_jeder_Schreibung(string form)
        => Assert.True(
            OllamaDocumentReader.StehtImText(new DateOnly(1984, 3, 7), $"Musterstadt, {form}"),
            $"Die Form {form} wurde nicht wiedererkannt.");

    /// <summary>
    /// Beide Fragen sagen dem Modell, wie viel es lesen darf.
    /// </summary>
    /// <remarks>
    /// Ohne diese Angabe nimmt Ollama seine eigene, kleine und weist einen längeren Beleg
    /// mit <c>400</c> ab. In der Anwendung sah das aus wie „auf dem Blatt steht kein Datum" —
    /// und das ist etwas anderes als „niemand hat hingesehen". Am 28.12.2026 traf es im
    /// Bestand mehrere Belege, erst viele und nach einem engeren Zuschnitt immer noch drei.
    /// </remarks>
    [Fact]
    public async Task Beide_Fragen_nennen_das_Gedaechtnis()
    {
        var eine = new Horcher();
        await Leser(eine).DatumAsync("Musterstadt, den 13.06.1987");

        var andere = new Horcher();
        await Leser(andere).ReadAsync([1, 2, 3], "application/pdf", "Ein Beleg mit Text.");

        Assert.Contains("\"num_ctx\"", eine.Draht, StringComparison.Ordinal);
        Assert.Contains("\"num_ctx\"", andere.Draht, StringComparison.Ordinal);
    }

    /// <summary>Ohne Text wird gar nicht erst gefragt.</summary>
    [Fact]
    public async Task Ohne_Text_fragt_die_Datumsfrage_nicht()
    {
        var horcher = new Horcher();

        Assert.Null(await Leser(horcher).DatumAsync("   "));
        Assert.Equal(0, horcher.Gefragt);
    }

    private static string Antwort() => """
        {
          "text": "Jahresabrechnung ...",
          "datum": "2027-01-15",
          "betrag": 44.90,
          "faellig": "2027-02-01",
          "absender": "Beispiel Versorgung",
          "nummer": "480000111222",
          "art": "Rechnung",
          "titel": "Jahresabrechnung"
        }
        """;

    private static OllamaDocumentReader Leser(
        Horcher horcher, bool aktiv = true, string lesemodell = "")
        => new(
            new HttpClient(horcher),
            new AiSettingsStore(
                new LanguageModelOptions
                {
                    ReadsDocuments = aktiv,
                    Model = "qwen2.5:7b",
                    ReaderModel = lesemodell,
                    Url = "http://localhost:11434",
                },
                new ClaudeOptions()),
            NullLogger<OllamaDocumentReader>.Instance);

    /// <summary>Zählt, ob überhaupt gefragt wurde — und antwortet nie etwas Brauchbares.</summary>
    private sealed class Horcher : HttpMessageHandler
    {
        public int Gefragt { get; private set; }

        /// <summary>Was zuletzt hinausging — Wort für Wort, wie es auf dem Draht stand.</summary>
        public string Draht { get; private set; } = string.Empty;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Gefragt++;
            Draht = request.Content?.ReadAsStringAsync(cancellationToken).Result ?? string.Empty;

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        }
    }
}
