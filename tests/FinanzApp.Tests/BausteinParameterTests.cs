using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Jeder Wert, den ein Schirm an einen Baustein übergibt, muss dort auch ankommen.
/// </summary>
/// <remarks>
/// <para><b>Der Anlass.</b> Ein Baustein bekam einen anderen Parameter — aus
/// <c>ForFolder</c> wurde <c>Kind</c> —, und die Seite davor übergab weiter den alten
/// Namen. <b>Der Bau meldete nichts.</b> Blazor prüft Parameternamen erst beim Zeichnen und
/// wirft dann eine Ausnahme mitten im Schirm. Der Fehler reiste also durch einen grünen
/// Bau und wäre erst beim Anklicken aufgefallen.</para>
/// <para>Das ist die gefährlichste Sorte: Sie sieht aus wie Erfolg. Zweitausend Prüfungen
/// hätten geschwiegen, weil keine von ihnen einen Schirm zeichnet.</para>
/// <para><b>Was hier nicht geprüft wird.</b> Bausteine aus fremden Bibliotheken —
/// <c>AuthorizeView</c>, <c>NavLink</c>, <c>CascadingValue</c> — liegen nicht im Quelltext
/// dieser Anwendung, und ihre Parameter stehen in keiner Datei hier. Sie werden übersprungen,
/// nicht beanstandet. Die Untergrenze weiter unten sorgt dafür, dass das Überspringen nicht
/// irgendwann alles verschluckt.</para>
/// </remarks>
public class BausteinParameterTests
{
    /// <summary>Ein öffnendes Tag eines Bausteins: Großbuchstabe am Anfang.</summary>
    /// <remarks>
    /// HTML-Elemente schreibt Razor klein, eigene Bausteine groß. Das trennt beide ohne
    /// Liste. Gelesen wird bis zum ersten <c>&gt;</c> — ein Attributwert mit einem
    /// Größerzeichen darin würde zu früh abbrechen, und genau deshalb ist jeder gefundene
    /// Name unten noch einmal auf seine Form geprüft.
    /// </remarks>
    private static readonly Regex Tag = new(
        @"<([A-Z]\w*)\b([^>]*)>", RegexOptions.Compiled);

    /// <summary>Ein Attribut im Tag: <c>Name="…"</c>.</summary>
    private static readonly Regex Attribut = new(
        @"(?<!\w)([A-Z]\w*)\s*=\s*""", RegexOptions.Compiled);

    /// <summary>Ein deklarierter Parameter im Baustein.</summary>
    /// <remarks>
    /// Nicht nur <c>[Parameter]</c> allein: Die Anwendung schreibt auch
    /// <c>[Parameter, EditorRequired]</c> und <c>[Parameter(CaptureUnmatchedValues = true)]</c>.
    /// Die erste Fassung las nur die bloße Form und hielt darum fast jedeübergabe für
    /// falsch — eine Prüfung, die alles beanstandet, taugt so wenig wie eine, die schweigt.
    /// </remarks>
    private static readonly Regex Deklariert = new(
        @"\[Parameter\b[^\]]*\]\s*(?:\[[^\]]*\]\s*)*public\s+[\w<>?\[\],\s\.]+?\s+(\w+)\s*\{",
        RegexOptions.Compiled | RegexOptions.Singleline);

    [Fact]
    public void Jeder_uebergebene_Parameter_existiert_im_Baustein()
    {
        var dateien = Razordateien();

        // Name des Bausteins -> seine Parameter. Mehrere Bausteine gleichen Namens gäbe es
        // nur bei doppelten Dateinamen; dann zählt die Vereinigung, und die Prüfung ist
        // nachsichtiger statt falsch.
        var bekannt = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var datei in dateien)
        {
            var name = Path.GetFileNameWithoutExtension(datei);
            if (!bekannt.TryGetValue(name, out var menge))
            {
                menge = new HashSet<string>(StringComparer.Ordinal);
                bekannt[name] = menge;
            }

            foreach (Match m in Deklariert.Matches(File.ReadAllText(datei)))
            {
                menge.Add(m.Groups[1].Value);
            }
        }

        Assert.True(bekannt.Count > 20,
            $"Nur {bekannt.Count} Bausteine gefunden — der Pfad stimmt nicht, "
            + "und eine Prüfung, die nichts ansieht, schweigt immer.");

        var geprueft = 0;
        var funde = new List<string>();

        foreach (var datei in dateien)
        {
            var zeilen = File.ReadAllLines(datei);
            var text = string.Join("\n", zeilen);

            foreach (Match tag in Tag.Matches(text))
            {
                var baustein = tag.Groups[1].Value;

                // Fremde Bausteine kennt der Quelltext nicht. Übergehen statt beanstanden.
                if (!bekannt.TryGetValue(baustein, out var parameter)) { continue; }

                foreach (Match attribut in Attribut.Matches(tag.Groups[2].Value))
                {
                    var uebergeben = attribut.Groups[1].Value;
                    geprueft++;

                    if (parameter.Contains(uebergeben)) { continue; }

                    var zeile = text[..tag.Index].Count(c => c == '\n') + 1;
                    funde.Add($"{Path.GetFileName(datei)}:{zeile} — <{baustein} {uebergeben}=…> "
                              + "gibt es dort nicht");
                }
            }
        }

        // Ohne diese Schranke bliebe die Prüfung grün, wenn der Tag-Ausdruck eines Tages
        // nichts mehr findet. Beim ersten Lauf waren es mehrere hundert.
        Assert.True(geprueft > 100,
            $"Nur {geprueft} Übergaben geprüft — der Ausdruck greift nicht mehr.");

        Assert.True(funde.Count == 0,
            "Diese Werte kommen im Baustein nicht an (der Bau meldet das nicht):\n  "
            + string.Join("\n  ", funde));
    }

    private static List<string> Razordateien()
    {
        var wurzel = Path.Combine(Quelltext.Datei("src"), "FinanzApp.Client");
        var dateien = Directory.EnumerateFiles(wurzel, "*.razor*", SearchOption.AllDirectories)
            .Where(p => p.EndsWith(".razor", StringComparison.Ordinal)
                     || p.EndsWith(".razor.cs", StringComparison.Ordinal))
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                     && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .ToList();

        Assert.True(dateien.Count > 30,
            $"Nur {dateien.Count} Razordateien gefunden — der Pfad stimmt nicht.");

        return dateien;
    }
}
