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
