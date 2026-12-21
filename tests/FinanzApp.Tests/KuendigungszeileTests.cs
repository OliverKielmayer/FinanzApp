using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using FinanzApp.Client.Pages;

namespace FinanzApp.Tests;

/// <summary>
/// In der Zeile eines Kündigungsvorgangs steht der Tag nur einmal.
/// </summary>
/// <remarks>
/// <para><b>Woher das kommt.</b> Am 21.12.2026 stand in der Vorgangsliste eine Zeile, die
/// denselben Tag zweimal trug: einmal hinter „kündbar zum“ und einmal hinter „fällig in N
/// Tagen“. Das sieht nach einem Anzeigefehler aus, ist aber keiner — es sind zwei
/// verschiedene Angaben, die zufällig zusammenfallen. <c>NoticeDeadline</c> wird aus
/// <c>NoticeToDate</c> zurückgerechnet, um die eingetragene Kündigungsfrist. Steht dort
/// keine, bleibt derselbe Tag stehen. Im Bestand traf das auf <em>jeden</em> Vertrag mit
/// Kündigungstag zu, weil bei keinem eine Frist eingetragen war.</para>
/// <para><b>Was hier bewacht wird.</b> Dass der Kündigungstag verschwindet, wenn er
/// nichts Neues sagt — und dass er <em>bleibt</em>, sobald er sich von der Frist
/// unterscheidet. Die zweite Hälfte ist die wichtigere: Wer die Doppelung durch
/// Weglassen des ganzen Zusatzes löst, nimmt dem Vorgang die Auskunft, wozu gekündigt
/// wird, und merkt es nie, weil im Bestand gerade kein solcher Vertrag steht.</para>
/// </remarks>
public sealed class KuendigungszeileTests : IDisposable
{
    private static readonly DateOnly Heute = new(2026, 12, 21);

    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 12, 21);

    /// <summary>
    /// Ohne eingetragene Kündigungsfrist fallen beide Tage zusammen — dann steht er einmal.
    /// </summary>
    [Fact]
    public async Task Faellt_der_Kuendigungstag_auf_die_Frist_steht_er_nicht_zweimal()
    {
        Vertrag("Strom", new DateOnly(2027, 2, 20), monate: 0);

        var zeile = await ZeileAsync("Kündigungsfrist Strom");

        Assert.Equal(1, Vorkommen(zeile, "20.02.2027"));
        Assert.DoesNotContain("kündbar zum", zeile, StringComparison.Ordinal);
    }

    /// <summary>
    /// Mit Frist sind es zwei Tage — dann stehen auch beide da.
    /// </summary>
    /// <remarks>
    /// Die Gegenprobe zur ersten Prüfung. Ohne sie wäre „Zusatz immer weglassen“ eine
    /// gültige Lösung, und die Zeile verlöre, wozu gekündigt wird.
    /// </remarks>
    [Fact]
    public async Task Ein_eigener_Kuendigungstag_bleibt_in_der_Zeile()
    {
        Vertrag("Mobilfunk", new DateOnly(2027, 2, 20), monate: 1);

        var zeile = await ZeileAsync("Kündigungsfrist Mobilfunk");

        Assert.Contains("kündbar zum 20.02.2027", zeile, StringComparison.Ordinal);
        Assert.Equal(1, Vorkommen(zeile, "20.02.2027"));
        Assert.Contains("20.01.2027", zeile, StringComparison.Ordinal);
    }

    /// <summary>
    /// Der Anbieter steht in beiden Fällen da.
    /// </summary>
    /// <remarks>
    /// Er ist das Einzige, woran sich zwei Kündigungsvorgänge unterscheiden, wenn beide
    /// „Strom“ heißen. Beim Kürzen der Zeile ist er die naheliegendste Beute.
    /// </remarks>
    [Fact]
    public async Task Der_Anbieter_bleibt_in_beiden_Faellen()
    {
        Vertrag("Gas", new DateOnly(2027, 2, 20), monate: 0);
        Vertrag("Wasser", new DateOnly(2027, 2, 20), monate: 1);

        Assert.Contains("Stadtwerke Musterstadt", await ZeileAsync("Kündigungsfrist Gas"),
            StringComparison.Ordinal);
        Assert.Contains("Stadtwerke Musterstadt", await ZeileAsync("Kündigungsfrist Wasser"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Selbstprobe des Messgriffs: Er zählt wirklich und sagt nicht immer eins.
    /// </summary>
    /// <remarks>
    /// Eine Zählung, die bei zwei Vorkommen auch eins liefert, bestätigt jede Fassung.
    /// </remarks>
    [Fact]
    public void Der_Messgriff_zaehlt_doppelte_Vorkommen()
    {
        Assert.Equal(2, Vorkommen("a 01.02.2027 b 01.02.2027", "01.02.2027"));
        Assert.Equal(0, Vorkommen("ohne Tag", "01.02.2027"));
    }

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────────

    private static int Vorkommen(string text, string teil)
    {
        var n = 0;
        for (var i = text.IndexOf(teil, StringComparison.Ordinal); i >= 0;
             i = text.IndexOf(teil, i + teil.Length, StringComparison.Ordinal))
        {
            n++;
        }

        return n;
    }

    private void Vertrag(string name, DateOnly kuendbarZum, int monate)
    {
        using var context = database.Context();

        context.Contracts.Add(new Contract
        {
            HouseholdId = database.HouseholdId,
            Name = name,
            Provider = "Stadtwerke Musterstadt",
            Amount = 40m,
            PaymentInterval = PremiumInterval.Monthly,
            StartsOn = new DateOnly(2020, 1, 1),
            NoticeToDate = kuendbarZum,
            NoticePeriodMonths = monate,
        });

        context.SaveChanges();
    }

    private async Task<string> ZeileAsync(string titel)
    {
        using var lesen = database.Context();
        var liste = await new TaskService(lesen, clock, new ObjectLabelService(lesen)).GetListAsync();
        var vorgang = Assert.Single(liste.Items, i => i.Title == titel);

        return Tasks.Describe(vorgang, Heute);
    }

    public void Dispose() => database.Dispose();
}
