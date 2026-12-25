using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Grundregel vor Breitenregel: Was eine Fensterbreite einschaltet, darf weiter unten nicht
/// wieder ausgeschaltet werden.
/// </summary>
/// <remarks>
/// <para><b>Der Fehler, gegen den das steht.</b> Ein Baustein, der erst ab Tablet sichtbar
/// wird, braucht zwei Regeln: <c>display: none</c> im Grundzustand und eine Gegenregel in
/// <c>@@media (min-width: …)</c>. Beide haben dieselbe Spezifitaet — es entscheidet allein,
/// welche weiter unten steht. Steht die Grundregel darunter, gewinnt sie bei <em>jeder</em>
/// Breite, und der Baustein bleibt unsichtbar.</para>
/// <para><b>Warum das keine Messung findet.</b> Die Seite baut, kein Werkzeug warnt, und im
/// Quelltext sehen beide Regeln richtig aus — sie stehen nur einige tausend Zeilen
/// auseinander. Am 25.12.2026 traf es das Auswahlkaestchen der Belegliste: Die Zeile hielt
/// die Spalte dafuer schon frei, das Kaestchen stand nie darin.</para>
/// <para>Die Regel gilt in beide Richtungen und nicht nur fuer <c>none</c>: Sobald dieselbe
/// Klasse <c>display</c> im Grundzustand und in einer Breitenregel setzt, muss der
/// Grundzustand zuerst kommen.</para>
/// </remarks>
public sealed class StilblattReihenfolgeTests
{
    private static string Blatt()
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Stilblaetter", "app.css"));

    /// <summary>Kommentare weg: Ein Beispiel darin ist keine Regel.</summary>
    private static string OhneKommentare(string css)
        => Regex.Replace(css, @"/\*.*?\*/", m => new string('\n', m.Value.Count(c => c == '\n')),
            RegexOptions.Singleline);

    /// <summary>
    /// Die Bereiche aller Klammerregeln, als Paare von Zeichenpositionen.
    /// </summary>
    /// <remarks>
    /// <para><c>nurBreite</c> grenzt auf <c>min-width</c> ein. Ohne die zweite, weitere
    /// Lesart waere die Pruefung falsch: Eine Regel in <c>@@media print</c> steht nicht im
    /// Grundzustand, sondern in einem eigenen Zusammenhang, und sie hebt eine Breitenregel
    /// nicht auf — sie gilt nur auf Papier. Beim ersten Lauf meldete die Pruefung genau
    /// dafuer vier Verstoesse, die keine waren.</para>
    /// </remarks>
    private static List<(int Von, int Bis)> Bereiche(string css, bool nurBreite)
    {
        var muster = nurBreite ? @"@media[^{]*min-width[^{]*\{" : @"@[a-z-]+[^{;]*\{";
        var bereiche = new List<(int, int)>();

        foreach (Match m in Regex.Matches(css, muster))
        {
            // Klammern zaehlen: Eine Breitenregel enthaelt selbst Regeln mit Klammern.
            var tiefe = 1;
            var i = m.Index + m.Length;

            while (i < css.Length && tiefe > 0)
            {
                if (css[i] == '{') { tiefe++; }
                else if (css[i] == '}') { tiefe--; }

                i++;
            }

            bereiche.Add((m.Index, i));
        }

        return bereiche;
    }

    /// <summary>
    /// Die einzelnen Waehler einer Regel, vereinheitlicht: ohne Zeilenumbrueche, ohne
    /// doppelte Leerzeichen. Nur solche mit einer Klasse darin — <c>body</c> oder
    /// <c>:root</c> gehoeren keinem Baustein.
    /// </summary>
    private static IEnumerable<string> Waehler(string kopf)
        => kopf.Split(',')
            .Select(w => Regex.Replace(w, @"\s+", " ").Trim())
            .Where(w => w.Contains('.', StringComparison.Ordinal));

    /// <summary>Wo ein Waehler <c>display</c> setzt — je Blattregel eine Position.</summary>
    private static Dictionary<string, (List<int> Grund, List<int> Breite)> Stellen(string css)
    {
        var breite = Bereiche(css, nurBreite: true);
        var klammern = Bereiche(css, nurBreite: false);
        var fund = new Dictionary<string, (List<int>, List<int>)>();

        // Blattregeln: Ein Rumpf ohne weitere Klammern. Die Breitenregel selbst faellt damit
        // heraus, ihre inneren Regeln nicht.
        foreach (Match regel in Regex.Matches(css, @"([^{}]+)\{([^{}]*)\}"))
        {
            if (!Regex.IsMatch(regel.Groups[2].Value, @"(^|[;\s])display\s*:"))
            {
                continue;
            }

            var inBreite = breite.Any(b => regel.Index > b.Von && regel.Index < b.Bis);

            // Grundzustand heisst: in gar keiner Klammerregel. Alles andere -- Papier,
            // Zeigergeraet, verringerte Bewegung -- ist ein eigener Zusammenhang und
            // vergleicht sich mit nichts.
            var frei = !klammern.Any(b => regel.Index > b.Von && regel.Index < b.Bis);

            if (!inBreite && !frei)
            {
                continue;
            }

            // Verglichen wird der ganze Waehler und nicht die Klassennamen darin. Sonst gaelte
            // `.steps:not(.keep)` und `.steps.keep` als dieselbe Regel, obwohl die beiden
            // einander ausschliessen und nie uebereinander liegen. Auch dafuer meldete die
            // Pruefung beim zweiten Lauf Verstoesse, die keine waren.
            foreach (var waehler in Waehler(regel.Groups[1].Value))
            {
                if (!fund.TryGetValue(waehler, out var listen))
                {
                    listen = ([], []);
                    fund[waehler] = listen;
                }

                (inBreite ? listen.Item2 : listen.Item1).Add(regel.Index);
            }
        }

        return fund;
    }

    [Fact]
    public void Der_Grundzustand_steht_vor_der_Breitenregel()
    {
        var css = OhneKommentare(Blatt());
        var stellen = Stellen(css);

        var paare = 0;
        var verdreht = new List<string>();

        foreach (var (name, listen) in stellen)
        {
            if (listen.Grund.Count == 0 || listen.Breite.Count == 0)
            {
                continue;
            }

            paare++;

            // Die letzte Grundregel gegen die erste Breitenregel: Steht auch nur eine
            // Grundregel hinter der ersten Breitenregel, hebt sie diese auf.
            if (listen.Grund.Max() > listen.Breite.Min())
            {
                var zeile = css[..listen.Grund.Max()].Count(c => c == '\n') + 1;
                verdreht.Add($"{name} — Grundregel in Zeile {zeile} steht hinter ihrer Breitenregel");
            }
        }

        // Mindestfang: Findet die Suche keine Paare mehr, misst sie auch nichts mehr.
        Assert.True(paare >= 3, $"Nur {paare} Paare gefunden — die Suche greift nicht mehr.");

        Assert.True(
            verdreht.Count == 0,
            "Diese Regeln heben ihre eigene Breitenregel auf:\n  " + string.Join("\n  ", verdreht));
    }
}
