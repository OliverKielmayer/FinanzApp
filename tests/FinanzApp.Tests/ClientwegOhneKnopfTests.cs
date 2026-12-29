using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Jeder Weg, den der Client kennt, wird von irgendeinem Bildschirm gegangen.
/// </summary>
/// <remarks>
/// <para><b>Der Anlass.</b> Ein Endpunkt lag zwei Tage eingecheckt und war nie erreichbar: Der
/// Dienst stand, der Vertrag stand, der Aufruf im Client stand — nur drückte ihn nichts. Es
/// gab keinen Fehler, nirgends. Die Schwesterprüfung
/// <see cref="EndpunktwegeTests"/> hält Client und Server nebeneinander und hätte das nicht
/// gesehen: Dort stimmte alles.</para>
/// <para><b>Was hier geprüft wird.</b> Die andere Hälfte derselben Kette — vom Bildschirm zum
/// Client. Eine Methode in <c>FinanzAppApiExtensions</c>, die kein Bildschirm ruft, ist eine
/// Leitung, die ins Leere geht: gebaut, geprüft, bezahlt und unbenutzbar.</para>
/// <para><b>Warum eine Liste und kein Verbot.</b> Nicht jeder ungenutzte Weg ist ein Fehler —
/// manche warten auf einen Bildschirm, der noch kommt. Die Liste macht nur den Unterschied
/// sichtbar: Wer einen Weg baut, ohne ihn anzuschließen, trägt ihn ein; wer ihn anschließt,
/// trägt ihn aus. Beides ist eine Zeile. Aber keines geschieht mehr unbemerkt.</para>
/// </remarks>
public sealed class ClientwegOhneKnopfTests
{
    /// <summary>
    /// Wege, die der Client kennt und die kein Bildschirm geht — Stand 29.12.2026: keiner.
    /// </summary>
    /// <remarks>
    /// <para>Jede Zeile wäre eine offene Frage, keine Festlegung: Entweder fehlt der Knopf,
    /// oder der Weg kann weg. Beides entscheidet nicht diese Prüfung.</para>
    /// <para><b>Leer, und dafür gibt es den Mindestfang weiter unten.</b> Eine leere Liste
    /// verträgt sich mit einer Suche, die gar nichts findet — dann wäre diese Prüfung still
    /// grün und bewiese nichts. Gemessen: Mit gefüllter Liste fängt die Prüfung eine blinde
    /// Suche auch ohne den Mindestfang; leer ist er der einzige Wächter.</para>
    /// </remarks>
    private static readonly HashSet<string> OhneBildschirm = [];

    /// <summary>Der Name jeder Erweiterungsmethode auf <c>FinanzAppApi</c>.</summary>
    /// <remarks>
    /// Zwei Formen, weil beide im Quelltext vorkommen: der Parameter in derselben Zeile wie
    /// der Name, und der Parameter auf der nächsten. Kein <c>.*?</c> über die ganze Datei —
    /// das hat an dieser Stelle schon einmal den Stapel gesprengt.
    /// </remarks>
    private static IReadOnlySet<string> Clientwege()
    {
        var quelle = File.ReadAllText(Quelltext.Datei(
            "src", "FinanzApp.Client", "Services", "FinanzAppApiExtensions.cs"));

        var namen = Regex
            .Matches(quelle, @"public static [^\n(]+?\b(\w+)\(\s*\r?\n?\s*this FinanzAppApi")
            .Select(t => t.Groups[1].Value)
            .ToHashSet();

        Assert.True(
            namen.Count > 100,
            $"Nur {namen.Count} Clientwege erkannt — der Ausdruck trifft nicht mehr.");

        return namen;
    }

    /// <summary>Alles, was in Bildschirmen und ihren Hilfsklassen steht.</summary>
    private static string Bildschirme()
    {
        var wurzel = Path.Combine(Quelltext.Wurzel(), "src", "FinanzApp.Client");

        var dateien = Directory
            .EnumerateFiles(wurzel, "*", SearchOption.AllDirectories)
            .Where(p => (p.EndsWith(".razor", StringComparison.Ordinal)
                      || p.EndsWith(".cs", StringComparison.Ordinal))
                     && !p.EndsWith("FinanzAppApiExtensions.cs", StringComparison.Ordinal));

        return string.Join("\n", dateien.Select(File.ReadAllText));
    }

    [Fact]
    public void Jeder_Clientweg_wird_von_einem_Bildschirm_gegangen()
    {
        var bildschirme = Bildschirme();

        var tot = Clientwege()
            .Where(name => !Regex.IsMatch(bildschirme, @"\b" + Regex.Escape(name) + @"\s*\("))
            .ToHashSet();

        var neu = tot.Except(OhneBildschirm).Order().ToList();
        var angeschlossen = OhneBildschirm.Except(tot).Order().ToList();

        Assert.True(
            neu.Count == 0,
            "Diese Wege kennt der Client, aber kein Bildschirm geht sie. Entweder fehlt der "
            + "Knopf, oder der Weg kann weg — eintragen allein ist keine Antwort:\n  "
            + string.Join("\n  ", neu));

        Assert.True(
            angeschlossen.Count == 0,
            "Diese Wege sind inzwischen angeschlossen und gehören aus der Liste:\n  "
            + string.Join("\n  ", angeschlossen));
    }
}
