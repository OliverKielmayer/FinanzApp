using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Bildschirme, die nach dem Laden nichts zeigen.
/// </summary>
/// <remarks>
/// <para>Das Postfach zeigte bis zum 15.12.2026 eine leere Fläche, sobald ein Konto eingetragen
/// war, der Eingang sich aber nicht holen ließ — der häufigste Fall überhaupt: ein Anbieter,
/// der gerade nicht antwortet, ein gesperrter Port, ein falsches Kennwort. Unter den Chips
/// stand dann nichts. Keine Zeile, kein Knopf. Der Grund kam nur als Einblendung, die nach
/// Sekunden verschwindet; wer die Seite später wieder aufschlug, sah bloß die Leere.</para>
/// <para>Im Quelltext war es eine Verzweigungskette ohne letzten Zweig. Keine der Prüfungen
/// sah das, weil keine die Form der Kette ansieht — und von außen ist eine Seite, die nichts
/// zeichnet, von einer Seite, die noch lädt, nicht zu unterscheiden.</para>
/// <para><b>Was diese Prüfung tut.</b> Sie liest jede Kette unmittelbar in einem
/// <c>&lt;AsyncView&gt;</c> und sieht ihren letzten Zweig an. Hat die Kette überhaupt
/// Alternativen — mindestens ein <c>else if</c> —, dann muss der letzte Zweig auffangen.
/// Als auffangend gilt dreierlei, und nur das:</para>
/// <list type="bullet">
/// <item><description>ein bloßes <c>else</c>;</description></item>
/// <item><description>eine Bedingung mit <c>!Loading</c> oder <c>HasLoadedOnce</c> — der
/// ausdrückliche Auffangzweig des Hauses, den <c>Depot</c>, <c>Loan</c> und <c>ScanTriage</c>
/// benutzen;</description></item>
/// <item><description>eine Bedingung der Form <c>data is { }</c> — das Ergebnis des Ladens.
/// Es ist da, sobald <c>AsyncView</c> den Inhalt überhaupt zeichnet, der Zweig greift also
/// immer. Das ist die verbreitetste Form im Projekt, und sie darf nicht auffallen.</description>
/// </item>
/// </list>
/// <para>Eine Kette ohne <c>else if</c> bleibt unbehelligt. Das einzelne
/// <c>@@if (data is { } x)</c> ist die Hausform für „das Laden hat es gebracht“, und über
/// dreißig Bildschirme schreiben sie so; sie hier aufzurollen wäre eine andere Arbeit.</para>
/// </remarks>
public sealed class LeerflaecheTests
{
    /// <summary>
    /// Keine Kette lässt einen Fall durchfallen.
    /// </summary>
    /// <remarks>
    /// Schlägt diese Prüfung an, zeigt der genannte Bildschirm unter Umständen nichts. Der
    /// Ausweg ist ein letzter Zweig, der sagt, was los ist, und einen Knopf anbietet — nicht
    /// eine Bedingung, die zufällig immer zutrifft.
    /// </remarks>
    [Fact]
    public void Keine_Kette_endet_ohne_Auffangzweig()
        => Assert.Empty(OhneAuffang());

    /// <summary>
    /// Die Prüfung sieht überhaupt Ketten.
    /// </summary>
    /// <remarks>
    /// Fände der Leser nichts — weil die Bildschirme nicht mitkopiert wurden, weil
    /// <c>AsyncView</c> einmal anders heißt oder weil die Klammerzählung an einer neuen
    /// Schreibweise scheitert —, wäre die Prüfung oben still und grün. Eine Messung, die nie
    /// etwas misst, sagt nichts. Deshalb zwei Haken: genügend Bildschirme insgesamt, und die
    /// Kette des Postfachs mit allen vier Zweigen.
    /// </remarks>
    [Fact]
    public void Der_Leser_findet_die_vorhandenen_Ketten()
    {
        var ketten = Ketten();

        Assert.True(
            ketten.Count >= 30,
            $"Nur {ketten.Count} Bildschirme mit einer Kette im AsyncView gefunden.");

        var postfach = Assert.Single(ketten, k => k.Datei == "Postfach.razor");
        Assert.Equal(["if", "elseif", "elseif", "else"], postfach.Zweige.Select(z => z.Art));
    }

    /// <summary>
    /// Der Auffangzweig des Postfachs nennt den Grund und den Weg hinaus.
    /// </summary>
    /// <remarks>
    /// Ein <c>else</c> mit einer freundlichen Floskel darin wäre dieselbe Sackgasse in schön.
    /// Zweierlei muss darin stehen: woran es lag — und zwar das, was gerade eben schiefging,
    /// nicht der Vermerk am Konto, der vom vorletzten Versuch stammt — und der Weg in die
    /// Kontenverwaltung, wo sich der Zugang berichtigen lässt.
    /// </remarks>
    [Fact]
    public void Das_Postfach_nennt_den_Grund_und_den_Weg_hinaus()
    {
        var postfach = Assert.Single(Ketten(), k => k.Datei == "Postfach.razor");
        var letzter = postfach.Zweige[^1];

        Assert.Equal("else", letzter.Art);
        Assert.Contains("eingangFehler", letzter.Rumpf, StringComparison.Ordinal);
        Assert.Contains("ToggleVerwalten", letzter.Rumpf, StringComparison.Ordinal);
    }

    // ── Innen ──────────────────────────────────────────────────────────────────────────────

    private sealed record Zweig(string Art, string Bedingung, string Rumpf);

    private sealed record Kette(string Datei, IReadOnlyList<Zweig> Zweige);

    /// <summary>Jeder Bildschirm mit einer Kette unmittelbar im <c>AsyncView</c>.</summary>
    private static HashSet<string> OhneAuffang()
        => [.. Ketten()
            .Where(k => k.Zweige.Any(z => z.Art == "elseif") && !Faengt(k.Zweige[^1]))
            .Select(k => $"{k.Datei}: {k.Zweige[^1].Bedingung}")];

    private static bool Faengt(Zweig z)
        => z.Art == "else"
           || z.Bedingung.Contains("!Loading", StringComparison.Ordinal)
           || z.Bedingung.Contains("HasLoadedOnce", StringComparison.Ordinal)
           || z.Bedingung.Contains("data is { }", StringComparison.Ordinal);

    private static List<Kette> Ketten()
    {
        var wurzel = Path.Combine(AppContext.BaseDirectory, "Bildschirme");
        List<Kette> alle = [];

        foreach (var datei in Directory.EnumerateFiles(wurzel, "*.razor", SearchOption.AllDirectories))
        {
            // Kommentare heraus: In einem erklärenden Absatz darf „else“ stehen.
            var text = Regex.Replace(
                File.ReadAllText(datei), "@[*].*?[*]@", " ", RegexOptions.Singleline);

            var anfang = text.IndexOf("<AsyncView", StringComparison.Ordinal);
            if (anfang < 0)
            {
                continue;
            }

            var ende = text.IndexOf("</AsyncView>", anfang, StringComparison.Ordinal);
            var kopf = text.IndexOf('>', anfang);
            if (ende < 0 || kopf < 0 || kopf > ende)
            {
                continue;
            }

            var zweige = Zerlegen(text[(kopf + 1)..ende]);
            if (zweige.Count > 0)
            {
                alle.Add(new Kette(Path.GetFileName(datei), zweige));
            }
        }

        return alle;
    }

    /// <summary>
    /// Die Zweige, die unmittelbar im <c>AsyncView</c> stehen — nicht die darin verschachtelten.
    /// </summary>
    /// <remarks>
    /// Gezählt wird über die geschweiften Klammern; was in Zeichenketten steht, zählt nicht mit.
    /// Ein <c>else</c> gilt nur, wenn davor eine Klammer zuging — so wird aus einem Wort im
    /// Fließtext kein Zweig.
    /// </remarks>
    private static List<Zweig> Zerlegen(string inhalt)
    {
        List<(string Art, int Pos, string Bedingung)> marken = [];
        var tiefe = 0;
        char? imText = null;

        for (var i = 0; i < inhalt.Length; i++)
        {
            var c = inhalt[i];

            if (imText is { } schluss)
            {
                if (c == '\\')
                {
                    i++;
                }
                else if (c == schluss)
                {
                    imText = null;
                }

                continue;
            }

            switch (c)
            {
                case '"' or '\'':
                    imText = c;
                    continue;
                case '{':
                    tiefe++;
                    continue;
                case '}':
                    tiefe--;
                    continue;
            }

            if (tiefe != 0)
            {
                continue;
            }

            if (Regex.IsMatch(Ab(inhalt, i, 12), @"^@if\s*\("))
            {
                marken.Add(("if", i, Bedingung(inhalt, i)));
                i += 2;
            }
            else if (NachKlammerZu(inhalt, i) && Regex.IsMatch(Ab(inhalt, i, 12), @"^else\s+if\s*\("))
            {
                marken.Add(("elseif", i, Bedingung(inhalt, i)));
                i += 3;
            }
            else if (NachKlammerZu(inhalt, i) && Regex.IsMatch(Ab(inhalt, i, 6), @"^else\b"))
            {
                marken.Add(("else", i, string.Empty));
                i += 3;
            }
        }

        return [.. marken.Select((m, nr) => new Zweig(
            m.Art,
            m.Bedingung,
            inhalt[m.Pos..(nr + 1 < marken.Count ? marken[nr + 1].Pos : inhalt.Length)]))];
    }

    private static string Ab(string s, int i, int wieviel)
        => s[i..Math.Min(s.Length, i + wieviel)];

    /// <summary>Steht vor dieser Stelle — bis auf Leerraum — eine schließende Klammer?</summary>
    private static bool NachKlammerZu(string s, int i)
    {
        for (var j = i - 1; j >= 0; j--)
        {
            if (!char.IsWhiteSpace(s[j]))
            {
                return s[j] == '}';
            }
        }

        return false;
    }

    /// <summary>Der Text zwischen den runden Klammern, auf einfachen Leerraum gebracht.</summary>
    private static string Bedingung(string s, int i)
    {
        var auf = s.IndexOf('(', i);
        if (auf < 0)
        {
            return string.Empty;
        }

        var tiefe = 0;
        for (var j = auf; j < s.Length; j++)
        {
            if (s[j] == '(')
            {
                tiefe++;
            }
            else if (s[j] == ')')
            {
                tiefe--;
                if (tiefe == 0)
                {
                    return Regex.Replace(s[(auf + 1)..j], @"\s+", " ").Trim();
                }
            }
        }

        return string.Empty;
    }
}
