using System.Text.RegularExpressions;

namespace FinanzApp.Tests;

/// <summary>
/// Was in der Startseite steht, muss der Browser auch anfragen können.
/// </summary>
/// <remarks>
/// <para>Das .NET-SDK erlaubt in <c>index.html</c> Platzhalter der Form
/// <c>datei#[.{fingerprint}].js</c> und ersetzt sie beim Veröffentlichen durch den Namen mit
/// Prüfsumme. Das geschieht aber nur, wenn der Client <em>selbst</em> veröffentlicht wird —
/// hier veröffentlicht die API und nimmt die Datei unverändert mit.</para>
/// <para>Genau so kam der rohe Platzhalter einmal beim Browser an. Der hält alles ab
/// <c>#</c> für einen Anker, fragte <c>_framework/blazor.webassembly</c> an, bekam 404, und
/// die Seite blieb auf „Wird geladen“ stehen — dem Text, der in dieser Datei als
/// Anfangszustand steht. Im Entwicklungsbetrieb fiel es nie auf, weil die Middleware dort
/// beim Ausliefern ersetzt.</para>
/// <para><b>Die Prüfung ist geeicht.</b> Eine Suche, die jede Datei durchwinkt, wäre so
/// wertlos wie gar keine. <see cref="Der_Platzhalter_wuerde_auffallen"/> hält derselben
/// Suche den Fehler hin, den sie fangen soll.</para>
/// </remarks>
public sealed class HtmlPlatzhalterTests
{
    // ── Die Suche ──────────────────────────────────────────────────────────────────────────

    /// <summary>Kommentare, damit ein erklärender Text nicht als Fund zählt.</summary>
    private static readonly Regex Kommentare = new(@"<!--.*?-->", RegexOptions.Singleline);

    /// <summary>Jedes <c>src="…"</c> und <c>href="…"</c>, also alles, was der Browser holt.</summary>
    private static readonly Regex Verweise = new(@"\b(?:src|href)\s*=\s*""([^""]*)""",
        RegexOptions.IgnoreCase);

    /// <summary>
    /// Die Verweise, die ein Bauschritt noch auflösen müsste.
    /// </summary>
    /// <remarks>
    /// Gesucht wird <c>#[</c>: der Anfang jedes SDK-Platzhalters. Ein echtes <c>#</c> als
    /// Anker steht nie vor einer eckigen Klammer, und ein unersetzter Platzhalter ist
    /// immer kaputt — welcher es war, ist für den Browser gleichgültig.
    /// </remarks>
    private static IEnumerable<string> OffeneVerweise(string html)
        => Verweise.Matches(Kommentare.Replace(html, string.Empty))
            .Select(treffer => treffer.Groups[1].Value)
            .Where(ziel => ziel.Contains("#["));

    // ── Die Eichung ────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Der Fehler von damals, derselben Suche hingehalten.
    /// </summary>
    /// <remarks>
    /// Die Zeile ist wörtlich die, die ausgeliefert wurde. Findet die Suche sie nicht mehr,
    /// bewacht sie nichts — und <see cref="Die_ausgelieferte_Startseite_ist_fertig"/> wäre
    /// nur noch grün, ohne etwas zu bedeuten.
    /// </remarks>
    [Fact]
    public void Der_Platzhalter_wuerde_auffallen()
    {
        const string kaputt =
            """<script src="_framework/blazor.webassembly#[.{fingerprint}].js"></script>""";

        Assert.Equal(["_framework/blazor.webassembly#[.{fingerprint}].js"],
            OffeneVerweise(kaputt));
    }

    /// <summary>
    /// Ein Platzhalter in einem Kommentar ist keiner.
    /// </summary>
    /// <remarks>
    /// Die Startseite erklärt an Ort und Stelle, warum dort der schlichte Name steht, und
    /// zitiert dabei den Platzhalter. Eine Suche, die darüber stolpert, wäre nach dem ersten
    /// Lauf wieder ausgebaut.
    /// </remarks>
    [Fact]
    public void Ein_Platzhalter_im_Kommentar_zaehlt_nicht()
    {
        const string erklaert =
            """
            <!-- Frueher stand hier "_framework/blazor.webassembly#[.{fingerprint}].js". -->
            <script src="_framework/blazor.webassembly.js"></script>
            """;

        Assert.Empty(OffeneVerweise(erklaert));
    }

    /// <summary>Ein Anker im Verweis bleibt erlaubt.</summary>
    /// <remarks>
    /// <c>#</c> allein ist gewöhnliches HTML. Wer darauf anschlüge, verböte jede Sprungmarke.
    /// </remarks>
    [Theory]
    [InlineData("""<a href="#inhalt">Zum Inhalt</a>""")]
    [InlineData("""<script src="_framework/blazor.webassembly.js"></script>""")]
    public void Ein_gewoehnlicher_Verweis_bleibt_unbehelligt(string html)
        => Assert.Empty(OffeneVerweise(html));

    // ── Die echte Datei ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Die Startseite, die wirklich ausgeliefert wird, ist fertig.
    /// </summary>
    [Fact]
    public void Die_ausgelieferte_Startseite_ist_fertig()
    {
        var offen = OffeneVerweise(Startseite()).ToArray();

        Assert.True(offen.Length == 0,
            "In index.html steht ein Verweis, den erst ein Bauschritt aufloesen wuerde. Beim "
            + "Veroeffentlichen der API geschieht das nicht, der Platzhalter kaeme so beim "
            + "Browser an und die Seite bliebe auf \"Wird geladen\" stehen: "
            + string.Join(", ", offen));
    }

    /// <summary>
    /// Die Laufzeit wird überhaupt geladen.
    /// </summary>
    /// <remarks>
    /// Die Gegenprobe zur Suche oben: Sie sagt nur, dass nichts Offenes dasteht — über eine
    /// Startseite ganz ohne Blazor sagt sie nichts, und die bliebe genauso stehen.
    /// </remarks>
    [Fact]
    public void Die_Startseite_laedt_die_Laufzeit()
        => Assert.Contains("""<script src="_framework/blazor.webassembly.js">""", Startseite());

    private static string Startseite()
        => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Startseite", "index.html"));
}
