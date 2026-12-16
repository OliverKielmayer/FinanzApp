namespace FinanzApp.Tests;

/// <summary>
/// Die Belegseite: Was man mit einem Beleg vorhat, steht über seinem Bild — nicht dahinter.
/// </summary>
/// <remarks>
/// <para>Am 16.12.2026 war auf dieser Seite nichts zu erreichen. Die eingebettete Vorschau ist
/// im Stilblatt auf <c>height: min(420px, 50vh)</c> festgelegt, also auf 420 Pixel. Gemessen:
/// In der Vorschauspalte eines 1280 Pixel breiten Fensters bleiben dem Rahmen 337 Pixel Breite
/// — ein A4-Blatt steht darin bei 42 Prozent. Auf einem 595 Pixel schmalen Fenster bekommt er
/// zwar 563 Pixel Breite, aber dieselben 420 Pixel Höhe, und der Betrachter staucht die Seite
/// auf etwa ein Drittel. An keiner Breite war der Beleg zu lesen.</para>
/// <para>Teuer war nicht der unlesbare Rahmen, sondern was hinter ihm lag: „Werte übernehmen“
/// und „Als offenen Posten erfassen“ — die beiden Gründe, aus denen man einen Beleg überhaupt
/// aufruft. 420 Pixel Bild ohne Auskunft standen davor.</para>
/// <para>Diese Prüfungen messen die Reihenfolge im Quelltext, nicht das Ergebnis auf dem
/// Schirm: Im Testprojekt steht kein Darsteller für Razor, der Bausteine zeichnen könnte. Sie
/// halten damit die Entscheidung fest, nicht die Pixel. Wer sie bricht, hat die Reihenfolge
/// umgedreht oder den Rahmen wieder ungefragt aufgespannt — beides fällt auf.</para>
/// </remarks>
public sealed class BelegseitenAufbauTests
{
    private static string Baustein()
        => File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "Bildschirme", "Components", "DocumentPane.razor"));

    /// <summary>Die Stelle, an der die Vorschau frühestens auftauchen darf.</summary>
    private static int VorschauAnfang(string quelle)
    {
        var stelle = quelle.IndexOf("@if (previewOpen", StringComparison.Ordinal);
        Assert.True(stelle >= 0, "Kein Block, der die Vorschau an previewOpen hängt.");
        return stelle;
    }

    /// <summary>„Werte übernehmen“ steht über dem Bild des Belegs.</summary>
    /// <remarks>
    /// Der Weg zum Prüfschritt lag unterhalb von 420 Pixeln Vorschau. Auf einem schmalen
    /// Fenster bedeutet das: erst scrollen, dann handeln — und wer die Seite aus einem Vorgang
    /// heraus aufruft, kommt genau deswegen her.
    /// </remarks>
    [Fact]
    public void Der_Weg_zum_Pruefschritt_steht_ueber_der_Vorschau()
    {
        var quelle = Baustein();
        var handlung = quelle.IndexOf("Werte übernehmen</a>", StringComparison.Ordinal);

        Assert.True(handlung >= 0, "Der Schalter „Werte übernehmen“ ist verschwunden.");
        Assert.True(
            handlung < VorschauAnfang(quelle),
            "„Werte übernehmen“ steht wieder hinter der Vorschau.");
    }

    /// <summary>Was das Schreiben verlangt, steht ebenfalls über dem Bild.</summary>
    /// <remarks>
    /// Derselbe Grund, und hier wiegt er schwerer: An einer Forderung hängt eine Frist. Sie
    /// hinter ein Bild zu schieben, das man ohnehin nicht lesen kann, ist der teuerste Platz
    /// auf der Seite.
    /// </remarks>
    [Fact]
    public void Die_Forderung_aus_dem_Schreiben_steht_ueber_der_Vorschau()
    {
        var quelle = Baustein();
        var forderung = quelle.IndexOf("document.ActionLine is", StringComparison.Ordinal);

        Assert.True(forderung >= 0, "Der Block für die Forderung ist verschwunden.");
        Assert.True(
            forderung < VorschauAnfang(quelle),
            "Die Forderung steht wieder hinter der Vorschau.");
    }

    /// <summary>Der Rahmen spannt sich erst auf, wenn jemand ihn öffnet.</summary>
    /// <remarks>
    /// Gemeint ist jede Art von Vorschau, nicht nur das PDF: Ein Bild mit
    /// <c>max-height: 420px</c> kostet denselben Platz. Deshalb prüft die Messung beide
    /// Klassen und nicht die eine, an die man zuerst denkt.
    /// </remarks>
    [Theory]
    [InlineData("doc-frame")]
    [InlineData("doc-image")]
    public void Die_Vorschau_bleibt_zu_bis_jemand_sie_oeffnet(string klasse)
    {
        var quelle = Baustein();
        var anfang = VorschauAnfang(quelle);
        var marke = $"class=\"{klasse}\"";

        var treffer = new List<int>();
        for (var i = quelle.IndexOf(marke, StringComparison.Ordinal); i >= 0;
             i = quelle.IndexOf(marke, i + 1, StringComparison.Ordinal))
        {
            treffer.Add(i);
        }

        Assert.NotEmpty(treffer);
        Assert.All(treffer, i => Assert.True(
            i > anfang, $"„{klasse}“ steht außerhalb des aufklappbaren Blocks."));
    }

    /// <summary>Es gibt einen Schalter, der sie zurückholt.</summary>
    /// <remarks>
    /// Die Entscheidung war verlagern, nicht streichen. Ohne diesen Schalter wäre aus dem
    /// Zuklappen ein Löschen geworden, und niemand hätte es an einer roten Prüfung gemerkt:
    /// Eine zugeklappte Vorschau ohne Schalter sieht im Quelltext genauso aus wie eine mit.
    /// </remarks>
    [Fact]
    public void Ein_Schalter_holt_die_Vorschau_zurueck()
    {
        var quelle = Baustein();

        Assert.Contains("previewOpen = !previewOpen", quelle, StringComparison.Ordinal);
        Assert.Contains("Vorschau anzeigen", quelle, StringComparison.Ordinal);
        Assert.Contains("Vorschau ausblenden", quelle, StringComparison.Ordinal);
    }

    /// <summary>Beim Blättern zum nächsten Beleg klappt sie wieder zu.</summary>
    /// <remarks>
    /// Ab Tablet bleibt der Baustein stehen und bekommt nur eine andere Id. Ohne das
    /// Zurücksetzen trüge ein einmal aufgeklappter Rahmen durch die ganze Liste — und
    /// ausgerechnet die Belege, durch die man blättert, will man meistens nicht ansehen.
    /// Gemessen wird, dass es vor dem Holen des neuen Belegs geschieht.
    /// </remarks>
    [Fact]
    public void Der_naechste_Beleg_faengt_wieder_zugeklappt_an()
    {
        var quelle = Baustein();
        var laden = quelle.IndexOf("protected override async Task LoadAsync()", StringComparison.Ordinal);
        var holen = quelle.IndexOf("data = await Api.GetDocumentAsync", StringComparison.Ordinal);

        Assert.True(laden >= 0 && holen > laden);

        var rumpf = quelle[laden..holen];
        Assert.Contains("previewOpen = false", rumpf, StringComparison.Ordinal);
    }
}
