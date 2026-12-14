namespace FinanzApp.Tests;

/// <summary>
/// Das Feld, in dem ein Beleg ausgewählt wird.
/// </summary>
/// <remarks>
/// <para>Es ging vorher leer auf: eine Überschrift, ein leeres Suchfeld, sonst nichts. Am
/// Vertrag trägt das, denn wer von dort kommt, weiß, welchen Beleg er sucht. An einer Zeile,
/// die aus einer Mail entstanden ist, weiß er es nicht — und stand vor einem Feld, in dem es
/// nichts auszuwählen gab.</para>
/// <para>Dazu kam, dass ein halbes Wort einen grossen Teil der Ablage traf — die Liste
/// wurde dann länger als der Schirm.</para>
/// </remarks>
public sealed class BelegwahlTests
{
    private static string Feld()
        => File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "Bildschirme", "Components", "DocumentAttach.razor"));

    /// <summary>Ohne Eingabe steht trotzdem etwas da.</summary>
    [Fact]
    public void Das_Feld_geht_nicht_leer_auf()
    {
        var text = Feld();

        Assert.Contains("OnInitializedAsync", text);
        Assert.Contains("GetDocumentsAsync", text);
    }

    /// <summary>
    /// Was ohne Eingabe dasteht, stammt aus der Ablage und nicht aus der Suche.
    /// </summary>
    /// <remarks>
    /// Die Unterscheidung ist der Kern: Die Suche liefert bei leerer Eingabe absichtlich
    /// nichts. Ein Vorschlag, der an ihr hinge, wäre wieder eine leere Liste.
    /// </remarks>
    [Fact]
    public void Der_Vorschlag_haengt_nicht_an_der_Suche()
    {
        var text = Feld();
        var beginn = text.IndexOf("protected override async Task OnInitializedAsync()",
            StringComparison.Ordinal);

        Assert.True(beginn > 0, "Das Holen des Vorschlags ist nicht zu finden.");

        var rumpf = text[beginn..];
        var ende = rumpf.IndexOf("private async Task OnSearchInput", StringComparison.Ordinal);

        Assert.True(ende > 0, "Die Suche steht nicht dahinter — der Ausschnitt stimmt nicht.");

        rumpf = rumpf[..ende];
        Assert.DoesNotContain("SearchDocumentsAsync", rumpf);
    }

    /// <summary>Was schon hängt, steht auch im Vorschlag nicht.</summary>
    /// <remarks>
    /// Dieselbe Regel wie bei den Treffern. Ein Klick, der nichts tut, darf eine Liste nicht
    /// anbieten — und im Vorschlag stünde er ganz oben, weil der zuletzt abgelegte Beleg
    /// meistens genau der ist, den jemand gerade angehängt hat.
    /// </remarks>
    [Fact]
    public void Der_Vorschlag_laesst_aus_was_schon_haengt()
    {
        var text = Feld();
        var beginn = text.IndexOf("protected override async Task OnInitializedAsync()",
            StringComparison.Ordinal);

        Assert.True(beginn > 0, "Das Holen des Vorschlags ist nicht zu finden.");

        var ende = text.IndexOf("private async Task OnSearchInput", beginn, StringComparison.Ordinal);
        var rumpf = text[beginn..ende];

        Assert.Contains("Linked.Contains", rumpf);
    }

    /// <summary>Die Liste hat ein Ende.</summary>
    /// <remarks>
    /// Eine Liste ohne Ende ist keine Auswahl, sondern die Ablage noch einmal. Der
    /// Deckel gilt für beides — für die Treffer wie für den Vorschlag —, weil beide durch
    /// dieselbe Zeile laufen.
    /// </remarks>
    [Fact]
    public void Die_Liste_ist_gedeckelt()
    {
        // Genau die eine Zeile und nicht die Datei: Die erste Fassung suchte überall und
        // fand den Deckel beim Vorschlag wieder, auch nachdem er aus der Liste entfernt war
        // — die Eichung blieb grün.
        var zeile = Feld().Split('\n')
            .Single(z => z.Contains("Angezeigt =>", StringComparison.Ordinal));

        Assert.Contains("Take(Hoechstens)", zeile);

        // Und der Rest wird nicht verschwiegen.
        Assert.Contains("und @Weitere weitere", Feld());
    }
}
