using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace FinanzApp.Tests;

/// <summary>
/// Jede scharfgestellte Loeschbestaetigung braucht einen Rueckweg.
/// </summary>
/// <remarks>
/// <para>Loeschen steht in dieser Anwendung hinter einem zweiten Tipp: Der erste Klick
/// stellt scharf und macht aus „Löschen“ ein „Wirklich löschen“, erst der zweite loescht.
/// Dieser Zwischenzustand ist nur dann eine Sicherung, wenn man aus ihm auch wieder
/// herauskommt.</para>
///
/// <para>Am 21.12.2026 war das an vier von sechzehn Stellen nicht so. Dort stand der
/// scharfe Knopf allein, und wer versehentlich auf „Löschen“ getippt hatte, konnte nur
/// wegnavigieren. In einer Datei trugen zwei Bestaetigungen den Rueckweg und die dritte
/// nicht — ein Versehen, keine Entscheidung.</para>
///
/// <para>Der Rueckweg hat noch eine zweite Wirkung, die man ihm nicht ansieht: Die
/// Knoepfe einer Handlungszeile strecken sich auf die volle Breite. Steht der scharfe
/// Knopf allein, wird er dadurch vierhundertsiebenundfuenfzig Punkte breit und traegt
/// sein Wort ganz links — das liest sich als Eingabefeld. Zu zweit teilen sie sich die
/// Zeile und sind gleich breit.</para>
/// </remarks>
public class LoeschRueckwegTests
{
    /// <summary>Woerter, die aus dem scharfen Zustand zurueckfuehren.</summary>
    /// <remarks>
    /// <para><b>„Auswahl aufheben" stand bis zum 27.12.2026 mit in dieser Liste und ist
    /// seitdem heraus.</b> In einer Auswahlleiste fuehrt es zwar aus dem scharfen Zustand
    /// heraus — aber es nimmt die Auswahl mit. Wer versehentlich auf „Löschen" getippt hat,
    /// verliert damit die vierzig Zeilen, die er vorher einzeln angehakt hat. Das ist kein
    /// Rueckweg, das ist ein zweiter Verlust.</para>
    /// <para>Ein Rueckweg nimmt den Zustand zurueck und sonst nichts. Beide Auswahlleisten
    /// des Hauses tragen deshalb jetzt „Behalten" neben dem scharfen Knopf; „Auswahl
    /// aufheben" steht weiter daneben und tut, was es sagt.</para>
    /// </remarks>
    private static readonly string[] Rueckwege =
        ["Behalten", "Abbrechen", "Doch nicht"];

    [Fact]
    public void Jede_Loeschbestaetigung_hat_einen_Rueckweg_daneben()
    {
        var bildschirme = Directory.GetFiles("Bildschirme", "*.razor", SearchOption.AllDirectories);

        Assert.True(bildschirme.Length > 20,
            $"Nur {bildschirme.Length} Bildschirme angesehen — die Suche greift zu kurz. "
            + "Ohne genug Dateien findet das Folgende nichts und bestaetigt sich selbst.");

        var gefunden = 0;
        var ohne = new List<string>();

        foreach (var pfad in bildschirme)
        {
            var text = OhneKommentare(File.ReadAllText(pfad));

            foreach (Match knopf in Regex.Matches(
                text, @"<button[^>]*btn-danger[^>]*>((?:(?!</button>).)*?)</button>",
                RegexOptions.Singleline))
            {
                var beschriftung = Regex.Replace(
                    Regex.Replace(knopf.Groups[1].Value, "<[^>]+>", string.Empty), @"\s+", " ").Trim();

                // Nur der scharfe Zustand. Der erste Knopf heisst schlicht „Löschen“ und
                // braucht keinen Rueckweg — ihn zu druecken ist selbst noch keiner.
                if (!beschriftung.Contains("Wirklich", StringComparison.Ordinal)) { continue; }

                gefunden++;

                var kasten = Huelle(text, knopf.Index);
                if (!Rueckwege.Any(w => Regex.IsMatch(kasten, @">\s*" + Regex.Escape(w) + @"\s*<")))
                {
                    ohne.Add($"{Path.GetFileName(pfad)}: „{Kuerzen(beschriftung)}“");
                }
            }
        }

        Assert.True(gefunden >= 14,
            $"Nur {gefunden} Loeschbestaetigungen gefunden, erwartet werden mindestens vierzehn. "
            + "Findet der Messgriff nichts, schweigt diese Pruefung aus dem falschen Grund.");

        Assert.True(ohne.Count == 0,
            "Ohne Rueckweg steht der scharfgestellte Loeschknopf allein — wer versehentlich "
            + "getippt hat, kann nur wegnavigieren:"
            + Environment.NewLine + "   " + string.Join(Environment.NewLine + "   ", ohne));
    }

    [Fact]
    public void Der_Messgriff_findet_eine_Huelle_auch_bei_verschachtelten_Kaesten()
    {
        // Selbstprobe: Ohne sie koennte Huelle() immer den ganzen Text liefern, und dann
        // faende sich irgendwo auf der Seite immer irgendein „Behalten“.
        const string Text = """
            <div class="aussen">
              <div class="erste"><button class="btn-danger">Wirklich löschen</button></div>
              <div class="zweite"><button>Behalten</button></div>
            </div>
            """;

        var kasten = Huelle(Text, Text.IndexOf("<button", StringComparison.Ordinal));

        Assert.Contains("erste", kasten, StringComparison.Ordinal);
        Assert.DoesNotContain("Behalten", kasten, StringComparison.Ordinal);
    }

    /// <summary>
    /// Der naechste umschliessende &lt;div&gt;…&lt;/div&gt;-Kasten um die Stelle.
    /// </summary>
    private static string Huelle(string text, int stelle)
    {
        var auf = text.LastIndexOf("<div", stelle, StringComparison.Ordinal);

        while (auf >= 0)
        {
            var tiefe = 0;
            var k = auf;

            while (k < text.Length)
            {
                if (string.CompareOrdinal(text, k, "<div", 0, 4) == 0) { tiefe++; k += 4; }
                else if (string.CompareOrdinal(text, k, "</div>", 0, 6) == 0)
                {
                    tiefe--; k += 6;
                    if (tiefe == 0) { break; }
                }
                else { k++; }
            }

            if (k > stelle) { return text[auf..Math.Min(k, text.Length)]; }

            auf = auf == 0 ? -1 : text.LastIndexOf("<div", auf - 1, StringComparison.Ordinal);
        }

        return text;
    }

    private static string OhneKommentare(string text)
        => Regex.Replace(text, @"@\*.*?\*@", " ", RegexOptions.Singleline);

    private static string Kuerzen(string wort)
        => wort.Length <= 34 ? wort : wort[..34] + "…";
}
