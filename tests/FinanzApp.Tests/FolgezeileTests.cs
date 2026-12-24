using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Eine Folge steht naeher an dem, was sie erklaert, als am naechsten Feld.
/// </summary>
/// <remarks>
/// <para><b>Woher das kommt.</b> Am 23.12.2026 am laufenden Schirm gemessen: Eine Folgezeile
/// unter einer Kaestchenzeile stand 25 Pixel unter dem Text, den sie erklaert, und 4 Pixel
/// ueber der naechsten Beschriftung. Sechsmal naeher am Fremden. Gelesen wird, was naeher
/// steht — und am Claude-Schalter ist die Folge der Satz, der sagt, dass ein Beleg den
/// Rechner verlaesst. An der falschen Stelle gelesen ist er eine Falschauskunft.</para>
/// <para>Niemand hatte diese Luft gesetzt. Sie fiel an: Die Kaestchenzeile ist 34 Pixel
/// hoch, damit das Kaestchen zu treffen ist, ihr Text 14 Pixel und mittig — und eine Folge
/// steht von Haus aus inline, wo Margen nicht greifen und die Zeilenhoehe noch einmal
/// Halbdurchschuss dazulegt.</para>
/// <para>Keine Textzaehlung findet so etwas, und kein Bau meldet es. Darum diese Pruefung
/// an der Regel selbst — und daran, dass keine spaetere Zeile sie wieder aufhebt. Genau so
/// ging schon einmal eine Rundung verloren.</para>
/// </remarks>
public sealed class FolgezeileTests
{
    private static string Stilblatt()
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Stilblaetter", "app.css"));

    /// <summary>Selektor und Rumpf jeder Regel, in der Reihenfolge des Blattes.</summary>
    private static List<(string Selektor, string Rumpf)> Regeln()
    {
        var text = Regex.Replace(Stilblatt(), @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);

        return Regex.Matches(text, @"([^{}]+)\{([^{}]*)\}")
            .Select(m => (m.Groups[1].Value.Trim(), m.Groups[2].Value))
            .ToList();
    }

    /// <summary>
    /// Die Regel steht da und holt die Folge an ihr Kaestchen heran.
    /// </summary>
    [Fact]
    public void Eine_Folge_unter_einem_Kaestchen_wird_herangeholt()
    {
        var regeln = Regeln()
            .Where(r => r.Selektor.Contains(".switch-row + .work-match-why", StringComparison.Ordinal))
            .ToList();

        Assert.True(
            regeln.Count > 0,
            "Keine Regel holt eine Folge an ihre Kaestchenzeile heran. Ohne sie steht sie "
                + "naeher am naechsten Feld als an dem Kaestchen, das sie erklaert.");

        foreach (var (selektor, rumpf) in regeln)
        {
            Assert.True(
                Regex.IsMatch(rumpf, @"display\s*:\s*block"),
                $"„{selektor}" + "“ setzt kein display: block. Inline greifen die Margen nicht.");

            var oben = Regex.Match(rumpf, @"margin-top\s*:\s*(-?\d+)px");

            Assert.True(oben.Success, $"„{selektor}" + "“ setzt kein margin-top.");

            Assert.True(
                int.Parse(oben.Groups[1].Value) < 0,
                $"„{selektor}" + "“ holt die Folge nicht heran, sondern schiebt sie weg: "
                    + $"margin-top {oben.Groups[1].Value}px.");
        }
    }

    /// <summary>
    /// Keine andere Regel hebt sie wieder auf.
    /// </summary>
    /// <remarks>
    /// <para>Nicht die Reihenfolge allein entscheidet, sondern die Staerke. Unsere Regel
    /// nennt zwei Klassen. Eine Regel mit mehr Klassen gewinnt, wo immer sie steht; eine mit
    /// gleich vielen gewinnt, wenn sie spaeter steht; und <c>!important</c> gewinnt ohnehin.
    /// Nur darauf wird geprueft — sonst meldete die Pruefung jede harmlose Grundregel.</para>
    /// <para>Dass dieser Unterschied noetig ist, zeigte sich beim Eichen selbst: Die
    /// Grundregel von <c>.read-from</c> steht weiter unten im Blatt und setzt dort
    /// <c>display</c> und <c>margin-top</c> — gewinnen kann sie damit nicht.</para>
    /// </remarks>
    [Fact]
    public void Keine_andere_Regel_hebt_sie_auf()
    {
        const string Unsere = ".switch-row + .work-match-why";

        var regeln = Regeln();
        var unsere = regeln.FindLastIndex(r => r.Selektor.Contains(Unsere, StringComparison.Ordinal));

        Assert.True(unsere >= 0, "Die Regel steht nicht im Blatt.");

        // So stark ist unsere: zwei Klassen in einem Teil des Selektors.
        var unsereStaerke = Klassen(Unsere);

        var staerker = new List<string>();

        for (var i = 0; i < regeln.Count; i++)
        {
            if (i == unsere)
            {
                continue;
            }

            var (selektor, rumpf) = regeln[i];

            if (!Regex.IsMatch(rumpf, @"margin-top\s*:|display\s*:"))
            {
                continue;
            }

            foreach (var teil in selektor.Split(','))
            {
                var s = teil.Trim();

                // Trifft dieser Teil ueberhaupt eine Folge?
                if (!s.Contains(".work-match-why", StringComparison.Ordinal)
                    && !s.Contains(".read-from", StringComparison.Ordinal))
                {
                    continue;
                }

                var wichtig = rumpf.Contains("!important", StringComparison.Ordinal);
                var staerke = Klassen(s);

                if (wichtig || staerke > unsereStaerke || (staerke == unsereStaerke && i > unsere))
                {
                    staerker.Add($"{s}  ({staerke} Klassen, {(i > unsere ? "spaeter" : "frueher")}"
                        + $"{(wichtig ? ", !important" : string.Empty)})");
                }
            }
        }

        Assert.True(
            staerker.Count == 0,
            "Diese Regeln setzen Lage oder Abstand einer Folge und schlagen unsere:"
                + Environment.NewLine
                + string.Join(Environment.NewLine, staerker));
    }

    /// <summary>Wie viele Klassen ein Selektorteil nennt — so stark ist er hier.</summary>
    /// <summary>
    /// Eine Folge unter einem Knopfblock steht auf dessen Kante, nicht am Seitenrand.
    /// </summary>
    /// <remarks>
    /// <para><b>Woher das kommt.</b> Am 24.12.2026 am laufenden Schirm gemessen: Die Zeile,
    /// die erklaert, warum der Pruefknopf gesperrt ist, begann sechzehn Pixel weiter links
    /// als der Knopf — buendig mit dem Seitenrand. Senkrecht stimmte es, waagerecht nicht,
    /// und so liest sie sich wie eine Fussnote zur ganzen Seite.</para>
    /// <para><b>Warum gegen den Block gerechnet wird und nicht gegen eine feste Zahl.</b>
    /// Die sechzehn Pixel sind nicht meine Zahl, sondern der Innenabstand von
    /// <c>.actions</c>. Stuende hier eine eigene, triebe ein spaeterer Griff an den Block
    /// die Zeile wieder weg, ohne dass etwas rot wuerde — der Fehler kaeme leise zurueck.
    /// Also wird beides nebeneinandergelegt.</para>
    /// </remarks>
    [Fact]
    public void Eine_Folge_unter_einem_Knopfblock_steht_auf_dessen_Kante()
    {
        var regeln = Regeln();

        var block = regeln.LastOrDefault(r => r.Selektor == ".actions");
        Assert.False(
            block.Rumpf is null,
            "Es gibt keine Regel .actions mehr — dann stimmt die Rechnung hier nicht.");

        var innen = Regex.Match(block.Rumpf, @"padding:\s*(\d+)px");
        Assert.True(innen.Success, "Der Knopfblock hat keinen Innenabstand in Pixeln.");

        var folge = regeln
            .Where(r => r.Selektor.Contains(".actions + .work-match-why", StringComparison.Ordinal))
            .ToList();

        Assert.True(
            folge.Count > 0,
            "Keine Regel holt die Folgezeile auf die Kante des Knopfblocks.");

        var links = folge
            .Select(r => Regex.Match(r.Rumpf, @"padding-left:\s*(\d+)px"))
            .LastOrDefault(m => m.Success);

        Assert.True(links is { Success: true }, "Die Regel setzt keinen linken Innenabstand.");

        Assert.Equal(innen.Groups[1].Value, links!.Groups[1].Value);
    }

    /// <summary>
    /// Sie greift auch nicht der Regel am Kaestchen ins Handwerk.
    /// </summary>
    /// <remarks>
    /// Gleich stark und spaeter: Setzte sie <c>display</c> oder einen Rand, hoebe sie der
    /// Kaestchenregel genau das auf, was diese herbeiholt. Deshalb darf sie nur den
    /// Innenabstand anfassen. Genau so ging schon einmal eine Rundung verloren.
    /// </remarks>
    [Fact]
    public void Die_Knopfregel_fasst_nur_den_Innenabstand_an()
    {
        var folge = Regeln()
            .Where(r => r.Selektor.Contains(".actions + .work-match-why", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(folge);

        foreach (var (selektor, rumpf) in folge)
        {
            foreach (var eigenschaft in Regex.Matches(rumpf, @"(?m)^\s*([a-z-]+)\s*:")
                         .Select(m => m.Groups[1].Value))
            {
                Assert.StartsWith("padding", eigenschaft, StringComparison.Ordinal);
            }
        }
    }

    private static int Klassen(string selektor)
        => Regex.Matches(selektor, @"\.[A-Za-z][\w-]*").Count;

    /// <summary>
    /// Es gibt ueberhaupt ein Paar, das die Regel schuetzt.
    /// </summary>
    /// <remarks>
    /// Mindestfang auf der heutigen Zahl. Faellt eines der Paare aus den Schirmen, schuetzt
    /// die Regel weniger, und die beiden Pruefungen darueber blieben trotzdem gruen —
    /// <c>groesser als null</c> haette das nicht gemerkt. Kommen Paare dazu, darf die Zahl
    /// mitwachsen; wird eines bewusst aufgegeben, muss jemand diese Zeile anfassen und sich
    /// dabei fragen, ob die Folge wirklich entbehrlich war.
    /// </remarks>
    [Fact]
    public void Mindestens_ein_Kaestchen_traegt_eine_Folge()
    {
        var paare = 0;

        foreach (var pfad in Directory.GetFiles(
            Path.Combine(AppContext.BaseDirectory, "Bildschirme"), "*.razor", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(pfad);

            paare += Regex.Matches(
                text,
                @"class=""switch-row""[\s\S]*?</label>\s*(?:@\*[\s\S]*?\*@\s*)?<span class=""(?:work-match-why|read-from)")
                .Count;
        }

        Assert.True(
            paare >= 2,
            $"Nur noch {paare} Kaestchen tragen eine Folge — die Regel schuetzt weniger als am "
                + "23.12.2026.");
    }
}
