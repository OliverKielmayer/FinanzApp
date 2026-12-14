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

    /// <summary>Jede angezeigte Zahl beschreibt den Lauf, nicht den letzten Durchgang.</summary>
    /// <remarks>
    /// <para>Ein Lauf besteht aus mehreren Durchgängen; welcher davon der letzte ist, hängt
    /// allein daran, wo die Zeitgrenze zuschlug. Ihn stellvertretend anzuzeigen heißt, eine
    /// zufällig geschnittene Scheibe als Ergebnis auszugeben.</para>
    /// <para>Am 14.12.2026 stand nach einem vollständigen Lauf „0 lagen schon da“ — während
    /// der erste Durchgang über fünfhundert Belege wiedererkannt hatte. Der letzte umfasste
    /// nur einen kurzen Rest, und ausgerechnet der beschrieb die Anzeige.</para>
    /// <para>Zwei der vier Zahlen waren beim Einbau des Fortsetzens stehengeblieben. Addieren
    /// war vorher tatsächlich falsch — da fing jeder Durchgang vorn an und hätte dieselbe Datei
    /// mehrfach gezählt. Seit die Durchgänge getrennte Abschnitte abdecken, ist es richtig.
    /// Eine Regel, die durch einen Umbau ihr Vorzeichen wechselt, und niemand sieht es.</para>
    /// </remarks>
    [Theory]
    [InlineData("uebernommen")]
    [InlineData("dubletten")]
    [InlineData("uebersprungen")]
    [InlineData("fehlgeschlagen")]
    public void Jede_Zahl_summiert_ueber_alle_Durchgaenge(string zahl)
    {
        var text = Schirm();
        var schleife = text.IndexOf("while (!anhalten)", StringComparison.Ordinal);

        Assert.True(schleife > 0, "Die Schleife über die Durchgänge ist nicht zu finden.");

        var rumpf = text[schleife..];
        var zuweisung = Regex.Match(rumpf, $@"\b{zahl}\s*(?<art>\+?=)\s*ergebnis\.");

        Assert.True(zuweisung.Success, $"„{zahl}“ wird im Durchgang gar nicht gesetzt.");
        Assert.Equal("+=", zuweisung.Groups["art"].Value);
    }

    /// <summary>Die Anzeige behauptet nicht mehr, den letzten Durchgang zu beschreiben.</summary>
    [Fact]
    public void Die_Anzeige_spricht_nicht_vom_letzten_Durchgang()
    {
        Assert.DoesNotContain("Im letzten Durchgang", Schirm());
    }

    /// <summary>Ein Lauf endet nie, ohne etwas zu sagen.</summary>
    /// <remarks>
    /// <para>Am 13.12.2026 stand nach einem Lauf vom Telefon „Abgebrochen“ da, alle Zahlen auf
    /// null und kein Hinweis. Durch den Quelltext gelesen gibt es diesen Weg nicht: Jeder
    /// Abbruch setzt eine Meldung, der saubere Schluss heißt „Fertig“. Also wurde ein Weg
    /// genommen, den niemand vorgesehen hatte.</para>
    /// <para>Daraus folgt nicht, den Weg zu suchen, sondern ihn unmöglich zu machen: Wer nicht
    /// sagen kann, was passiert ist, sagt wenigstens das. Ein Schirm, der schweigt, schickt die
    /// Suche an die falsche Stelle — hier zwei Abende lang.</para>
    /// </remarks>
    [Fact]
    public void Ein_Lauf_ohne_jede_Meldung_sagt_wenigstens_das()
    {
        var schluss = Regex.Match(Schirm(), @"finally\s*\{(?<rumpf>(?:[^{}]|\{[^{}]*\})*)\}");

        Assert.True(schluss.Success, "Kein finally-Block zu finden.");
        Assert.Contains("hinweis.Length == 0", schluss.Groups["rumpf"].Value);
    }

    /// <summary>Ein zweiter Druck startet keinen zweiten Lauf.</summary>
    /// <remarks>
    /// Zwei Läufe räumen einander die Anzeige leer: Der zweite setzt alles zurück, der erste
    /// schreibt beim Beenden „laeuft = false“ darüber. Übrig bleibt ein Schirm, der behauptet,
    /// fertig zu sein, während noch gearbeitet wird — genau das Bild vom 13.12.2026.
    /// </remarks>
    [Fact]
    public void Ein_zweiter_Druck_startet_keinen_zweiten_Lauf()
    {
        var text = Schirm();
        var beginn = text.IndexOf("private async Task NachziehenAsync()", StringComparison.Ordinal);

        Assert.True(beginn > 0, "Die Methode ist nicht zu finden.");

        var kopf = text[beginn..];
        var wache = kopf.IndexOf("if (laeuft)", StringComparison.Ordinal);
        var ersteZuweisung = kopf.IndexOf("laeuft = true", StringComparison.Ordinal);

        Assert.True(wache > 0, "Keine Wache gegen den zweiten Druck.");
        Assert.True(ersteZuweisung > 0, "Der Start ist nicht zu finden.");
        Assert.True(
            wache < ersteZuweisung,
            "Die Wache steht hinter dem Start — dann hat sie nichts zu wachen.");
    }

    /// <summary>Ein Fehler ohne Text wird wenigstens beim Namen genannt.</summary>
    [Fact]
    public void Ein_Fehler_ohne_Text_nennt_seine_Art()
    {
        Assert.Contains("ex.GetType().Name", Schirm());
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
