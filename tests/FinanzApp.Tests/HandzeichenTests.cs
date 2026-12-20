using System.Text.RegularExpressions;
using System.Xml.Linq;
using FinanzApp.Client.Navigation;

namespace FinanzApp.Tests;

/// <summary>
/// Die Sinnbilder der Handlungen: jedes benutzte ist gezeichnet, und keines schweigt.
/// </summary>
/// <remarks>
/// <para><b>Der Fehler, der hier droht, macht keinen Lärm.</b> <c>ActionIcon</c> gibt nichts
/// aus, wenn es den Namen nicht kennt. Ein Tippfehler in <c>Name="ablegn"</c> baut sauber,
/// prüft sauber, und am Schirm fehlt stumm ein Zeichen — bei einem Knopf, den man nur selten
/// sieht, womöglich für immer.</para>
/// <para>Darum sucht die erste Prüfung die Namen im Quelltext der Schirme <i>selbst</i>,
/// statt eine Liste zu führen, die ich pflegen müsste. Was gefunden wird, muss gezeichnet
/// sein; was gezeichnet ist, muss irgendwo stehen.</para>
/// </remarks>
public sealed class HandzeichenTests
{
    private static readonly string Wurzel = Path.Combine(AppContext.BaseDirectory, "Bildschirme");

    /// <summary>Alle Namen, die irgendein Schirm an <c>ActionIcon</c> übergibt.</summary>
    private static IReadOnlyList<(string Name, string Datei)> BenutzteNamen()
    {
        var gefunden = new List<(string, string)>();

        foreach (var datei in Directory.GetFiles(Wurzel, "*.razor", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(datei);

            // Jeder Aufruf, vom Namen bis zum schliessenden Zeichen. Aus ihm alle Woerter
            // in Anfuehrungszeichen: beim festen Fall ist das der Name, beim bedingten sind
            // es beide Zweige -- und beide erscheinen am Schirm, nur nie zugleich.
            //
            // Erst stand hier ein Muster, das den Ausdruck zwischen Klammern suchte. Es
            // brach an der ersten inneren Klammer ab, und damit war „ablegen" fuer die
            // Suche unsichtbar. Gefunden hat das die Gegenrichtung: eine Zeichnung, die
            // angeblich niemand ruft, obwohl der Hauptschalter sie traegt.
            foreach (Match aufruf in Regex.Matches(text, "<ActionIcon.*?/>", RegexOptions.Singleline))
            {
                foreach (Match wort in Regex.Matches(aufruf.Value, "\"([a-z]+)\""))
                {
                    gefunden.Add((wort.Groups[1].Value, Path.GetFileName(datei)));
                }
            }
        }

        return gefunden;
    }

    public static TheoryData<string, string> JedesHandzeichen()
    {
        var daten = new TheoryData<string, string>();

        foreach (var (begriff, zeichnung) in ActionIcons.Alle)
        {
            daten.Add(begriff, zeichnung);
        }

        return daten;
    }

    /// <summary>Jeder benutzte Name ist gezeichnet.</summary>
    /// <remarks>
    /// Die Prüfung sagt auch, wie viele Namen sie gefunden hat. Eine Suche, die keinen
    /// findet, hat nichts zu beanstanden und sähe aus wie eine, die alles geprüft hat —
    /// derselbe Fehllauf, der schon einmal einen ungeprüften Bestand vollständig geprüft
    /// aussehen ließ.
    /// </remarks>
    [Fact]
    public void Jeder_benutzte_Name_ist_gezeichnet()
    {
        var benutzt = BenutzteNamen();

        Assert.True(benutzt.Count >= 10,
            $"Nur {benutzt.Count} Zeichen an den Schirmen gefunden — die Suche greift zu kurz.");

        var blind = benutzt
            .Where(b => ActionIcons.Fuer(b.Name) is null)
            .Select(b => $"{b.Datei} ruft „{b.Name}“ — dazu gibt es keine Zeichnung.")
            .Distinct()
            .ToList();

        Assert.Empty(blind);
    }

    /// <summary>Keine Zeichnung liegt herum, die kein Schirm benutzt.</summary>
    /// <remarks>
    /// Die Gegenrichtung. Eine Zeichnung ohne Leser ist kein Schaden am Schirm, aber sie
    /// ist Quelltext, den niemand mehr prüft und den der Nächste für benutzt hält.
    /// </remarks>
    [Fact]
    public void Keine_Zeichnung_ohne_Leser()
    {
        var benutzt = BenutzteNamen().Select(b => b.Name).ToHashSet(StringComparer.Ordinal);

        var ungelesen = ActionIcons.Alle.Keys
            .Where(k => !benutzt.Contains(k))
            .ToList();

        Assert.True(ungelesen.Count == 0,
            $"Gezeichnet, aber von keinem Schirm gerufen: {string.Join(", ", ungelesen)}.");
    }

    /// <summary>Kein Handzeichen nennt eine Farbe.</summary>
    /// <remarks>
    /// Dieselbe Eigenschaft wie bei den Bereichen: Weil keine Zeichnung eine Farbe nennt,
    /// erbt jede die der Schrift daneben und wechselt den einstellbaren Farbton mit.
    /// </remarks>
    [Theory]
    [MemberData(nameof(JedesHandzeichen))]
    public void Kein_Handzeichen_nennt_eine_Farbe(string begriff, string zeichnung)
    {
        foreach (var verboten in new[] { "fill=", "stroke=", "style=", "color", "#" })
        {
            Assert.False(zeichnung.Contains(verboten, StringComparison.OrdinalIgnoreCase),
                $"{begriff} nennt „{verboten}“ — damit folgt es der Schrift nicht mehr.");
        }
    }

    /// <summary>Jede Zeichnung ist wohlgeformt und besteht nur aus Strich und Kreis.</summary>
    /// <remarks>
    /// Sie wird als rohe Auszeichnung eingesetzt. Eine zerrissene zerreißt die Seite, ohne
    /// dass der Bau etwas meldete.
    /// </remarks>
    [Theory]
    [MemberData(nameof(JedesHandzeichen))]
    public void Jede_Zeichnung_ist_wohlgeformt(string begriff, string zeichnung)
    {
        var teile = XDocument.Parse($"<svg>{zeichnung}</svg>").Root!.Elements().ToArray();

        Assert.True(teile.Length > 0, $"{begriff} ist leer.");

        foreach (var teil in teile)
        {
            Assert.True(teil.Name.LocalName is "path" or "circle",
                $"{begriff} enthält „{teil.Name.LocalName}“.");
        }
    }

    /// <summary>Jeder Kreis liegt ganz im Raster.</summary>
    [Theory]
    [MemberData(nameof(JedesHandzeichen))]
    public void Jeder_Kreis_liegt_im_Raster(string begriff, string zeichnung)
    {
        foreach (var kreis in XDocument.Parse($"<svg>{zeichnung}</svg>")
                     .Root!.Elements().Where(e => e.Name.LocalName == "circle"))
        {
            double Wert(string name) => double.Parse(kreis.Attribute(name)!.Value,
                System.Globalization.CultureInfo.InvariantCulture);

            var (x, y, r) = (Wert("cx"), Wert("cy"), Wert("r"));

            Assert.True(x - r >= 0 && y - r >= 0 && x + r <= 24 && y + r <= 24,
                $"{begriff}: Kreis um ({x}|{y}) mit Radius {r} ragt aus dem Raster.");
        }
    }

    /// <summary>Ein Zustand steht nicht in der Reihe der Knöpfe.</summary>
    /// <remarks>
    /// <para><b>Was hier schiefging.</b> Die Zustandszeile trägt Zeichen und Wort, waagerecht,
    /// im selben Abstand wie ein Knopf — nur grau. Im Fuß des Prüfschirms reihte sie sich
    /// damit zwischen „Ablegen und Vorgang" und „Werte lesen" ein und sah aus wie ein Knopf,
    /// auf den man gerade nicht drücken darf. „Ohne Objekt" ist aber kein Schalter.</para>
    /// <para><b>Was diese Prüfung ist und was nicht.</b> Sie liest einen Wert aus dem
    /// Stilblatt und beweist damit nichts über das Aussehen — das sieht nur das Auge, und
    /// nur dieses hat den Fehler gefunden. Sie hält fest, was danach entschieden wurde,
    /// damit es nicht beim nächsten Umbau still zurückfällt.</para>
    /// <para>Die erste Fassung gab der Zeile nur die volle Breite. Das zerriss die Reihe an
    /// ihrer Stelle im Quelltext, und die halben Knöpfe rutschten unter den Rand — darum
    /// gehört beides geprüft: eigene Zeile <i>und</i> nach vorn gezogen.</para>
    /// </remarks>
    [Fact]
    public void Ein_Zustand_steht_nicht_in_der_Knopfreihe()
    {
        var stilblatt = File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Stilblaetter", "app.css"));

        var anfang = stilblatt.IndexOf(".triage-foot .state-line", StringComparison.Ordinal);
        Assert.True(anfang >= 0, "Die Regel für die Zustandszeile im Fuß gibt es nicht mehr.");

        var block = stilblatt[anfang..stilblatt.IndexOf('}', anfang)];

        Assert.Contains("flex-basis: 100%", block, StringComparison.Ordinal);
        Assert.Contains("order: -1", block, StringComparison.Ordinal);
    }

    /// <summary>
    /// Jede Klasse, die ein Handzeichen traegt, hat auch eine Regel im Stilblatt.
    /// </summary>
    /// <remarks>
    /// Ein Zeichen ohne Groessenregel ist 1,15em gross -- so gross wie der Text daneben.
    /// Auf einer leeren Flaeche oder in einer Ablegeflaeche soll es gross sein, und das
    /// steht nur im Stilblatt. Wird dort umbenannt, bleibt das Zeichen stehen und
    /// schrumpft still: nichts bricht, nichts meldet sich, es sieht nur falsch aus.
    ///
    /// Gesucht wird wie in den Einleseproben eine Zeile, die den Namen traegt und mit
    /// <c>{</c> oder <c>,</c> endet -- also ein Selektor und kein Kommentar.
    /// </remarks>
    [Theory]
    [InlineData("actionicon")]
    [InlineData("with-icon")]
    [InlineData("state-line")]
    [InlineData("empty-area-icon")]
    [InlineData("empty-area-title")]
    [InlineData("dropzone-sign")]
    [InlineData("btn-sign")]
    public void Jede_Traegerklasse_hat_eine_Regel(string klasse)
    {
        var stilblatt = File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Stilblaetter", "app.css"));

        var male = System.Text.RegularExpressions.Regex.Matches(
            stilblatt,
            $@"(?m)^[^/\n]*\.{System.Text.RegularExpressions.Regex.Escape(klasse)}(?![-\w])[^\n]*[{{,]\s*$")
            .Count;

        Assert.True(male >= 1, $".{klasse} steht nirgends als Regel im Stilblatt.");
    }

    /// <summary>
    /// Jede leere Flaeche traegt ein Zeichen und einen Titel, und keinen Absatz.
    /// </summary>
    /// <remarks>
    /// Eine leere Flaeche ist der einzige Ort im Haus, den niemand beim Nachmessen sieht:
    /// Solange Bestand da ist, rendert sie nicht. Zweiundzwanzig von ihnen trugen deshalb
    /// jahrelang einen Absatz, ohne dass es jemandem auffiel -- gefunden wurden sie erst
    /// beim Durchzaehlen des Quelltextes, nicht am Bildschirm.
    ///
    /// Darum steht die Form hier und nicht nur in der Gewohnheit: Zeichen, Titel, fertig.
    /// Ein Resttext darf bleiben, wo er einen Fehler nennt oder sagt, woher eine Zahl
    /// kaeme -- aber nie allein.
    /// </remarks>
    [Fact]
    public void Jede_leere_Flaeche_traegt_Zeichen_und_Titel()
    {
        var bloecke = new List<(string Datei, string Block)>();

        foreach (var datei in Directory.EnumerateFiles(Wurzel, "*.razor", SearchOption.AllDirectories))
        {
            var inhalt = File.ReadAllText(datei);
            foreach (System.Text.RegularExpressions.Match treffer in
                     System.Text.RegularExpressions.Regex.Matches(
                         inhalt,
                         "<div class=\"empty-area\">.*?</div>",
                         System.Text.RegularExpressions.RegexOptions.Singleline))
            {
                bloecke.Add((Path.GetFileName(datei), treffer.Value));
            }
        }

        Assert.True(bloecke.Count >= 50, $"Nur {bloecke.Count} leere Flaechen gefunden — der Griff greift nicht mehr.");

        var nackt = bloecke
            .Where(b => !b.Block.Contains("empty-area-icon", StringComparison.Ordinal)
                     || !b.Block.Contains("empty-area-title", StringComparison.Ordinal))
            .Select(b => b.Datei)
            .ToList();

        Assert.True(nackt.Count == 0,
            "Leere Flaeche ohne Zeichen oder Titel in: " + string.Join(", ", nackt));
    }

    /// <summary>In diesem Haus heisst eine leere Flaeche an jeder Stelle gleich.</summary>
    /// <remarks>
    /// <para>Die Probe darueber war ein halbes Jahr lang gruen und uebersah trotzdem
    /// fuenfundzwanzig Flaechen mit Absatz: Sie suchte nach <c>empty-area</c>, und daneben
    /// hiess dieselbe Sache <c>import-nothing</c>, <c>empty-state</c> und
    /// <c>tx-detail-empty</c>. Drei Namen, die kein Griff der Welt mitgefunden haette, weil
    /// niemand wusste, dass es sie gibt.</para>
    /// <para>Gegen diesen Fehler hilft keine laengere Liste, sondern nur die Sperre: Hier
    /// steht nicht, was eine leere Flaeche ist, sondern was sie nicht mehr heissen darf. Der
    /// naechste Name faellt damit beim Hinschreiben auf und nicht ein halbes Jahr spaeter.
    /// Geprueft werden Schirme und Stilblatt, denn eine Regel ohne Traeger ist die Einladung,
    /// den Namen wieder zu benutzen.</para>
    /// </remarks>
    [Theory]
    [InlineData("import-nothing")]
    [InlineData("empty-state")]
    [InlineData("tx-detail-empty")]
    public void Eine_leere_Flaeche_heisst_ueberall_gleich(string abgeschafft)
    {
        var traeger = new List<string>();

        foreach (var datei in Directory.EnumerateFiles(Wurzel, "*.razor", SearchOption.AllDirectories))
        {
            if (File.ReadAllText(datei).Contains(abgeschafft, StringComparison.Ordinal))
            {
                traeger.Add(Path.GetFileName(datei));
            }
        }

        Assert.True(traeger.Count == 0,
            $"„{abgeschafft}“ ist abgeschafft — eine leere Flaeche heisst „empty-area“. Steht noch in: "
            + string.Join(", ", traeger));

        // Im Stilblatt zaehlt nur die Regel, nicht der Kommentar, der die Abschaffung erklaert.
        var stil = File.ReadAllLines(
            Path.Combine(AppContext.BaseDirectory, "Stilblaetter", "app.css"));

        var regeln = stil
            .Select(z => z.Trim())
            .Where(z => z.StartsWith(".", StringComparison.Ordinal))
            .Where(z => z.Contains(abgeschafft, StringComparison.Ordinal))
            .ToList();

        Assert.True(regeln.Count == 0,
            $"Im Stilblatt steht noch eine Regel fuer „{abgeschafft}“: " + string.Join(" / ", regeln));
    }

    /// <summary>Das Bauteil holt die Zeichnung aus dem Satz und erfindet sie nicht.</summary>
    [Fact]
    public void Das_Bauteil_holt_die_Zeichnung_aus_dem_Satz()
    {
        var teil = File.ReadAllText(
            Path.Combine(Wurzel, "Components", "ActionIcon.razor"));

        Assert.Contains("ActionIcons.Fuer(Name)", teil, StringComparison.Ordinal);
        Assert.Contains("aria-hidden=\"true\"", teil, StringComparison.Ordinal);
    }

    /// <summary>
    /// Ein Knopf, der nichts als ein Zeichen trägt, sagt seinen Namen anderswo.
    /// </summary>
    /// <remarks>
    /// <para>Seit die Postfachzeilen ihre Worte abgelegt haben, steht in manchem Knopf
    /// nichts als eine Zeichnung. Wer sie nicht deutet, hat keinen zweiten Anhalt — und
    /// ein Vorleser liest dort „Schaltfläche“ und sonst nichts. Das Zeichen selbst ist
    /// mit <c>aria-hidden</c> stumm gestellt, es kann also nicht einspringen.</para>
    /// <para>Der Mindestfang ist Absicht. Ohne ihn würde ein Muster, das nichts mehr
    /// findet, als „alles in Ordnung“ durchgehen — derselbe Fehlschluss, der bei den
    /// leeren Flächen schon einmal drohte.</para>
    /// </remarks>
    [Fact]
    public void Jeder_Zeichenknopf_sagt_seinen_Namen()
    {
        var gefunden = 0;
        var stumm = new List<string>();

        foreach (var datei in Directory.EnumerateFiles(Wurzel, "*.razor", SearchOption.AllDirectories))
        {
            var inhalt = File.ReadAllText(datei);

            foreach (Match treffer in Regex.Matches(inhalt, "<button\\b.*?</button>", RegexOptions.Singleline))
            {
                var kopf = Oeffner(treffer.Value);

                if (!kopf.Contains("btn-sign", StringComparison.Ordinal))
                {
                    continue;
                }

                gefunden++;

                if (!kopf.Contains("aria-label", StringComparison.Ordinal))
                {
                    stumm.Add(Path.GetFileName(datei));
                }
            }
        }

        Assert.True(gefunden >= 3, $"Nur {gefunden} Zeichenknöpfe gefunden — der Griff greift nicht mehr.");

        Assert.True(stumm.Count == 0,
            "Zeichenknopf ohne aria-label in: " + string.Join(", ", stumm));
    }

    /// <summary>
    /// <c>with-icon</c> steht nie neben einer Klasse, die selbst eine Gestalt setzt.
    /// </summary>
    /// <remarks>
    /// <para><b>Der Fehler ist unsichtbar und faellt nur beim Nachmessen auf.</b>
    /// <c>with-icon</c> ist <c>inline-flex</c> und richtet die Zeichnung mittig zum Wort.
    /// Traegt dasselbe Element noch eine Klasse mit eigenem <c>display</c>, gewinnt die, die
    /// im Stilblatt spaeter steht — gleiche Spezifitaet, letzte Regel zaehlt. Dann faellt die
    /// Zeichnung auf die Grundlinie und laesst darunter die Unterlaenge frei.</para>
    /// <para>Genau so war es bei <c>report-view-drop</c>: gemessen wurden drei Pixel statt
    /// der acht, die in der Regel standen. Das Haus loest es verschachtelt — aussen der
    /// Block, innen ein <c>&lt;span class="with-icon"&gt;</c>.</para>
    /// </remarks>
    [Fact]
    public void Ein_Zeichen_steht_nie_neben_einer_zweiten_Gestalt()
    {
        var gestalt = GestaltKlassen();
        Assert.True(gestalt.Count >= 100,
            $"Nur {gestalt.Count} Gestaltklassen gelesen — der Griff greift nicht mehr.");

        var streit = new List<string>();
        var gesehen = 0;

        foreach (var datei in Directory.EnumerateFiles(Wurzel, "*.razor", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(datei);

            foreach (Match m in Regex.Matches(text, "class=\"([^\"]*\\bwith-icon\\b[^\"]*)\""))
            {
                gesehen++;

                // Was Razor erst zur Laufzeit einsetzt, laesst sich hier nicht pruefen.
                var andere = m.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Where(k => k != "with-icon" && !k.Contains('@', StringComparison.Ordinal));

                foreach (var k in andere.Where(gestalt.ContainsKey))
                {
                    streit.Add($"{Path.GetFileName(datei)}: with-icon neben .{k} ({gestalt[k]})");
                }
            }
        }

        Assert.True(gesehen >= 20, $"Nur {gesehen} Zeichenzeilen gefunden — der Griff greift nicht mehr.");

        Assert.True(streit.Count == 0,
            "Zwei Gestalten an einem Element — die Zeichnung sitzt dann auf der Grundlinie:"
            + Environment.NewLine + string.Join(Environment.NewLine, streit));
    }

    /// <summary>Jede einfache Klasse, die in einem der beiden Blaetter <c>display</c> setzt.</summary>
    /// <remarks>
    /// Gelesen wird in der Ladereihenfolge der Seite, damit der Wert der ist, der am Schirm
    /// gilt. Nur oberste Regeln: Was in <c>@media</c> steht, gilt nicht immer.
    /// </remarks>
    private static IReadOnlyDictionary<string, string> GestaltKlassen()
    {
        var gefunden = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var blatt in new[] { "industry.css", "app.css" })
        {
            var pfad = Path.Combine(AppContext.BaseDirectory, "Stilblaetter", blatt);
            var text = Regex.Replace(File.ReadAllText(pfad), @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);

            foreach (Match regel in Regex.Matches(text, @"(?m)^([^@{}\n][^{}\n]*)\{([^{}]*)\}"))
            {
                var wert = Regex.Match(regel.Groups[2].Value, @"(?m)^\s*display\s*:\s*([^;]+);");
                if (!wert.Success) { continue; }

                foreach (var teil in regel.Groups[1].Value.Split(','))
                {
                    var sel = teil.Trim();
                    if (Regex.IsMatch(sel, "^\\.[a-z0-9-]+$"))
                    {
                        gefunden[sel[1..]] = wert.Groups[1].Value.Trim();
                    }
                }
            }
        }

        return gefunden;
    }

    /// <summary>
    /// Der Bestätigungsschritt heißt überall „Wirklich“ plus das Verb der Anwendung.
    /// </summary>
    /// <remarks>
    /// <para>Bis zum 20.12.2026 sagten die achtzehn Knöpfe mit <c>btn-danger</c> fünf
    /// verschiedene Dinge: „Wirklich löschen“, „Wirklich löschen?“, „Löschen bestätigen“,
    /// „Wirklich entfernen“ und „Buchung wird gelöscht — erneut tippen“. Gleiche Handlung,
    /// seit demselben Tag auch gleiches Aussehen — und trotzdem fünf Wortlaute.</para>
    /// <para><b>Warum nicht „erneut tippen“.</b> Dass ein zweiter Tipp nötig ist, sagt schon
    /// der Knopf: Er hat sich unter dem Finger verändert, vom leisen <c>btn-ghost</c> zum
    /// kräftig umrandeten mit Papierkorb. Der Satz daneben erklärt die Maske, und Erklärung
    /// fliegt raus. Was bleibt, ist die Folge — und die steckt im Verb.</para>
    /// <para><b>Das Verb ist nicht frei gewählt.</b> Es ist dasselbe, das die Anwendung
    /// danach selbst sagt: Wo die Rückmeldung „Kennzahl entfernt“ lautet, heißt der Knopf
    /// „Wirklich entfernen“, nicht „Wirklich löschen“ — auch wenn dahinter ein
    /// <c>Delete…Async</c> steht.</para>
    /// <para>Geprüft wird nur, was ein Bestätigungsschritt ist, also ein Knopf mit einem
    /// dieser Verben. Die beiden Überweisungsknöpfe tragen dieselbe Klasse und sind keiner;
    /// sie heißen weiter „Auftrag erteilen“.</para>
    /// </remarks>
    [Fact]
    public void Ein_Bestaetigungsschritt_heisst_ueberall_gleich()
    {
        string[] verben = ["löschen", "entfernen", "zurücknehmen"];
        var falsch = new List<string>();
        var gesehen = 0;

        foreach (var datei in Directory.EnumerateFiles(Wurzel, "*.razor", SearchOption.AllDirectories))
        {
            var text = Regex.Replace(File.ReadAllText(datei), @"@\*.*?\*@", string.Empty, RegexOptions.Singleline);

            foreach (Match m in Regex.Matches(text, @"<button[^>]*?\bbtn-danger\b.*?</button>", RegexOptions.Singleline))
            {
                // Nur der sichtbare Text: Zeichen, Attribute und Lambda-Pfeile fliegen raus.
                var sichtbar = m.Value[Oeffner(m.Value).Length..];
                sichtbar = Regex.Replace(sichtbar, "<[^>]*>", " ");
                sichtbar = Regex.Replace(sichtbar, @"\s+", " ").Trim();

                if (!verben.Any(v => sichtbar.Contains(v, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                gesehen++;

                if (!sichtbar.StartsWith("Wirklich ", StringComparison.Ordinal))
                {
                    falsch.Add($"  {Path.GetFileName(datei)}: \"{sichtbar}\"");
                }
            }
        }

        Assert.True(gesehen >= 12, $"Nur {gesehen} Bestaetigungsschritte gefunden — der Griff greift nicht mehr.");

        Assert.True(falsch.Count == 0,
            "Ein Bestaetigungsschritt faengt mit \"Wirklich \" an, dann das Verb der Anwendung:"
            + Environment.NewLine + string.Join(Environment.NewLine, falsch));
    }

    /// <summary>Der öffnende Teil eines Elements, bis zu seiner spitzen Klammer.</summary>
    /// <remarks>
    /// Nicht bis zum ersten <c>&gt;</c>: In Razor steht in jedem zweiten Knopf ein
    /// <c>() =&gt;</c>, und davor bricht die naive Suche ab. Gezählt wird darum nur eine
    /// spitze Klammer, der kein Gleichheitszeichen vorausgeht.
    /// </remarks>
    private static string Oeffner(string element)
    {
        for (var i = 1; i < element.Length; i++)
        {
            if (element[i] == '>' && element[i - 1] != '=')
            {
                return element[..(i + 1)];
            }
        }

        return element;
    }
}
