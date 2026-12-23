using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Das Sprachmodell findet, es entscheidet nicht.
/// </summary>
/// <remarks>
/// <para>Ein Modell erfindet Beträge und Daten, und zwar überzeugend. Deshalb wird es nie nach
/// dem Wert gefragt, sondern nach der <em>Fundstelle</em> — und eine erfundene Fundstelle steht
/// nicht im Beleg. Das ist nachprüfbar, und hier wird es geprüft.</para>
/// <para>Diese Tests sind die eigentliche Absicherung der zweiten Schicht. Ob ein bestimmtes
/// Modell gut rät, kann kein Test festhalten; dass nichts gespeichert wird, was nicht im Papier
/// steht, schon.</para>
/// </remarks>
public sealed class DocumentActionFindingTests : IDisposable
{
    /// <summary>
    /// Eine Adresse, hinter der nichts horcht.
    /// </summary>
    /// <remarks>
    /// Sie stand bis zum 23.12.2026 am <c>HttpClient</c>. Seit der Sucher seine Adresse je
    /// Aufruf aus den Einstellungen nimmt, galt sie nicht mehr — und „unerreichbar" hätte
    /// still auf den Vorgabewert gezeigt, also auf das Ollama dieses Rechners. Auf einem
    /// Rechner, auf dem eines läuft, hätte die Prüfung dann gegen ein echtes Modell gemessen
    /// und wäre je nach Antwort grün oder rot gewesen.
    /// </remarks>
    private const string Tot = "http://127.0.0.1:1";

    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 11, 6);

    /// <summary>Ein Ordner, in dem nichts liegt — geprüft wird der Eintrag, nicht die Datei.</summary>
    private readonly string ablage =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private const string Beleg =
        "Stadtwerke Musterstadt GmbH\n"
        + "Musterstadt, den 02.11.2026\n"
        + "Sehr geehrte Damen und Herren,\n"
        + "Ihr Vertrag wurde zum 01.11.2026 auf den neuen Betreiber übertragen.\n"
        + "Bitte stellen Sie Ihren Lastschrifteinzug bis zum 30.11.2026 auf das neue\n"
        + "Konto um.\n"
        + "Mit freundlichen Grüßen";

    // ── Der Prüfer ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Ein_Satz_aus_dem_Beleg_wird_angenommen()
    {
        var gefunden = ActionEvidence.Verify(
            Beleg, "Ihr Vertrag wurde zum 01.11.2026 auf den neuen Betreiber übertragen.",
            clock.Today);

        Assert.NotNull(gefunden);
        Assert.Contains("neuen Betreiber", gefunden.Value.Line);
    }

    /// <summary>
    /// Ein erfundener Satz wird verworfen.
    /// </summary>
    /// <remarks>
    /// Der Kern der ganzen Schicht. Er klingt richtig, er nennt einen plausiblen Termin, und er
    /// steht nirgends. Ohne diese Prüfung landete er als Vorgang im Vorgänge-Tab, und niemand
    /// könnte sagen, woher er stammt.
    /// </remarks>
    [Fact]
    public void Ein_erfundener_Satz_wird_verworfen()
    {
        var gefunden = ActionEvidence.Verify(
            Beleg, "Bitte überweisen Sie 149,90 Euro bis zum 15.12.2026.", clock.Today);

        Assert.Null(gefunden);
    }

    /// <summary>
    /// Ein Satz über einen Zeilenumbruch hinweg wird angenommen.
    /// </summary>
    /// <remarks>
    /// Ein PDF bricht Zeilen dort, wo das Papier zu Ende ist, und kein Modell gibt das
    /// zeichengetreu zurück. Verglichen wird deshalb mit zusammengezogenen Leerräumen — die
    /// Eigenschaft, auf die es ankommt, bleibt dabei erhalten: Die Wörter stammen aus diesem
    /// Beleg.
    /// </remarks>
    [Fact]
    public void Ein_Satz_ueber_einen_Zeilenumbruch_hinweg_wird_angenommen()
    {
        var gefunden = ActionEvidence.Verify(
            Beleg, "Bitte stellen Sie Ihren Lastschrifteinzug bis zum 30.11.2026 auf das neue Konto um.",
            clock.Today);

        Assert.NotNull(gefunden);
        Assert.Equal(new DateOnly(2026, 11, 30), gefunden.Value.Due);
    }

    /// <summary>
    /// Der ganze Beleg als Antwort beweist nichts und wird verworfen.
    /// </summary>
    /// <remarks>
    /// Er käme durch jede Vorkommensprüfung — er steht ja im Beleg. Eine Forderung ist er
    /// trotzdem nicht, und als Zeile in einem Vorgang wäre er unlesbar.
    /// </remarks>
    [Fact]
    public void Der_ganze_Beleg_als_Antwort_wird_verworfen()
    {
        Assert.Null(ActionEvidence.Verify(Beleg + Beleg + Beleg, Beleg + Beleg, clock.Today));
    }

    [Fact]
    public void Ein_zu_kurzer_Schnipsel_wird_verworfen()
    {
        Assert.Null(ActionEvidence.Verify(Beleg, "Konto", clock.Today));
    }

    /// <summary>
    /// Zurückgegeben wird der Ausschnitt aus dem Beleg, nicht die Antwort des Modells.
    /// </summary>
    /// <remarks>
    /// Sie sind nach dem Zusammenziehen gleich. Was abgelegt wird, soll trotzdem aus dem Papier
    /// stammen — sonst stünde am Ende die Schreibweise des Modells in der Ablage.
    /// </remarks>
    [Fact]
    public void Abgelegt_wird_die_Schreibweise_des_Belegs()
    {
        var gefunden = ActionEvidence.Verify(
            Beleg, "ihr vertrag wurde zum 01.11.2026 auf den neuen betreiber übertragen.",
            clock.Today);

        Assert.NotNull(gefunden);
        Assert.StartsWith("Ihr Vertrag", gefunden.Value.Line);
    }

    /// <summary>Ein Termin weit außerhalb jeder Frist wird nicht übernommen.</summary>
    [Fact]
    public void Ein_unplausibler_Termin_wird_nicht_uebernommen()
    {
        const string text = "Die Anlage läuft bis zum 01.01.2099 und wird dann abgerechnet.";

        var gefunden = ActionEvidence.Verify(text, text, clock.Today);

        Assert.NotNull(gefunden);
        Assert.Null(gefunden.Value.Due);
    }

    // ── Die Vorauswahl ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Vorgelegt wird nur, was überhaupt eine Forderung sein kann.
    /// </summary>
    /// <remarks>
    /// Ein eingescanntes Schreiben hat hundert Zeilen und mehr, die meisten davon Anschrift,
    /// Tabellenreste und Fußzeile. An echten Belegen gemessen: Legt man alle vor, zählt ein
    /// kleines Modell ins Blaue und greift die Objektzeile statt der Fälligkeit zwei Zeilen
    /// weiter.
    /// </remarks>
    [Fact]
    public void Die_Vorauswahl_laesst_nur_moegliche_Forderungen_durch()
    {
        var kandidaten = ActionEvidence.Candidates(Beleg);

        Assert.Contains(kandidaten, z => z.StartsWith("Bitte stellen Sie", StringComparison.Ordinal));
        Assert.DoesNotContain(kandidaten, z => z.Contains("Mit freundlichen", StringComparison.Ordinal));
        Assert.DoesNotContain(kandidaten, z => z.Contains("Sehr geehrte", StringComparison.Ordinal));
    }

    /// <summary>Eine Zeile mit Datum kommt immer mit, auch ohne Forderungswort.</summary>
    /// <remarks>
    /// Eine Frist ohne Datum gibt es nicht, und die Formulierungen, die ein Datum begleiten,
    /// sind zu viele zum Aufzählen. Was hier herausfiele, sähe das Modell nie.
    /// </remarks>
    [Fact]
    public void Eine_Zeile_mit_Datum_kommt_immer_mit()
    {
        var kandidaten = ActionEvidence.Candidates(
            "Guten Tag\nDer Umbau beginnt am 03.03.2027 im Erdgeschoss.\nViele Gruesse");

        Assert.Contains(kandidaten, z => z.Contains("03.03.2027", StringComparison.Ordinal));
    }

    [Fact]
    public void Ohne_Text_gibt_es_keine_Kandidaten()
        => Assert.Empty(ActionEvidence.Candidates(null));

    // ── Die Antwort des Modells ────────────────────────────────────────────────────────────

    [Fact]
    public void Eine_Zahl_zeigt_auf_ihre_Zeile()
    {
        string[] kandidaten = ["erste Zeile hier", "zweite Zeile hier", "dritte Zeile hier"];

        Assert.Equal("zweite Zeile hier", ActionEvidence.LineFrom("2", kandidaten));
    }

    /// <summary>
    /// Eine Zahl außerhalb der Liste ist kein Treffer.
    /// </summary>
    /// <remarks>
    /// Das Modell hat sich verzählt. Geraten wird hier nicht — eine danebenliegende Zeile wäre
    /// schlechter als keine, weil sie plausibel aussieht.
    /// </remarks>
    [Theory]
    [InlineData("0")]
    [InlineData("9")]
    [InlineData("")]
    [InlineData("keine Ahnung")]
    [InlineData(null)]
    public void Eine_Zahl_ausserhalb_der_Liste_zeigt_auf_nichts(string? antwort)
        => Assert.Null(ActionEvidence.LineFrom(antwort, ["erste Zeile", "zweite Zeile"]));

    /// <summary>Ein erklärendes Wort vor der Zahl stört nicht.</summary>
    [Fact]
    public void Ein_Wort_vor_der_Zahl_stoert_nicht()
        => Assert.Equal("zweite Zeile", ActionEvidence.LineFrom("Antwort: 2", ["erste Zeile", "zweite Zeile"]));

    // ── Der Dienst ─────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Ein_gefundener_Satz_steht_danach_am_Beleg()
    {
        var id = Abgelegt(Beleg);
        var sucher = new StubFinder(
            "Bitte stellen Sie Ihren Lastschrifteinzug bis zum 30.11.2026 auf das neue Konto um.");

        Assert.True(await Dienst(sucher).ExamineAsync(id));

        var dokument = Geladen(id);
        Assert.Contains("Lastschrifteinzug", dokument.ActionLine);
        Assert.Equal(new DateOnly(2026, 11, 30), dokument.DueDate);
        Assert.True(dokument.ActionFromModel);
    }

    /// <summary>
    /// Ein erfundener Satz landet nicht am Beleg — der Beleg gilt trotzdem als durchgesehen.
    /// </summary>
    /// <remarks>
    /// Sonst ginge er bei jedem Schub erneut durch das Modell, bekäme jedes Mal dieselbe
    /// erfundene Antwort, und die Zahl der offenen Belege stünde für immer still.
    /// </remarks>
    [Fact]
    public async Task Ein_erfundener_Satz_landet_nicht_am_Beleg()
    {
        var id = Abgelegt(Beleg);
        var sucher = new StubFinder("Bitte überweisen Sie 149,90 Euro bis zum 15.12.2026.");

        Assert.False(await Dienst(sucher).ExamineAsync(id));

        var dokument = Geladen(id);
        Assert.Equal(string.Empty, dokument.ActionLine);
        Assert.Null(dokument.DueDate);
        Assert.False(dokument.ActionFromModel);
    }

    /// <summary>
    /// Ohne Modell wird nichts vermerkt.
    /// </summary>
    /// <remarks>
    /// Sonst bekäme der ganze Bestand beim ersten Durchlauf den Vermerk „angesehen, nichts
    /// dabei“, obwohl nie jemand hingesehen hat — und ein später eingerichtetes Modell sähe
    /// keinen Beleg mehr.
    /// </remarks>
    [Fact]
    public async Task Ohne_Modell_bleibt_der_Beleg_unvermerkt()
    {
        var id = Abgelegt(Beleg);
        var sucher = new StubFinder(null, available: false);

        Assert.False(await Dienst(sucher).ExamineAsync(id));

        Assert.Null(Geladen(id).ActionLine);
        Assert.Equal(0, sucher.Aufrufe);
    }

    [Fact]
    public async Task Ein_zweiter_Schub_sieht_denselben_Beleg_nicht_noch_einmal_an()
    {
        Abgelegt(Beleg);
        var sucher = new StubFinder(null);

        var erster = await Dienst(sucher).ScanAsync();
        var zweiter = await Dienst(sucher).ScanAsync();

        Assert.Equal(1, erster.Durchgesehen);
        Assert.Equal(0, zweiter.Durchgesehen);
        Assert.Equal(0, zweiter.Offen);
        Assert.Equal(1, sucher.Aufrufe);
    }

    /// <summary>
    /// Was die Leseregel schon gefunden hat, geht nicht durch das Modell.
    /// </summary>
    /// <remarks>
    /// Ein Modell für etwas zu laden, das ein Wortvergleich in Millisekunden erledigt, hieße
    /// einen Nagel mit dem Vorschlaghammer zu treffen — und das Ergebnis wäre nicht besser,
    /// nur unsicherer.
    /// </remarks>
    [Fact]
    public async Task Was_die_Leseregel_fand_geht_nicht_durch_das_Modell()
    {
        var id = Abgelegt(Beleg);

        using (var context = database.Context())
        {
            var dokument = context.Documents.Single(d => d.Id == id);
            dokument.ActionLine = "Dieser Betrag ist am 20.11.2026 zur Zahlung fällig.";
            context.SaveChanges();
        }

        var sucher = new StubFinder("Bitte stellen Sie Ihren Lastschrifteinzug um.");

        Assert.False(await Dienst(sucher).ExamineAsync(id));
        Assert.Equal(0, sucher.Aufrufe);
        Assert.StartsWith("Dieser Betrag", Geladen(id).ActionLine);
    }

    /// <summary>Der Schub hat eine Obergrenze und meldet, wie viel offen bleibt.</summary>
    [Fact]
    public async Task Der_Schub_hat_eine_Obergrenze_und_meldet_den_Rest()
    {
        for (var i = 0; i < 5; i++)
        {
            Abgelegt(Beleg);
        }

        var ergebnis = await Dienst(new StubFinder(null)).ScanAsync(limit: 2);

        Assert.True(ergebnis.Verfuegbar);
        Assert.Equal(2, ergebnis.Durchgesehen);
        Assert.Equal(0, ergebnis.Gefunden);
        Assert.Equal(3, ergebnis.Offen);
    }

    // ── Mitteilungen ───────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Eine erkannte Mitteilung geht gar nicht erst durch das Modell.
    /// </summary>
    /// <remarks>
    /// <para>An der gewachsenen Ablage gemessen und dort schmerzhaft gelernt: Von
    /// dreiundfünfzig Funden kamen zweiundvierzig aus Statusreporten, und alle zweiundvierzig
    /// waren falsch. Solche Belege sind voll von Daten und Beträgen in Sätzen, die wie
    /// Forderungen klingen — „Garantierte finanzielle Leistungen zum Ablauf bei
    /// Beitragsfreistellung zum 01.01.2031“ — und keine sind.</para>
    /// <para>Gemessen hatte ich vorher an den zwanzig neuesten Belegen. Darunter war kein
    /// einziger Statusreport, und deshalb sah die Trefferquote gut aus.</para>
    /// </remarks>
    [Theory]
    [InlineData("statusreport-lv")]
    [InlineData("statusreport-fonds-lv")]
    [InlineData("statusreport-riester")]
    [InlineData("quartalsaufstellung")]
    [InlineData("kontoauszug")]
    public async Task Eine_erkannte_Mitteilung_geht_nicht_durch_das_Modell(string art)
    {
        var id = Abgelegt(Beleg, scanKind: art);
        var sucher = new StubFinder(
            "Bitte stellen Sie Ihren Lastschrifteinzug bis zum 30.11.2026 auf das neue Konto um.");

        Assert.False(await Dienst(sucher).ExamineAsync(id));

        Assert.Equal(0, sucher.Aufrufe);
        Assert.Equal(string.Empty, Geladen(id).ActionLine);
    }

    /// <summary>
    /// Ohne erkannte Art geht der Beleg durch.
    /// </summary>
    /// <remarks>
    /// Das ist der Normalfall für Post, die etwas verlangt: Eine Rechnung, ein Bescheid, ein
    /// Anschreiben trägt keine der Arten, für die es Leseregeln gibt.
    /// </remarks>
    [Fact]
    public async Task Ohne_erkannte_Art_geht_der_Beleg_durch_das_Modell()
    {
        var id = Abgelegt(Beleg, scanKind: null);
        var sucher = new StubFinder(
            "Bitte stellen Sie Ihren Lastschrifteinzug bis zum 30.11.2026 auf das neue Konto um.");

        Assert.True(await Dienst(sucher).ExamineAsync(id));
        Assert.Equal(1, sucher.Aufrufe);
    }

    /// <summary>Eine unbekannte Kennung hält nichts auf.</summary>
    [Fact]
    public async Task Eine_unbekannte_Art_haelt_den_Beleg_nicht_auf()
    {
        var id = Abgelegt(Beleg, scanKind: "rechnung-handwerker");
        var sucher = new StubFinder(
            "Bitte stellen Sie Ihren Lastschrifteinzug bis zum 30.11.2026 auf das neue Konto um.");

        Assert.True(await Dienst(sucher).ExamineAsync(id));
    }

    [Fact]
    public async Task Ein_Beleg_ohne_Text_wird_nicht_durchgesehen()
    {
        Abgelegt(text: null);

        var ergebnis = await Dienst(new StubFinder(null)).ScanAsync();

        Assert.Equal(0, ergebnis.Durchgesehen);
        Assert.Equal(0, ergebnis.Offen);
    }

    // ── Am Beleg ───────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Was der Beleg verlangt, steht auch am Beleg.
    /// </summary>
    /// <remarks>
    /// Es stand bisher nur im Vorgang. Der Vorgang führt zum Beleg — und dort sah man das
    /// Papier und nicht mehr den Satz, um den es ging. Wer hier ankommt, soll beides vor sich
    /// haben: die Forderung, ihre Frist und den Hinweis, woher sie stammt.
    /// </remarks>
    [Fact]
    public async Task Am_Beleg_steht_was_er_verlangt()
    {
        var id = Abgelegt(Beleg);
        var sucher = new StubFinder(
            "Bitte stellen Sie Ihren Lastschrifteinzug bis zum 30.11.2026 auf das neue Konto um.");

        Assert.True(await Dienst(sucher).ExamineAsync(id));

        using var context = database.Context();
        var beleg = await Documents(context).GetAsync(id);

        Assert.NotNull(beleg);
        Assert.Contains("Lastschrifteinzug", beleg.ActionLine);
        Assert.Equal(new DateOnly(2026, 11, 30), beleg.ActionDueDate);
        Assert.True(beleg.ActionFromModel);
    }

    /// <summary>
    /// Ein durchgesehener Beleg ohne Forderung behauptet keine.
    /// </summary>
    /// <remarks>
    /// Die leere Zeile heißt „durchgesehen, nichts gefunden“ und darf am Schirm nicht als
    /// Forderung erscheinen — sonst stünde an vierundneunzig Belegen ein leerer Kasten.
    /// </remarks>
    [Fact]
    public async Task Ein_Beleg_ohne_Forderung_zeigt_keine()
    {
        var id = Abgelegt(Beleg);

        Assert.False(await Dienst(new StubFinder(null)).ExamineAsync(id));

        using var context = database.Context();
        var beleg = await Documents(context).GetAsync(id);

        Assert.NotNull(beleg);
        Assert.Equal(string.Empty, beleg.ActionLine);
        Assert.Null(beleg.ActionDueDate);
        Assert.False(beleg.ActionFromModel);
    }

    // ── Der Fehllauf ───────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Ein Modell, das nicht antwortet, hakt keinen Beleg ab.
    /// </summary>
    /// <remarks>
    /// <para><b>Der Befund vom 09.12.2026.</b> Bis dahin gaben „geantwortet, nichts dabei" und
    /// „nicht erreichbar" dasselbe zurück: <c>null</c>. Der Beleg bekam darauf den Vermerk
    /// „nachgesehen, nichts gefunden" und ging nie wieder durch das Modell — obwohl ihn keines
    /// je gesehen hatte.</para>
    /// <para>In der echten Ablage trugen 112 von 194 Belegen diesen Vermerk. Wie viele davon
    /// Fehlläufe waren, kann bis heute niemand sagen; mit einem Ollama, das eine Woche lang
    /// aus ist, sähe ein ungeprüfter Bestand vollständig geprüft aus.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_totes_Modell_hakt_keinen_Beleg_ab()
    {
        var id = Abgelegt("Bitte überweisen Sie den Betrag bis zum 30.06.2026.");

        var modell = new TotesModell();
        Assert.False(await Dienst(modell).ExamineAsync(id));
        Assert.Equal(1, modell.Aufrufe);

        using var pruefen = database.Context();
        var beleg = pruefen.Documents.Single(d => d.Id == id);

        // null heißt „noch niemand hat nachgesehen" — und genau das ist der Fall.
        Assert.Null(beleg.ActionLine);
        Assert.Null(beleg.ActionModel);
        Assert.Null(beleg.ActionCheckedAt);
    }

    /// <summary>
    /// Der Beleg, den ein totes Modell liegen ließ, kommt beim nächsten Lauf wieder dran.
    /// </summary>
    /// <remarks>
    /// Die Prüfung, die den Nutzen trägt. Dass der Vermerk ausbleibt, hilft nur, wenn der
    /// Beleg dadurch wieder vorgelegt wird — sonst hätte man ihn bloß anders verloren.
    /// </remarks>
    [Fact]
    public async Task Was_ein_totes_Modell_liegen_liess_kommt_wieder_dran()
    {
        var id = Abgelegt("Bitte überweisen Sie den Betrag bis zum 30.06.2026.");

        await Dienst(new TotesModell()).ScanAsync();

        var lebendig = new StubFinder("Bitte überweisen Sie den Betrag bis zum 30.06.2026.");
        var zweiter = await Dienst(lebendig).ScanAsync();

        Assert.Equal(1, zweiter.Durchgesehen);
        Assert.Equal(1, zweiter.Gefunden);
        Assert.Equal(0, zweiter.Offen);

        using var pruefen = database.Context();
        Assert.NotNull(pruefen.Documents.Single(d => d.Id == id).ActionLine);
    }

    /// <summary>
    /// Der Lauf sagt, wie viele Belege das Modell nicht beantwortet hat.
    /// </summary>
    /// <remarks>
    /// Ohne diese Zahl sähe ein toter Lauf aus wie ein erfolgreicher, bei dem nichts gefunden
    /// wurde: beide Male null gefundene Forderungen. Wer den Lauf angestoßen hat, soll nicht
    /// raten müssen, warum die offene Zahl nicht sinkt.
    /// </remarks>
    [Fact]
    public async Task Der_Lauf_nennt_die_nicht_beantworteten_Belege()
    {
        Abgelegt("Bitte überweisen Sie den Betrag bis zum 30.06.2026.");
        Abgelegt("Zahlbar bis 15.08.2026.");

        var ergebnis = await Dienst(new TotesModell()).ScanAsync();

        Assert.True(ergebnis.Verfuegbar);
        Assert.Equal(0, ergebnis.Durchgesehen);
        Assert.Equal(2, ergebnis.Gescheitert);
        Assert.Equal(2, ergebnis.Offen);
        Assert.Equal("totesmodell:1b", ergebnis.Modell);
    }

    /// <summary>
    /// Die Anbindung meldet einen toten Port als „nicht erreichbar", nicht als „nichts dabei".
    /// </summary>
    /// <remarks>
    /// <para>Die Prüfung am Ursprung des Befunds. Alles Übrige hängt daran: Gibt
    /// <see cref="OllamaActionFinder"/> bei einem Abbruch <see cref="ActionFinding.Nothing"/>
    /// zurück, hilft die beste Behandlung im Dienst nichts mehr — der Unterschied ist dann
    /// schon eine Ebene tiefer verloren.</para>
    /// <para>Port 1 ist nie belegt; der Verbindungsversuch scheitert sofort, und die Prüfung
    /// braucht weder ein laufendes Ollama noch eine Wartezeit.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_toter_Port_meldet_nicht_erreichbar()
    {
        using var client = new HttpClient();

        var sucher = new OllamaActionFinder(
            client,
            new AiSettingsStore(
                new LanguageModelOptions { Model = "totesmodell:7b", Url = Tot },
                new ClaudeOptions()),
            NullLogger<OllamaActionFinder>.Instance);

        var befund = await sucher.FindActionLineAsync(
            "Bitte überweisen Sie den Betrag bis zum 30.06.2026.");

        Assert.False(befund.Reached);
        Assert.Null(befund.Line);
        Assert.NotNull(befund.Problem);
        Assert.Equal("totesmodell:7b", sucher.ModelName);
    }

    /// <summary>
    /// Ohne forderungsähnliche Zeile fragt die Anbindung gar nicht erst — und sagt das.
    /// </summary>
    /// <remarks>
    /// Die Gegenprobe zu <see cref="Ein_toter_Port_meldet_nicht_erreichbar"/>: Auch hier geht
    /// nichts über das Netz, aber aus einem anderen Grund, und der Unterschied muss am
    /// Ergebnis ablesbar sein. Würde hier <c>Nothing</c> gemeldet, bekäme der Beleg einen
    /// Modellnamen, obwohl das Modell nie gefragt wurde — der Fehler aus dem Probelauf.
    /// </remarks>
    [Fact]
    public async Task Ohne_Kandidatenzeile_wird_nicht_gefragt()
    {
        // Port 1 ist tot: Würde die Anbindung doch fragen, käme Unreachable statt NotAsked.
        using var client = new HttpClient();

        var sucher = new OllamaActionFinder(
            client,
            new AiSettingsStore(
                new LanguageModelOptions { Model = "ungefragt:7b", Url = Tot },
                new ClaudeOptions()),
            NullLogger<OllamaActionFinder>.Instance);

        var befund = await sucher.FindActionLineAsync("Wir danken für Ihr Vertrauen.");

        Assert.True(befund.Reached);
        Assert.False(befund.Asked);
        Assert.Null(befund.Line);
    }

    // ── Der Herkunftsvermerk ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Am Beleg steht, welches Modell ihn durchgesehen hat.
    /// </summary>
    /// <remarks>
    /// Der Name und nicht nur ein Kennzeichen: Die Größe des Modells entscheidet über das
    /// Ergebnis — am 06.11.2026 gemessen fand ein Modell mit drei Milliarden Gewichten
    /// deutlich weniger als eines mit sieben. Wer wechselt, will die Belege des kleineren
    /// erneut durchsehen.
    /// </remarks>
    [Fact]
    public async Task Am_Beleg_steht_welches_Modell_ihn_durchsah()
    {
        var id = Abgelegt("Bitte überweisen Sie den Betrag bis zum 30.06.2026.");

        await Dienst(new StubFinder(
            "Bitte überweisen Sie den Betrag bis zum 30.06.2026.",
            modell: "grossesmodell:7b")).ExamineAsync(id);

        using var pruefen = database.Context();
        var beleg = pruefen.Documents.Single(d => d.Id == id);

        Assert.Equal("grossesmodell:7b", beleg.ActionModel);
        Assert.NotNull(beleg.ActionCheckedAt);
    }

    /// <summary>
    /// Auch an einem Beleg, der nichts verlangt, steht das Modell.
    /// </summary>
    /// <remarks>
    /// Hier ist die Frage sogar die wichtigere: Ein übersehener Satz fällt niemandem auf. Wer
    /// später wissen will, welche Belege noch ein kleines Modell für harmlos erklärt hat,
    /// findet es nur an diesem Vermerk.
    /// </remarks>
    [Fact]
    public async Task Auch_ein_harmloser_Beleg_traegt_sein_Modell()
    {
        var id = Abgelegt("Wir danken für Ihr Vertrauen.");

        await Dienst(new StubFinder(null, modell: "kleinesmodell:3b")).ExamineAsync(id);

        using var pruefen = database.Context();
        var beleg = pruefen.Documents.Single(d => d.Id == id);

        Assert.Equal(string.Empty, beleg.ActionLine);
        Assert.False(beleg.ActionFromModel);
        Assert.Equal("kleinesmodell:3b", beleg.ActionModel);
    }

    /// <summary>
    /// Was gar nicht erst durch das Modell geht, trägt auch keinen Modellnamen.
    /// </summary>
    /// <remarks>
    /// Ein Kontoauszug wird an seiner erkannten Art abgehakt, ohne dass ein Modell ihn sieht.
    /// Stünde dort trotzdem ein Name, behauptete der Vermerk eine Durchsicht, die nie
    /// stattfand — und nach einem Modellwechsel bliebe der Beleg zu Unrecht liegen.
    /// </remarks>
    [Fact]
    public async Task Eine_erkannte_Mitteilung_traegt_keinen_Modellnamen()
    {
        var id = Abgelegt("Kontoauszug Nr. 4", scanKind: "kontoauszug");

        var modell = new StubFinder("Bitte überweisen Sie.");
        Assert.False(await Dienst(modell).ExamineAsync(id));
        Assert.Equal(0, modell.Aufrufe);

        using var pruefen = database.Context();
        var beleg = pruefen.Documents.Single(d => d.Id == id);

        Assert.Equal(string.Empty, beleg.ActionLine);
        Assert.Null(beleg.ActionModel);
    }

    /// <summary>
    /// Ein Beleg ohne forderungsähnliche Zeile trägt keinen Modellnamen.
    /// </summary>
    /// <remarks>
    /// <para><b>Aus dem Probelauf vom 09.12.2026</b> gegen die echte Ablage: Dort trug ein
    /// Beleg den Namen eines Modells, das an dem Tag nie geantwortet hatte. Die Ursache war
    /// dieselbe wie bei der erkannten Mitteilung — enthält ein Text keine Zeile, die wie eine
    /// Forderung aussieht, wird gar nicht erst gefragt.</para>
    /// <para>Der Beleg ist damit trotzdem erledigt: Es gibt nichts zu finden. Nur der Name
    /// darf nicht dastehen, denn die Vorauswahl ist Regelarbeit und hängt an keinem Modell.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task Ohne_etwas_zu_fragen_bleibt_der_Beleg_ohne_Modellnamen()
    {
        var id = Abgelegt("Wir danken für Ihr Vertrauen.");

        Assert.False(await Dienst(new NieGefragt()).ExamineAsync(id));

        using var pruefen = database.Context();
        var beleg = pruefen.Documents.Single(d => d.Id == id);

        // Erledigt — aber von niemandem angesehen.
        Assert.Equal(string.Empty, beleg.ActionLine);
        Assert.Null(beleg.ActionModel);
        Assert.Null(beleg.ActionCheckedAt);
    }

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────────

    private DocumentService Documents(FinanzAppDbContext context)
        => new(context, TestDatabase.PathService(ablage), new ObjectLabelService(context), clock,
            new PdfPigTextReader(), NullLogger<DocumentService>.Instance);

    /// <summary>
    /// Ein Modell, das antwortet, was man ihm sagt.
    /// </summary>
    /// <remarks>
    /// <c>antwort</c> ist der genannte Satz, <c>null</c> heißt „geantwortet, nichts dabei".
    /// Ein Modell, das <em>nicht</em> antwortet, ist ein eigener Fall — dafür
    /// <see cref="TotesModell"/>; die beiden auseinanderzuhalten ist seit dem 09.12.2026 der
    /// Punkt.
    /// </remarks>
    private sealed class StubFinder(
        string? antwort, bool available = true, string modell = "pruefmodell:1b")
        : IDocumentActionFinder
    {
        public int Aufrufe { get; private set; }

        public bool Available => available;

        public string ModelName => modell;

        public Task<ActionFinding> FindActionLineAsync(string text, CancellationToken ct = default)
        {
            Aufrufe++;

            return Task.FromResult(antwort is { Length: > 0 } zeile
                ? ActionFinding.Found(zeile)
                : ActionFinding.Nothing());
        }
    }

    /// <summary>Ein Modell, das nicht antwortet — abgeschaltet, überlastet, nicht erreichbar.</summary>
    /// <summary>Ein Modell, das nie gefragt wird — weil kein Satz im Text danach aussieht.</summary>
    private sealed class NieGefragt : IDocumentActionFinder
    {
        public bool Available => true;

        public string ModelName => "ungefragt:7b";

        public Task<ActionFinding> FindActionLineAsync(string text, CancellationToken ct = default)
            => Task.FromResult(ActionFinding.NotAsked());
    }

    private sealed class TotesModell(string grund = "Verbindung abgelehnt") : IDocumentActionFinder
    {
        public int Aufrufe { get; private set; }

        public bool Available => true;

        public string ModelName => "totesmodell:1b";

        public Task<ActionFinding> FindActionLineAsync(string text, CancellationToken ct = default)
        {
            Aufrufe++;
            return Task.FromResult(ActionFinding.Unreachable(grund));
        }
    }

    private DocumentActionService Dienst(IDocumentActionFinder sucher)
        => new(database.Context(), sucher, clock, NullLogger<DocumentActionService>.Instance);

    private int Abgelegt(string? text, string? scanKind = null)
    {
        using var context = database.Context();

        var dokument = new Document
        {
            Title = "Schreiben",
            RelativePath = $"Wohnen/{Guid.NewGuid():N}.pdf",
            FileName = "Schreiben.pdf",
            Extension = ".pdf",
            Area = DocumentArea.Housing,
            ContentText = text,
            ScanKind = scanKind,
            DocumentDate = new DateOnly(2026, 11, 2),
            CreatedAt = clock.Now,
            UpdatedAt = clock.Now,
        };

        context.Documents.Add(dokument);
        context.SaveChanges();
        return dokument.Id;
    }

    private Document Geladen(int id)
    {
        using var context = database.Context();
        return context.Documents.Single(d => d.Id == id);
    }

    // ── Eine Frist, die kein Datum nennt ───────────────────────────────────────────────────

    /// <summary>
    /// „Innerhalb von 14 Tagen“ ist eine Frist und wird vom Belegdatum aus gerechnet.
    /// </summary>
    /// <remarks>
    /// <para>Bisher blieb ein solcher Satz ohne Termin: Der Vorgang stand in der Liste, wurde
    /// nie dringend und sortierte sich ans Ende — ausgerechnet bei Rechnungen, die am ehesten
    /// eine Zahlung verlangen.</para>
    /// <para>Die drei Formen stammen aus den echten Schreiben, nicht aus der Vorstellung: über
    /// den gelesenen Text aller Belege gezählt kamen „innerhalb von N Tagen“, „innerhalb N
    /// Tagen“ ohne das <em>von</em> und sonst nichts vor. „Binnen“ ist mitgenommen, weil es
    /// dasselbe Wort ist.</para>
    /// </remarks>
    [Theory]
    [InlineData("Bitte überweisen Sie den Betrag innerhalb von 14 Tagen.", 14)]
    [InlineData("Zahlbar innerhalb 8 Tagen nach Rechnungseingang.", 8)]
    [InlineData("Wir bitten um Ausgleich binnen 30 Tagen.", 30)]
    [InlineData("Bitte überweisen Sie den Betrag innerhalb von 1 Tag.", 1)]
    public void Eine_Spanne_wird_vom_Belegdatum_aus_gerechnet(string satz, int tage)
    {
        var papier = new DateOnly(2026, 4, 3);
        var gefunden = ActionEvidence.Verify(satz, satz, clock.Today, papier);

        Assert.NotNull(gefunden);
        Assert.Equal(papier.AddDays(tage), gefunden!.Value.Due);
    }

    /// <summary>
    /// Ohne Belegdatum bleibt die Spanne eine Spanne.
    /// </summary>
    /// <remarks>
    /// Eine Frist ohne Anfang ist keine. Hier wäre das Erfinden besonders verlockend — heute
    /// als Anfang zu nehmen läge nahe und wäre falsch: Das Schreiben kann Monate alt sein.
    /// </remarks>
    [Fact]
    public void Ohne_Belegdatum_bleibt_die_Spanne_ohne_Termin()
    {
        const string satz = "Bitte überweisen Sie den Betrag innerhalb von 14 Tagen.";

        Assert.Null(ActionEvidence.Verify(satz, satz, clock.Today, paperDate: null)!.Value.Due);
    }

    /// <summary>Ein genannter Tag schlägt die Spanne im selben Satz.</summary>
    /// <remarks>
    /// „Zahlbar innerhalb von 14 Tagen, spätestens am 27.11.2026“ nennt beides. Der Tag steht
    /// da; die Spanne ist nur seine Begründung.
    /// </remarks>
    [Fact]
    public void Ein_genannter_Tag_schlaegt_die_Spanne()
    {
        const string satz = "Zahlbar innerhalb von 14 Tagen, spätestens am 27.11.2026.";

        var gefunden = ActionEvidence.Verify(satz, satz, clock.Today, new DateOnly(2026, 4, 3));

        Assert.Equal(new DateOnly(2026, 11, 27), gefunden!.Value.Due);
    }

    /// <summary>
    /// Was keine Frist ist, wird keine.
    /// </summary>
    /// <remarks>
    /// „Sofort“ sagen mehrere Schreiben im echten Bestand. Es ist keine Frist, sondern eine
    /// Haltung — daraus ein Datum zu machen hieße, eine Dringlichkeit zu erfinden, die das
    /// Papier nicht hergibt. Eine Spanne über ein Jahr ist ebenso wenig ein Zahlungsziel.
    /// </remarks>
    [Theory]
    [InlineData("Bitte überweisen Sie den Betrag sofort auf unser Konto.")]
    [InlineData("Bitte überweisen Sie den Betrag umgehend auf unser Konto.")]
    [InlineData("Bitte überweisen Sie den Betrag innerhalb von 400 Tagen.")]
    [InlineData("Bitte überweisen Sie den Betrag innerhalb von 0 Tagen.")]
    [InlineData("Wir bitten um Antwort innerhalb von zwei Wochen.")]
    public void Was_keine_Spanne_in_Tagen_ist_bleibt_ohne_Termin(string satz)
        => Assert.Null(
            ActionEvidence.Verify(satz, satz, clock.Today, new DateOnly(2026, 4, 3))!.Value.Due);

    /// <summary>
    /// Ob die Frist abgelesen oder gerechnet wurde, steht in der Zeile selbst.
    /// </summary>
    /// <remarks>
    /// Deshalb liegt am Beleg kein Kennzeichen dafür. Eine zweite Spalte könnte von der Zeile
    /// abweichen — diese Frage kann es nicht, denn sie liest dieselbe Zeile noch einmal.
    /// </remarks>
    [Theory]
    [InlineData("Dieser Betrag ist am 20.11.2026 zur Zahlung fällig.", true)]
    [InlineData("Bitte überweisen Sie den Betrag innerhalb von 14 Tagen.", false)]
    [InlineData("Bitte stellen Sie Ihren Einzug um.", false)]
    [InlineData(null, false)]
    public void Die_Zeile_sagt_selbst_ob_sie_einen_Tag_nennt(string? satz, bool nennt)
        => Assert.Equal(nennt, ActionEvidence.StatesDate(satz));

    public void Dispose() => database.Dispose();
}
