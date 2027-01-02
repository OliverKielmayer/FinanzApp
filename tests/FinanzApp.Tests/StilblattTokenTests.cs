using System.Globalization;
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
    /// Ein gesperrter Knopf daempft seine Beschriftung.
    /// </summary>
    /// <remarks>
    /// <para>Ohne diese Zeile sieht ein gesperrter Knopf aus wie ein bedienbarer. Das waere
    /// schlimmer als der Zustand, der am 23.12.2026 abgeloest wurde: Damals war er wenigstens
    /// blass, nur eben die falsche Art von blass.</para>
    /// <para>Geprueft wird, dass die Regel eine Schriftfarbe setzt und sie aus
    /// <c>--color-text</c> nimmt. Den Akzent zu daempfen waere keine Loesung: Die Akzentfarbe
    /// ist in dieser Anwendung das Versprechen, dass etwas passiert, wenn man drueckt.</para>
    /// </remarks>
    [Fact]
    public void Der_gesperrte_Knopf_daempft_seine_Beschriftung()
    {
        var koerper = AlleObersteRegeln()
            .Where(r => r.Selektor.Split(',').Any(e => e.Trim() == ".btn:disabled"))
            .Select(r => r.Koerper)
            .ToArray();

        Assert.True(koerper.Length == 1,
            $"{koerper.Length} Regeln fuer .btn:disabled — erwartet genau eine.");

        var farbe = Regex.Match(koerper[0], @"(?m)(?:^|;)\s*color\s*:\s*([^;]+);");

        Assert.True(farbe.Success,
            "`.btn:disabled` setzt keine Schriftfarbe — gesperrt saehe aus wie bedienbar.");

        Assert.Contains("--color-text", farbe.Groups[1].Value, StringComparison.Ordinal);
        Assert.DoesNotContain("--color-accent", farbe.Groups[1].Value, StringComparison.Ordinal);
    }

    /// <summary>
    /// Kein Knopf wird allein dadurch gesperrt, dass er durchscheinend wird.
    /// </summary>
    /// <remarks>
    /// <para><b>Deckkraft nimmt nicht das Knopfhafte, sondern den Kontrast</b> — und jeder
    /// Knopfart an einer anderen Stelle. Dem Umrissknopf nimmt sie die Schrift, und blasse
    /// Schrift liest jeder als „aus". Dem gefuellten Knopf laesst sie die Flaeche und nimmt
    /// ihm die Beschriftung, weil deren Farbe und die des Hintergrunds beim Verblassen
    /// aufeinander zu laufen. Am Schirm gemessen stand die Beschriftung des gesperrten
    /// Hauptknopfs bei 1,7 zu 1 im Dunkeln und 1,4 zu 1 im Hellen, waehrend die gruene
    /// Flaeche darunter mit 2,7 zu 1 weiter zum Druecken einlud.</para>
    /// <para>Die Begruendung steht im Stilblatt bei der Regel. Hier steht nur, dass niemand
    /// den kurzen Weg zurueck nimmt — eine Zeile, die wieder jede Art ueber einen Kamm
    /// schert.</para>
    /// </remarks>
    [Fact]
    public void Kein_Knopf_wird_durch_blosse_Deckkraft_gesperrt()
    {
        var gesehen = 0;
        var blass = new List<string>();

        foreach (var (blatt, selektor, koerper) in AlleObersteRegeln())
        {
            foreach (var einzel in selektor.Split(','))
            {
                var e = einzel.Trim();
                if (!e.Contains(":disabled", StringComparison.Ordinal)) { continue; }
                if (!Regex.IsMatch(e, @"(^|\s|\.)btn(-[a-z0-9-]+)?:disabled")) { continue; }

                gesehen++;
                if (Regex.IsMatch(koerper, @"(?m)(?:^|;)\s*opacity\s*:"))
                {
                    blass.Add($"{blatt}: {e}");
                }
            }
        }

        // Der Fang steht auf eins und nicht auf der heutigen Zahl: Sonst meldete sich diese
        // Pruefung, sobald jemand eine Sperregel zusammenlegt — mit einem Satz ueber
        // Deckkraft, von der dann gar nicht die Rede waere. Dass es die Grundregel gibt,
        // haelt die Pruefung darueber fest.
        Assert.True(gesehen >= 1, "Keine einzige Sperregel gelesen — der Griff greift nicht mehr.");

        Assert.True(blass.Count == 0,
            "Hier sperrt wieder die Deckkraft, und sie trifft Flaeche und Schrift zugleich:"
            + Environment.NewLine + string.Join(Environment.NewLine, blass.Select(z => "  " + z)));
    }

    /// <summary>
    /// Wer sich selbst faerbt, gibt die Farbe im gesperrten Zustand ab.
    /// </summary>
    /// <remarks>
    /// <para>Der gefuellte Knopf verspricht mit seiner Farbe, dass etwas passiert. Bleibt die
    /// Fuellung stehen, haelt der gesperrte Knopf dieses Versprechen weiter — am Telefon ohne
    /// jedes Gegenzeichen, denn <c>cursor: not-allowed</c> gibt es dort nicht.</para>
    /// <para>Geprueft wird die allgemeine Form, nicht die heutigen zwei Faelle: Jede Spielart,
    /// die sich einen Grund gibt oder einen anderen Rand als den blossen Trennstrich, braucht
    /// eine <c>:disabled</c>-Regel, die genau das zuruecknimmt. Eine kuenftige dritte Spielart
    /// faellt damit von selbst auf.</para>
    /// <para><b>Was sie nicht sieht:</b> ob die Ruecknahme auch reicht. <c>border-color</c> auf
    /// einen anderen kraeftigen Ton zu setzen besteht diese Pruefung. Dass der Trennstrich es
    /// ist, steht im Stilblatt und nicht hier.</para>
    /// </remarks>
    [Fact]
    public void Wer_sich_selbst_faerbt_gibt_die_Farbe_im_gesperrten_Zustand_ab()
    {
        var faerbt = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        var nimmtZurueck = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);

        foreach (var (_, selektor, koerper) in AlleObersteRegeln())
        {
            foreach (var einzel in selektor.Split(','))
            {
                var m = Regex.Match(einzel.Trim(), @"^\.(btn-[a-z0-9-]+)(:disabled)?$");
                if (!m.Success) { continue; }

                var art = m.Groups[1].Value;
                var gesperrt = m.Groups[2].Success;
                var ziel = gesperrt ? nimmtZurueck : faerbt;

                foreach (var feld in new[] { "background", "border-color" })
                {
                    var w = Regex.Match(koerper, @"(?m)(?:^|;)\s*" + feld + @"\s*:\s*([^;]+);");
                    if (!w.Success) { continue; }

                    var wert = w.Groups[1].Value.Trim();
                    var zahm = wert is "transparent" || wert.Contains("--color-divider", StringComparison.Ordinal);

                    if (gesperrt ? zahm : !zahm)
                    {
                        if (!ziel.TryGetValue(art, out var felder)) { ziel[art] = felder = new SortedSet<string>(StringComparer.Ordinal); }
                        felder.Add(feld);
                    }
                }
            }
        }

        Assert.True(faerbt.Count >= 2, $"Nur {faerbt.Count} faerbende Knopfarten gelesen — der Griff greift nicht mehr.");

        var offen = faerbt
            .SelectMany(e => e.Value.Where(f => !(nimmtZurueck.TryGetValue(e.Key, out var z) && z.Contains(f)))
                .Select(f => $"  .{e.Key} setzt {f}, nimmt es gesperrt aber nicht zurueck"))
            .ToArray();

        Assert.True(offen.Length == 0,
            "Diese Knopfarten tragen ihre Farbe in den gesperrten Zustand hinueber:"
            + Environment.NewLine + string.Join(Environment.NewLine, offen));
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
    public void Der_PKV_Beleg_steht_erst_zweispaltig_wenn_die_Spalte_ihn_traegt()
    {
        // Die linke Spalte des PKV-Vorgangs traegt drei Geldspalten nebeneinander. Ein
        // Rasterfeld wird nie schmaler als sein kuerzestes Wort, und „Rechnung“,
        // „Erstattung“, „Eigenanteil“ brauchen zusammen rund 286 Punkte. Stand die
        // Zweispaltigkeit frueher, nahm sich das Raster die 286 trotzdem und schob die
        // letzte Spalte in den Nachbarn — bei 768 Punkten um 66, bei 820 um 45. Dort
        // stand dann „EIGENANTEI“ und mitten darin „VERLAUF“.
        //
        // Keine Ueberlaufmessung schlaegt bei so etwas an: Die Seite steht still, nichts
        // rollt, nichts ragt ueber den Rand. Nur der Nachbar wird ueberschrieben. Diese
        // Pruefung rechnet daher nach, statt zu messen.
        const string Blatt = "app.css";

        // Die 286 sind gemessen, nicht gerechnet: Sie haengen an Schriftschnitt und
        // Laufweite der drei Beschriftungen. Wird eine laenger, gilt die Zahl nicht mehr —
        // dann faellt es hier auf, weil die Grenze dann zu klein ist.
        const int Beschriftungen = 286;

        var zwei = RegelnMitUntergrenze(Blatt)
            .Where(r => r.Selektor == ".scan-split"
                && Regex.IsMatch(r.Koerper, @"display\s*:\s*grid"))
            .ToList();

        Assert.True(zwei.Count == 1,
            $"Genau ein Block darf .scan-split zweispaltig machen, gefunden: {zwei.Count}. "
            + "Bei mehreren entscheidet die Reihenfolge im Blatt, und die sieht man keiner "
            + "einzelnen Regel an.");

        var grenze = zwei[0].Grenze;
        var angabe = Spaltenangabe(zwei[0].Koerper);
        Assert.False(string.IsNullOrEmpty(angabe),
            "Der zweispaltige Block nennt keine Spalten — dann teilt er nichts auf.");

        var anteile = Anteile(angabe);
        Assert.True(anteile.Count == 2,
            $"Erwartet werden zwei Spaltenanteile, gelesen wurden {anteile.Count} aus \"{angabe}\". "
            + "Ohne sie ist die Rechnung unten gegenstandslos.");

        var anteilLinks = anteile[0] / anteile.Sum();
        Assert.True(anteilLinks > 0.1 && anteilLinks < 0.9,
            $"Der Anteil der linken Spalte ist {anteilLinks:0.###} — das liest sich wie ein "
            + "Messfehler, nicht wie eine Aufteilung.");

        var leiste = RegelnMitUntergrenze(Blatt)
            .Where(r => r.Selektor == ".sidenav" && r.Grenze <= grenze)
            .Select(r => Regex.Match(r.Koerper, @"width\s*:\s*(\d+)px"))
            .Where(m => m.Success)
            .Select(m => int.Parse(m.Groups[1].Value))
            .DefaultIfEmpty(0)
            .Max();

        Assert.True(leiste > 0,
            "Die Breite der Seitenleiste wurde nicht gefunden. Ohne sie rechnet das Folgende "
            + "mit null und bestaetigt jede Grenze.");

        var noetig = leiste + (Beschriftungen / anteilLinks);

        Assert.True(grenze >= noetig,
            $"Die Zweispaltigkeit beginnt bei {grenze} Punkten, traegt aber erst ab "
            + $"{noetig:0} — Seitenleiste {leiste} plus {Beschriftungen} geteilt durch "
            + $"{anteilLinks:0.###}. Dazwischen schiebt die dritte Geldspalte sich ueber "
            + "den Verlauf daneben.");

        // Selbstprobe des Messgriffs: Er muss ein Verhaeltnis auch dann lesen, wenn die
        // erste Spalte in einem minmax steckt — sonst findet er bei der echten Angabe
        // nichts und schweigt aus dem falschen Grund.
        Assert.Equal(2, Anteile("minmax(220px, 1fr) 1.4fr").Count);
        Assert.Equal(1.0, Anteile("minmax(220px, 1fr) 1.4fr")[0], 3);
        Assert.Equal(1.4, Anteile("minmax(220px, 1fr) 1.4fr")[1], 3);
    }

    [Fact]
    public void Der_Sitzungsknopf_ist_auf_breiten_Schirmen_kein_Streifen()
    {
        // Zwei Angaben, die auf einem Handyschirm zusammen richtig sind: Der zweitrangige
        // Knopf nimmt, was neben dem anderen uebrig bleibt, und sein Text beginnt links.
        // Das macht ihn breit genug zum Tippen und reiht ihn wie einen Listeneintrag.
        //
        // Auf einem breiten Schirm wurde daraus ein sechshundertsiebenundsechzig Punkte
        // breiter Kasten mit einem Wort am linken Rand. Der sieht aus wie ein Eingabefeld.
        // „Benutzer wechseln“ und „Passwort aendern“ standen so da, und es fiel keiner
        // Messung auf: Es ragte nichts hinaus, nichts ueberlappte, der Schirm stand still.
        // Gesehen hat es erst ein Blick.
        //
        // Geprueft wird die Paarung in beide Richtungen. Ohne die Grundregel waere der
        // Block fuer breite Schirme ohne Wirkung; ohne den Block kommt der Streifen zurueck.
        // Und beide Angaben gehoeren zusammen zurueckgenommen: Ein schmaler Knopf mit
        // linksbuendigem Text sieht schief aus, weil seine Polsterung rechts dann breiter
        // ist als links.
        const string Blatt = "app.css";

        var grundSekundaer = Rumpf(Blatt, ".session-actions .btn-secondary");
        var grundKnopf = Rumpf(Blatt, ".session-actions .btn");

        Assert.True(Regex.IsMatch(grundSekundaer, @"flex\s*:\s*1\b"),
            "Der zweitrangige Knopf streckt sich nicht mehr. Dann ist er auf einem Handyschirm "
            + "schmaler als noetig — und der Block fuer breite Schirme nimmt etwas zurueck, was "
            + "gar nicht mehr passiert, und gehoert mit weg.");

        Assert.True(Regex.IsMatch(grundKnopf, @"justify-content\s*:\s*flex-start"),
            "Der Text steht nicht mehr links. Dann ist die Zentrierung im Block fuer breite "
            + "Schirme ohne Wirkung und gehoert mit weg.");

        // Nur Bloecke, deren Grenze ueberhaupt erreicht wird. Eine Untergrenze darf hier
        // nicht groesser sein als die zweite, die das Haus benutzt — ein Block, der erst bei
        // einer Breite greift, die kaum ein Schirm hat, nimmt nichts zurueck und sieht in
        // einer Pruefung trotzdem aus wie eine Behebung. Genau so ist diese Lage beim Eichen
        // zunaechst gruen geblieben.
        const int Erreichbar = 1200;

        var breit = RegelnMitUntergrenze(Blatt)
            .Where(r => r.Selektor.StartsWith(".session-actions") && r.Grenze <= Erreichbar)
            .ToList();

        var zurueck = breit.Where(r => r.Selektor == ".session-actions .btn-secondary").ToList();
        Assert.True(zurueck.Count > 0,
            "Kein Block mit Untergrenze nimmt die Streckung zurueck. Auf einem breiten Schirm "
            + "steht dann wieder ein Streifen statt eines Knopfes.");
        Assert.True(zurueck.Any(r => Regex.IsMatch(r.Koerper, @"flex\s*:\s*0\b")),
            "Die Streckung wird nicht wirklich zurueckgenommen: "
            + string.Join(" | ", zurueck.Select(r => r.Koerper.Trim())));

        var mitte = breit.Where(r => r.Selektor == ".session-actions .btn").ToList();
        Assert.True(mitte.Any(r => Regex.IsMatch(r.Koerper, @"justify-content\s*:\s*center")),
            "Der Text bleibt auf breiten Schirmen links. An einem Knopf, der dann nur noch so "
            + "breit ist wie sein Wort, sieht das schief aus — rechts mehr Luft als links.");

        // Und die Masken der Anmeldung: Dort ist der breite Hauptknopf mit Absicht breit, er
        // traegt die eine Handlung des Schirms. Sein Text gehoert trotzdem in die Mitte.
        Assert.False(Regex.IsMatch(Rumpf(Blatt, ".auth-actions .btn"),
                @"justify-content\s*:\s*flex-start"),
            "Der Hauptknopf der Anmeldemasken hat seinen Text wieder links. Er ist dort "
            + "vierhundert Punkte breit und liest sich mit einem Wort am Rand als Eingabefeld. "
            + "Keiner dieser Knoepfe traegt ein Zeichen, fuer das links richtig waere.");
    }

    [Fact]
    public void Die_vierte_Spalte_kommt_erst_wenn_die_Liste_sie_traegt()
    {
        // Der Kontenschirm legt ab einer Breite eine vierte Spalte fuer die Buchungsdetails
        // daneben. Die kostet Platz, und zwar der Buchungsliste. Lange stand die Grenze bei
        // 1600 Bildpunkten, und dort ging die eigene Rechnung nicht auf: Der Liste blieben
        // 440, ihre Zeile braucht 508. Einen Bildpunkt darunter hatte sie noch 740 gehabt —
        // die vierte Spalte nahm mehr, als die Liste dazugewann.
        //
        // Zu sehen war das nicht als schiefe Seite. Die Liste rollt waagrecht fuer sich,
        // verschluckte den Ueberlauf also und schob dafuer die Betragsspalte aus dem Bild:
        // Auf einem 1600er Schirm stand jede Buchung ohne ihren Betrag. Ein 1500er zeigte
        // alles. Eine Messung des Seitenueberlaufs sah davon nichts.
        //
        // Darum rechnet diese Pruefung nach, was der Kommentar ueber der Regel behauptet:
        // Am Umbruchpunkt muss der Liste bleiben, was ihre Zeile braucht. Alle Zahlen kommen
        // aus dem Blatt, keine steht hier doppelt — wer eine davon aendert, rechnet hier mit.
        const string Blatt = "app.css";

        // Der Block, der die vierte Spalte einschaltet.
        var vierte = RegelnMitUntergrenze(Blatt)
            .Where(r => r.Selektor == ".tx-detail" && Regex.IsMatch(r.Koerper, @"display\s*:\s*flex"))
            .ToList();

        Assert.True(vierte.Count == 1,
            $"Die vierte Spalte wird nicht in genau einem Block mit Untergrenze eingeschaltet "
            + $"({vierte.Count}). Dann weiss diese Pruefung nicht, welche Breite sie nachrechnen soll.");

        var grenze = vierte[0].Grenze;

        // Was die Seitenleiste nimmt, bevor der Inhalt ueberhaupt anfaengt. Die breiteste
        // ihrer Fassungen: Sie waechst mit dem Schirm, und am Umbruchpunkt gilt die groesste.
        var leiste = RegelnMitUntergrenze(Blatt)
            .Where(r => r.Selektor == ".sidenav" && r.Grenze <= grenze)
            .Select(r => Regex.Match(r.Koerper, @"width\s*:\s*(\d+)px"))
            .Where(m => m.Success)
            .Select(m => int.Parse(m.Groups[1].Value))
            .DefaultIfEmpty(0)
            .Max();

        Assert.True(leiste > 0,
            "Keine feste Breite fuer die Seitenleiste gefunden. Ohne sie ist nicht zu sagen, "
            + "wie viel vom Fenster beim Inhalt ankommt.");

        // Die festen Spalten neben der Liste. Ueber alle Fassungen die breiteste: Wenn eine
        // davon so viel nimmt, muss der Platz dafuer reichen.
        var aufteilungen = AlleSpaltenangaben(Blatt, ".ledger").ToList();

        Assert.True(aufteilungen.Count > 0,
            "Keine Aufteilung fuer den Kontenschirm gefunden. Dann steht die Detailspalte ohne "
            + "Platz da und diese Pruefung hat nichts nachzurechnen.");

        var nachbarn = aufteilungen.Max(FesteBreite);

        Assert.True(nachbarn > 0,
            $"Die Spalten neben der Liste messen null ({string.Join(" | ", aufteilungen)}). Das "
            + "stimmt nicht — und eine Rechnung mit null auf dieser Seite geht immer auf.");

        // Was die Buchungszeile braucht: die Auswahlspalte, die festen Spalten der Zeile,
        // ihre Polsterung und ein lesbarer Rest fuer den Empfaengernamen. Auch hier jeweils
        // die breiteste Fassung — die Grundregel der Zeile ist uebrigens gar kein Raster und
        // traegt keine Spalten; wer hier die erste Regel naehme, bekaeme eine Null.
        var auswahl = AlleSpaltenangaben(Blatt, ".tx-line").Select(FesteBreite).DefaultIfEmpty(0).Max();
        var zeile = AlleSpaltenangaben(Blatt, ".tx-row")
            .Concat(AlleSpaltenangaben(Blatt, ".ledger-list .tx-row"))
            .Select(FesteBreite).DefaultIfEmpty(0).Max();
        var polster = PolsterungMitSpalten(Blatt, ".tx-row");

        Assert.True(auswahl > 0 && zeile > 0 && polster > 0,
            $"Die Buchungszeile misst null (Auswahl {auswahl}, Spalten {zeile}, Polsterung "
            + $"{polster}). Dann rechnet diese Pruefung mit nichts und geht immer auf. Die "
            + "Polsterung faellt dabei am wenigsten ins Gewicht und wuerde ohne diese Zeile "
            + "unbemerkt wegfallen — gerade darum steht sie hier mit drin.");

        // Die 160 sind kein frei gegriffener Wert: Genau so breit war die Untergrenze, die
        // frueher in der Spaltenangabe stand. Sie ist dort falsch — eine Untergrenze schiebt
        // im Zweifel den Betrag aus dem Bild, statt den Namen zu kuerzen. Als Mass dafuer,
        // ab wann eine Namensspalte sich lohnt, taugt die Zahl aber weiter.
        const int Lesbar = 160;

        var braucht = auswahl + zeile + polster + Lesbar;
        var noetig = leiste + nachbarn + braucht;

        Assert.True(grenze >= noetig,
            $"Die vierte Spalte kommt ab {grenze} Bildpunkten, traegt sich aber erst ab {noetig}. "
            + $"Seitenleiste {leiste} plus die Spalten daneben {nachbarn} plus die Buchungszeile "
            + $"{braucht} (Auswahl {auswahl}, Spalten {zeile}, Polsterung {polster}, Name {Lesbar}). "
            + "Dazwischen rollt die Liste waagrecht und der Betrag steht ausserhalb des Bildes — "
            + "ohne dass die Seite selbst schief stuende. Entweder die Grenze hoeher oder die "
            + "Spalten daneben schmaler.");

        // Und die zweite Haelfte: Keine wachsende Spalte der Buchungszeile darf auf einer
        // Breite beharren. Es gibt zwei Arten, auf denen sie es tut, und beide sehen im Blatt
        // harmlos aus:
        //
        //   `minmax(160px, 2fr)` — eine ausgeschriebene Untergrenze. Gut gemeint als Schutz
        //   fuer den Empfaengernamen, in Wirklichkeit das, was den Betrag hinausschiebt.
        //
        //   `1fr` allein — in Wahrheit `minmax(auto, 1fr)`, und dieses `auto` ist die
        //   Mindestbreite des Inhalts. Dieselbe Wirkung, nur unsichtbar. Genau diese Form
        //   stand in `.tx-line` und machte die Zeile breiter als ihre eigene Spalte.
        //
        // Richtig ist beide Male `minmax(0, …)`: Die Spalte darf schrumpfen, der Name kuerzt
        // mit drei Punkten, und was rechts steht, bleibt im Bild.
        // Eine Selbstprobe davor, und zwar notwendig: Im richtigen Zustand findet der Griff
        // nichts, und "nichts gefunden" sieht genauso aus wie "kann nichts finden". Ohne diese
        // drei Zeilen bliebe die Pruefung gruen, wenn jemand den Griff lahmlegt — gemessen,
        // nicht vermutet.
        Assert.True(BeharrtAufBreite("118px minmax(160px, 2fr) 110px"),
            "Der Messgriff erkennt eine ausgeschriebene Untergrenze nicht mehr. Dann faellt der "
            + "Rest dieser Pruefung in sich zusammen, ohne rot zu werden.");
        Assert.True(BeharrtAufBreite("28px 1fr"),
            "Der Messgriff erkennt ein blosses `1fr` nicht mehr — die unsichtbare Gestalt "
            + "derselben Sache. Genau die stand in der Zeile, als der Betrag aus dem Bild fiel.");
        Assert.False(BeharrtAufBreite("28px minmax(0, 1fr)"),
            "Der Messgriff haelt die richtige Form fuer falsch. Dann ist diese Pruefung nicht "
            + "mehr zu erfuellen, egal was im Blatt steht.");

        var beharrend = AlleSpaltenangaben(Blatt, ".tx-row")
            .Concat(AlleSpaltenangaben(Blatt, ".ledger-list .tx-row"))
            .Concat(AlleSpaltenangaben(Blatt, ".tx-line"))
            .Where(a => BeharrtAufBreite(a))
            .ToList();

        Assert.True(beharrend.Count == 0,
            "Eine wachsende Spalte der Buchungszeile beharrt wieder auf einer Breite: "
            + string.Join(" | ", beharrend)
            + ". Entweder als ausgeschriebene Untergrenze in `minmax(120px, …)` oder als "
            + "blosses `1fr`, das in Wahrheit `minmax(auto, 1fr)` ist. Wo es eng wird, nimmt "
            + "der Name lieber drei Punkte, als den Betrag aus dem Bild zu schieben. Auf einem "
            + "Schirm, der Geld zeigt, ist die Zahl das Wichtigere.");
    }

    /// <summary>
    /// Ob eine Spaltenangabe eine wachsende Spalte enthaelt, die auf einer Breite beharrt —
    /// sei es als ausgeschriebene Untergrenze (`minmax(160px, 2fr)`) oder als blosses `1fr`,
    /// das dasselbe auf unsichtbare Weise tut.
    /// </summary>
    private static bool BeharrtAufBreite(string angabe)
    {
        // Die Null ausgenommen: `minmax(0, 2fr)` ist genau die richtige Form. Jede andere
        // Zahl an dieser Stelle ist eine Untergrenze, auch `minmax(1px, …)`.
        if (Regex.IsMatch(angabe, @"minmax\(\s*(?!0\s*[,)])\d")) { return true; }

        var ohneMinmax = Regex.Replace(angabe, @"minmax\([^)]*\)", " ");
        return Regex.IsMatch(ohneMinmax, @"[\d.]+fr\b");
    }

    /// <summary>Jede Spaltenangabe zu einem Selektor, ueber alle Bloecke hinweg.</summary>
    private static IEnumerable<string> AlleSpaltenangaben(string blatt, string selektor)
    {
        var text = Regex.Replace(Lies(blatt), @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        foreach (Match m in Regex.Matches(
            text, @"(?m)^\s*" + Regex.Escape(selektor) + @"\s*\{([^}]*)\}"))
        {
            var a = Spaltenangabe(m.Groups[1].Value);
            if (!string.IsNullOrEmpty(a)) { yield return a; }
        }
    }

    /// <summary>
    /// Die seitliche Polsterung der Regel, die auch Spalten angibt. Die Zeile hat mehrere
    /// Fassungen, und nur die mit Spalten ist die, um deren Platz es hier geht.
    /// </summary>
    private static int PolsterungMitSpalten(string blatt, string selektor)
    {
        var text = Regex.Replace(Lies(blatt), @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        foreach (Match m in Regex.Matches(
            text, @"(?m)^\s*" + Regex.Escape(selektor) + @"\s*\{([^}]*)\}"))
        {
            if (!string.IsNullOrEmpty(Spaltenangabe(m.Groups[1].Value)))
            {
                return Polsterung(m.Groups[1].Value);
            }
        }

        return 0;
    }

    /// <summary>Linke und rechte Polsterung einer Regel zusammen, in Bildpunkten.</summary>
    private static int Polsterung(string koerper)
    {
        var m = Regex.Match(koerper, @"padding\s*:\s*([^;}]+)");
        if (!m.Success) { return 0; }

        var teile = Regex.Matches(m.Groups[1].Value.Trim(), @"(\d+)px|\b0\b")
            .Select(x => x.Groups[1].Success ? int.Parse(x.Groups[1].Value) : 0)
            .ToArray();

        return teile.Length switch
        {
            1 => teile[0] * 2,
            2 or 3 => teile[1] * 2,
            >= 4 => teile[1] + teile[3],
            _ => 0,
        };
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

    /// <summary>
    /// Die Verwendungszeile der Dokumenttypen zerfaellt auf schmalen Schirmen nicht.
    /// </summary>
    /// <remarks>
    /// <para><b>Was dastand.</b> Am 02.01.2027 bei 375 Bildpunkten gemessen: In jeder Zeile
    /// der Typenliste stand die Zahl, daneben das Bereichskaestchen und erst auf der naechsten
    /// Zeile das Wort dazu. Eine Angabe, in drei Teile zerlegt und von einem Kaestchen
    /// unterbrochen.</para>
    /// <para><b>Woran es lag.</b> Nicht am Umbruch, sondern an der Grundbreite. Die Spalte
    /// mit Name und Verwendung stand auf <c>flex: 1</c>, und das heisst <c>flex: 1 1 0</c>:
    /// Sie meldet als eigenen Bedarf null an und bekommt nur, was die Nachbarn uebrig lassen.
    /// Von 323 Bildpunkten Zeileninhalt nahmen die drei beschrifteten Knoepfe 209 und das
    /// Kaestchen 86 -- der Spalte blieben sieben. Weil nichts fehlte, schrumpfte auch nichts:
    /// Der Browser sah eine Zeile, die aufgeht, und die Spalte hatte ihren Bedarf ja mit null
    /// angegeben.</para>
    /// <para><b>Warum es drei Behauptungen sind.</b> Die Grundbreite schafft Platz, sagt aber
    /// nicht, dass eine Angabe zusammenbleibt -- sie war am laengsten Text von heute nur vier
    /// Bildpunkte entfernt. Das sagt <c>clipped</c> am Element. Und beides zusammen legt den
    /// Namen erst frei, der vorher unter dem Kaestchen lag: ohne eine Umbruchregel laeuft ein
    /// langes Wort aus seiner Spalte heraus, ohne dass die Seite dabei rollt.</para>
    /// </remarks>
    [Fact]
    public void Die_Verwendung_einer_Typenzeile_bleibt_auf_einer_Zeile()
    {
        const string Blatt = "app.css";

        // Erstens: Die Spalte fordert eine Grundbreite, statt von Resten zu leben.
        var spalte = Grundbreite(Rumpf(Blatt, ".import-row.plain > .stack"));
        Assert.True(spalte is { Length: > 0 },
            "Die Namensspalte der schlichten Zeile nennt keine Grundbreite. `flex: 1` ist "
            + "`flex: 1 1 0`: Die Spalte meldet null Bedarf an und bekommt nur, was Kaestchen "
            + "und Knoepfe uebrig lassen -- am Telefon ist das nichts. Name und Verwendung "
            + "brechen dann mitten in der Angabe um.");
        Assert.False(Regex.IsMatch(spalte!, @"^0(px|%|em|rem)?$"),
            $"Die Grundbreite der Namensspalte ist null ({spalte}) und damit keine.");

        // Dieselbe Gestalt traegt `.work-row`, und von dort stammt das Mass. Wer die eine
        // Zeile auf Reste zurueckstellt, soll auch hier aufgefallen sein.
        var vorbild = Grundbreite(Rumpf(Blatt, ".work-row > .work-main"));
        Assert.False(vorbild is null || Regex.IsMatch(vorbild, @"^0(px|%|em|rem)?$"),
            $"Die Textspalte der Vorgangszeile nennt keine Grundbreite mehr ({vorbild}). Sie "
            + "ist das Vorbild der Regel darueber; faellt sie, steht die andere allein da.");

        // Zweitens: Der Name bleibt in seiner Spalte. Entweder er bricht mitten im Wort,
        // oder er endet mit drei Punkten -- das Haus kennt beide Formen. Keine von beiden
        // heisst: Er laeuft hinaus und liegt unter dem Kaestchen, und zwar lautlos, denn
        // sein eigener Kasten bleibt schmal und die Seite rollt nicht.
        var bricht = Regex.IsMatch(
            Lies(Blatt),
            @"(?s)(^|,)[^{}]*\.import-row-payee\s*[,{][^{}]*\{[^}]*overflow-wrap\s*:\s*(break-word|anywhere)",
            RegexOptions.Multiline);
        var kuerzt = Regex.IsMatch(Rumpf(Blatt, ".import-row-payee"), @"text-overflow\s*:\s*ellipsis");
        Assert.True(bricht || kuerzt,
            "Der Name einer schlichten Zeile hat keine Regel gegen ein zu langes Wort. Ohne "
            + "sie ragt er aus seiner Spalte und liegt unter dem Bereichskaestchen -- gemessen "
            + "bis zu 126 Bildpunkte weit, ohne dass die Seite seitlich rollt. Entweder "
            + "`overflow-wrap: break-word` wie bei den anderen Namen dieses Hauses, oder die "
            + "drei Zeilen von `.doc-name`.");

        // Drittens: Die Verwendung ist als einzeilig ausgewiesen -- und `clipped` haelt das
        // auch. Eine Grundbreite, die heute reicht, ist keine Zusage fuer morgen.
        Assert.Matches(@"white-space\s*:\s*nowrap", Rumpf(Blatt, ".meta.clipped"));

        var seite = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "Bildschirme", "Pages", "DocumentTypes.razor"));
        var ohneKommentar = Regex.Replace(seite, @"@\*.*?\*@", string.Empty, RegexOptions.Singleline);

        var verwendung = Regex.Match(ohneKommentar, @"<span class=""([^""]*)"">@Usage\(");
        Assert.True(verwendung.Success,
            "Die Verwendung steht nicht mehr in einem span mit fester Klassenliste. Dann "
            + "prueft diese Zusage nichts mehr und muss nachgezogen werden.");
        Assert.Contains(
            "clipped",
            verwendung.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>
    /// Die Grundbreite einer Flex-Angabe, aus <c>flex-basis</c> oder aus der Kurzform.
    /// </summary>
    /// <remarks>
    /// Die Kurzform mit einer einzigen Zahl (<c>flex: 1</c>) hat laut Norm die Grundbreite
    /// <c>0%</c> -- und genau das ist der Fall, um den es hier geht. Er darf deshalb nicht
    /// als "keine Angabe" durchgehen, sondern muss als Null zurueckkommen.
    /// </remarks>
    private static string? Grundbreite(string koerper)
    {
        var eigen = Regex.Match(koerper, @"(?m)^\s*flex-basis\s*:\s*([^;}]+)");
        if (eigen.Success) { return eigen.Groups[1].Value.Trim(); }

        var kurz = Regex.Match(koerper, @"(?m)^\s*flex\s*:\s*([^;}]+)");
        if (!kurz.Success) { return null; }

        var teile = kurz.Groups[1].Value.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return teile.Length switch
        {
            1 => Regex.IsMatch(teile[0], @"^[\d.]+$") ? "0%" : teile[0],
            2 => Regex.IsMatch(teile[1], @"^[\d.]+$") ? "0%" : teile[1],
            _ => teile[2],
        };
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
    /// <summary>
    /// Alle Regeln aus Bloecken mit einer Untergrenze, samt dieser Grenze. Das Gegenstueck
    /// zu <see cref="RegelnMitObergrenze"/>: Dort geht es um schmale Schirme, hier um breite.
    /// </summary>
    private static IEnumerable<(int Grenze, string Selektor, string Koerper)> RegelnMitUntergrenze(string blatt)
    {
        var text = Regex.Replace(Lies(blatt), @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
        foreach (Match kopf in Regex.Matches(text, @"@media[^{]*min-width:\s*(\d+)px[^{]*\{"))
        {
            var grenze = int.Parse(kopf.Groups[1].Value);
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
                yield return (grenze, regel.Groups[1].Value.Trim(), regel.Groups[2].Value);
            }
        }
    }

    /// <summary>
    /// Die Summe der festen Breiten einer Spaltenangabe, in Bildpunkten. Was mit `fr` oder
    /// `minmax(0, …)` angegeben ist, zaehlt null: Es darf schrumpfen und belegt im engsten
    /// Fall nichts. Eine Untergrenze in `minmax(120px, …)` zaehlt dagegen voll — genau das
    /// ist der Platz, den so eine Spalte nicht hergibt.
    /// </summary>
    /// <summary>
    /// Die fr-Anteile einer Spaltenangabe, der Reihe nach. Ein minmax zaehlt mit seiner
    /// Obergrenze — die entscheidet, wie der uebrige Platz verteilt wird.
    /// </summary>
    private static List<double> Anteile(string angabe)
    {
        var ohne = Regex.Replace(angabe, @"minmax\(\s*[^,]+,\s*([^)]+)\)", "$1");
        return Regex.Matches(ohne, @"([\d.]*)fr\b")
            .Select(m => m.Groups[1].Value.Length == 0
                ? 1.0
                : double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))
            .ToList();
    }

    private static int FesteBreite(string angabe)
    {
        var summe = 0;
        var rest = angabe;

        foreach (Match m in Regex.Matches(angabe, @"minmax\(\s*([^,]+),[^)]*\)"))
        {
            var unten = m.Groups[1].Value.Trim();
            var z = Regex.Match(unten, @"^(\d+)px$");
            if (z.Success) { summe += int.Parse(z.Groups[1].Value); }
            rest = rest.Replace(m.Value, " ");
        }

        var w = Regex.Match(rest, @"^repeat\(\s*(\d+)\s*,\s*(\d+)px\s*\)");
        if (w.Success) { return summe + (int.Parse(w.Groups[1].Value) * int.Parse(w.Groups[2].Value)); }

        foreach (Match m in Regex.Matches(rest, @"(?<![\w(])(\d+)px"))
        {
            summe += int.Parse(m.Groups[1].Value);
        }

        return summe;
    }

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
