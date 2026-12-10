using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Wächter über den Dunkelmodus.
/// </summary>
/// <remarks>
/// <para>Beide Farbregeln sind an einem Fehler geeicht, der beim Bauen wirklich drohte: Der
/// Druckbogen trägt ein fest verdrahtetes weißes Papier und griff zugleich auf Token zu
/// (<c>--color-text</c>, <c>--color-divider</c>, <c>--color-accent-800</c> und weitere). Im
/// Dunkelmodus hätte das hellen Text auf weißem Grund ergeben — und zwar einen Fehler, den auf
/// dem Schirm niemand bemerkt, weil er erst beim Ausdruck auffällt.</para>
///
/// <para>Geprüft wird die Vollständigkeit, nicht der Geschmack: Ob ein Grauton gut gewählt ist,
/// kann keine Messung sagen. Ob ein Token im Dunkelmodus vergessen wurde, sehr wohl.</para>
/// </remarks>
public sealed class DunkelmodusTests
{
    [Fact]
    public void Jeder_Farbton_hat_einen_dunklen_Gegenwert()
    {
        var hell = Farbtoene(Block(Industry(), @"^:root \{"));
        var dunkel = Farbtoene(Block(Industry(), @"^:root\[data-theme=""dark""\] \{"));

        Assert.NotEmpty(hell);

        var fehlen = hell.Keys.Except(dunkel.Keys).Order().ToArray();
        Assert.True(fehlen.Length == 0,
            "Diese Farb-Token haben keinen dunklen Gegenwert. Sie behalten im Dunkelmodus ihren "
            + "hellen Wert, und zwar still: " + string.Join(", ", fehlen));

        var verwaist = dunkel.Keys.Except(hell.Keys).Order().ToArray();
        Assert.True(verwaist.Length == 0,
            "Diese Token stehen nur im dunklen Block. Entweder fehlt der helle Gegenwert, oder "
            + "es ist ein Tippfehler im Namen: " + string.Join(", ", verwaist));
    }

    [Fact]
    public void Der_Druckbogen_setzt_jeden_Farbton_wieder_auf_hell()
    {
        var hell = Farbtoene(Block(Industry(), @"^:root \{"));
        var bogen = Druckbogen();

        var fehlen = hell.Keys.Except(bogen.Keys).Order().ToArray();
        Assert.True(fehlen.Length == 0,
            "Der Druckbogen erbt diese Token aus dem Dunkelmodus. Das Blatt ist weiß — heller "
            + "Text darauf ist unlesbar, und das fällt erst im Ausdruck auf: "
            + string.Join(", ", fehlen));

        var abweichend = hell
            .Where(paar => bogen.TryGetValue(paar.Key, out var wert) && wert != paar.Value)
            .Select(paar => paar.Key).Order().ToArray();
        Assert.True(abweichend.Length == 0,
            "Der Druckbogen setzt diese Token auf einen anderen Wert als den hellen aus dem "
            + "Stilblatt. Papier soll aussehen wie Papier: " + string.Join(", ", abweichend));
    }

    [Fact]
    public void Der_Modus_steht_fest_bevor_das_erste_Bild_kommt()
    {
        var html = Startseite();
        var ende = html.IndexOf("</head>", StringComparison.Ordinal);
        Assert.True(ende > 0, "In der Startseite fehlt der Kopf.");

        var kopf = html[..ende];

        Assert.True(kopf.Contains("finanzapp.thema", StringComparison.Ordinal),
            "Das Themenskript steht nicht im Kopf der Startseite. Liefe es erst mit der Laufzeit "
            + "an, blitzte bei jedem Aufruf die helle Seite auf, ehe sie dunkel wird.");

        Assert.True(
            kopf.IndexOf("theme-color", StringComparison.Ordinal)
                < kopf.IndexOf("finanzapp.thema", StringComparison.Ordinal),
            "Das Themenskript steht vor der Marke theme-color. Es schreibt sie um, und was noch "
            + "nicht im Dokument steht, findet querySelector nicht.");
    }

    /// <summary>
    /// Alle <c>--color-*</c> aus allen Regeln, deren Selektor genau <c>.print-sheet</c> ist.
    /// Es sind zwei Regeln: die alte mit dem weißen Papier und der Block, der die Token
    /// zurücksetzt. Welche von beiden sie trägt, soll diese Prüfung nicht festlegen.
    /// </summary>
    private static Dictionary<string, string> Druckbogen()
    {
        var alle = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (Match treffer in Regex.Matches(
            App(), @"^\.print-sheet \{(.*?)^\}", RegexOptions.Singleline | RegexOptions.Multiline))
        {
            foreach (var paar in Farbtoene(treffer.Groups[1].Value))
            {
                alle[paar.Key] = paar.Value;
            }
        }

        Assert.NotEmpty(alle);
        return alle;
    }

    /// <summary>Der Rumpf der ersten Regel mit diesem Selektor.</summary>
    private static string Block(string stilblatt, string selektor)
    {
        var treffer = Regex.Match(stilblatt, selektor + @"(.*?)^\}",
            RegexOptions.Singleline | RegexOptions.Multiline);

        Assert.True(treffer.Success, $"Im Stilblatt fehlt der Block {selektor}.");
        return treffer.Groups[1].Value;
    }

    private static Dictionary<string, string> Farbtoene(string rumpf)
        => Regex.Matches(rumpf, @"^\s*(--color-[a-z0-9-]+)\s*:\s*([^;]+);", RegexOptions.Multiline)
            .ToDictionary(t => t.Groups[1].Value, t => Geglaettet(t.Groups[2].Value),
                StringComparer.Ordinal);

    /// <summary>Mehrfache Leerzeichen zusammenziehen — <c>color-mix</c> schreibt sich gern breit.</summary>
    private static string Geglaettet(string wert) => Regex.Replace(wert.Trim(), @"\s+", " ");

    private static string Industry() => Lies("Stilblaetter", "industry.css");

    private static string App() => Lies("Stilblaetter", "app.css");

    private static string Startseite() => Lies("Startseite", "index.html");

    private static string Lies(params string[] teile)
        => File.ReadAllText(Path.Combine([AppContext.BaseDirectory, .. teile]));
}
