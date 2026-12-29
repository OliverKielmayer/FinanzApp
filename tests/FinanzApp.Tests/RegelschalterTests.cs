using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Der Regelschalter: Aus einer Zuordnung wird keine Regel, solange niemand zustimmt.
/// </summary>
/// <remarks>
/// <para><b>Der Fehler, gegen den das steht.</b> Ein Tipp auf einen Kategorie-Chip hat
/// zweierlei getan: die Buchung eingeordnet — und eine Regel auf das erste Wort des
/// Empfaengers geschrieben, die jeden kuenftigen Import desselben Zahlungspartners
/// einordnet. Der Schalter dafuer stand bei jeder Buchung neu auf an. An einem einzigen
/// Abend hat das mehrfach zugeschlagen: Regeln neu angelegt, bestehende ueberschrieben, eine
/// davon zweimal hintereinander, sodass die zweite die erste still verdraengte. Nichts davon
/// war gewollt, und keine Meldung hat es gesagt.</para>
/// <para>Die Vorgabe ist darum aus. Das Umlegen des Schalters IST die Zustimmung. Wer eine
/// Regel will, bekommt sie weiterhin in einem Griff — aber in einem bewussten.</para>
/// <para>Drei Stellen, nicht eine: das Feld der Seite, das Zuruecksetzen beim Oeffnen einer
/// Buchung, und die Vorgabe des Bausteins selbst. Faellt eine davon auf „an" zurueck, ist
/// der Automatismus wieder da — einmal fuer alle Buchungen, einmal ab der zweiten, einmal
/// fuer jeden kuenftigen Aufrufer, der nichts bindet.</para>
/// <para>Die vierte Pruefung haelt den Schalter am Leben. Waere er aus dem Blatt
/// verschwunden, koennte bei dieser Vorgabe nie wieder eine Regel entstehen: Der Weg waere
/// dann nicht sicherer, sondern zu.</para>
/// <para>Was hier NICHT geprueft wird: der Importschirm. Der traegt denselben Schalter,
/// zeigt aber das Muster im Klartext, zaehlt vor dem Uebernehmen mit, wie viele Regeln
/// daraus werden, und schreibt erst beim Uebernehmen. Dort wird vorher gesagt, was
/// geschieht — hier geschah es wortlos.</para>
/// </remarks>
public sealed class RegelschalterTests
{
    private static string Schirm()
        => File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "Bildschirme", "Pages", "Accounts.razor"));

    private static string Blatt()
        => File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "Bildschirme", "Components", "CategorySheet.razor"));

    [Fact]
    public void Das_Feld_der_Seite_steht_auf_aus()
    {
        var treffer = Regex.Match(Schirm(), @"private\s+bool\s+rememberRule\b(?<rest>[^;]*);");

        Assert.True(treffer.Success, "Das Feld rememberRule steht nicht mehr in Accounts.razor.");
        Assert.DoesNotContain("true", treffer.Groups["rest"].Value, StringComparison.Ordinal);
    }

    [Fact]
    public void Das_Oeffnen_einer_Buchung_schaltet_die_Regel_nicht_ein()
    {
        var treffer = Regex.Match(
            Schirm(), @"private\s+void\s+OpenSheet\s*\([^)]*\)\s*\{(?<rumpf>[^}]*)\}");

        Assert.True(treffer.Success, "OpenSheet steht nicht mehr in Accounts.razor.");

        var rumpf = treffer.Groups["rumpf"].Value;
        Assert.Contains("rememberRule = false;", rumpf, StringComparison.Ordinal);
        Assert.DoesNotContain("rememberRule = true", rumpf, StringComparison.Ordinal);
    }

    [Fact]
    public void Die_Vorgabe_des_Bausteins_steht_auf_aus()
    {
        var treffer = Regex.Match(
            Blatt(), @"public\s+bool\s+RememberRule\s*\{[^}]*\}(?<rest>[^\r\n]*)");

        Assert.True(treffer.Success, "Der Parameter RememberRule steht nicht mehr im Blatt.");
        Assert.DoesNotContain("true", treffer.Groups["rest"].Value, StringComparison.Ordinal);
    }

    [Fact]
    public void Der_Schalter_steht_weiterhin_im_Blatt()
    {
        var blatt = Blatt();

        Assert.Contains("checked=\"@RememberRule\"", blatt, StringComparison.Ordinal);
        Assert.Contains("RememberRuleChanged", blatt, StringComparison.Ordinal);
    }
}
