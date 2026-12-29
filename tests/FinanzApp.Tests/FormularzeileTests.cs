using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Ein Formularfeld traegt die Form des Hauses: beschriftete Kaestchen und leise
/// Beschriftungen.
/// </summary>
/// <remarks>
/// <para><b>Woher das kommt.</b> Der Schirm der KI-Anbindung wurde am 23.12.2026 gebaut,
/// bestand zweitausend Pruefungen und sah trotzdem falsch aus. Zwei Gruende, beide erst am
/// Bildschirm zu sehen:</para>
/// <para>Die Kaestchen trugen keine Hausklasse. Ohne sie zeichnet der Browser sein eigenes:
/// dreizehn Pixel statt achtzehn, der blaue Haken des Betriebssystems statt der Akzentfarbe,
/// und die Zeile ohne Mindesthoehe. Vier von fuenf klassenlosen Kaestchen der ganzen
/// Anwendung standen auf diesem einen Schirm.</para>
/// <para>Die Beschriftung des Schluesselfelds trug <c>label-strong</c> — als einzige von
/// 144 Beschriftungen. Sie stand VERSAL, elf statt zwoelf Pixel, in voller Deckung statt in
/// siebzig Prozent, zwischen sieben Nachbarn, die normal schreiben. Eine laute Stimme in
/// einem leisen Formular, und gemeint war nur „hier steht ein Geheimnis" — was das Feld
/// selbst schon sagt.</para>
/// <para>Beides faellt keiner Messung auf, die Text zaehlt. Darum zwei Regeln, die die Form
/// pruefen und nicht den Inhalt.</para>
/// </remarks>
public sealed class FormularzeileTests
{
    /// <summary>Klassen, unter denen das Haus ein Kaestchen zeichnet.</summary>
    /// <remarks>
    /// <c>switch-row</c> ist die Zeile mit Kaestchen und Beschriftung, <c>radio</c> der
    /// runde Punkt fuer eine Wahl unter mehreren, <c>sheet-rule</c> die abgesetzte Regel
    /// unter einem Formular, <c>tx-check</c>/<c>import-check</c>/<c>doc-check</c> das
    /// Kaestchen in einer Buchungs-, Import- oder Belegzeile, <c>doc-line-head</c> und
    /// <c>tx-line-head</c> die Kopfzeile darueber, die alle waehlt, <c>report-entry</c> die
    /// Zeile einer Auswertung.
    ///
    /// Die beiden Kopfzeilen stehen hier, weil dort die ganze Zeile die Beschriftung ist und
    /// das Kaestchen in einer Huelle darin sitzt; gezeichnet wird es ueber diese Huelle
    /// (<c>.doc-check input</c>, <c>.tx-check input</c>). Dass die Huelle fuer die
    /// Buchungsliste wirklich zeichnet, prueft <c>AllesWaehlenTests</c> — ohne das waere der
    /// Eintrag hier eine Erlaubnis ohne Deckung.
    /// </remarks>
    private static readonly string[] Hausklassen =
    [
        "switch-row", "radio", "sheet-rule", "tx-check", "import-check", "doc-check",
        "doc-line-head", "tx-line-head", "report-entry",
    ];

    /// <summary>
    /// Leer, und das ist der Zielzustand: Die Regel gilt fuer jeden Schirm ohne Ausnahme.
    /// </summary>
    /// <remarks>
    /// Am 23.12.2026 stand hier eine Altlast — das SSL-Kaestchen der Postfacheinrichtung,
    /// das aelter war als die Regel. Sie wurde am selben Tag behoben, und die Liste blieb
    /// stehen: Eine Ausnahmeliste, die nur schrumpfen kann, ist die ertraegliche Sorte, und
    /// eine leere ist besser als keine. Wer hier etwas eintraegt, muss sagen warum.
    /// </remarks>
    private static readonly string[] Altlasten = [];

    private static string Wurzel => Path.Combine(AppContext.BaseDirectory, "Bildschirme");

    private static IEnumerable<(string Name, string Text)> Schirme()
    {
        foreach (var pfad in Directory.GetFiles(Wurzel, "*.razor", SearchOption.AllDirectories))
        {
            yield return (Path.GetFileName(pfad), File.ReadAllText(pfad));
        }
    }

    /// <summary>
    /// Jedes Kaestchen steht in einer Beschriftung mit einer Hausklasse.
    /// </summary>
    /// <remarks>
    /// Gesucht wird die zuletzt geoeffnete und noch offene <c>label</c>-Marke vor dem
    /// Kaestchen. Steht keine da oder traegt sie keine der Hausklassen, zeichnet der
    /// Browser — und der weiss nichts von dieser Anwendung.
    /// </remarks>
    [Fact]
    public void Jedes_Kaestchen_steht_in_einer_Hausbeschriftung()
    {
        var nackt = new List<string>();
        var gesehen = 0;

        foreach (var (name, text) in Schirme())
        {
            if (Altlasten.Contains(name))
            {
                continue;
            }

            foreach (Match k in Regex.Matches(text, @"<input[^>]*type=""checkbox"""))
            {
                gesehen++;
                var davor = text[..k.Index];

                // Die letzte oeffnende Marke, und nur wenn sie nach dem letzten Schluss steht.
                Match? marke = null;
                foreach (Match m in Regex.Matches(davor, @"<label\b([^>]*)>"))
                {
                    marke = m;
                }

                var zeile = davor.Count(c => c == '\n') + 1;

                if (marke is null || marke.Index < davor.LastIndexOf("</label>", StringComparison.Ordinal))
                {
                    nackt.Add($"{name}:{zeile} — ohne Beschriftung");
                    continue;
                }

                var klasse = Regex.Match(marke.Groups[1].Value, @"class=""([^""]*)""");

                if (!klasse.Success || !Hausklassen.Any(h => klasse.Groups[1].Value.Contains(h, StringComparison.Ordinal)))
                {
                    nackt.Add($"{name}:{zeile} — Beschriftung ohne Hausklasse");
                }
            }
        }

        // Mindestfang: Findet die Suche nichts mehr, misst sie auch nichts mehr.
        Assert.True(gesehen >= 10, $"Nur {gesehen} Kaestchen gefunden — die Suche greift nicht mehr.");

        Assert.True(
            nackt.Count == 0,
            "Diese Kaestchen zeichnet der Browser, nicht das Haus:"
                + Environment.NewLine
                + string.Join(Environment.NewLine, nackt));
    }

    /// <summary>
    /// Keine Feldbeschriftung spricht lauter als ihre Nachbarn.
    /// </summary>
    /// <remarks>
    /// <c>label-strong</c> steht im Haus ueber einem Abschnitt, nicht an einem Feld: VERSAL,
    /// kleiner, in voller Deckung. In einer <c>label</c>-Marke macht es aus einer von acht
    /// Beschriftungen eine Ueberschrift — und der Blick springt dorthin, wo nichts
    /// Besonderes ist.
    /// </remarks>
    [Fact]
    public void Keine_Feldbeschriftung_traegt_label_strong()
    {
        var laut = new List<string>();
        var gesehen = 0;

        foreach (var (name, text) in Schirme())
        {
            foreach (Match m in Regex.Matches(text, @"<label\b[^>]*>(.*?)</label>", RegexOptions.Singleline))
            {
                gesehen++;

                if (m.Groups[1].Value.Contains("label-strong", StringComparison.Ordinal))
                {
                    laut.Add($"{name}:{text[..m.Index].Count(c => c == '\n') + 1}");
                }
            }
        }

        Assert.True(gesehen >= 100, $"Nur {gesehen} Beschriftungen gefunden — die Suche greift nicht mehr.");

        Assert.True(
            laut.Count == 0,
            "Diese Feldbeschriftungen tragen label-strong und schreien damit:"
                + Environment.NewLine
                + string.Join(Environment.NewLine, laut));
    }

    /// <summary>
    /// Jede Hausklasse zeichnet ihr Kaestchen auch wirklich.
    /// </summary>
    /// <remarks>
    /// <para><b>Die Luecke, die das schliesst.</b> Die Pruefung darueber zaehlt die Klasse an
    /// der Marke. Sie sagt nichts darueber, ob diese Klasse im Stilblatt ueberhaupt etwas
    /// tut -- und am 25.12.2026 taten fuenf von sieben nichts. <c>switch-row</c> hatte seine
    /// Regel seit je; <c>sheet-rule</c>, <c>report-entry</c>, <c>tx-check</c>,
    /// <c>import-check</c> und <c>doc-check</c> kamen spaeter dazu und bekamen sie nie. Am
    /// Bildschirm gemessen: dreizehn Pixel statt achtzehn, Systemblau statt Akzentfarbe.</para>
    /// <para><b>Eine Hausklasse, die nichts tut, sieht aus wie eine, die etwas tut.</b> Im
    /// Quelltext steht sie da, die Pruefung ist gruen, und nur das Auge sieht den
    /// Unterschied. Darum wird hier nicht die Klasse gesucht, sondern ihre Regel.</para>
    /// <para><c>width</c> ist der Pruefstein und nicht die Farbe: Wer die Breite setzt, hat
    /// das Kaestchen in die Hand genommen. <c>radio</c> besteht damit ebenfalls -- es setzt
    /// <c>width: 0</c> und stellt einen eigenen Punkt daneben, was eine vollstaendige
    /// Zeichnung ist und keine fehlende.</para>
    /// </remarks>
    [Fact]
    public void Jede_Hausklasse_zeichnet_ihr_Kaestchen_auch()
    {
        var blaetter = string.Join(
            "\n",
            new[] { "app.css", "industry.css" }.Select(
                n => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Stilblaetter", n))));

        // Nur die Klassen, die im Haus wirklich ein Kaestchen umschliessen.
        var umschliessend = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var (name, text) in Schirme())
        {
            foreach (Match k in Regex.Matches(text, @"<input[^>]*type=""checkbox"""))
            {
                var davor = text[..k.Index];
                Match? marke = null;

                foreach (Match m in Regex.Matches(davor, @"<label\b([^>]*)>"))
                {
                    marke = m;
                }

                if (marke is null || marke.Index < davor.LastIndexOf("</label>", StringComparison.Ordinal))
                {
                    continue;
                }

                var klasse = Regex.Match(marke.Groups[1].Value, @"class=""([^""]*)""");

                if (klasse.Success)
                {
                    umschliessend.UnionWith(Hausklassen.Where(
                        h => klasse.Groups[1].Value.Contains(h, StringComparison.Ordinal)));
                }
            }
        }

        var ohneZeichnung = umschliessend
            .Where(h => !ZeichnetSeinKaestchen(blaetter, h))
            .ToList();

        // Mindestfang: Findet die Suche keine Klassen mehr, misst sie auch nichts mehr.
        Assert.True(
            umschliessend.Count >= 5,
            $"Nur {umschliessend.Count} Klassen gefunden — die Suche greift nicht mehr.");

        Assert.True(
            ohneZeichnung.Count == 0,
            "Diese Hausklassen umschliessen ein Kaestchen, ohne es zu zeichnen:"
                + Environment.NewLine
                + string.Join(Environment.NewLine, ohneZeichnung));
    }

    /// <summary>Ob irgendeine Regel das Kaestchen dieser Klasse bemisst.</summary>
    private static bool ZeichnetSeinKaestchen(string css, string klasse)
    {
        foreach (Match regel in Regex.Matches(css, @"([^{}]+)\{([^}]*)\}"))
        {
            if (!Regex.IsMatch(regel.Groups[2].Value, @"(^|[;\s])width\s*:"))
            {
                continue;
            }

            foreach (var waehler in regel.Groups[1].Value.Split(','))
            {
                if (Regex.IsMatch(waehler, @"\." + Regex.Escape(klasse) + @"\b[^,]*\binput\b"))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
