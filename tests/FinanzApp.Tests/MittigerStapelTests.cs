using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Ein Stapel, der in einem zentrierenden Kasten steht.
/// </summary>
/// <remarks>
/// <para><b>Woher das kommt.</b> Am 29.12.2026 bekam die Kontolade eine Liste erteilter
/// Aufträge. Jede Zeile stapelt links Empfänger und Zustand, rechts steht der Betrag — die
/// Hausform <c>stack</c>. Am Schirm stand der Empfänger <em>mittig</em> über einer mittigen
/// Zustandszeile über einer mittigen Fehlermeldung, mit einem rechtsbündigen Betrag daneben.
/// Das liest sich wie ein Gedicht und nicht wie eine Liste.</para>
/// <para><b>Warum es keine Messung sah.</b> Der Text war weder zu breit noch zu hoch, nichts
/// lief über, nichts rollte seitlich. Er stand nur an der falschen Stelle. Gefunden wurde es
/// erst beim Ansehen — und die Ursache lag nicht in der neuen Zeile, sondern vier Ebenen
/// darüber: <c>acct-sheet</c> trägt <c>text-align: center</c>, richtig für seinen Kopf mit
/// IBAN, Saldo und Stand untereinander. Ein Nachfahre erbt das stillschweigend mit.</para>
/// <para><b>Was hier bewacht wird.</b> Dass jeder <c>stack</c> unterhalb einer zentrierenden
/// Hausklasse im Stylesheet wieder links gestellt wird. Die zentrierenden Klassen werden
/// dabei <em>aus dem Stylesheet gelesen</em> und nicht von Hand gepflegt — eine Liste von
/// Hand wäre an dem Tag veraltet, an dem jemand die achte anlegt.</para>
/// </remarks>
public sealed class MittigerStapelTests
{
    private static string Bildschirme => Path.Combine(AppContext.BaseDirectory, "Bildschirme");

    private static string Stilblatt =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Stilblaetter", "app.css"));

    /// <summary>Die Hausklassen, die ihren Inhalt mittig stellen — aus dem Stylesheet gelesen.</summary>
    private static HashSet<string> Zentrierer()
    {
        HashSet<string> namen = [];

        // Der Wähler muss mit . oder # anfangen und darf keine Klammer enthalten: Sonst
        // liest der Ausdruck quer über einen @media-Block hinweg und hält dessen Bedingung
        // für einen Wähler. Genau daran ging die erste Fassung am 29.12.2026 vorbei — sie
        // fand zwar Zentrierer, aber nicht den, der in der Kontolade steht.
        foreach (Match regel in Regex.Matches(Stilblatt, @"([.#][\w.\-\s,>]*)\{([^}]*)\}"))
        {
            if (!Regex.IsMatch(regel.Groups[2].Value, @"text-align:\s*center")) { continue; }

            foreach (var waehler in regel.Groups[1].Value.Split(','))
            {
                var w = waehler.Trim();

                // Nur einfache Klassenwähler: ".acct-sheet", nicht ".a .b" oder ".a:hover".
                if (w.StartsWith('.') && !w.Contains(' ') && !w.Contains(':') && !w.Contains('>'))
                {
                    namen.Add(w[1..]);
                }
            }
        }

        return namen;
    }

    /// <summary>
    /// <b>Der Leser findet die Zentrierer, die es gibt.</b>
    /// </summary>
    /// <remarks>
    /// Nicht nur <c>NotEmpty</c>: Die erste Fassung fand welche und trotzdem nicht den
    /// richtigen — ihr Ausdruck las quer über einen <c>@media</c>-Block hinweg. Eine
    /// Zentrierung, die nur die halbe Datei sieht, ist so gut wie keine, und <c>NotEmpty</c>
    /// hätte es nie gezeigt. Darum wird eine namentlich verlangt.
    /// </remarks>
    [Fact]
    public void Das_Stilblatt_kennt_zentrierende_Klassen()
    {
        var gefunden = Zentrierer();

        Assert.NotEmpty(gefunden);
        Assert.Contains("acct-sheet", gefunden);
    }

    /// <summary>
    /// <b>Jeder Stapel unter einem Zentrierer wird wieder links gestellt.</b>
    /// </summary>
    /// <remarks>
    /// Gesucht wird in den Masken: ein <c>class="stack"</c>, über dem — flacher eingerückt und
    /// noch offen — ein Element mit einer zentrierenden Klasse steht. Die Einrückung ist ein
    /// grobes Maß für Verschachtelung, aber in dieser Anwendung ein verlässliches: Jede Maske
    /// hält sie ein. Für jeden Fund muss das Stylesheet eine Regel tragen, die den Stapel
    /// unterhalb dieser Klasse links stellt.
    /// </remarks>
    [Fact]
    public void Kein_Stapel_erbt_eine_Zentrierung()
    {
        var zentrierer = Zentrierer();
        var blatt = Stilblatt;
        List<string> offen = [];
        var gesehen = 0;

        foreach (var datei in Directory.EnumerateFiles(Bildschirme, "*.razor", SearchOption.AllDirectories))
        {
            var zeilen = File.ReadAllLines(datei);

            // Welche zentrierende Klasse auf welcher Einrücktiefe aufgemacht wurde.
            List<(int Tiefe, string Klasse)> daraeber = [];

            for (var i = 0; i < zeilen.Length; i++)
            {
                var zeile = zeilen[i];
                if (zeile.Trim().Length == 0) { continue; }

                var tiefe = zeile.Length - zeile.TrimStart().Length;
                daraeber.RemoveAll(e => e.Tiefe >= tiefe);

                foreach (Match treffer in Regex.Matches(zeile, @"class=""([^""]*)"""))
                {
                    var klassen = treffer.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);

                    if (klassen.Contains("stack") && daraeber.Count > 0)
                    {
                        gesehen++;
                        var wirt = daraeber[^1].Klasse;

                        // Eine Regel wie ".acct-bank-row .stack { text-align: left }" genügt
                        // nicht allein — sie muss unterhalb des Zentrierers greifen. Geprüft
                        // wird darum auf irgendeine Linksregel für stack in dieser Datei.
                        var gerichtet = Regex.IsMatch(
                            blatt,
                            @"\.stack\s*\{[^}]*text-align:\s*(left|start)",
                            RegexOptions.Singleline);

                        if (!gerichtet)
                        {
                            offen.Add($"{Path.GetFileName(datei)}:{i + 1} — stack unter .{wirt}");
                        }
                    }

                    foreach (var k in klassen)
                    {
                        if (zentrierer.Contains(k)) { daraeber.Add((tiefe, k)); }
                    }
                }
            }
        }

        Assert.True(
            gesehen > 0,
            "Kein einziger stack unter einem Zentrierer gefunden — die Suche greift nicht mehr.");

        Assert.True(
            offen.Count == 0,
            $"Stapel erbt eine Zentrierung:{Environment.NewLine}{string.Join(Environment.NewLine, offen)}");
    }

    /// <summary>
    /// <b>Eine Liste gestapelter Zeilen trennt ihre Zeilen.</b>
    /// </summary>
    /// <remarks>
    /// <para>Der zweite Befund desselben Tages, und auch er stand erst am Schirm: Zwischen
    /// den Teilen einer Zeile lagen zwei Pixel, zwischen den Zeilen vier. Eins zu zwei — zu
    /// wenig, als dass das Auge sieht, wo eine Zeile aufhört. Drei Aufträge lasen sich als
    /// ein einziger Block aus neun Zeilen.</para>
    /// <para>Die Nähe-Regel verlangt, dass zwischen Gruppen mehr Platz ist als darin. Bei
    /// einer mehrteiligen Zeile reicht Abstand allein nicht — sie bekommt eine Kante, wie
    /// <c>.row</c> sie trägt.</para>
    /// <para>Geprüft wird nicht am Schirm, sondern am Stylesheet: Zu jeder Regel, die
    /// gestapelte Zeilen links stellt, muss eine stehen, die sie trennt.</para>
    /// </remarks>
    [Fact]
    public void Gestapelte_Zeilen_sind_voneinander_getrennt()
    {
        var blatt = Stilblatt;

        var gerichtet = Regex.Matches(blatt, @"\.([\w-]+)\s+\.stack\s*\{[^}]*text-align:\s*(left|start)")
            .Select(m => m.Groups[1].Value)
            .ToList();

        Assert.True(gerichtet.Count > 0, "Keine linksgestellte Stapelzeile gefunden — die Suche greift nicht mehr.");

        foreach (var klasse in gerichtet)
        {
            // Negative Vorschau und nicht [^;n]: \s* gibt beim Zurueckrollen nach, und dann
            // trifft die Zeichenklasse das Leerzeichen vor "none" statt des n. So kam die
            // Mutation "border-bottom: none" am 29.12.2026 gruen durch — gemessen, nicht
            // vermutet.
            var trennt = Regex.IsMatch(
                blatt,
                $@"\.{Regex.Escape(klasse)}:has\(\s*>\s*\.stack\s*\)\s*\{{[^}}]*border-bottom:\s*(?!none\b|0\b)\S",
                RegexOptions.Singleline);

            Assert.True(
                trennt,
                $".{klasse} stapelt seine Zeilen, trennt sie aber nicht — "
                + $"erwartet eine Regel .{klasse}:has(> .stack) mit border-bottom.");
        }
    }
}
