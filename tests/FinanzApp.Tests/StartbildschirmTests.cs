using FinanzApp.Client.Navigation;
using FinanzApp.Client.Pages;

namespace FinanzApp.Tests;

/// <summary>
/// Der Startbildschirm ist ein Einstieg und keine Auswertung.
/// </summary>
/// <remarks>
/// <para>Am 13.12.2026 trug die Übersicht rund fünfundzwanzig Zahlen und zwei graue
/// Textknöpfe ganz unten. Der Umbau hat die Zahlen nicht gestrichen, sondern auf
/// <c>/vermoegen</c> verlegt — und genau diese Unterscheidung bewacht diese Datei:
/// Was hier verschwindet, muss dort ankommen.</para>
/// <para>Der Fehler, der hier droht, macht keinen Lärm. Eine Kachel, deren Route es nicht
/// gibt, landet über <see cref="ScreenCatalog.Resolve"/> still auf der Übersicht: Der
/// Schnellzugriff führt dann viermal auf die Seite, auf der man schon steht, und am
/// Bildschirm sieht man vier richtig aussehende Kacheln.</para>
/// </remarks>
public sealed class StartbildschirmTests
{
    private static string Bildschirm(string datei)
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Bildschirme", datei));

    private static string Stilblatt()
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Stilblaetter", "app.css"));

    private static string Start() => Bildschirm(Path.Combine("Pages", "Dashboard.razor"));

    private static string Vermoegen() => Bildschirm(Path.Combine("Pages", "Assets.razor"));

    // ── Was den Startbildschirm verlassen hat ────────────────────────────────────

    /// <summary>Die Auswertung steht nicht mehr auf dem Einstieg.</summary>
    /// <remarks>
    /// Geprüft an den Bausteinen und nicht an einer Zahl: Kurve, Bilanz, Kachelraster und
    /// Monatskennzahlen sind je ein eigener Block, und jeder einzelne brächte das Dutzend
    /// Zahlen zurück, das hier weg sollte.
    /// </remarks>
    [Theory]
    [InlineData("<Sparkline")]
    [InlineData("chart-balance")]
    [InlineData("class=\"balance\"")]
    [InlineData("asset-grid")]
    [InlineData("class=\"kpi\"")]
    [InlineData("budget-mini")]
    public void Die_Auswertung_steht_nicht_mehr_auf_dem_Einstieg(string baustein)
        => Assert.DoesNotContain(baustein, Start());

    /// <summary>Und sie ist vollständig auf der neuen Seite angekommen.</summary>
    /// <remarks>
    /// Die Gegenprobe zur Prüfung darüber. Ohne sie bestünde ein Umbau, der die Blöcke
    /// einfach löscht, beide Hälften der Zusage — und der Nutzer hätte seine Zahlen verloren
    /// statt verlegt.
    /// </remarks>
    [Theory]
    [InlineData("<Sparkline")]
    [InlineData("chart-balance")]
    [InlineData("class=\"balance\"")]
    [InlineData("asset-grid")]
    [InlineData("class=\"kpi\"")]
    [InlineData("budget-mini")]
    [InlineData("Gesamtvermögen netto")]
    public void Die_Auswertung_ist_auf_der_neuen_Seite_angekommen(string baustein)
        => Assert.Contains(baustein, Vermoegen());

    /// <summary>Die neue Seite ist erreichbar, und zwar auf beiden Wegen.</summary>
    /// <remarks>
    /// Eine Seite ohne Eintrag im <see cref="ScreenCatalog"/> hat keine Kopfzeile und steht in
    /// keiner Navigation; eine ohne Verweis vom Einstieg findet nur, wer die Adresse kennt.
    /// Beides sähe im Browser gleich aus, solange man sie von Hand aufruft.
    /// </remarks>
    [Fact]
    public void Die_neue_Seite_ist_erreichbar()
    {
        Assert.Equal("/vermoegen", ScreenCatalog.Resolve("/vermoegen").Route);
        Assert.Contains(ScreenCatalog.NavGroups.SelectMany(g => g.Item3),
            s => s.Route == "/vermoegen");
        Assert.Contains("NavigateTo(\"/vermoegen\")", Start());
    }

    // ── Der Schnellzugriff ───────────────────────────────────────────────────────

    /// <summary>Jede Kachel führt auf einen Bildschirm, den es gibt.</summary>
    /// <remarks>
    /// <see cref="ScreenCatalog.Resolve"/> fällt bei einem unbekannten Pfad auf die Übersicht
    /// zurück, ohne zu klagen. Ein Tippfehler in der Liste gäbe damit eine Kachel, die auf
    /// den Bildschirm führt, auf dem sie steht — und nichts daran sähe falsch aus.
    /// </remarks>
    [Fact]
    public void Jede_Kachel_fuehrt_auf_einen_Bildschirm_den_es_gibt()
    {
        Assert.NotEmpty(Dashboard.QuickTiles);

        foreach (var kachel in Dashboard.QuickTiles)
        {
            Assert.Equal(kachel.Route, ScreenCatalog.Resolve(kachel.Route).Route);
        }
    }

    /// <summary>Jede Kachel ist gezeichnet.</summary>
    /// <remarks>
    /// <see cref="NavIcon"/> zeichnet nichts, wo es keine Zeichnung gibt — kein Platzhalter,
    /// kein leerer Kasten. Eine Kachel ohne Sinnbild wäre deshalb schlicht ein Wort in einem
    /// Rahmen, und der Schnellzugriff verlöre genau das, wofür er gebaut wurde.
    /// </remarks>
    [Fact]
    public void Jede_Kachel_ist_gezeichnet()
    {
        foreach (var kachel in Dashboard.QuickTiles)
        {
            Assert.NotNull(NavIcons.Fuer(kachel.Route));
        }
    }

    /// <summary>Der Schnellzugriff wiederholt nicht, was die untere Leiste schon trägt.</summary>
    /// <remarks>
    /// Eine Abkürzung zu einem Ziel, das einen Tipp entfernt ist, ist keine. Die Leiste trägt
    /// Vorgänge, Eingang, Finanzen und Objekte; was dort steht, gehört hier nicht hin.
    /// </remarks>
    [Fact]
    public void Der_Schnellzugriff_wiederholt_die_untere_Leiste_nicht()
    {
        var leiste = ScreenCatalog.Tabs.Select(t => t.Route).ToHashSet(StringComparer.Ordinal);

        foreach (var kachel in Dashboard.QuickTiles)
        {
            Assert.DoesNotContain(kachel.Route, leiste);
        }
    }

    /// <summary>Ohne Schreibrecht fällt die Kamera weg — mit Schreibrecht ist sie da.</summary>
    /// <remarks>
    /// Beide Richtungen, und das ist der Punkt: Eine Schranke, die alles durchlässt, und eine,
    /// die alles sperrt, bestehen je die Hälfte dieser Prüfung.
    /// </remarks>
    [Fact]
    public void Ohne_Schreibrecht_faellt_die_Kamera_weg()
    {
        var mit = Dashboard.Sichtbar(darfSchreiben: true).Select(k => k.Route).ToArray();
        var ohne = Dashboard.Sichtbar(darfSchreiben: false).Select(k => k.Route).ToArray();

        Assert.Contains("/scannen", mit);
        Assert.DoesNotContain("/scannen", ohne);

        // Was kein Schreibrecht braucht, bleibt in beiden Fällen stehen.
        Assert.Contains("/dokumente", ohne);
        Assert.Equal(Dashboard.QuickTiles.Count, mit.Length);
    }

    // ── Anrede und Zeitangaben ───────────────────────────────────────────────────

    /// <summary>Der Gruß wechselt an den Grenzen, die er nennt.</summary>
    [Theory]
    [InlineData(4, "Guten Abend")]
    [InlineData(5, "Guten Morgen")]
    [InlineData(10, "Guten Morgen")]
    [InlineData(11, "Guten Tag")]
    [InlineData(17, "Guten Tag")]
    [InlineData(18, "Guten Abend")]
    [InlineData(23, "Guten Abend")]
    public void Der_Gruss_wechselt_an_seinen_Grenzen(int stunde, string erwartet)
        => Assert.Equal(erwartet, Dashboard.Tageszeit(stunde));

    /// <summary>Angeredet wird mit dem Rufnamen, nicht mit dem ganzen Namen.</summary>
    [Theory]
    [InlineData("Martin Mustermann", "Martin")]
    [InlineData("  Martina  ", "Martina")]
    [InlineData("Anna Maria Muster", "Anna")]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    public void Angeredet_wird_mit_dem_Rufnamen(string? voll, string erwartet)
        => Assert.Equal(erwartet, Dashboard.Rufname(voll));

    /// <summary>Frische Buchungen stehen in Worten da, ältere mit Datum.</summary>
    /// <remarks>
    /// Die Grenze liegt bei einer Woche: „vor sechs Tagen" ist noch eine Auskunft, „vor
    /// dreiundzwanzig Tagen" ist selbst eine Rechenaufgabe.
    /// </remarks>
    [Theory]
    [InlineData(0, "Heute")]
    [InlineData(1, "Gestern")]
    [InlineData(2, "vor 2 Tagen")]
    [InlineData(6, "vor 6 Tagen")]
    public void Frische_Buchungen_stehen_in_Worten_da(int tageHer, string erwartet)
    {
        var heute = new DateOnly(2026, 12, 13);
        Assert.Equal(erwartet, Dashboard.Wann(heute.AddDays(-tageHer), heute));
    }

    /// <summary>Ab einer Woche steht das Datum.</summary>
    [Fact]
    public void Ab_einer_Woche_steht_das_Datum()
    {
        var heute = new DateOnly(2026, 12, 13);
        var wann = Dashboard.Wann(heute.AddDays(-7), heute);

        Assert.DoesNotContain("Tagen", wann);
        Assert.Contains("12", wann);
    }

    // ── Die Zeichen im Feed ──────────────────────────────────────────────────────

    /// <summary>Die Richtung des Pfeils kommt aus dem Vorzeichen, nicht aus der Buchungsart.</summary>
    /// <remarks>
    /// Eine abgehende Umbuchung ist keine Ausgabe (<c>Kind</c> sagt <c>Transfer</c>), verlässt
    /// das Konto aber trotzdem. Wer den Pfeil an <c>Kind</c> hängt, zeichnet dort einen
    /// Zufluss — und die Zeile widerspricht ihrem eigenen Betrag.
    /// </remarks>
    [Fact]
    public void Die_Richtung_kommt_aus_dem_Vorzeichen()
    {
        var quelle = Start();

        Assert.Contains("buchung.Amount < 0", quelle);
        Assert.DoesNotContain("TransactionKind.Expense", quelle);
        Assert.DoesNotContain("buchung.Kind", quelle);
    }

    // ── Gestaltung ───────────────────────────────────────────────────────────────

    /// <summary>Jede Klasse des Startbildschirms steht wirklich im Stilblatt.</summary>
    /// <remarks>
    /// <para>CSS-Klassen werden nicht übersetzt: Ein erfundener Name baut fehlerfrei und
    /// zeigt nichts.</para>
    /// <para>Geprüft wird auf <c>.klasse {</c> oder <c>.klasse,</c> — beides heißt, dass die
    /// Klasse Gegenstand einer Regel ist, einzeln oder in einer Gruppe. Der bloße Name
    /// genügt nicht: <c>.feed</c> steht auch in <c>.feed-icon svg</c>, und eine Klasse ganz
    /// ohne Regel bliebe damit unbemerkt — genau so ist eine frühere Prüfung dieser Art
    /// grün geblieben, obwohl die Regel fehlte.</para>
    /// </remarks>
    [Theory]
    [InlineData("greeting")]
    [InlineData("greeting-hello")]
    [InlineData("greeting-sub")]
    [InlineData("start-tiles")]
    [InlineData("start-tile")]
    [InlineData("start-tile-head")]
    [InlineData("start-tile-icon")]
    [InlineData("start-tile-label")]
    [InlineData("start-tile-value")]
    [InlineData("quick-grid")]
    [InlineData("quick-tile")]
    [InlineData("quick-icon")]
    [InlineData("quick-label")]
    [InlineData("feed")]
    [InlineData("feed-row")]
    [InlineData("feed-icon")]
    [InlineData("feed-title")]
    [InlineData("feed-amount")]
    [InlineData("feed-empty")]
    [InlineData("openwork-icon")]
    public void Jede_Klasse_des_Startbildschirms_steht_im_Stilblatt(string klasse)
    {
        Assert.True(Start().Contains(klasse, StringComparison.Ordinal),
            $"Der Startbildschirm benutzt „{klasse}\u201c gar nicht.");
        var stil = Stilblatt();
        Assert.True(stil.Contains($".{klasse} {{", StringComparison.Ordinal)
                    || stil.Contains($".{klasse},", StringComparison.Ordinal),
            $"Das Stilblatt hat keine Regel f\u00fcr \u201e{klasse}\u201c.");
    }

    /// <summary>Jeder eigene Block des Startbildschirms liegt in einer Karte.</summary>
    /// <remarks>
    /// <para>Der Abschnitt „Karten statt nackter Zeilen“ greift über
    /// <c>.app-content &gt; *</c>: Jeder oberste Block einer Seite wird dort zur Karte. Eine
    /// Kopfzeile bekommt dabei nur den runden Deckel <em>ohne Boden</em> — den Boden setzt
    /// die Regel für den Block, der auf sie folgt.</para>
    /// <para>Bis zum 13.12.2026 gab es diesen Boden nur für <c>.asset-grid</c>, den einzigen
    /// Block, der damals je auf eine Kopfzeile folgte. Schnellzugriff und Buchungsliste
    /// standen danach unter einer offenen Karte: gebaut, geprüft, grün — und am Bildschirm
    /// falsch. Gefunden hat es erst der Blick darauf, nicht der Testlauf.</para>
    /// </remarks>
    [Theory]
    [InlineData(".app-content > .start-tiles")]
    [InlineData(".app-content > .list-head + .quick-grid")]
    [InlineData(".app-content > .list-head + .feed")]
    public void Jeder_Block_des_Startbildschirms_liegt_in_einer_Karte(string wahl)
    {
        // Mit dem Ende: Beim Eichen hiess die Regel versuchsweise „.feed x" — und der
        // blosse Name stand darin noch immer, also blieb die Pruefung gruen. Eine Regel
        // endet hinter ihrem Namen entweder mit der Klammer oder mit dem Komma der Gruppe.
        var stil = Stilblatt();

        Assert.True(stil.Contains(wahl + " {", StringComparison.Ordinal)
                    || stil.Contains(wahl + ",", StringComparison.Ordinal),
            $"Keine Kartenregel f\u00fcr \u201e{wahl}\u201c.");
    }

    /// <summary>Der Startbildschirm hat genau die zwei Kopfzeilen, für die es Böden gibt.</summary>
    /// <remarks>
    /// Die Prüfung darüber kennt zwei Böden. Eine dritte Kopfzeile brächte lautlos eine
    /// dritte offene Karte — diese Zahl macht daraus einen roten Testlauf und verweist auf
    /// die Stelle, an der die Regel fehlt.
    /// </remarks>
    [Fact]
    public void Der_Startbildschirm_hat_genau_zwei_Kopfzeilen()
        => Assert.Equal(2, System.Text.RegularExpressions.Regex
            .Matches(Start(), "class=\"list-head\"").Count);

    /// <summary>Die Kachelreihe trägt zwei Spalten auch auf dem schmalsten Telefon.</summary>
    /// <remarks>
    /// <para>Gerechnet: Bei 320 Pixeln Fensterbreite — einem iPhone im vergrößerten
    /// Anzeigemodus — bleiben dem Raster 298 Pixel: die Fensterbreite abzüglich zweimal zehn
    /// Rand der Karte und zweimal einem Pixel Rahmen. Zwei Spalten entstehen nur, wenn die
    /// Mindestbreite höchstens die Hälfte davon verlangt.</para>
    /// <para>Mit hundertfünfzig waren es zwei Pixel zu viel. Das Raster fiel auf eine Spalte,
    /// die beiden Kacheln wurden turmhoch, und der Schnellzugriff — der Grund des ganzen
    /// Umbaus — stand unterhalb des Bildrands. Auf dem Telefon des Nutzers gesehen; in der
    /// Browserbreite, mit der geprüft worden war, passte es.</para>
    /// </remarks>
    [Fact]
    public void Die_Kachelreihe_traegt_zwei_Spalten_auf_dem_schmalsten_Telefon()
    {
        var regel = System.Text.RegularExpressions.Regex.Match(
            Stilblatt(), @"\.start-tiles\s*\{[^}]*minmax\((\d+)px");

        Assert.True(regel.Success, "Die Kachelreihe hat kein minmax mehr.");

        var mindestens = int.Parse(regel.Groups[1].Value);

        Assert.True(mindestens <= 149,
            $"Mindestbreite {mindestens}px: Bei 320 Pixeln Fensterbreite bleibt nur eine Spalte.");
    }

    /// <summary>Die beiden Zahlen stehen auf gleicher Höhe, auch wenn eine Beschriftung umbricht.</summary>
    /// <remarks>
    /// Das Raster macht beide Kacheln gleich hoch, aber nicht beide Beschriftungen gleich
    /// lang. Auf einem Telefon von dreihundertzwanzig Pixeln braucht „Bleibt übrig ·
    /// Dezember“ zwei Zeilen und „Gesamtvermögen“ eine — die beiden Zahlen standen dadurch
    /// sechzehn Pixel versetzt. Unten bündig stimmt es bei jeder Länge, auch bei einem
    /// Monatsnamen, den heute niemand im Blick hat.
    /// </remarks>
    [Fact]
    public void Die_beiden_Zahlen_stehen_auf_gleicher_Hoehe()
    {
        var regel = System.Text.RegularExpressions.Regex.Match(
            Stilblatt(), @"\.start-tile-value\s*\{([^}]*)\}");

        Assert.True(regel.Success, "Die Regel f\u00fcr die Zahl der Kachel fehlt.");
        Assert.Contains("margin-top: auto", regel.Groups[1].Value);
    }

    /// <summary>Jeder Name des Startbildschirms gehört ihm allein.</summary>
    /// <remarks>
    /// Der Vorgangsbanner hiess einmal .triage — so wie der Bildschirm „Beleg
    /// prüfen“, der weiter unten im selben Blatt .triage { display: grid } setzt.
    /// Die spätere Regel gewinnt, also stand der Banner gestapelt statt in einer
    /// Zeile, und niemand sah es: Das Blatt war gültig, die Seite baute, alle
    /// Zusicherungen blieben grün. Ein zweites Mal fängt diese Zählung es ab.
    /// </remarks>
    [Theory]
    [InlineData("openwork")]
    [InlineData("greeting")]
    [InlineData("start-tiles")]
    [InlineData("start-tile")]
    [InlineData("start-tile-head")]
    [InlineData("start-tile-icon")]
    [InlineData("quick-grid")]
    [InlineData("quick-tile")]
    [InlineData("feed")]
    public void Jeder_Name_des_Startbildschirms_gehoert_ihm_allein(string klasse)
    {
        var male = System.Text.RegularExpressions.Regex.Matches(
            Stilblatt(), $@"(?m)^\.{System.Text.RegularExpressions.Regex.Escape(klasse)}\s*\{{").Count;

        Assert.True(male == 1,
            $".{klasse} ist {male}x als eigene Regel gesetzt. Bei mehr als einer gewinnt "
            + "die sp\u00e4tere, und der Bildschirm sieht anders aus, als seine Regel sagt.");
    }

    /// <summary>Die Beschriftungen der beiden Kacheln bleiben einzeilig.</summary>
    /// <remarks>
    /// Gemessen am lebenden Bildschirm bei dreihundertzwanzig Pixeln: Neben dem Sinnbild
    /// bleiben der Beschriftung achtundneunzig Pixel. „Gesamtvermögen“ braucht
    /// hundertzwei und lief stumm über den Rand, „Übrig · Dezember“ hundert und brach um,
    /// „Übrig · September“ hätte hundertsechs gebraucht. Kurzform und kürzeres Wort
    /// liegen bei siebenundsechzig und achtundfünfzig — Luft genug für jeden Monat.
    /// Diese Zusicherung hält beides fest; die Breite selbst kann sie nicht messen.
    /// </remarks>
    [Fact]
    public void Die_Kacheln_tragen_die_kurzen_Beschriftungen()
    {
        var start = Start();

        Assert.Contains("GermanFormat.MonthShort(", start, StringComparison.Ordinal);
        Assert.DoesNotContain("GermanFormat.MonthName(", start, StringComparison.Ordinal);
        Assert.Contains(">Verm\u00f6gen<", start, StringComparison.Ordinal);
        Assert.DoesNotContain(">Gesamtverm\u00f6gen<", start, StringComparison.Ordinal);
    }

    /// <summary>Das Raster des Schnellzugriffs schreibt keine Kachelzahl fest.</summary>
    /// <remarks>
    /// Wie viele Kacheln dort stehen, entscheidet <see cref="Dashboard.Sichtbar"/> und nicht
    /// das Stilblatt: Ohne Schreibrecht fällt eine weg, und die Liste selbst ändert sich,
    /// sobald ein Weg überflüssig wird. Eine feste Spaltenzahl im Blatt lässt dann eine
    /// Lücke stehen — ohne Fehler, ohne Hinweis, nur schief.
    /// </remarks>
    [Fact]
    public void Das_Raster_des_Schnellzugriffs_folgt_der_Anzahl()
    {
        var regel = System.Text.RegularExpressions.Regex.Match(
            Stilblatt(), @"\.quick-grid\s*\{[^}]*grid-template-columns:\s*([^;]+);");

        Assert.True(regel.Success, "Das Raster des Schnellzugriffs hat keine Spalten mehr.");

        var spalten = regel.Groups[1].Value;

        Assert.Contains("auto-fit", spalten, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"repeat\(\s*\d", spalten);
    }

    /// <summary>Das Stilblatt nennt keine eigene Farbe für den Startbildschirm.</summary>
    /// <remarks>
    /// Der Entwurf, an dem sich der Umbau orientiert, färbt Zuflüsse grün und Abflüsse
    /// orange. Diese Anwendung hat dafür kein Token — sie färbt Zuflüsse im Akzent und lässt
    /// den Rest in der Textfarbe. Eine Farbe von Hand wäre im Dunkelmodus und auf dem
    /// Druckblatt eine Fremdfarbe, die niemand mitzieht.
    /// </remarks>
    [Fact]
    public void Der_Startbildschirm_nennt_keine_eigene_Farbe()
    {
        var stil = Stilblatt();
        var anfang = stil.IndexOf(".greeting {", StringComparison.Ordinal);
        var ende = stil.IndexOf(".feed-empty {", StringComparison.Ordinal);

        Assert.True(anfang > 0 && ende > anfang, "Der Abschnitt des Startbildschirms fehlt.");

        var abschnitt = stil[anfang..ende];

        Assert.DoesNotContain("#", abschnitt);
        Assert.DoesNotContain("rgb(", abschnitt);
        Assert.DoesNotContain("hsl(", abschnitt);
    }
}
