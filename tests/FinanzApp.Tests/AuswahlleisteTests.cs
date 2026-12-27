using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Die Auswahlleisten der Listen sind dieselbe Sache und sehen deshalb gleich aus.
/// </summary>
/// <remarks>
/// <para>Es gibt zwei davon — ueber der Buchungsliste und ueber der Belegliste. Beide
/// erscheinen, sobald Zeilen angehakt sind, beide nennen links die Zahl und tragen rechts
/// die Knoepfe, beide sind in derselben Farbe hinterlegt. Fuer den, der sie bedient, ist es
/// ein Baustein.</para>
/// <para><b>Der Fehler, gegen den das steht.</b> Am 27.12.2026 war die eine gerundet und die
/// andere nicht: <c>.tx-selection</c> stand in der grossen Rundungsregel am Fuss des
/// Stilblatts, <c>.doc-selection</c> war beim Nachbauen schlicht vergessen worden. Gleiche
/// Leiste, zwei Gestalten — und zwar genau die Sorte Unterschied, die niemand meldet, weil
/// man die beiden Schirme nie nebeneinander sieht.</para>
/// <para>Geprueft wird nicht auf Gleichheit in allem: Die Belegliste bricht ihre Leiste um
/// (<c>flex-wrap</c>), die Buchungsliste braucht das nicht. Geprueft wird der Umriss — was
/// eine Leiste zur Leiste macht.</para>
/// </remarks>
public sealed class AuswahlleisteTests
{
    private static string Blatt()
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Stilblaetter", "app.css"));

    /// <summary>Kommentare weg: Ein Beispiel darin ist keine Regel.</summary>
    private static string OhneKommentare(string css)
        => Regex.Replace(css, @"/\*.*?\*/", " ", RegexOptions.Singleline);

    /// <summary>
    /// Jede Klasse auf <c>-selection</c>, die wie eine Auswahlleiste hinterlegt ist.
    /// </summary>
    /// <remarks>
    /// Am Hintergrund erkannt und nicht am Namen: <c>.doc-selection-count</c> endet auch auf
    /// einen Leistennamen, ist aber die Zahl darin und soll nicht gerundet sein.
    /// </remarks>
    private static List<string> Leisten(string css)
    {
        var gefunden = new List<string>();

        foreach (Match m in Regex.Matches(css, @"\.([a-z-]+-selection)\s*\{([^{}]*)\}"))
        {
            if (m.Groups[2].Value.Contains("--color-accent-100", StringComparison.Ordinal))
            {
                gefunden.Add("." + m.Groups[1].Value);
            }
        }

        return gefunden;
    }

    /// <summary>Alle Waehler, die irgendwo einen Eckenradius bekommen.</summary>
    private static HashSet<string> Gerundet(string css)
    {
        var gerundet = new HashSet<string>(StringComparer.Ordinal);

        foreach (Match m in Regex.Matches(css, @"([^{}]+)\{([^{}]*)\}"))
        {
            if (!m.Groups[2].Value.Contains("border-radius", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var waehler in m.Groups[1].Value.Split(','))
            {
                gerundet.Add(waehler.Trim());
            }
        }

        return gerundet;
    }

    [Fact]
    public void Jede_Auswahlleiste_hat_gerundete_Ecken()
    {
        var css = OhneKommentare(Blatt());
        var leisten = Leisten(css);

        // Ohne diese Schranke bestaetigt sich das Folgende selbst: Findet der Messgriff
        // keine Leiste, ist jede gefundene gerundet.
        Assert.True(leisten.Count >= 2,
            $"Nur {leisten.Count} Auswahlleisten gefunden, erwartet werden mindestens zwei "
            + "(Buchungsliste und Belegliste). Der Messgriff greift nicht mehr.");

        var gerundet = Gerundet(css);
        var ohne = leisten.Where(l => !gerundet.Contains(l)).ToList();

        Assert.True(ohne.Count == 0,
            "Dieselbe Leiste in zwei Gestalten: ohne Eckenradius steht da "
            + string.Join(", ", ohne));
    }

    /// <summary>Beide Leisten tragen denselben Hintergrund und dieselbe Trennlinie.</summary>
    /// <remarks>
    /// Der Hintergrund ist das, was die Leiste ueberhaupt als Leiste lesbar macht, die Linie
    /// darunter trennt sie von der Liste. Weicht eine davon ab, ist es kein Baustein mehr,
    /// sondern ein Einzelstueck mit aehnlichem Zweck.
    /// </remarks>
    [Fact]
    public void Beide_Leisten_tragen_denselben_Hintergrund_und_dieselbe_Linie()
    {
        var css = OhneKommentare(Blatt());
        var leisten = Leisten(css);

        Assert.True(leisten.Count >= 2,
            $"Nur {leisten.Count} Auswahlleisten gefunden — der Messgriff greift nicht mehr.");

        var ohneLinie = new List<string>();

        foreach (var leiste in leisten)
        {
            var rumpf = Regex.Match(
                css, Regex.Escape(leiste) + @"\s*\{([^{}]*)\}").Groups[1].Value;

            if (!rumpf.Contains("border-bottom: 1px solid var(--color-text)", StringComparison.Ordinal))
            {
                ohneLinie.Add(leiste);
            }
        }

        Assert.True(ohneLinie.Count == 0,
            "Ohne die Trennlinie zur Liste darunter steht da " + string.Join(", ", ohneLinie));
    }
}
