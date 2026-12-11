using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Knopfreihen, die am Telefon die ganze Breite nehmen, duerfen das am Bildschirm nicht.
/// </summary>
/// <remarks>
/// <para>Im Posteingang trug jeder Eintrag zwei Knoepfe untereinander, jeder ueber die volle
/// Breite — am Bildschirm gemessen tausend Bildpunkte je Knopf. Bei zweiundzwanzig
/// Eintraegen war das mehr als die halbe Seite, und keiner der Knoepfe wurde dadurch
/// leichter zu treffen.</para>
/// <para>Die Prueflinge sind zwei: dass es die Regel gibt — und dass sie <em>hinter</em>
/// der Grundregel steht. Daran ist der erste Versuch gescheitert: Der Block lag bei den
/// uebrigen Tablet-Regeln, die Grundregel zweitausend Zeilen weiter unten, und bei gleicher
/// Spezifitaet gewinnt die spaetere — auch gegen einen Media-Block. Sichtbar war davon
/// nichts; die Seite blieb einfach gleich lang.</para>
/// </remarks>
public sealed class KnopfreihenTests
{
    private static string Stilblatt()
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Stilblaetter", "app.css"));

    /// <summary>Am Telefon stehen die Knoepfe untereinander.</summary>
    /// <remarks>
    /// Nebeneinander waeren sie dort zu eng, und ein Daumen trifft eine breite Flaeche
    /// besser als eine schmale.
    /// </remarks>
    [Fact]
    public void Am_Telefon_stehen_die_Knoepfe_untereinander()
    {
        var regel = Regex.Match(Stilblatt(), @"(?m)^\.doc-actions \{[^}]*\}", RegexOptions.Singleline);

        Assert.True(regel.Success, "Die Grundregel der Knopfreihe gibt es nicht mehr.");
        Assert.Contains("flex-direction: column", regel.Value, StringComparison.Ordinal);
    }

    /// <summary>Ab Tablet stehen sie nebeneinander und nehmen nur ihre Breite.</summary>
    [Fact]
    public void Ab_Tablet_stehen_sie_nebeneinander()
    {
        var block = AbTabletFuerKnopfreihen();

        Assert.Contains("flex-direction: row", block, StringComparison.Ordinal);

        // Ohne das streckt die Reihe sie wieder auf gleiche Breite, und gewonnen waere
        // nur die halbe Hoehe.
        Assert.Contains("flex: none", block, StringComparison.Ordinal);
    }

    /// <summary>
    /// Die Regel steht hinter der Grundregel, sonst hebt diese sie wieder auf.
    /// </summary>
    /// <remarks>
    /// Beide treffen dasselbe mit derselben Spezifitaet. Ein Media-Block aendert daran
    /// nichts — allein die Reihenfolge entscheidet. Stuende er davor, waere die Regel da
    /// und ohne jede Wirkung: der unangenehmste Zustand, weil er beim Lesen richtig
    /// aussieht.
    /// </remarks>
    [Fact]
    public void Die_Regel_steht_hinter_der_Grundregel()
    {
        // Jede Regel, die der Knopfreihe eine Richtung gibt, in der Reihenfolge des
        // Stilblatts. Die letzte gewinnt — und sie muss die fuer nebeneinander sein.
        var richtungen = Regex.Matches(
                Stilblatt(), @"\.doc-actions \{[^}]*?flex-direction: (row|column)", RegexOptions.Singleline)
            .Select(m => m.Groups[1].Value)
            .ToArray();

        Assert.Equal(["column", "row"], richtungen);
    }

    /// <summary>Der Block, der die Knopfreihe ab Tablet umstellt.</summary>
    private static string AbTabletFuerKnopfreihen()
    {
        var blatt = Stilblatt();
        var grund = blatt.IndexOf("\n.doc-actions {", StringComparison.Ordinal);
        Assert.True(grund > 0, "Die Grundregel der Knopfreihe gibt es nicht mehr.");

        var block = blatt.IndexOf("@media (min-width: 768px)", grund, StringComparison.Ordinal);
        Assert.True(block > 0, "Hinter der Grundregel steht kein Block fuer Tabletbreite.");

        var ende = blatt.IndexOf("\n}", blatt.IndexOf("\n  }", block, StringComparison.Ordinal),
            StringComparison.Ordinal);
        return blatt[block..(ende + 2)];
    }
}
