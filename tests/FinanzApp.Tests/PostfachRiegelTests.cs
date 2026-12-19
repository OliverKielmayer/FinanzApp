using FinanzApp.Api.Application;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Der Riegel: Hat der Server die Anmeldung abgelehnt, fragt von selbst nichts mehr nach.
/// </summary>
/// <remarks>
/// <para>Anlass war der 15.12.2026. Ein vertippter Benutzername erzeugte Fehlanmeldungen;
/// der Anbieter sperrte daraufhin die Herkunft — und damit auch den Weg, der mit richtigen
/// Daten seit Wochen lief. Drei Tage später war er immer noch zu.</para>
/// <para>Der Dienst daneben trug dieselbe Ablehnung alle fünf Minuten erneut vor. Genau das
/// ist hier abgestellt.</para>
/// <para>Alle Zugangsdaten sind erfunden. Als Server steht <c>127.0.0.1</c> auf einem Port,
/// auf dem nichts horcht: Der Aufruf wird sofort abgewiesen, verlässt diesen Rechner nicht
/// und braucht kein Netz. Zuerst stand hier ein Name auf <c>.invalid</c> — das greift in die
/// Namensauflösung hinaus, war dadurch langsam, und auf diesem Rechner riss es den Prüfwirt
/// mit einem Kellerüberlauf um. Eine Prüfung, die ins Netz geht, prüft auch das Netz.</para>
/// </remarks>
public sealed class PostfachRiegelTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 18);

    [Fact]
    public async Task Ein_verriegeltes_Konto_wird_von_selbst_nicht_mehr_angefragt()
    {
        var konto = await Dienst().CreateAsync(Wunsch());
        Verriegeln(konto.Id);

        // Keiner dieser Wege darf den Server noch berühren: Jede weitere Fehlanmeldung
        // verlängert die Sperre, die ohnehin schon alles lahmlegt.
        var inbox = await Assert.ThrowsAsync<RuleViolationException>(
            () => Dienst().GetInboxAsync(konto.Id));
        await Assert.ThrowsAsync<RuleViolationException>(
            () => Dienst().GetMessageAsync(konto.Id, 1));
        await Assert.ThrowsAsync<RuleViolationException>(
            () => Dienst().GetFoldersAsync(konto.Id));
        await Assert.ThrowsAsync<RuleViolationException>(
            () => Dienst().MoveAsync(konto.Id, 1, "Rechnungen"));
        await Assert.ThrowsAsync<RuleViolationException>(
            () => Dienst().TrashAsync(konto.Id, 1));
        await Assert.ThrowsAsync<RuleViolationException>(
            () => Dienst().GetAccessAsync(konto.Id));

        Assert.Contains("wartet", inbox.Message);
        Assert.Contains("Prüfen", inbox.Message);
    }

    [Fact]
    public async Task Pruefen_laeuft_auch_am_verriegelten_Konto()
    {
        // Der Mensch, der drückt, ist kein Dienst, der alle fünf Minuten anklopft. Ohne
        // diesen Weg gäbe es kein Zurück: Der Riegel hielte sich selbst fest.
        var konto = await Dienst().CreateAsync(Wunsch());
        Verriegeln(konto.Id);

        var probe = await Dienst().ProbeAsync(konto.Id);

        Assert.NotNull(probe);
        Assert.False(probe.Ok);
        Assert.DoesNotContain("wartet", probe.Problem ?? string.Empty);
    }

    [Fact]
    public async Task Das_Berichtigen_der_Zugangsdaten_loest_den_Riegel()
    {
        var konto = await Dienst().CreateAsync(Wunsch());
        Verriegeln(konto.Id);

        var danach = await Dienst().UpdateAsync(konto.Id, Wunsch(kennwort: "Nun-aber-richtig-9!"));

        Assert.NotNull(danach);
        Assert.Null(danach.AuthRejectedAt);
        Assert.NotNull(await Dienst().GetAccessAsync(konto.Id));
    }

    [Fact]
    public async Task Ein_Aussetzer_verriegelt_nicht()
    {
        // Der Server ist unbekannt — das ist kein abgelehntes Kennwort. Würde das
        // verriegeln, wäre ein Konto nach der ersten Netzstörung tot.
        var konto = await Dienst().CreateAsync(Wunsch());

        var probe = await Dienst().ProbeAsync(konto.Id);

        Assert.NotNull(probe);
        Assert.False(probe.Ok);

        using var context = database.Context(userId: 1);
        Assert.Null(context.MailAccounts.Single().AuthRejectedAt);
    }

    // ── Form: dass keiner der Wege den Riegel vergisst ──────────────────────────────────────

    /// <summary>
    /// Jeder Weg, der das Postfach anfasst, trägt den Riegel — außer „Prüfen“.
    /// </summary>
    /// <remarks>
    /// <para>Eine Prüfung über die <em>Form</em> und nicht über das Verhalten: Ein Weg, den
    /// jemand morgen dazuschreibt, würde sonst stillschweigend wieder anklopfen, und die
    /// Verhaltensprüfungen oben kennen ihn nicht. Dieselbe Bauart wie anderswo im Haus, wo
    /// eine Regel für „alle N“ gilt.</para>
    /// <para>Erkannt werden die Wege an <c>Zugang(konto)</c> — daran, dass sie wirklich
    /// hinausgehen. An der Form der Unterschrift wäre es falsch: Auch Ändern und Wegnehmen
    /// bekommen eine Nummer herein und fassen doch kein Postfach an.</para>
    /// </remarks>
    [Fact]
    public void Jeder_Weg_zum_Postfach_traegt_den_Riegel()
    {
        var wege = Quelltext.OeffentlicheRuempfe(Path.Combine(
            Quelltext.Wurzel(), "src", "FinanzApp.Api", "Application", "MailAccountService.cs"));

        var hinaus = wege
            .Where(w => w.Value.Contains("Zugang(konto)", StringComparison.Ordinal))
            .ToList();

        Assert.True(hinaus.Count >= 6, $"Nur {hinaus.Count} Wege nach draußen — die Suche greift nicht.");

        var ohne = hinaus
            .Where(w => !w.Value.Contains("Riegel(konto);", StringComparison.Ordinal))
            .Select(w => w.Key)
            .ToList();

        // Genau einer darf fehlen, und es muss dieser sein.
        Assert.Equal(["ProbeAsync"], ohne);
    }

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────────

    /// <summary>Setzt die Marke unmittelbar — den Weg dorthin gäbe nur ein echter Server.</summary>
    private void Verriegeln(int id)
    {
        using var context = database.Context(userId: 1);
        var zeile = context.MailAccounts.Single(k => k.Id == id);
        zeile.AuthRejectedAt = clock.Now;
        context.SaveChanges();
    }

    private MailAccountService Dienst(int benutzer = 1) => new(
        database.Context(userId: benutzer),
        TestDatabase.SignedIn(benutzer, database.HouseholdId),
        clock,
        DataProtectionProvider.Create("FinanzApp.Pruefung"),
        NullLogger<MailAccountService>.Instance);

    private static SaveMailAccountRequest Wunsch(string? kennwort = "Hoppelhase-7!") => new()
    {
        Label = "Privat",
        Host = "127.0.0.1",
        Port = 1,
        UseSsl = true,
        Username = "jemand@example.net",
        Secret = kennwort,
        Folder = "INBOX",
    };

    public void Dispose() => database.Dispose();
}
