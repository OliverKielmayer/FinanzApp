using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Jedes Kästchen des Kalenders hat einen Namen, den man vorlesen kann.
/// </summary>
/// <remarks>
/// <para>Im Kästchen steht nur die Tageszahl. Der Monat hängt über dem Gitter, die Wochentage
/// stehen in einer Kopfzeile, die mit keiner Zelle verbunden ist, und die Marken darin sind
/// Abkürzungen. Vorgelesen ergab das „elf“ und danach Bruchstücke.</para>
/// <para><b>Warum das eine Prüfung braucht.</b> Eine fehlende Beschriftung sieht man nicht:
/// Die Seite sieht richtig aus, die Maus trifft, der Bildschirm zeigt alles. Nur wer sie
/// nicht sieht, merkt es — und der sagt es niemandem, weil der Kalender für ihn einfach nie
/// benutzbar war.</para>
/// </remarks>
public sealed class KalenderNamenTests
{
    private static string Seite()
        => File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "Bildschirme", "Pages", "Calendar.razor"));

    /// <summary>Das Kästchen trägt eine Beschriftung, und zwar die vom Namensgeber.</summary>
    /// <remarks>
    /// Nur nach <c>aria-label=</c> zu fragen reichte nicht: Eine Beschriftung, die das Datum
    /// an Ort und Stelle formatiert, bestand das — und verschwieg dabei, ob an dem Tag etwas
    /// ansteht. Der Namensgeber blieb daneben stehen, ungenutzt. Darum wird hier die
    /// Verbindung geprüft und nicht das Vorhandensein zweier Teile.
    /// </remarks>
    [Fact]
    public void Jedes_Kaestchen_traegt_eine_Beschriftung()
    {
        var kaestchen = Regex.Match(
            Seite(), @"<button[^>]*class=""cal-day[^>]*>", RegexOptions.Singleline);

        Assert.True(kaestchen.Success, "Kein Kästchen im Kalender gefunden.");
        Assert.Contains(@"aria-label=""@Tagesname(", kaestchen.Value);
    }

    /// <summary>Die Zeile, mit der der Namensgeber antwortet.</summary>
    /// <remarks>
    /// Sein ganzer Rumpf taugt nicht als Maßstab: Darin dürfen Bausteine stehen, die niemand
    /// mehr benutzt. Was zählt, ist, was er zurückgibt.
    /// </remarks>
    private static string Rueckgabe()
    {
        var m = Regex.Match(
            Seite(), @"private string Tagesname\(.*?\n        return ([^;]+);",
            RegexOptions.Singleline);

        Assert.True(m.Success, "Kein Namensgeber für die Kästchen.");
        return m.Groups[1].Value;
    }

    /// <summary>
    /// Die Beschriftung nennt Wochentag, Tag, Monat und Jahr — nicht nur die Zahl.
    /// </summary>
    /// <remarks>
    /// Gefragt wird nach dem Formatmuster und nicht nach dem Wort „aria-label“: Eine
    /// Beschriftung, die wieder nur <c>tag.Day</c> ausspricht, wäre keine.
    /// </remarks>
    [Fact]
    public void Die_Beschriftung_nennt_das_ganze_Datum()
    {
        Assert.Contains("dddd, d. MMMM yyyy", Rueckgabe());
    }

    /// <summary>
    /// Die Beschriftung sagt, ob an dem Tag etwas ansteht.
    /// </summary>
    /// <remarks>
    /// Das ist der einzige Grund, ein Kästchen überhaupt anzusteuern. Ohne diese Angabe
    /// müsste man zweiundvierzig Tage einzeln durchklicken, um den einen mit einem Termin zu
    /// finden — und die Marken im Kästchen liest ein Vorleseprogramm nicht mehr, sobald eine
    /// Beschriftung darübersteht.
    /// </remarks>
    [Fact]
    public void Die_Beschriftung_sagt_ob_etwas_ansteht()
    {
        // Die Rueckgabe muss den Baustein wirklich einsetzen - sonst steht der Schalter
        // mit den drei Faellen zwar da, spricht aber niemanden mehr an.
        Assert.Contains("{was}", Rueckgabe());

        var geber = Regex.Match(
            Seite(), @"private string Tagesname\(.*?\n    \}", RegexOptions.Singleline).Value;

        Assert.Contains("nichts eingetragen", geber);
        Assert.Contains("ein Eintrag", geber);
        Assert.Contains("Einträge", geber);
    }

    /// <summary>Der gewählte Tag und der heutige sind auch ohne Farbe zu erkennen.</summary>
    /// <remarks>
    /// Beide werden im Bild allein durch eine Fläche beziehungsweise einen Rahmen angezeigt.
    /// Wer die Seite vorgelesen bekommt, sähe sonst keinen Unterschied zwischen dem Tag, auf
    /// dem er steht, und den einundvierzig anderen.
    /// </remarks>
    [Fact]
    public void Gewaehlt_und_heute_stehen_nicht_nur_in_der_Farbe()
    {
        var kaestchen = Regex.Match(
            Seite(), @"<button[^>]*class=""cal-day[^>]*>", RegexOptions.Singleline).Value;

        Assert.Contains("aria-pressed=", kaestchen);
        Assert.Contains("aria-current=", kaestchen);
    }

    /// <summary>Die Kopfzeile schweigt, weil ihr Inhalt jetzt in jedem Kästchen steht.</summary>
    /// <remarks>
    /// Sonst käme vor dem ersten Tag siebenmal eine Silbe — „Mo“, „Di“, „Mi“ — die mit keiner
    /// Zelle verbunden ist und deshalb nichts erklärt.
    /// </remarks>
    [Fact]
    public void Die_Kopfzeile_wird_nicht_mit_vorgelesen()
        => Assert.Contains(@"<div class=""cal-head"" aria-hidden=""true"">", Seite());
}
