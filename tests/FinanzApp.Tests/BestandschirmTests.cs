using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Der Schirm „Bestand nachziehen“ muss sein Ergebnis behalten.
/// </summary>
/// <remarks>
/// <para>Am 13.12.2026 hat ein Lauf vom Telefon aus nichts mitgebracht — richtig so, es lag
/// schon alles in der Ablage. Danach stand der Schirm da wie vorher: kein Ergebnis, keine
/// Zahl, kein Hinweis. Er sah aus, als hätte niemand gedrückt.</para>
/// <para>Die Bedingung lautete <c>laeuft || uebernommen &gt; 0 || fertig</c>. Ein Lauf ohne
/// neue Belege erfüllt keine davon. Mit dem Block verschwand auch der Hinweis, der erklärt
/// hätte, warum abgebrochen wurde — also genau die Nachricht, die man zum Nachsehen braucht.
/// Das ist der teure Teil: Nicht dass nichts dastand, sondern dass die Begründung mit
/// weggeworfen wurde.</para>
/// </remarks>
public sealed class BestandschirmTests
{
    private static string Schirm()
        => File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "Bildschirme", "Pages", "ArchiveImport.razor"));

    /// <summary>Der Ergebnisblock hängt nicht daran, dass etwas übernommen wurde.</summary>
    [Fact]
    public void Ein_Lauf_ohne_neue_Belege_hinterlaesst_trotzdem_ein_Ergebnis()
    {
        var bedingungen = Regex.Matches(Schirm(), @"@if \((?<teil>[^)]*)\)")
            .Select(t => t.Groups["teil"].Value)
            .ToList();

        Assert.NotEmpty(bedingungen);

        // Keine Anzeige haengt daran, dass eine Zahl ueber null steht. Null ist ein Ergebnis.
        Assert.DoesNotContain(bedingungen, b => b.Contains("uebernommen > 0"));

        // Und es gibt eine, die nur sagt: Es wurde gedrueckt.
        Assert.Contains(bedingungen, b => b.Contains("gelaufen"));
    }

    /// <summary>Nach einem Lauf steht die Marke, egal wie er endete.</summary>
    /// <remarks>
    /// Im <c>finally</c> und nicht am Ende des Versuchs: Sonst setzte sie der Abbruch nie,
    /// und gerade dort wird der Hinweis gebraucht.
    /// </remarks>
    [Fact]
    public void Die_Marke_wird_auch_nach_einem_Abbruch_gesetzt()
    {
        var text = Schirm();

        var schluss = Regex.Match(text, @"finally\s*\{(?<rumpf>[^}]*)\}");

        Assert.True(schluss.Success, "Kein finally-Block zu finden.");
        Assert.Contains("gelaufen = true", schluss.Groups["rumpf"].Value);
    }

    /// <summary>Ein Abbruch heißt nicht „Fertig“.</summary>
    /// <remarks>
    /// Sonst behauptete die Überschrift das Gegenteil dessen, was der Hinweis darunter sagt —
    /// und die größere Schrift gewinnt.
    /// </remarks>
    [Fact]
    public void Ein_Abbruch_nennt_sich_nicht_fertig()
    {
        Assert.Contains("\"Abgebrochen\"", Schirm());
    }

    /// <summary>Die Abbruchmeldung nennt auch den Fall, der am Telefon eintritt.</summary>
    /// <remarks>
    /// Die alte Fassung nannte nur die Zeitgrenze. Am Telefon reicht aber ein gesperrter
    /// Bildschirm, und dann sucht man an der falschen Stelle.
    /// </remarks>
    [Fact]
    public void Die_Abbruchmeldung_nennt_den_gesperrten_Bildschirm()
    {
        var text = Schirm();

        Assert.Contains("TaskCanceledException", text);
        Assert.Contains("gesperrter Bildschirm", text);
    }
}
