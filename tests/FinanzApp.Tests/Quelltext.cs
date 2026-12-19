using System.Runtime.CompilerServices;

namespace FinanzApp.Tests;

/// <summary>Liest Quelltext als Text, um die Form einer Datei zu prüfen.</summary>
/// <remarks>
/// <para>Für Zusagen, die kein Aufruf zeigen kann: „jeder Weg trägt den Riegel", „die Seite
/// wendet die geprüfte Regel wirklich an". Eine Regel, die geprüft wird und die niemand
/// aufruft, ist genauso wertlos wie gar keine.</para>
/// <para><b>Zeilenweise und über die Klammern gezählt, nicht mit einem regulären
/// Ausdruck.</b> Ein <c>.*?</c> über eine ganze Quelldatei sprengt den Kellerspeicher der
/// Regex-Maschine — am 18.12.2026 ist genau das geschehen, und der Prüflauf stürzte mitten
/// in der Meldung ab. Von außen sah es aus, als sei nur ein Teil gelaufen.</para>
/// </remarks>
public static class Quelltext
{
    /// <summary>
    /// Der Projektordner, aus dem Pfad dieser Datei — nicht aus dem Ausgabeordner.
    /// </summary>
    /// <remarks>
    /// <c>AppContext.BaseDirectory</c> liegt bei einem eigenen Ausgabeordner außerhalb des
    /// Projekts, und die Suche ginge ins Leere.
    /// </remarks>
    public static string Wurzel([CallerFilePath] string hier = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(hier)!, "..", ".."));

    /// <summary>Eine Datei im Projektordner.</summary>
    public static string Datei(params string[] teile)
        => Path.Combine(new[] { Wurzel() }.Concat(teile).ToArray());

    /// <summary>Die Rümpfe aller öffentlichen Methoden einer Datei, nach Namen.</summary>
    public static Dictionary<string, string> OeffentlicheRuempfe(string datei)
    {
        var zeilen = File.ReadAllLines(datei);
        var treffer = new Dictionary<string, string>(StringComparer.Ordinal);

        for (var i = 0; i < zeilen.Length; i++)
        {
            var zeile = zeilen[i];
            if (!zeile.StartsWith("    public ", StringComparison.Ordinal) ||
                !zeile.Contains('(', StringComparison.Ordinal))
            {
                continue;
            }

            treffer[Name(zeile)] = string.Join("\n", Block(zeilen, i));
        }

        return treffer;
    }

    /// <summary>Der Rumpf genau einer Methode, über ihren Namen gefunden.</summary>
    /// <remarks>
    /// <para>Auch für <c>.razor</c>: Dort stehen die Methoden im <c>@code</c>-Block und
    /// tragen andere Vorzeichen als in einer <c>.cs</c>-Datei.</para>
    /// <para><b>Die Zeile muss eine Deklaration sein</b>, nicht irgendein Vorkommen des
    /// Namens. In einer <c>.razor</c>-Datei steht der Aufruf im Markup weit oben —
    /// <c>@onclick="() =&gt; ProbeAsync(konto)"</c> am Knopf, die Methode selbst erst
    /// mehrere hundert Zeilen tiefer im <c>@code</c>-Block. Wer das erste Vorkommen nimmt,
    /// zählt Klammern ab dem Markup und bekommt Unfug zurück.</para>
    /// </remarks>
    public static string Rumpf(string datei, string name)
    {
        var zeilen = File.ReadAllLines(datei);

        for (var i = 0; i < zeilen.Length; i++)
        {
            var zeile = zeilen[i];
            if (!zeile.Contains(' ' + name + '(', StringComparison.Ordinal) ||
                !Deklaration(zeile))
            {
                continue;
            }

            return string.Join("\n", Block(zeilen, i));
        }

        throw new InvalidOperationException(
            $"In {Path.GetFileName(datei)} steht keine Methode namens {name}.");
    }

    /// <summary>Von dieser Zeile bis zur schließenden Klammer, über die Tiefe gezählt.</summary>
    public static IEnumerable<string> Block(string[] zeilen, int ab)
    {
        var tiefe = 0;
        var begonnen = false;

        for (var i = ab; i < zeilen.Length; i++)
        {
            foreach (var z in zeilen[i])
            {
                if (z == '{')
                {
                    tiefe++;
                    begonnen = true;
                }
                else if (z == '}')
                {
                    tiefe--;
                }
            }

            yield return zeilen[i];

            if (begonnen && tiefe <= 0)
            {
                yield break;
            }
        }
    }

    /// <summary>Ob diese Zeile eine Methode erklärt und sie nicht bloß aufruft.</summary>
    private static bool Deklaration(string zeile)
        => zeile.TrimStart().StartsWith("public ", StringComparison.Ordinal)
        || zeile.TrimStart().StartsWith("private ", StringComparison.Ordinal)
        || zeile.TrimStart().StartsWith("internal ", StringComparison.Ordinal)
        || zeile.TrimStart().StartsWith("protected ", StringComparison.Ordinal)
        || zeile.TrimStart().StartsWith("static ", StringComparison.Ordinal);

    private static string Name(string zeile)
    {
        var klammer = zeile.IndexOf('(', StringComparison.Ordinal);
        return zeile[..klammer].Split(' ', StringSplitOptions.RemoveEmptyEntries)[^1];
    }
}
