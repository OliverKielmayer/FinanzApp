using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Der Vorschlag am Beleg: Welches Objekt nennt dieser Beleg bei seiner Nummer?
/// </summary>
/// <remarks>
/// <para>Gebaut, weil der größte Teil der abgelegten Belege an keinem Objekt hing, obwohl die
/// Suche daneben sie längst gefunden hätte — es musste nur jemand die Nummer abtippen. Die
/// Eichung am eigenen Bestand lief gegen die Belege, die der Nutzer selbst zugeordnet hatte:
/// Der Vorschlag traf dort fast alle, aber eben nicht alle. Deshalb bleibt es ein Vorschlag.</para>
/// <para>Die beiden Fallen, die die Messung zeigte, stehen hier je als eigene Prüfung: eine
/// Nummer mitten in einer längeren Zahl, und die Kontonummer, die auf jeder Lastschrift steht.
/// Beide kosteten beim ersten Anlauf echte Fehltreffer.</para>
/// </remarks>
public sealed class NummernvorschlagTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 22);
    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    private DocumentService Dienst()
    {
        var context = database.Context();

        return new DocumentService(
            context,
            TestDatabase.PathService(root),
            new ObjectLabelService(context),
            clock,
            new PdfPigTextReader(),
            NullLogger<DocumentService>.Instance);
    }

    private int Beleg(string text)
    {
        using var context = database.Context();

        var beleg = new Document
        {
            Title = "Scannen0001",
            FileName = "Scannen0001.pdf",
            RelativePath = "Scannen0001.pdf",
            ContentText = text,
            ContentHash = Guid.NewGuid().ToString("N"),
        };

        context.Documents.Add(beleg);
        context.SaveChanges();
        return beleg.Id;
    }

    private int Police(string name, string nummer)
    {
        using var context = database.Context();

        var police = new Policy
        {
            Name = name,
            Provider = "Nordmuster",
            Kind = PolicyKind.Liability,
            PolicyNumber = nummer,
        };

        context.Policies.Add(police);
        context.SaveChanges();
        return police.Id;
    }

    private void Konto(string name, string iban)
    {
        using var context = database.Context();
        context.Accounts.Add(new Account
        {
            Name = name,
            ShortName = name,
            BankName = "Nordmuster Bank",
            Iban = iban,
        });
        context.SaveChanges();
    }

    private async Task<IReadOnlyList<LinkSuggestionDto>> VorschlaegeAsync(int belegId)
        => (await Dienst().GetAsync(belegId))!.LinkSuggestions;

    // ── Der Kern: steht die Nummer im Text? ────────────────────────────────────────────────

    /// <summary>Die Nummer, wie sie gepflegt ist, steht so im Text.</summary>
    [Fact]
    public void Die_nackte_Nummer_wird_gefunden()
        => Assert.True(ObjectNumberSearch.Enthalten("4711000815", "Zu Vertrag 4711000815 teilen wir mit"));

    /// <summary>
    /// Gruppiert geschrieben — der eigentliche Fall.
    /// </summary>
    /// <remarks>
    /// Ohne diese Toleranz fand die Messung am eigenen Bestand nur einen Bruchteil: Auf dem
    /// Papier steht eine Nummer so gut wie nie am Stück. Jede dieser Schreibweisen kam dort
    /// tatsächlich vor.
    /// </remarks>
    [Theory]
    [InlineData("4711 000815")]
    [InlineData("4711000-815")]
    [InlineData("4711.000.815")]
    [InlineData("4711000815")]
    public void Eine_gruppierte_Nummer_wird_gefunden(string geschrieben)
        => Assert.True(ObjectNumberSearch.Enthalten("4711000815", $"Vers.-Nr. {geschrieben} vom Januar"));

    /// <summary>Eine lange Nummer, in die der Zeilenumbruch fällt.</summary>
    [Fact]
    public void Eine_umbrochene_Nummer_wird_gefunden()
        => Assert.True(ObjectNumberSearch.Enthalten("DE02120300000000202051",
            "IBAN DE02 1203 0000 0000\r\n2020 51 lautet das Konto"));

    /// <summary>
    /// Eine Nummer mitten in einer längeren Zahl ist kein Treffer.
    /// </summary>
    /// <remarks>
    /// Die erste Fassung kannte diese Grenze nicht und holte sich damit mehrere Fehltreffer im
    /// eigenen Bestand — alle wortlos falsch. Eine Kundennummer steht neben einer
    /// Rechnungsnummer, und die eine steckt in der anderen.
    /// </remarks>
    [Theory]
    [InlineData("Beleg 99471100081500 vom Montag")]
    [InlineData("Beleg 004711000815 vom Montag")]
    [InlineData("Beleg A4711000815 vom Montag")]

    // Die Ziffern rechts fehlten zuerst: Alle drei Faelle darueber tragen ihre
    // Zusatzzeichen links, und die Eichung zeigte, dass die hintere Grenze damit
    // ungeprueft blieb -- ohne sie lief die Pruefung weiter durch.
    [InlineData("Beleg 471100081599 vom Montag")]
    [InlineData("Beleg 4711000815X vom Montag")]
    public void Eine_Nummer_in_einer_laengeren_Zahl_zaehlt_nicht(string text)
        => Assert.False(ObjectNumberSearch.Enthalten("4711000815", text));

    /// <summary>Zu kurz, um etwas zu bedeuten.</summary>
    /// <remarks>
    /// Eine Postleitzahl hat fünf Zeichen und steht auf jedem Brief. Was darunter liegt, wird
    /// gar nicht erst gesucht.
    /// </remarks>
    [Fact]
    public void Eine_zu_kurze_Nummer_wird_nicht_gesucht()
    {
        Assert.False(ObjectNumberSearch.Suchbar("12345"));
        Assert.False(ObjectNumberSearch.Enthalten("12345", "12345 Musterstadt"));
    }

    /// <summary>Ohne Text und ohne Nummer gibt es nichts zu finden.</summary>
    [Theory]
    [InlineData(null, "4711000815 steht da")]
    [InlineData("4711000815", null)]
    [InlineData("4711000815", "")]
    [InlineData("", "")]
    public void Ohne_Angabe_kein_Treffer(string? nummer, string? text)
        => Assert.False(ObjectNumberSearch.Enthalten(nummer, text));

    // ── Der Vorschlag am Beleg ─────────────────────────────────────────────────────────────

    /// <summary>Der Beleg nennt die Nummer — die Police steht als Vorschlag da.</summary>
    [Fact]
    public async Task Ein_genanntes_Objekt_wird_vorgeschlagen()
    {
        Police("Haftpflicht", "4711000815");
        var beleg = Beleg("Beitragsrechnung zu Vers.-Nr. 4711 000 815");

        var vorschlaege = await VorschlaegeAsync(beleg);

        Assert.Equal("Haftpflicht", Assert.Single(vorschlaege).Label);
    }

    /// <summary>
    /// Der Vorschlag nennt die Nummer, auf der er beruht.
    /// </summary>
    /// <remarks>
    /// Ohne sie wäre er eine Behauptung: Wer „Haftpflicht" liest, kann nicht nachsehen, warum
    /// gerade die. Mit der Nummer findet er sie auf dem Papier vor sich wieder.
    /// </remarks>
    [Fact]
    public async Task Der_Vorschlag_nennt_seinen_Grund()
    {
        Police("Haftpflicht", "4711000815");
        var beleg = Beleg("Beitragsrechnung zu Vers.-Nr. 4711 000 815");

        var vorschlag = Assert.Single(await VorschlaegeAsync(beleg));

        Assert.Equal("4711000815", vorschlag.MatchedNumber);
    }

    /// <summary>Was schon dranhängt, wird nicht noch einmal vorgeschlagen.</summary>
    [Fact]
    public async Task Ein_bereits_verknuepftes_Objekt_wird_nicht_vorgeschlagen()
    {
        var policeId = Police("Haftpflicht", "4711000815");
        var beleg = Beleg("Beitragsrechnung zu Vers.-Nr. 4711 000 815");

        await Dienst().LinkAsync(beleg, LinkTargetType.Policy, policeId);

        Assert.Empty(await VorschlaegeAsync(beleg));
    }

    /// <summary>
    /// Eine Kontonummer schlägt nichts vor.
    /// </summary>
    /// <remarks>
    /// Die Falle, die die Eichung zeigte: Eine IBAN steht auf jeder Lastschrift. Sie sagt, von
    /// welchem Konto abgebucht wird — nicht, wohin der Beleg gehört. In keinem einzigen
    /// gemessenen Fall traf sie das Objekt, mit dem der Beleg tatsächlich verknüpft war.
    /// </remarks>
    [Fact]
    public async Task Eine_Kontonummer_schlaegt_nichts_vor()
    {
        Konto("Girokonto", "DE02120300000000202051");
        var beleg = Beleg("Wir buchen ab von DE02 1203 0000 0000 2020 51 zum Monatsende.");

        Assert.Empty(await VorschlaegeAsync(beleg));
    }

    /// <summary>Nennt der Beleg zwei Objekte, stehen beide da.</summary>
    /// <remarks>
    /// Eine Vermögensübersicht nennt jede Police. Eine davon auszuwählen wäre geraten; beide
    /// anzubieten ist die Frage, die der Beleg tatsächlich stellt.
    /// </remarks>
    [Fact]
    public async Task Nennt_ein_Beleg_zwei_Objekte_stehen_beide_da()
    {
        Police("Haftpflicht", "4711000815");
        Police("Hausrat", "4711000816");
        var beleg = Beleg("Übersicht: 4711 000 815 und 4711 000 816");

        Assert.Equal(2, (await VorschlaegeAsync(beleg)).Count);
    }

    /// <summary>Ein Beleg ohne gelesenen Text schlägt nichts vor.</summary>
    [Fact]
    public async Task Ohne_gelesenen_Text_kein_Vorschlag()
    {
        Police("Haftpflicht", "4711000815");
        var beleg = Beleg(string.Empty);

        Assert.Empty(await VorschlaegeAsync(beleg));
    }

    // ── Der Schirm ─────────────────────────────────────────────────────────────────────────

    /// <summary>Das Belegblatt zeigt den Grund, nicht nur den Namen.</summary>
    [Fact]
    public void Das_Belegblatt_zeigt_die_Nummer()
        => Assert.Contains("MatchedNumber", Blatt());

    /// <summary>
    /// Der Block haengt an den Vorschlaegen und an nichts sonst.
    /// </summary>
    /// <remarks>
    /// Die erste Fassung dieser Pruefung suchte nur das Wort im Quelltext. Ein
    /// vorgeschaltetes <c>false &amp;&amp;</c> liess den ganzen Block damit verschwinden, ohne
    /// dass etwas anschlug -- das Wort stand ja noch da. Die Eichung zeigte es, und seither
    /// steht hier die Bedingung selbst.
    /// </remarks>
    [Fact]
    public void Der_Block_haengt_an_den_Vorschlaegen()
    {
        var zeile = Blatt().Split('\n').Single(z => z.Contains("LinkSuggestions.Count"));

        Assert.Equal("@if (document.LinkSuggestions.Count > 0)", zeile.Trim());
    }

    /// <summary>
    /// Die Beschriftung trägt die Klasse, die ihr Zeichen ausrichtet.
    /// </summary>
    /// <remarks>
    /// Ein <c>ActionIcon</c> in einer Beschriftung ohne <c>with-icon</c> steht auf der
    /// Grundlinie statt mittig — die erste Fassung dieses Blocks hatte genau das.
    /// </remarks>
    [Fact]
    public void Die_Beschriftung_richtet_ihr_Zeichen_aus()
    {
        var blatt = Blatt();
        var zeile = blatt.Split('\n').Single(z => z.Contains("Auf dem Beleg genannt"));

        Assert.Contains("with-icon", zeile);
    }

    /// <summary>Der Messgriff liest das Belegblatt.</summary>
    /// <remarks>
    /// Ohne ihn bestünden die beiden Prüfungen darüber auch an einer leeren Datei.
    /// </remarks>
    [Fact]
    public void Der_Messgriff_liest_das_Belegblatt()
        => Assert.Contains("Objekt anhängen", Blatt());

    private static string Blatt()
    {
        var pfad = Directory.GetFiles(
            Path.Combine(AppContext.BaseDirectory, "Bildschirme"),
            "DocumentPane.razor", SearchOption.AllDirectories).Single();

        return File.ReadAllText(pfad);
    }

    public void Dispose()
    {
        database.Dispose();

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
