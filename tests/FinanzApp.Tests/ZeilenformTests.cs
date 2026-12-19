using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Die Zeilenform „work-match“ an Stellen, für die sie nicht gemacht ist.
/// </summary>
/// <remarks>
/// <para><c>work-match</c> ist eine <em>Zeile</em>: ein Text links, eine Aktion rechts, mittig
/// ausgerichtet — <c>justify-content: space-between</c>, <c>align-items: center</c>. Für einen
/// Zahlungsvorschlag mit einem Knopf daneben ist das genau richtig. Zweimal am 15.12.2026
/// zeigte sich, dass sie auch für zweierlei benutzt wurde, wofür sie falsch ist:</para>
/// <list type="bullet">
/// <item><description><b>Als Knopfleiste.</b> Stehen nur zwei Knöpfe darin, reißt
/// <c>space-between</c> sie an die gegenüberliegenden Ränder: „Anlegen“ links, „Abbrechen“
/// rechts, die ganze Breite dazwischen. Vier Masken schrieben es so. Dafür gibt es
/// <c>actions</c>.</description></item>
/// <item><description><b>Für hohen Inhalt ohne <c>stacked</c>.</b> Steht links eine Liste, ein
/// Wähler oder ein Mailtext, schwebt die Aktion rechts auf halber Höhe — am Belegwähler des
/// Vorgangs auf Höhe des sechsten Treffers, mit einer breiten leeren Fläche daneben.</description>
/// </item>
/// </list>
/// <para><b>Warum eine Prüfung und nicht nur die Reparatur.</b> Der erste Fund (Ordnerwähler im
/// Postfach) wurde beim Hinsehen entdeckt, nicht beim Prüfen — und vier Tage später stand
/// derselbe Fehler unbemerkt an einer zweiten Stelle. Eine Bauform, die man an der falschen
/// Stelle nicht sieht, wird wieder an der falschen Stelle landen.</para>
/// <para><b>Was <em>nicht</em> anschlägt.</b> <c>AuthorizeView</c> zählt nicht als hoher
/// Inhalt: Es zeichnet kein eigenes Element, sondern reicht durch. Und eine gestapelte Form ist
/// von beidem frei — sie ist erklärtermaßen eine Tafel und keine Zeile.</para>
/// </remarks>
public sealed class ZeilenformTests
{
    /// <summary>
    /// Keine Zeilenform trägt nur Knöpfe.
    /// </summary>
    /// <remarks>
    /// Erkannt am fehlenden <c>work-match-text</c>: Wo kein Text links steht, gibt es nichts,
    /// wovon die Aktion rechts abgesetzt werden könnte — dann ist es eine Knopfleiste.
    /// </remarks>
    [Fact]
    public void Keine_Zeilenform_traegt_nur_Knoepfe()
        => Assert.Empty(Auffaellig(b
            => b.Rumpf.Contains("<button", StringComparison.Ordinal)
               && !b.Rumpf.Contains("work-match-text", StringComparison.Ordinal)));

    /// <summary>
    /// Hoher Inhalt steht in der Stapelform.
    /// </summary>
    /// <remarks>
    /// Hoch ist, was selbst Zeilen erzeugt: eine Schleife, ein vorformatierter Text, eine
    /// eigene Komponente. Die Liste ist bewusst grob — lieber einmal zu viel nachsehen als
    /// die nächste schwebende Aktion wieder dem Zufall überlassen.
    /// </remarks>
    [Fact]
    public void Kein_hoher_Inhalt_ohne_Stapelform()
        => Assert.Empty(Auffaellig(b => Hoch.IsMatch(b.Rumpf)));

    /// <summary>
    /// Der Leser sieht überhaupt Zeilenformen.
    /// </summary>
    /// <remarks>
    /// Ohne diesen Haken wären beide Prüfungen oben still und grün, sobald der Ausdruck nicht
    /// mehr greift — weil die Bildschirme nicht mitkopiert wurden, weil die Klasse anders
    /// heißt oder weil die Klammerzählung an einer neuen Schreibweise scheitert. Eine Messung,
    /// die nie etwas misst, sagt nichts.
    /// </remarks>
    [Fact]
    public void Der_Leser_findet_die_Zeilenformen()
    {
        var bloecke = Bloecke();

        Assert.True(bloecke.Count >= 6, $"Nur {bloecke.Count} Zeilenformen gefunden.");
        Assert.True(
            bloecke.Count(b => b.Gestapelt) >= 3,
            "Keine ausreichende Zahl gestapelter Formen gefunden.");

        // Und die Hausform selbst — Text links, Aktion rechts — gibt es noch.
        Assert.Contains(
            bloecke,
            b => !b.Gestapelt && b.Rumpf.Contains("work-match-text", StringComparison.Ordinal));
    }

    // ── Innen ──────────────────────────────────────────────────────────────────────────────

    /// <summary>Was selbst Zeilen erzeugt. <c>AuthorizeView</c> tut das nicht.</summary>
    /// <remarks>
    /// <para><b>Zwei Ausnahmen, und beide aus demselben Grund:</b> Sie machen keine eigene
    /// Fläche auf. <c>AuthorizeView</c> gibt durch, was in ihm steht, und <c>ActionIcon</c>
    /// zeichnet ein einziges Zeichen in Schriftgröße — <c>1,15 em</c> breit und hoch,
    /// mitten in der Zeile, die es begleitet.</para>
    /// <para>Ohne die zweite Ausnahme fiele die Regel bei jedem Knopf, der ein Zeichen
    /// bekommt, und das sind seit dem 20.12.2026 die meisten. Eine Regel, die überall
    /// anschlägt, sagt so wenig wie eine, die nirgends anschlägt.</para>
    /// </remarks>
    private static readonly Regex Hoch = new(
        @"@foreach\b|<pre\b|<(?!AuthorizeView\b|ActionIcon\b)[A-Z][A-Za-z0-9]*\s",
        RegexOptions.Compiled);

    private sealed record Block(string Datei, int Zeile, bool Gestapelt, string Rumpf);

    /// <summary>Die nicht gestapelten Formen, auf die die Bedingung zutrifft.</summary>
    private static List<string> Auffaellig(Func<Block, bool> trifft)
        => [.. Bloecke()
            .Where(b => !b.Gestapelt && trifft(b))
            .Select(b => $"{b.Datei}:{b.Zeile}")];

    private static List<Block> Bloecke()
    {
        var wurzel = Path.Combine(AppContext.BaseDirectory, "Bildschirme");
        List<Block> alle = [];

        foreach (var datei in Directory.EnumerateFiles(wurzel, "*.razor", SearchOption.AllDirectories))
        {
            // Kommentare heraus, ihre Zeilenumbrüche bleiben — sonst stimmt die Zeilennummer
            // in der Fehlermeldung nicht, und genau die soll zur Stelle führen.
            var text = Regex.Replace(
                File.ReadAllText(datei),
                "@[*].*?[*]@",
                m => new string('\n', m.Value.Count(c => c == '\n')),
                RegexOptions.Singleline);

            foreach (Match fund in Regex.Matches(text, "<div class=\"work-match([^\"]*)\">"))
            {
                var ab = fund.Index + fund.Length;

                alle.Add(new Block(
                    Path.GetFileName(datei),
                    text[..fund.Index].Count(c => c == '\n') + 1,
                    fund.Groups[1].Value.Contains("stacked", StringComparison.Ordinal),
                    text[ab..Ende(text, ab)]));
            }
        }

        return alle;
    }

    /// <summary>Wo der Block zu Ende ist — über die <c>div</c> gezählt, nicht geraten.</summary>
    private static int Ende(string text, int ab)
    {
        var tiefe = 1;
        var i = ab;

        while (i < text.Length && tiefe > 0)
        {
            var auf = text.IndexOf("<div", i, StringComparison.Ordinal);
            var zu = text.IndexOf("</div>", i, StringComparison.Ordinal);

            if (zu < 0)
            {
                return text.Length;
            }

            if (auf >= 0 && auf < zu)
            {
                tiefe++;
                i = auf + 4;
            }
            else
            {
                tiefe--;
                i = zu + 6;
            }
        }

        return i;
    }
}
