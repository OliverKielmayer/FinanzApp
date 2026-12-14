namespace FinanzApp.Tests;

/// <summary>
/// Die Vorgangszeile: der Knopf „Beleg“ und der Satz, wenn eine Zeile nirgendwohin führt.
/// </summary>
/// <remarks>
/// Der Dienst dahinter steht in <see cref="TaskBelegTests"/>. Hier steht die andere Hälfte:
/// dass es den Knopf gibt, dass er nur dort steht, wo er etwas bewirkt — und dass der Satz
/// daneben nichts mehr behauptet, was niemand nachgesehen hat.
/// </remarks>
public sealed class VorgangszeileTests
{
    private static string Schirm()
        => File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "Bildschirme", "Pages", "Tasks.razor"));

    /// <summary>Die Zeile bietet an, einen Beleg zuzuordnen.</summary>
    /// <remarks>
    /// Ohne diesen Knopf bleibt der Dienst dahinter ein Weg, den niemand geht — gebaut,
    /// geprüft, unerreichbar.
    /// </remarks>
    [Fact]
    public void Die_Zeile_bietet_einen_Beleg_an()
    {
        Assert.Contains("StartAttach", Schirm());
    }

    /// <summary>Nur wo kein Ziel steht — und nur bei selbst angelegten Vorgängen.</summary>
    /// <remarks>
    /// <para>Was die Anwendung selbst ableitet, bekommt sein Ziel bei jeder Neuberechnung
    /// frisch gesetzt. Der Knopf dort wäre einer, dessen Ergebnis beim nächsten Blick weg ist
    /// — der Dienst weist es ab, und anbieten soll die Seite es gar nicht erst.</para>
    /// <para>Und wo schon ein Ziel steht, führt die Zeile bereits irgendwohin.</para>
    /// </remarks>
    [Fact]
    public void Der_Knopf_steht_nur_wo_er_etwas_bewirkt()
    {
        var text = Schirm();
        var stelle = text.IndexOf("StartAttach(item)", StringComparison.Ordinal);

        Assert.True(stelle > 0, "Der Knopf ist nicht zu finden.");

        // Rueckwaerts bis zur Bedingung, die ihn umschliesst: Die ganze Datei zu durchsuchen
        // faende „SourceId is null“ auch an einer Stelle, die mit dem Knopf nichts zu tun hat.
        var davor = text[..stelle];
        var bedingung = davor[Math.Max(0, davor.Length - 600)..];

        Assert.Contains("TaskSource.Manual", bedingung);
        Assert.Contains("SourceId is null", bedingung);
    }

    /// <summary>Der Satz behauptet nicht mehr, die Ablage sei leer.</summary>
    /// <remarks>
    /// Er sagte „zu diesem Vorgang liegt kein Beleg in der Ablage“ — nachgesehen hatte das
    /// niemand, und bei zwei Zeilen, die „1 Anhang“ nannten, lag der Anhang sehr wohl dort.
    /// Eine Begründung, die das Nachsehen ersetzt, ist schlimmer als keine: Sie beendet die
    /// Suche.
    /// </remarks>
    [Fact]
    public void Der_Satz_behauptet_nichts_ueber_die_Ablage()
    {
        // Kommentare heraus, nicht Zeichenketten herein: Im Kommentar darueber steht der
        // alte Satz als Begruendung, und das soll er auch. Zeichenketten aus einer
        // Razor-Datei zu paaren misslingt dagegen — dort stehen Anfuehrungszeichen auch in
        // HTML-Attributen, und die Paarung verschiebt sich. Die erste Fassung dieser Pruefung
        // blieb deshalb gruen, als der alte Satz zurueckkam.
        var ohneRazorKommentar = System.Text.RegularExpressions.Regex.Replace(
            Schirm(), @"@\*.*?\*@", string.Empty,
            System.Text.RegularExpressions.RegexOptions.Singleline);

        var ohneKommentare = string.Join(
            "\n",
            ohneRazorKommentar
                .Split('\n')
                .Where(z => !z.TrimStart().StartsWith("//", StringComparison.Ordinal)));

        Assert.DoesNotContain("kein Beleg in der Ablage", ohneKommentare);
    }

    /// <summary>Und er sagt, wo es weitergeht.</summary>
    [Fact]
    public void Der_Satz_sagt_wohin()
    {
        Assert.Contains("lässt sich einer", Schirm());
    }
}
