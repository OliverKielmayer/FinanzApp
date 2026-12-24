using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Die KI-Anbindung, eingestellt in der Anwendung statt in der Betriebsdatei.
/// </summary>
/// <remarks>
/// <para>Zwei Dinge sind hier zu sichern, und beide fallen sonst nicht auf.</para>
/// <para><b>Der Schlüssel.</b> Ein Feld, das ihn zurückgibt, sähe aus wie Bequemlichkeit und
/// trüge ihn in jeden Browser-Zwischenspeicher, jedes Protokoll, jeden Fehlerbericht. Dass er
/// nirgends herauskommt, lässt sich nicht an einem Schirm sehen — nur am Vertrag.</para>
/// <para><b>Dass ein Schalter wirkt.</b> Bis zum 23.12.2026 entschied der Start, welcher Leser
/// gefragt wird; eine Maske hätte gespeichert, und der Beleg wäre zum alten gegangen. Beides
/// sähe identisch aus: gespeichert ist gespeichert.</para>
/// </remarks>
public sealed class KiEinstellungenTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 23);

    private const string Schluessel = "sk-ant-erfunden-fuer-diese-pruefung";

    // ── Der Schlüssel ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Kein Feld der Antwort kann einen Schlüssel tragen.
    /// </summary>
    /// <remarks>
    /// Am Typ geprüft und nicht am Inhalt: Ein Feld, das heute leer bleibt, ist morgen
    /// gefüllt. Was es nicht gibt, lässt sich nicht versehentlich füllen.
    /// </remarks>
    [Fact]
    public void Der_Schluessel_steht_in_keiner_Antwort()
    {
        var verdaechtig = typeof(AiSettingsDto).GetProperties()
            .Where(e => e.PropertyType == typeof(string)
                        && (e.Name.Contains("Key", StringComparison.OrdinalIgnoreCase)
                            || e.Name.Contains("Secret", StringComparison.OrdinalIgnoreCase)
                            || e.Name.Contains("Schluessel", StringComparison.OrdinalIgnoreCase)))
            .Select(e => e.Name)
            .ToList();

        Assert.Empty(verdaechtig);

        // Und die eine Angabe, die es dazu gibt, ist eine Frage und keine Antwort.
        Assert.Equal(
            typeof(bool),
            typeof(AiSettingsDto).GetProperty(nameof(AiSettingsDto.ClaudeKeySet))!.PropertyType);
    }

    /// <summary>
    /// Was in der Datenbank steht, ist nicht der Schlüssel.
    /// </summary>
    /// <remarks>
    /// Von dieser Datenbank gibt es Kopien — im Labor und bei jeder Zahlenkontrolle. Läge der
    /// Schlüssel im Klartext darin, wanderte er bei jeder Kopie mit, und niemand sähe es.
    /// </remarks>
    [Fact]
    public async Task Der_Schluessel_liegt_verschluesselt_in_der_Datenbank()
    {
        var context = database.Context();
        await Dienst(context).SaveAsync(Wunsch(schluessel: Schluessel));

        var zeile = Assert.Single(context.AiSettings.ToList());

        Assert.NotEqual(Schluessel, zeile.ClaudeSecretCipher);
        Assert.DoesNotContain(Schluessel, zeile.ClaudeSecretCipher, StringComparison.Ordinal);
        Assert.NotEmpty(zeile.ClaudeSecretCipher);
    }

    /// <summary>Ein leeres Feld lässt den hinterlegten Schlüssel stehen.</summary>
    /// <remarks>
    /// Sonst wäre jede andere Änderung nur möglich, indem man ihn neu tippt — und wer ihn
    /// nicht zur Hand hat, verliert ihn beim Speichern einer Adresse.
    /// </remarks>
    [Fact]
    public async Task Ein_leeres_Feld_laesst_den_Schluessel_stehen()
    {
        var context = database.Context();
        var dienst = Dienst(context);

        await dienst.SaveAsync(Wunsch(schluessel: Schluessel));
        var danach = await dienst.SaveAsync(Wunsch(schluessel: null) with { ClaudeModel = "anderes" });

        Assert.True(danach.ClaudeKeySet);
        Assert.Equal("anderes", danach.ClaudeModel);
    }

    /// <summary>Wegnehmen nimmt ihn weg — und zwar nur auf Ansage.</summary>
    [Fact]
    public async Task Wegnehmen_nimmt_den_Schluessel_weg()
    {
        var context = database.Context();
        var dienst = Dienst(context);

        await dienst.SaveAsync(Wunsch(schluessel: Schluessel));
        var danach = await dienst.SaveAsync(Wunsch(schluessel: null) with { ClearClaudeKey = true });

        Assert.False(danach.ClaudeKeySet);
        Assert.Empty(context.AiSettings.Single().ClaudeSecretCipher);
    }

    // ── Dass ein Schalter wirkt ───────────────────────────────────────────────────────────

    /// <summary>
    /// Nach dem Speichern antwortet sofort der neue Leser.
    /// </summary>
    /// <remarks>
    /// Das ist die Prüfung, die den Fehler vom 23.12.2026 gefangen hätte: Die Leser bekamen
    /// ihre Werte beim Bauen mit. Gespeichert wurde richtig, die Datenbank stimmte, der nächste
    /// Seitenaufbau stimmte — nur die Maske unmittelbar nach dem Speichern nannte das alte
    /// Modell. Ein Fehler, der sich beim Nachsehen selbst wegräumt.
    /// </remarks>
    [Fact]
    public async Task Nach_dem_Speichern_gilt_der_neue_Stand_sofort()
    {
        var ablage = Ablage();
        var leser = Weiche(ablage);

        Assert.False(leser.Available);

        var context = database.Context();
        await Dienst(context, ablage).SaveAsync(
            Wunsch(schluessel: null) with { LocalReadsDocuments = true, LocalModel = "neu:12b" });

        Assert.True(leser.Available);
        Assert.Equal("neu:12b", leser.ModelName);
    }

    /// <summary>
    /// Das örtliche Modell kommt vor dem auswärtigen dran.
    /// </summary>
    /// <remarks>
    /// Wer beides eingerichtet hat, will nicht, dass der Beleg trotzdem hinausgeht. Andersherum
    /// fiele es nie auf: Beide liefern dieselbe Art Antwort, und nur die Rechnung des Anbieters
    /// verriete am Monatsende, welcher gelaufen ist.
    /// </remarks>
    [Fact]
    public void Das_Oertliche_hat_Vorrang_vor_Claude()
    {
        var ablage = Ablage();
        ablage.Uebernehmen(
            new AiSettings
            {
                LocalReadsDocuments = true,
                LocalUrl = "http://localhost:11434",
                LocalModel = "oertlich:7b",
                ClaudeEnabled = true,
                ClaudeModel = "claude-haiku-5-5",
            },
            Schluessel);

        var leser = Weiche(ablage);

        Assert.True(leser.Available);
        Assert.True(leser.Local, "Beides eingerichtet — der Beleg geht trotzdem hinaus.");
        Assert.Equal("oertlich:7b", leser.ModelName);
    }

    /// <summary>Ohne örtlichen Leser antwortet der auswärtige — aber nur mit Schlüssel.</summary>
    [Fact]
    public void Ohne_Schluessel_antwortet_niemand()
    {
        var ablage = Ablage();
        var zeile = new AiSettings { ClaudeEnabled = true, ClaudeModel = "claude-haiku-5-5" };

        ablage.Uebernehmen(zeile, string.Empty);
        var ohne = Weiche(ablage);
        Assert.False(ohne.Available);

        // Und der Zustand sagt es auch: Ohne Schlüssel ist niemand zuständig, der hinausginge.
        // Ohne diese Zeile bliebe die Prüfung grün, wenn der Weichensteller den auswärtigen
        // Leser wählte — der meldet sich selbst als nicht verfügbar, nennt sich aber
        // „nicht örtlich", und am Schirm stünde „außer Haus".
        Assert.True(ohne.Local, "Ohne Schlüssel ist der auswärtige Leser zuständig.");

        ablage.Uebernehmen(zeile, Schluessel);
        var mit = Weiche(ablage);
        Assert.True(mit.Available);
        Assert.False(mit.Local);
    }

    // ── Wo die Einstellung hängt ──────────────────────────────────────────────────────────

    /// <summary>
    /// Die Einstellung hängt an keinem Haushalt.
    /// </summary>
    /// <remarks>
    /// Es gibt einen Dienst auf diesem Rechner, nicht einen je Haushalt. Würde die Entität
    /// nachträglich an den Haushalt gehängt, griffe der Abfragefilter — und beim Start steht
    /// kein Haushalt fest. Die gespeicherte Zeile wäre dann unsichtbar, die Anwendung fiele
    /// stillschweigend auf die Betriebsdatei zurück, und am Schirm sähe es aus, als hätte
    /// nie jemand gespeichert.
    /// </remarks>
    [Fact]
    public void Die_Einstellung_haengt_an_keinem_Haushalt()
        => Assert.False(typeof(IHouseholdOwned).IsAssignableFrom(typeof(AiSettings)));

    /// <summary>
    /// Eine unbrauchbare Adresse wird beim Speichern abgewiesen.
    /// </summary>
    /// <remarks>
    /// Sonst fiele sie erst am Beleg auf, und zwar als „Modell nicht erreichbar" — was sonst
    /// heißt, dass Ollama aus ist. Wer danach sucht, sucht am falschen Ende.
    /// </remarks>
    [Theory]
    [InlineData("localhost:11434")]
    [InlineData("ftp://localhost:11434")]
    [InlineData("")]
    public async Task Eine_unbrauchbare_Adresse_wird_abgewiesen(string adresse)
    {
        var dienst = Dienst(database.Context());

        await Assert.ThrowsAsync<RuleViolationException>(
            () => dienst.SaveAsync(Wunsch(schluessel: null) with
            {
                LocalEnabled = true,
                LocalUrl = adresse,
            }));
    }

    /// <summary>Ohne eingeschaltetes Modell ist die Adresse gleichgültig.</summary>
    /// <remarks>
    /// Sonst ließe sich eine abgeschaltete Anbindung nicht speichern, solange in einem Feld
    /// steht, was dort vom Abschalten übrig blieb.
    /// </remarks>
    [Fact]
    public async Task Ohne_eingeschaltetes_Modell_zaehlt_die_Adresse_nicht()
    {
        var stand = await Dienst(database.Context())
            .SaveAsync(Wunsch(schluessel: null) with { LocalUrl = "Unsinn" });

        Assert.False(stand.LocalEnabled);
    }

    // ── Aufbau ────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Ohne hinterlegten Schlüssel klopft die Probe gar nicht erst an.
    /// </summary>
    /// <remarks>
    /// Der Unterschied ist am Wortlaut zu erkennen: Diese Meldung schreibt die Anwendung
    /// selbst. Haette sie angeklopft und waere abgewiesen worden, stuende dort der Satz der
    /// Gegenseite. Ein Aufruf ohne Schluessel waere nicht nur sinnlos, sondern eine Wartezeit
    /// und ein Eintrag im Protokoll des Anbieters.
    /// </remarks>
    [Fact]
    public async Task Ohne_Schluessel_klopft_die_Probe_nicht_an()
    {
        var context = database.Context();
        var ablage = Ablage();

        await Dienst(context, ablage).SaveAsync(Wunsch(null));

        var probe = await Dienst(context, ablage).ProbeAsync();

        Assert.False(probe.Ok);
        Assert.Equal("Kein Schlüssel hinterlegt.", probe.Problem);
        Assert.Equal("claude-haiku-5-5", probe.Model);
    }

    /// <summary>
    /// Ausgeschaltet klopft sie auch nicht an.
    /// </summary>
    [Fact]
    public async Task Ausgeschaltet_klopft_die_Probe_nicht_an()
    {
        var context = database.Context();
        var ablage = Ablage();
        var dienst = Dienst(context, ablage);

        await dienst.SaveAsync(Wunsch("sk-ant-pruefung"));
        await dienst.SaveAsync(Wunsch(null) with { ClaudeEnabled = false });

        var probe = await Dienst(context, ablage).ProbeAsync();

        Assert.False(probe.Ok);
        Assert.Equal("Claude ist ausgeschaltet.", probe.Problem);
    }

    /// <summary>
    /// Der Befund der Probe trägt den Schlüssel nicht.
    /// </summary>
    /// <remarks>
    /// <para>Dieselbe Regel wie für den Einstellungsvertrag, eine Tür weiter. Eine Antwort,
    /// die man dem Nutzer zeigt, ist eine Stelle, an der Dinge entwischen — und eine
    /// Fehlermeldung der Gegenseite kommt von jemandem, der unsere Regeln nicht kennt.</para>
    /// <para><b>Claude bleibt dabei aus.</b> Sonst ginge diese Pruefung bei jedem Lauf
    /// wirklich hinaus — mit einem erfundenen Schluessel an einen fremden Rechner, tausende
    /// Male. Eine Pruefung, die das Netz braucht, misst das Netz und nicht die Regel. Was
    /// eine echte Fehlermeldung angeht, prueft
    /// <see cref="Eine_fremde_Meldung_traegt_den_Schluessel_nicht"/> sie unmittelbar.</para>
    /// </remarks>
    [Fact]
    public async Task Der_Befund_der_Probe_traegt_den_Schluessel_nicht()
    {
        var context = database.Context();
        var ablage = Ablage();

        await Dienst(context, ablage)
            .SaveAsync(Wunsch("sk-ant-geheim-nicht-zeigen") with { ClaudeEnabled = false });

        var probe = await Dienst(context, ablage).ProbeAsync();
        var alsText = System.Text.Json.JsonSerializer.Serialize(probe);

        Assert.DoesNotContain("sk-ant", alsText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("geheim", alsText, StringComparison.OrdinalIgnoreCase);

        Assert.DoesNotContain(
            typeof(AiProbeDto).GetProperties(),
            eigenschaft => eigenschaft.Name.Contains("Key", StringComparison.OrdinalIgnoreCase)
                || eigenschaft.Name.Contains("Secret", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Eine fremde Meldung wird vom Schlüssel befreit, bevor sie jemand sieht.
    /// </summary>
    /// <remarks>
    /// Zwei Wege, auf denen er in einem Text stehen könnte: wörtlich, oder in der Form, in
    /// der Anbieter ihn in Meldungen abkürzen. Gesehen wurde keiner von beiden — das ist der
    /// Grund, nicht der Einwand: Was man erst nach dem ersten Fall einbaut, hat einmal zu
    /// lange gefehlt.
    /// </remarks>
    [Theory]
    [InlineData("Abgewiesen: sk-ant-abcDEF123_- ist unbekannt.", "sk-ant-abcDEF123_-")]
    [InlineData("invalid x-api-key: sk-ant-api03-XYZ", "sk-ant-api03-XYZ")]
    [InlineData("Der Wert MEIN-GEHEIMNIS gilt nicht.", "MEIN-GEHEIMNIS")]

    // Ein fremder Schluessel, der nicht der hinterlegte ist: Nur die Form faengt ihn, das
    // woertliche Ersetzen nicht. Ohne diesen Fall stuende die halbe Regel ungeprueft da.
    [InlineData("Unbekannt: sk-ant-api03-FREMD", "ein-anderer-schluessel")]
    public void Eine_fremde_Meldung_traegt_den_Schluessel_nicht(string meldung, string schluessel)
    {
        var sauber = AiSettingsService.OhneSchluessel(meldung, schluessel);

        Assert.DoesNotContain(schluessel, sauber, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-ant-", sauber, StringComparison.Ordinal);
        Assert.Contains("«verdeckt»", sauber, StringComparison.Ordinal);
    }

    private static AiSettingsStore Ablage()
        => new(new LanguageModelOptions { Url = "http://localhost:11434" }, new ClaudeOptions());

    private static SettingsDocumentReader Weiche(AiSettingsStore ablage)
        => new(
            ablage,
            new OllamaDocumentReader(
                new HttpClient(), ablage, NullLogger<OllamaDocumentReader>.Instance),
            new ClaudeDocumentReader(ablage, NullLogger<ClaudeDocumentReader>.Instance),
            new NoDocumentReader());

    private AiSettingsService Dienst(
        FinanzApp.Api.Data.FinanzAppDbContext context, AiSettingsStore? ablage = null)
    {
        ablage ??= Ablage();

        return new AiSettingsService(
            context,
            ablage,
            TestDatabase.SignedIn(1, database.HouseholdId),
            clock,
            DataProtectionProvider.Create("FinanzApp.Pruefung"),
            Weiche(ablage),
            NullLogger<AiSettingsService>.Instance);
    }

    private static SaveAiSettingsRequest Wunsch(string? schluessel) => new()
    {
        LocalEnabled = false,
        LocalUrl = "http://localhost:11434",
        LocalModel = "qwen2.5:7b",
        LocalReadsDocuments = false,
        LocalReaderModel = string.Empty,
        ClaudeEnabled = true,
        ClaudeModel = "claude-haiku-5-5",
        ClaudeKey = schluessel,
    };

    public void Dispose() => database.Dispose();
}
