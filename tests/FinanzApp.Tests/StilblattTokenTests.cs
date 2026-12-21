using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Jeder Token, den ein Stilblatt benutzt, ist auch definiert.
/// </summary>
/// <remarks>
/// <para>Ein <c>var(--gibts-nicht)</c> ist in CSS kein Fehler. Die Deklaration wird
/// stillschweigend ungültig, die Eigenschaft fällt auf ihren Anfangswert zurück, und die
/// Seite lädt ohne eine Zeile im Protokoll.</para>
/// <para><b>Was das angerichtet hatte.</b> Am 11.12.2026 benutzten die Stilblätter drei
/// Token, die es nirgends gab. Die Kopfzeile des Kalenders und die Tage der Nachbarmonate
/// standen dadurch ganz ohne Fläche; weil das Gitter seine Linien über einen farbigen Grund
/// mit Lücken zieht, schien diese Farbe durch sie hindurch. Sie traten damit <em>hervor</em>,
/// obwohl der Kommentar daneben versprach, sie träten zurück. Die Rettungsschlüssel standen
/// in Proportionalschrift, wo gleiche Schrittweite die Null vom O trennen sollte. Monatelang,
/// ohne eine einzige Fehlermeldung.</para>
/// <para>Eine solche Prüfung ist nur so viel wert wie ihre Reichweite: Sie liest beide
/// Stilblätter, nicht nur das eine, in dem die Token stehen.</para>
/// </remarks>
public sealed class StilblattTokenTests
{
    private static readonly string[] Blaetter = ["industry.css", "app.css"];

    private static string Lies(string name)
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Stilblaetter", name));

    /// <summary>Alles, was irgendwo als <c>--name:</c> deklariert wird.</summary>
    private static HashSet<string> Definierte()
    {
        var namen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var blatt in Blaetter)
        {
            foreach (Match m in Regex.Matches(Lies(blatt), @"(?m)^\s*(--[a-z0-9-]+)\s*:"))
            {
                namen.Add(m.Groups[1].Value);
            }
        }

        return namen;
    }

    /// <summary>Jede Stelle, an der ein Token gelesen wird, mit und ohne Ersatzwert.</summary>
    private static List<(string Blatt, string Token, bool MitErsatz)> Benutzte()
    {
        var stellen = new List<(string, string, bool)>();

        foreach (var blatt in Blaetter)
        {
            foreach (Match m in Regex.Matches(Lies(blatt), @"var\(\s*(--[a-z0-9-]+)\s*(,)?"))
            {
                stellen.Add((blatt, m.Groups[1].Value, m.Groups[2].Success));
            }
        }

        return stellen;
    }

    /// <summary>Kein Stilblatt liest einen Token, den es nicht gibt.</summary>
    /// <remarks>
    /// Auch ein Ersatzwert rettet das nicht: Er verdeckt den fehlenden Token nur. Wer ihn
    /// später doch anlegt, ändert damit unbemerkt das Aussehen einer Stelle, die seit Monaten
    /// von ihrem Ersatzwert lebt — und niemand sucht den Grund im neuen Token.
    /// </remarks>
    [Fact]
    public void Kein_Stilblatt_liest_einen_Token_den_es_nicht_gibt()
    {
        var definiert = Definierte();
        var stellen = Benutzte();

        // Ohne Untergrenze wäre diese Prüfung über einem leeren Stilblatt grün.
        Assert.True(stellen.Count > 500, $"Nur {stellen.Count} Token-Lesungen gefunden.");

        var geister = stellen
            .Where(s => !definiert.Contains(s.Token))
            .Select(s => $"{s.Token} in {s.Blatt}"
                         + (s.MitErsatz ? " (mit Ersatzwert, aber trotzdem ein Geist)" : string.Empty))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        Assert.True(geister.Count == 0, "Token ohne Definition: " + string.Join("; ", geister));
    }

    /// <summary>
    /// Die vier Stellen, an denen es geklemmt hat, haben wieder eine Fläche.
    /// </summary>
    /// <remarks>
    /// Die Prüfung darüber fängt den allgemeinen Fall. Diese hier nennt die Stellen beim
    /// Namen, damit eine Umbenennung des Tokens nicht wieder genau hier landet — und damit
    /// beim Lesen sichtbar bleibt, worum es ging.
    /// </remarks>
    [Theory]
    [InlineData(".cal-head")]
    [InlineData(".cal-day.aussen")]
    [InlineData(".schluessel")]
    [InlineData(".rights-panel")]
    public void Die_eingelassenen_Flaechen_haben_einen_Grund(string klasse)
    {
        var rumpf = Rumpf("app.css", klasse);

        Assert.Contains("background:", rumpf);
        Assert.DoesNotContain("transparent", rumpf);
    }

    /// <summary>Die Kennungen stehen in gleicher Schrittweite.</summary>
    /// <remarks>
    /// Rettungsschlüssel werden abgetippt, meist unter Druck. In Proportionalschrift sind
    /// Null und O kaum zu trennen, Eins und kleines L gar nicht.
    /// </remarks>
    [Theory]
    [InlineData(".schluessel")]
    [InlineData(".camt-element")]
    public void Abzutippendes_steht_in_gleicher_Schrittweite(string klasse)
        => Assert.Contains("font-family: var(--font-mono)", Rumpf("app.css", klasse));

    /// <summary>
    /// Kein Klassenname steht zweimal mit verschiedener Gestalt im Blatt.
    /// </summary>
    /// <remarks>
    /// <para><b>Was das angerichtet hatte.</b> <c>.report-line</c> hiess zweierlei: oben die
    /// Knopfzeile der Auswertungen (<c>display: flex</c>, Abstand 8) und weiter unten die
    /// gezeichnete Verlaufslinie einer Police (<c>display: block</c>, Hoehe 72). Bei gleicher
    /// Staerke gilt die spaetere — also standen beide Knopfzeilen der Auswertungen als
    /// 72 Pixel hohe Bloecke da, ohne Abstand zwischen ihren Knoepfen. Monatelang, und nichts
    /// meldete sich: Kein Werkzeug haelt es fuer einen Fehler, wenn eine Regel die andere
    /// verdeckt. Dasselbe lag bei <c>.import-row</c> (flex, dann grid), dort folgenlos, weil
    /// jede benutzte Zeile ohnehin einen Zusatz trug.</para>
    /// <para>Gefunden wurde es nur, weil am Bildschirm nachgemessen wurde, warum zwischen
    /// zwei Knoepfen drei Pixel standen statt der acht aus der Regel. Gemessen worden war
    /// eine Regel, die gar nicht galt — der teuerste Fehler beim Nachmessen.</para>
    /// <para>Gelesen werden nur Regeln der obersten Ebene und nur einfache Klassenselektoren:
    /// In einem <c>@@media</c>-Block ist ein zweites <c>display</c> gerade der Sinn der Sache,
    /// und <c>.import-row.plain</c> ist absichtlich etwas anderes als <c>.import-row</c>.</para>
    /// <para>Beide Blaetter zusammen und in der Reihenfolge, in der die Seite sie laedt:
    /// Eine Klasse, die in industry.css steht und in app.css noch einmal, verdeckt sich
    /// genauso wie zwei Regeln im selben Blatt.</para>
    /// </remarks>
    [Fact]
    public void Kein_Klassenname_traegt_zwei_Gestalten()
    {
        var gesehen = new Dictionary<string, (string Wert, string Blatt)>(StringComparer.Ordinal);
        var doppelt = new List<string>();
        var regeln = 0;

        foreach (var (blatt, selektor, koerper) in AlleObersteRegeln())
        {
            var gestalt = Regex.Match(koerper, @"(?m)^\s*display\s*:\s*([^;]+);");
            if (!gestalt.Success) { continue; }

            foreach (var einzel in selektor.Split(','))
            {
                var m = Regex.Match(einzel.Trim(), @"^\.([a-z][a-z0-9-]*)$");
                if (!m.Success) { continue; }

                regeln++;
                var name = m.Groups[1].Value;
                var wert = gestalt.Groups[1].Value.Trim();

                if (gesehen.TryGetValue(name, out var frueher))
                {
                    if (!string.Equals(frueher.Wert, wert, StringComparison.Ordinal))
                    {
                        doppelt.Add($".{name}: {frueher.Blatt} {frueher.Wert}, dann {blatt} {wert}");
                    }
                }
                else
                {
                    gesehen[name] = (wert, blatt);
                }
            }
        }

        // Ohne Mindestfang ginge ein Leser, der nichts mehr findet, als „alles in Ordnung"
        // durch — derselbe Fehlschluss wie bei den leeren Flaechen.
        Assert.True(regeln >= 50, $"Nur {regeln} Gestaltregeln gelesen — der Griff greift nicht mehr.");

        Assert.True(doppelt.Count == 0,
            "Eine spaetere Regel verdeckt eine fruehere: " + string.Join(" | ", doppelt));
    }

    /// <summary>
    /// Jede benutzte <c>btn-</c>-Spielart hat auch eine Regel.
    /// </summary>
    /// <remarks>
    /// <para><b>Eine Spielart ohne Regel ist keine Spielart.</b> Der Knopf traegt die Klasse,
    /// sieht aber aus wie der nackte <c>btn</c> daneben -- kein Fehler, keine Meldung, nur
    /// zwei Knoepfe, die gleich aussehen und Verschiedenes tun.</para>
    /// <para>Am 20.12.2026 traf das zwei Klassen. <c>btn-link</c> hatte in keinem der beiden
    /// Blaetter eine Regel; vier Knoepfe standen dadurch als nackte Systemknoepfe mitten unter
    /// Textlinks. <c>btn-danger</c> ebenso: Auf dem Rechnungsschirm stand „Auftrag erteilen“
    /// neben „Abbrechen“, und am Schirm gemessen war an den beiden nichts zu unterscheiden --
    /// gleicher Grund, gleiche Schriftfarbe, gleicher Rand.</para>
    /// <para>Geprueft wird nur diese eine Richtung. Eine Regel ohne Benutzer ist Ballast und
    /// taeuscht niemanden; ein Benutzer ohne Regel taeuscht jeden.</para>
    /// <para><b>Was sie nicht sieht:</b> eine Regel, die zwar dasteht, aber nichts anderes sagt
    /// als der nackte <c>btn</c> -- so wie <c>btn-secondary</c>, dessen einzige Zeile genau den
    /// Rand setzt, den die Grundregel ohnehin gibt. Das zu pruefen hiesse, Kurz- gegen
    /// Langschreibweise aufzuloesen, und es wuerde eine Entscheidung rot machen, die so
    /// gewollt ist.</para>
    /// <para>Beim Eichen ist die erste Mutation durchgerutscht, weil sie nur die Grundzeile
    /// wegnahm: <c>:hover</c> und <c>:active</c> blieben stehen, und damit gab es die Regel
    /// weiterhin. Nicht die Pruefung war zu schwach, die Mutation war es.</para>
    /// </remarks>
    [Fact]
    public void Jede_benutzte_Knopfart_hat_eine_Regel()
    {
        var mitRegel = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (_, selektor, _) in AlleObersteRegeln())
        {
            foreach (Match m in Regex.Matches(selektor, @"\.(btn-[a-z0-9-]+)"))
            {
                mitRegel.Add(m.Groups[1].Value);
            }
        }

        var wurzel = Path.Combine(AppContext.BaseDirectory, "Bildschirme");
        var ohne = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        var gesehen = 0;

        foreach (var datei in Directory.EnumerateFiles(wurzel, "*.razor", SearchOption.AllDirectories))
        {
            var text = Regex.Replace(File.ReadAllText(datei), @"@\*.*?\*@", string.Empty, RegexOptions.Singleline);

            foreach (Match m in Regex.Matches(text, "class=\"([^\"]*)\""))
            {
                foreach (var klasse in m.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!klasse.StartsWith("btn-", StringComparison.Ordinal)) { continue; }

                    gesehen++;
                    if (mitRegel.Contains(klasse))
                    {
                        continue;
                    }

                    if (!ohne.TryGetValue(klasse, out var wo))
                    {
                        ohne[klasse] = wo = new SortedSet<string>(StringComparer.Ordinal);
                    }

                    wo.Add(Path.GetFileName(datei));
                }
            }
        }

        Assert.True(mitRegel.Count >= 5, $"Nur {mitRegel.Count} Knopfregeln gelesen — der Griff greift nicht mehr.");
        Assert.True(gesehen >= 100, $"Nur {gesehen} Knopfklassen gefunden — der Griff greift nicht mehr.");

        Assert.True(ohne.Count == 0,
            "Diese Knopfarten haben keine Regel und sehen aus wie der nackte Knopf:"
            + Environment.NewLine
            + string.Join(Environment.NewLine, ohne.Select(e => $"  .{e.Key} in {string.Join(", ", e.Value)}")));
    }

    /// <summary>
    /// Ein Knopf nimmt seine Farbe allein aus seiner <c>btn-</c>-Spielart.
    /// </summary>
    /// <remarks>
    /// <para><b>So entsteht ein zweiter Dialekt.</b> Nicht dadurch, dass jemand eine neue
    /// Knopfart erfindet -- das faellt auf -, sondern dadurch, dass er einer vorhandenen eine
    /// zweite Klasse danebensetzt, die sie umfaerbt. Der Knopf heisst dann weiter
    /// <c>btn-primary</c> und sieht doch anders aus als jeder andere <c>btn-primary</c>.</para>
    /// <para>Genau das war bis zum 20.12.2026 der Fall. Zwoelf Loeschknoepfe trugen
    /// <c>btn btn-primary delete-confirm</c>, und <c>delete-confirm</c> setzte Flaeche und
    /// Randfarbe neu. Sechs weitere trugen <c>btn-danger</c>. „Wirklich loeschen“ sah dadurch
    /// auf zwei Schirmen verschieden aus, obwohl beide dasselbe tun.</para>
    /// <para>Gemessen, bevor diese Pruefung geschrieben wurde: 110 Klassen faerben irgendetwas,
    /// 319 Elemente tragen <c>btn</c> -- und keines von ihnen holt sich seine Farbe woanders
    /// her. Die Pruefung war in dem Augenblick gruen, in dem der zweite Dialekt verschwand.</para>
    /// </remarks>
    [Fact]
    public void Ein_Knopf_holt_seine_Farbe_nur_aus_seiner_Spielart()
    {
        var faerbt = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (_, selektor, koerper) in AlleObersteRegeln())
        {
            if (!Regex.IsMatch(koerper, @"\bbackground(-color)?\s*:|\bborder-color\s*:"))
            {
                continue;
            }

            foreach (var teil in selektor.Split(','))
            {
                var m = Regex.Match(teil.Trim(), @"^\.([a-z][a-z0-9-]*)$");
                if (m.Success) { faerbt.Add(m.Groups[1].Value); }
            }
        }

        var wurzel = Path.Combine(AppContext.BaseDirectory, "Bildschirme");
        var fremd = new List<string>();
        var knoepfe = 0;

        foreach (var datei in Directory.EnumerateFiles(wurzel, "*.razor", SearchOption.AllDirectories))
        {
            var text = Regex.Replace(File.ReadAllText(datei), @"@\*.*?\*@", string.Empty, RegexOptions.Singleline);

            foreach (Match m in Regex.Matches(text, "class=\"([^\"]*)\""))
            {
                var klassen = m.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (!klassen.Contains("btn")) { continue; }

                knoepfe++;

                var schuldige = klassen
                    .Where(k => !k.StartsWith("btn", StringComparison.Ordinal) && faerbt.Contains(k))
                    .ToList();

                if (schuldige.Count > 0)
                {
                    fremd.Add($"  {Path.GetFileName(datei)}: \"{m.Groups[1].Value}\" — faerbt ueber {string.Join(", ", schuldige)}");
                }
            }
        }

        Assert.True(faerbt.Count >= 50, $"Nur {faerbt.Count} faerbende Klassen gelesen — der Griff greift nicht mehr.");
        Assert.True(knoepfe >= 200, $"Nur {knoepfe} Knoepfe gefunden — der Griff greift nicht mehr.");

        Assert.True(fremd.Count == 0,
            "Diese Knoepfe holen ihre Farbe nicht aus ihrer Spielart — das ist ein zweiter Dialekt:"
            + Environment.NewLine + string.Join(Environment.NewLine, fremd));
    }

    /// <summary>Alle obersten Regeln beider Blaetter, in der Ladereihenfolge der Seite.</summary>
    [Fact]
    public void Keine_Zustandsklasse_bleibt_stumm()
    {
        // „accent“ wirkt nicht fuer sich: Eine Regel `.accent` gibt es nicht, nur Paarungen
        // wie `.meta.accent`. Wer die Klasse an eine Grundklasse haengt, fuer die keine
        // Paarung besteht, schreibt eine Hervorhebung hin, die nichts tut — und merkt es
        // nie, weil nichts bricht und nichts rot wird. So stand die Warnung beim Eintippen
        // eines Zaehlerstands in demselben Grau wie der harmlose Hinweis darueber.
        var paare = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (_, selektor, _) in AlleObersteRegeln())
        {
            foreach (var teil in selektor.Split(','))
            {
                var letzte = teil.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
                if (letzte is null) { continue; }

                var klassen = letzte.Split('.', StringSplitOptions.RemoveEmptyEntries);
                if (!klassen.Contains("accent", StringComparer.Ordinal)) { continue; }

                foreach (var k in klassen)
                {
                    if (!string.Equals(k, "accent", StringComparison.Ordinal)) { paare.Add(k); }
                }
            }
        }

        var wurzel = Path.Combine(AppContext.BaseDirectory, "Bildschirme");
        var stumm = new List<string>();
        var gesehen = 0;

        foreach (var datei in Directory.EnumerateFiles(wurzel, "*.razor", SearchOption.AllDirectories))
        {
            var text = Regex.Replace(File.ReadAllText(datei), @"@\*.*?\*@", string.Empty, RegexOptions.Singleline);

            foreach (Match m in Regex.Matches(text, "class=\""))
            {
                var klassen = KlassenAn(text, m.Index + m.Length);
                if (!klassen.Contains("accent", StringComparer.Ordinal)) { continue; }

                gesehen++;

                var grund = klassen.Where(k => !string.Equals(k, "accent", StringComparison.Ordinal)).ToList();
                if (grund.Any(paare.Contains))
                {
                    continue;
                }

                var zeile = text[..m.Index].Count(c => c == '\n') + 1;
                stumm.Add($"  {Path.GetFileName(datei)}:{zeile}  .{string.Join('.', grund)}.accent");
            }
        }

        Assert.True(paare.Count >= 8, $"Nur {paare.Count} Paarungen im Stilblatt — der Griff greift nicht mehr.");
        Assert.True(gesehen >= 25, $"Nur {gesehen} Stellen mit „accent“ gefunden — der Griff greift nicht mehr.");

        Assert.True(stumm.Count == 0,
            "„accent“ ohne Regel fuer diese Paarung — die Hervorhebung bleibt aus:"
            + Environment.NewLine + string.Join(Environment.NewLine, stumm));
    }

    [Fact]
    public void Kein_Block_mit_Seitenrand_bleibt_ohne_Hoechstbreite()
    {
        // Die obersten Bloecke einer Seite bekommen ihren Abstand zum Rand ueber
        // `margin: … 10px`. Traegt so ein Block zugleich `width: 100%` — und das tun
        // `.tap` und jede Zeilenart —, dann belegt er `100% + 20px` und schiebt die
        // Seite waagrecht. `box-sizing: border-box` faengt das nicht ab: Es rechnet
        // den Rahmen in die Breite, den Rand aber nie.
        //
        // Beim Hinsehen faellt das nicht auf; zehn Bildpunkte sieht niemand. Sichtbar
        // wird es erst, wenn der Browser zu einem Element weiter unten rollt und dabei
        // auch waagrecht nachschiebt — dann verschwinden die ersten Zeichen jeder
        // Zeile unter der Seitenspalte. Gemessen bei 1024 Bildpunkten: dreizehn von
        // sechsundzwanzig Schirmen.
        //
        // Geprueft wird in beide Richtungen. Ein Rand ohne Deckel laeuft hinaus; ein
        // Deckel ohne Rand macht den Block zwanzig Bildpunkte zu schmal. Beides
        // entsteht, sobald jemand eine Regel aendert und die andere vergisst.
        var brauchtDeckel = new Dictionary<string, string>(StringComparer.Ordinal);
        var hatDeckel = new HashSet<string>(StringComparer.Ordinal);

        foreach (var (_, selektor, koerper) in AlleObersteRegeln())
        {
            var ziele = ZieleUnterAppContent(selektor);
            if (ziele.Count == 0) { continue; }

            var (links, rechts) = SeitenRand(koerper);
            if (!IstOhneWirkung(links) || !IstOhneWirkung(rechts))
            {
                foreach (var ziel in ziele) { brauchtDeckel[ziel] = $"{links} / {rechts}"; }
            }

            if (Regex.IsMatch(koerper, @"(^|[;\s])max-width\s*:"))
            {
                foreach (var ziel in ziele) { hatDeckel.Add(ziel); }
            }
        }

        Assert.True(brauchtDeckel.Count >= 15,
            $"Nur {brauchtDeckel.Count} Bloecke mit Seitenrand gefunden — der Griff greift nicht mehr.");

        var ohne = brauchtDeckel.Where(p => !hatDeckel.Contains(p.Key))
            .Select(p => $"  .app-content > {p.Key}  (Rand {p.Value})")
            .OrderBy(z => z, StringComparer.Ordinal).ToList();
        Assert.True(ohne.Count == 0,
            "Seitenrand ohne Hoechstbreite — der Block belegt 100% samt Rand und schiebt die Seite waagrecht:"
            + Environment.NewLine + string.Join(Environment.NewLine, ohne));

        var zuviel = hatDeckel.Where(z => !brauchtDeckel.ContainsKey(z))
            .Select(z => $"  .app-content > {z}")
            .OrderBy(z => z, StringComparer.Ordinal).ToList();
        Assert.True(zuviel.Count == 0,
            "Hoechstbreite ohne Seitenrand — der Block stuende zwanzig Bildpunkte zu schmal da:"
            + Environment.NewLine + string.Join(Environment.NewLine, zuviel));
    }

    [Fact]
    public void Die_Summenzeile_steht_auf_schmalen_Schirmen_untereinander()
    {
        // Drei Geldbetraege nebeneinander brauchen Breite, die ein Handyschirm nicht hat.
        // Gemessen bei 375 Bildpunkten: Die drei Spalten wollten elf Bildpunkte mehr, als
        // da waren. Elf sieht niemand — bis der Browser zu etwas weiter unten rollt und
        // dabei waagrecht nachschiebt. Dann rutscht die Seite nach links aus dem Bild, und
        // von jeder Zeile fehlt vorne ein Stueck.
        //
        // Gleich breite Spalten allein reichen nicht. Der Saldo traegt ein Vorzeichen mehr
        // als die beiden Zahlen ueber ihm und drueckte sich bei gleicher Spaltenbreite aus
        // seiner eigenen Polsterung heraus: Die Messung waere gruen, der Schirm trotzdem
        // falsch. Erst untereinander hat jede Summe die volle Breite.
        //
        // Geprueft wird die Paarung, nicht eine einzelne Zahl. Oben stehen die Summen
        // nebeneinander, ein Block mit Obergrenze nimmt das fuer schmale Schirme zurueck.
        // Wer eine der beiden aendert und die andere vergisst, faellt hier auf.
        //
        // Warum nur diese Klasse und keine Regel fuers ganze Haus: Ein Verbot von blossem
        // `1fr` traefe sechsundzwanzig der dreissig mehrspaltigen Angaben in diesem Blatt,
        // die allermeisten davon zu Recht harmlos — zwei gleich breite Kacheln mit kurzem
        // Text kommen damit gut aus. Eine Pruefung, die fast jede Zeile trifft, sagt nichts
        // mehr. Eng ist hier richtig.
        const string Blatt = "app.css";

        var obenSpalten = Spaltenangabe(Rumpf(Blatt, ".tx-totals"));
        Assert.True(SpaltenZahl(obenSpalten) >= 3,
            $"Die Summen stehen oben nicht mehr nebeneinander ({obenSpalten}). Dann ist der "
            + "Block fuer schmale Schirme ohne Wirkung und gehoert mit weg.");

        Assert.True(obenSpalten.Replace(" ", string.Empty).Contains("minmax(0,"),
            $"Die Spalten der Summenzeile sind nicht gedeckelt ({obenSpalten}). Ein blosses "
            + "`1fr` ist in Wahrheit `minmax(auto, 1fr)`: Die Spalten geben die Breite ihres "
            + "Inhalts nicht auf und schieben die Seite hinaus, sobald es eng wird. Eng wird "
            + "es ab 768 Bildpunkten, wo die Seitenspalte 240 davon nimmt.");

        var schmal = RegelnMitObergrenze(Blatt).ToList();

        var summen = schmal.Where(r => r.Selektor == ".tx-totals").ToList();
        Assert.True(summen.Count > 0,
            "Kein Block mit Obergrenze stellt .tx-totals um. Auf einem Handyschirm stuenden "
            + "die drei Betraege wieder nebeneinander und schoeben die Seite hinaus.");
        Assert.True(summen.Any(r => SpaltenZahl(Spaltenangabe(r.Koerper)) == 1),
            "Der Block fuer schmale Schirme stellt die Summen nicht auf eine Spalte: "
            + string.Join(" | ", summen.Select(r => Spaltenangabe(r.Koerper))));

        var kachel = schmal.Where(r => r.Selektor == ".tx-total").ToList();
        Assert.True(kachel.Any(r => Regex.IsMatch(r.Koerper, @"flex-direction\s*:\s*row\b")),
            "Untereinander, aber jede Summe weiter als Saeule: Beschriftung ueber Betrag, in "
            + "voller Breite. Das sind drei fast leere Zeilen statt drei knappen. Dieselbe "
            + "Umstellung macht weiter unten die Regel fuer .ledger-account.");

        var trenner = schmal.Where(r => r.Selektor == ".tx-total + .tx-total").ToList();
        Assert.True(trenner.Any(r => Regex.IsMatch(r.Koerper, @"border-top\s*:\s*1px")),
            "Die Trennlinie steht noch an der linken Kante. Untereinander gehoert sie nach "
            + "oben, sonst stehen drei Striche im Nichts und zwischen den Summen keiner.");
        Assert.True(trenner.Any(r => Regex.IsMatch(r.Koerper, @"border-left\s*:\s*0\b")),
            "Die linke Trennlinie der oberen Regel wird nicht zurueckgenommen — sie laeuft "
            + "dann als senkrechter Strich durch die untereinander stehenden Summen.");
    }

    /// <summary>Jede Klasse an einem Element — fest geschrieben wie bedingt vergeben.</summary>
    /// <remarks>
    /// <para>Ein Razor-Attribut darf Anfuehrungszeichen enthalten:
    /// <c>class="meta @@(warnt ? "accent" : null)"</c>. Wer den Wert mit
    /// <c>class="([^"]*)"</c> liest, bekommt davon nur <c>meta @@(warnt ?</c> — und uebersieht
    /// damit ausgerechnet die Klassen, die einen Zustand anzeigen, denn die werden fast immer
    /// bedingt vergeben. Darum wird hier bis zu dem Anfuehrungszeichen gelesen, das ausserhalb
    /// jeder Klammer steht.</para>
    /// <para>Zurueckgegeben werden beide Arten: die festen Namen und jede Zeichenkette, die in
    /// einem Ausdruck steht. Ein Ausdruck vergibt die eine oder die andere — welche, entscheidet
    /// sich erst am Schirm, und ein Stilblatt muss fuer beide eine Regel haben.</para>
    /// </remarks>
    private static IReadOnlyList<string> KlassenAn(string text, int abHier)
    {
        var tiefe = 0;
        var ende = text.Length;

        for (var i = abHier; i < text.Length; i++)
        {
            if (text[i] == '(') { tiefe++; }
            else if (text[i] == ')') { tiefe--; }
            else if (text[i] == '"' && tiefe == 0) { ende = i; break; }
        }

        var wert = text[abHier..ende];
        var namen = new List<string>();

        foreach (var stueck in Ausdruck.Replace(wert, " ").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!stueck.StartsWith('@')) { namen.Add(stueck); }
        }

        foreach (Match a in Ausdruck.Matches(wert))
        {
            foreach (Match s in Regex.Matches(a.Value, "\"([^\"]*)\""))
            {
                namen.AddRange(s.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            }
        }

        return namen;
    }

    /// <summary>Ein <c>@@(…)</c> samt einer Ebene innerer Klammern.</summary>
    private static readonly Regex Ausdruck = new(@"@\([^()]*(?:\([^()]*\)[^()]*)*\)", RegexOptions.Compiled);

    /// <summary>Der Wert von <c>grid-template-columns</c> in einem Regelrumpf, auf einfache
    /// Leerzeichen gebracht; leer, wenn die Regel nichts darueber sagt.</summary>
    private static string Spaltenangabe(string koerper)
    {
        var m = Regex.Match(koerper, @"grid-template-columns\s*:\s*([^;}]+)");
        return m.Success ? Regex.Replace(m.Groups[1].Value.Trim(), @"\s+", " ") : string.Empty;
    }

    /// <summary>Wie viele Spalten eine Angabe beschreibt.</summary>
    /// <remarks>
    /// <c>repeat(N, …)</c> zaehlt als N. Sonst wird gezaehlt, was durch Leerzeichen getrennt
    /// dasteht — wobei <c>minmax(…)</c> und <c>repeat(…)</c> als ein Stueck gelten, denn die
    /// Leerzeichen in ihren Klammern trennen keine Spalten.
    /// </remarks>
    private static int SpaltenZahl(string angabe)
    {
        if (string.IsNullOrWhiteSpace(angabe)) { return 0; }

        var wiederholt = Regex.Match(angabe, @"^repeat\(\s*(\d+)\s*,");
        if (wiederholt.Success) { return int.Parse(wiederholt.Groups[1].Value); }

        return Regex.Matches(angabe, @"minmax\([^)]*\)|repeat\([^)]*\)|\S+").Count;
    }

    /// <summary>Selektor und Rumpf jeder Regel, die in einem Block mit Breitenobergrenze
    /// steht.</summary>
    /// <remarks>
    /// Gemeint ist jedes <c>@@media</c>, dessen Bedingung ein <c>max-width</c> enthaelt — auch
    /// zusammen mit einer Untergrenze. Das Gegenstueck zu <see cref="ObersteRegeln"/>, das nur
    /// liest, was ausserhalb aller solchen Bloecke steht.
    /// </remarks>
    private static IEnumerable<(string Selektor, string Koerper)> RegelnMitObergrenze(string blatt)
    {
        var text = Regex.Replace(Lies(blatt), @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);

        foreach (Match kopf in Regex.Matches(text, @"@media[^{]*max-width[^{]*\{"))
        {
            var auf = kopf.Index + kopf.Length - 1;
            var tiefe = 1;
            var k = auf + 1;
            while (k < text.Length && tiefe > 0)
            {
                if (text[k] == '{') { tiefe++; }
                else if (text[k] == '}') { tiefe--; }
                k++;
            }

            foreach (Match regel in Regex.Matches(text[(auf + 1)..(k - 1)], @"([^{}]+)\{([^{}]*)\}"))
            {
                yield return (regel.Groups[1].Value.Trim(), regel.Groups[2].Value);
            }
        }
    }

    /// <summary>Was in einem Selektor hinter <c>.app-content &gt;</c> steht, mit
    /// <c>:is(…)</c> ausgefaltet.</summary>
    /// <remarks>Aus <c>.app-content &gt; :is(.tap, .kpi)</c> werden <c>.tap</c> und <c>.kpi</c>,
    /// aus <c>.app-content &gt; .list-head + :is(.feed, .quick-grid)</c> entsprechend
    /// <c>.list-head + .feed</c> und <c>.list-head + .quick-grid</c>. Nur so stehen die Regel,
    /// die den Rand gibt, und die, die ihn deckelt, als dieselben Namen nebeneinander —
    /// die eine schreibt sie einzeln, die andere in einer Liste.</remarks>
    private static IReadOnlyList<string> ZieleUnterAppContent(string selektor)
    {
        var raus = new List<string>();

        foreach (var teil in KommaTeilen(selektor))
        {
            var m = Regex.Match(teil, @"^\.app-content\s*>\s*(.+)$", RegexOptions.Singleline);
            if (!m.Success) { continue; }

            var offen = new Stack<string>();
            offen.Push(m.Groups[1].Value);

            while (offen.Count > 0)
            {
                var rest = offen.Pop();
                var ist = Regex.Match(rest, @":is\(([^()]*)\)");
                if (ist.Success)
                {
                    foreach (var stueck in KommaTeilen(ist.Groups[1].Value))
                    {
                        offen.Push(rest[..ist.Index] + stueck + rest[(ist.Index + ist.Length)..]);
                    }
                }
                else
                {
                    raus.Add(Regex.Replace(rest.Trim(), @"\s+", " "));
                }
            }
        }

        return raus;
    }

    /// <summary>Nach Kommas teilen, aber nicht innerhalb von Klammern.</summary>
    /// <remarks><c>:is(.a, .b)</c> ist ein Stueck, keine zwei. Ein naives Teilen an jedem
    /// Komma zerrisse die Liste und liesse <c>:is(.a</c> als Selektor uebrig — der auf nichts
    /// passt, also lautlos nichts findet.</remarks>
    private static IReadOnlyList<string> KommaTeilen(string s)
    {
        var teile = new List<string>();
        var tiefe = 0;
        var start = 0;

        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] is '(' or '[') { tiefe++; }
            else if (s[i] is ')' or ']') { tiefe--; }
            else if (s[i] == ',' && tiefe == 0)
            {
                teile.Add(s[start..i].Trim());
                start = i + 1;
            }
        }

        teile.Add(s[start..].Trim());
        return teile.Where(t => t.Length > 0).ToList();
    }

    /// <summary>Der linke und rechte Rand einer Regel, wie ihre Deklarationen ihn
    /// der Reihe nach setzen.</summary>
    /// <remarks>Die Kurzform <c>margin</c> setzt immer beide Seiten mit: ein Wert gilt rundum,
    /// zwei und drei geben die Seiten im zweiten an, vier in zweitem und viertem. Danach darf
    /// <c>margin-left</c> oder <c>margin-right</c> noch einmal eingreifen.</remarks>
    private static (string Links, string Rechts) SeitenRand(string koerper)
    {
        var links = "0";
        var rechts = "0";

        foreach (var dekl in koerper.Split(';'))
        {
            var dp = dekl.IndexOf(':');
            if (dp < 0) { continue; }

            var name = dekl[..dp].Trim().ToLowerInvariant();
            var werte = dekl[(dp + 1)..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (werte.Length == 0) { continue; }

            switch (name)
            {
                case "margin":
                    if (werte.Length <= 3) { links = rechts = werte.Length == 1 ? werte[0] : werte[1]; }
                    else { rechts = werte[1]; links = werte[3]; }
                    break;
                case "margin-left": links = werte[0]; break;
                case "margin-right": rechts = werte[0]; break;
                case "margin-inline":
                    links = werte[0];
                    rechts = werte.Length > 1 ? werte[1] : werte[0];
                    break;
            }
        }

        return (links, rechts);
    }

    /// <summary>Ein Rand, der nichts wegnimmt.</summary>
    /// <remarks><c>auto</c> zaehlt dazu: Es verteilt den Platz, der da ist, und schiebt nie
    /// hinaus.</remarks>
    private static bool IstOhneWirkung(string wert)
        => wert is "0" or "0px" or "0rem" or "0em" or "auto";

    private static IEnumerable<(string Blatt, string Selektor, string Koerper)> AlleObersteRegeln()
    {
        foreach (var blatt in Blaetter)
        {
            foreach (var (selektor, koerper) in ObersteRegeln(blatt))
            {
                yield return (blatt, selektor, koerper);
            }
        }
    }

    /// <summary>Selektor und Rumpf jeder Regel, die in keinem <c>@@media</c>-Block steht.</summary>
    private static IEnumerable<(string Selektor, string Koerper)> ObersteRegeln(string blatt)
    {
        var text = Regex.Replace(Lies(blatt), @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        var oben = new System.Text.StringBuilder();

        for (var i = 0; i < text.Length;)
        {
            if (text[i] == '@' && Regex.IsMatch(text[i..], @"^@(media|supports|container|print)\b"))
            {
                var auf = text.IndexOf('{', i);
                if (auf < 0) { break; }

                var tiefe = 1;
                var k = auf + 1;
                while (k < text.Length && tiefe > 0)
                {
                    if (text[k] == '{') { tiefe++; }
                    else if (text[k] == '}') { tiefe--; }
                    k++;
                }

                i = k;
                continue;
            }

            oben.Append(text[i]);
            i++;
        }

        foreach (Match m in Regex.Matches(oben.ToString(), @"([^{}]+)\{([^{}]*)\}"))
        {
            yield return (m.Groups[1].Value.Trim(), m.Groups[2].Value);
        }
    }

    /// <summary>Der Rumpf der ersten Regel mit genau diesem Selektor.</summary>
    private static string Rumpf(string blatt, string selektor)
    {
        var m = Regex.Match(
            Lies(blatt),
            @"(?m)^" + Regex.Escape(selektor) + @"\s*\{([^}]*)\}");

        Assert.True(m.Success, $"Keine Regel für {selektor} in {blatt}.");
        return m.Groups[1].Value;
    }
}
