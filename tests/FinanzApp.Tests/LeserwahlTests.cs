using FinanzApp.Api.Infrastructure;

using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Welcher Leser welchen Beleg bekommt — das haengt am Blatt, nicht nur an der Einstellung.
/// </summary>
/// <remarks>
/// <para><b>Woher das kommt.</b> Bis zum 24.12.2026 entschied die Weiche einmal fuer alle
/// Belege: Ist das oertliche Lesen eingeschaltet, bekommt es jedes Blatt. Der oertliche
/// Leser verarbeitet aber nur Text — die Bilddaten bekommt er uebergeben und laesst sie
/// liegen. Ein abfotografiertes oder eingescanntes Blatt ohne Textebene ging also an den,
/// der es nicht lesen kann, und der auswaertige, der es haette ansehen koennen, wurde nie
/// gefragt. Im echten Bestand betraf das gut jeden zehnten Beleg.</para>
/// <para><b>Nichts hier geht nach aussen.</b> Die Adresse des oertlichen Modells zeigt
/// absichtlich ins Leere, und ein Aufruf findet gar nicht erst statt: Geprueft wird die
/// Wahl, nicht das Lesen.</para>
/// </remarks>
public sealed class LeserwahlTests
{
    /// <summary>Eine Adresse, an der nichts horcht — damit keine Pruefung hinausgeht.</summary>
    private const string Tot = "http://127.0.0.1:1";

    private const string Schluessel = "sk-ant-erfunden-fuer-die-pruefung";

    /// <summary>
    /// Ein Blatt mit Text bleibt hier.
    /// </summary>
    /// <remarks>
    /// Die aeltere Regel, und sie gilt unveraendert: Wer beides eingerichtet hat, will nicht,
    /// dass ein Beleg hinausgeht, den dieser Rechner selbst lesen kann.
    /// </remarks>
    [Fact]
    public void Ein_Blatt_mit_Text_bleibt_hier()
    {
        var leser = Weiche(oertlichLiest: true, claude: true).For("Hier steht lesbarer Text");

        Assert.True(leser.Local);
        Assert.Equal("gemma4:12b", leser.ModelName);
    }

    /// <summary>
    /// Ein Blatt ohne Text geht hinaus — sonst liest es niemand.
    /// </summary>
    [Fact]
    public void Ein_Blatt_ohne_Text_geht_hinaus()
    {
        var leser = Weiche(oertlichLiest: true, claude: true).For(null);

        Assert.False(leser.Local);
        Assert.True(leser.Available);
        Assert.Equal("claude-haiku-5-5", leser.ModelName);
    }

    /// <summary>
    /// Leerraum ist kein Text.
    /// </summary>
    /// <remarks>
    /// Ein leeres Feld und eines mit zwei Leerzeichen sehen in der Datenbank verschieden aus
    /// und bedeuten dasselbe. Die Entscheidung faellt ueber denselben Aufruf, den der Leser
    /// gleich darauf selbst macht — nicht ueber eine zweite, eigene Pruefung.
    /// </remarks>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\n\t ")]
    public void Leerraum_ist_kein_Text(string? text)
    {
        Assert.False(Weiche(oertlichLiest: true, claude: true).For(text).Local);
    }

    /// <summary>
    /// Ohne auswaertigen Leser faellt der Knopf weg, statt sicher zu scheitern.
    /// </summary>
    /// <remarks>
    /// Vorher erschien er und tat nichts: Der oertliche Leser schrieb „Beleg ohne Text" ins
    /// Protokoll und gab auf. Ein Knopf, der sicher scheitert, ist schlimmer als keiner —
    /// dieselbe Regel, die am Endpunkt steht, seit es ihn gibt.
    /// </remarks>
    [Fact]
    public void Ohne_auswaertigen_Leser_faellt_der_Knopf_weg()
    {
        var leser = Weiche(oertlichLiest: true, claude: false).For(null);

        Assert.False(leser.Available);
    }

    /// <summary>
    /// Ist das oertliche Lesen aus, geht jedes Blatt hinaus — auch eines mit Text.
    /// </summary>
    [Fact]
    public void Ohne_oertliches_Lesen_geht_auch_ein_Blatt_mit_Text_hinaus()
    {
        var leser = Weiche(oertlichLiest: false, claude: true).For("Hier steht lesbarer Text");

        Assert.False(leser.Local);
        Assert.Equal("claude-haiku-5-5", leser.ModelName);
    }

    /// <summary>
    /// Ist gar nichts eingerichtet, liest niemand.
    /// </summary>
    [Fact]
    public void Ohne_alles_liest_niemand()
    {
        var weiche = Weiche(oertlichLiest: false, claude: false);

        Assert.False(weiche.For("Hier steht lesbarer Text").Available);
        Assert.False(weiche.For(null).Available);
    }

    /// <summary>
    /// Die Weiche fragt den oertlichen Leser selbst, ob er kann.
    /// </summary>
    /// <remarks>
    /// Das ist der Punkt, an dem zwei Wege zu derselben Zeile entstehen koennten: eine eigene
    /// Pruefung auf Text in der Weiche und die des Lesers. Hier wird nachgehalten, dass
    /// beide dasselbe sagen — fuer jeden Fall, den die Faelle oben abdecken.
    /// </remarks>
    [Theory]
    [InlineData(null, false)]
    [InlineData("   ", false)]
    [InlineData("Rechnung", true)]
    public void Die_Weiche_fragt_den_Leser_selbst(string? text, bool kann)
    {
        var oertlich = new OllamaDocumentReader(
            new HttpClient(),
            Ablage(oertlichLiest: true, claude: false),
            NullLogger<OllamaDocumentReader>.Instance);

        Assert.Equal(kann, oertlich.CanRead(text));
        Assert.Equal(kann, Weiche(oertlichLiest: true, claude: true).For(text).Local);
    }

    private static AiSettingsStore Ablage(bool oertlichLiest, bool claude) => new(
        new LanguageModelOptions
        {
            Enabled = true,
            Url = Tot,
            Model = "qwen2.5:7b",
            ReadsDocuments = oertlichLiest,
            ReaderModel = "gemma4:12b",
        },
        new ClaudeOptions
        {
            Enabled = claude,
            ApiKey = claude ? Schluessel : string.Empty,
            Model = "claude-haiku-5-5",
        });

    private static SettingsDocumentReader Weiche(bool oertlichLiest, bool claude)
    {
        var ablage = Ablage(oertlichLiest, claude);

        return new SettingsDocumentReader(
            ablage,
            new OllamaDocumentReader(
                new HttpClient(), ablage, NullLogger<OllamaDocumentReader>.Instance),
            new ClaudeDocumentReader(ablage, NullLogger<ClaudeDocumentReader>.Instance),
            new NoDocumentReader());
    }
}
