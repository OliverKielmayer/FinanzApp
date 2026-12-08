using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Tests;

/// <summary>
/// Wie weit ein namentlich Berechtigter an einem Konto darf.
/// </summary>
/// <remarks>
/// <para><b>Die Stufe lag seit Stufe 4 in der Tabelle und war nirgends einstellbar.</b> Jede
/// Kontofreigabe hieß damit stillschweigend <em>ändern</em>: Wer ein Konto freigab, gab das
/// Buchen mit frei, ohne gefragt zu werden. Dass der Wächter die Stufe durchsetzt, steht in
/// <see cref="WaechterTests"/>; hier geht es darum, dass sie sich überhaupt setzen lässt.</para>
/// <para><b>Die Vorbelegung bleibt <see cref="AccessLevel.Write"/></b>, und das ist kein
/// Versehen: Es ist, was eine Freigabe bis zum 07.12.2026 bedeutete. Eine neue Voreinstellung
/// hätte bestehende Freigaben stillschweigend umgedeutet.</para>
/// </remarks>
public sealed class KontofreigabeStufeTests : IDisposable
{
    private readonly TestDatabase db = new();
    private readonly int haushalt;
    private readonly int eigner;
    private readonly int mitglied;
    private readonly int konto;

    public KontofreigabeStufeTests()
    {
        haushalt = db.AddHousehold("Eigener Haushalt");

        using var c = db.Context(haushalt);
        var a = Benutzer("Eignerin", "eignerin@example.invalid", HouseholdRole.Owner);
        var b = Benutzer("Mitglied", "mitglied@example.invalid", HouseholdRole.Member);
        c.Users.AddRange(a, b);
        c.SaveChanges();

        eigner = a.Id;
        mitglied = b.Id;

        var k = new Account
        {
            Name = "Nebenkonto", ShortName = "Neben", BankName = "Prüfbank",
            Kind = AccountKind.Checking, BalanceAsOf = new DateOnly(2026, 12, 1),
            OwnerUserId = eigner, Sharing = SharingMode.Household,
        };

        c.Accounts.Add(k);
        c.SaveChanges();
        konto = k.Id;
    }

    public void Dispose() => db.Dispose();

    /// <summary>
    /// Eine frisch vergebene Freigabe steht auf „ändern“.
    /// </summary>
    /// <remarks>
    /// Das Umstellen der Freigabestufe schickt keine Stufe mit — es sagt, <em>wer</em>
    /// herankommt, nicht <em>wie weit</em>. Was dabei herauskommt, muss trotzdem feststehen,
    /// und es ist das, was eine Freigabe immer bedeutet hat.
    /// </remarks>
    [Fact]
    public async Task Eine_neue_Freigabe_beginnt_beim_Aendern()
    {
        var geaendert = await Konten(eigner)
            .SetSharingAsync(konto, SharingMode.Named, [mitglied], CancellationToken.None);

        var freigabe = Assert.Single(geaendert.SharedWith);
        Assert.Equal(mitglied, freigabe.UserId);
        Assert.Equal(AccessLevel.Write, freigabe.Level);
    }

    /// <summary>Die Stufe lässt sich herabsetzen, und das Konto trägt sie zurück.</summary>
    [Fact]
    public async Task Die_Stufe_einer_Freigabe_laesst_sich_herabsetzen()
    {
        await Freigeben();

        var geaendert = await Konten(eigner)
            .SetShareLevelAsync(konto, mitglied, AccessLevel.Read, CancellationToken.None);

        Assert.Equal(AccessLevel.Read, Assert.Single(geaendert.SharedWith).Level);

        using var c = db.Context(haushalt, eigner, HouseholdRole.Owner);
        Assert.Equal(AccessLevel.Read, Assert.Single(c.AccountShares).Level);
    }

    /// <summary>
    /// „Nichts“ wird abgewiesen, und die bestehende Stufe bleibt stehen.
    /// </summary>
    /// <remarks>
    /// <para>Die zweite Hälfte ist die wichtigere: Eine Absage, die unterwegs schon geschrieben
    /// hat, ist schlimmer als keine.</para>
    /// <para>Warum überhaupt abgewiesen: Wer nichts darf, gehört aus der Liste heraus. Eine
    /// Zeile, die „nichts“ sagt, stünde in jeder Aufzählung der Freigaben mit drin und sähe
    /// aus wie eine. Entziehen geht über den Namenschip, nicht über die Stufe.</para>
    /// </remarks>
    [Fact]
    public async Task Die_Stufe_Nichts_wird_abgewiesen()
    {
        await Freigeben();

        await Assert.ThrowsAsync<RuleViolationException>(() =>
            Konten(eigner).SetShareLevelAsync(konto, mitglied, AccessLevel.None, CancellationToken.None));

        using var c = db.Context(haushalt, eigner, HouseholdRole.Owner);
        Assert.Equal(AccessLevel.Write, Assert.Single(c.AccountShares).Level);
    }

    /// <summary>Wo keine Freigabe steht, gibt es auch keine Stufe zu setzen.</summary>
    /// <remarks>
    /// Sonst entstünde eine Freigabe als Nebenwirkung davon, dass jemand eine Stufe wählt —
    /// und niemand hätte sie vergeben.
    /// </remarks>
    [Fact]
    public async Task Ohne_bestehende_Freigabe_gibt_es_keine_Stufe_zu_setzen()
    {
        var fehler = await Assert.ThrowsAsync<RuleViolationException>(() =>
            Konten(eigner).SetShareLevelAsync(konto, mitglied, AccessLevel.Read, CancellationToken.None));

        Assert.Contains("keine Freigabe", fehler.Message);

        using var c = db.Context(haushalt, eigner, HouseholdRole.Owner);
        Assert.Empty(c.AccountShares);
    }

    /// <summary>
    /// Wer das Konto nicht verwaltet, ändert auch keine Stufe daran.
    /// </summary>
    /// <remarks>
    /// Geprüft am Dienst und damit über das Speichern: Eine Freigabezeile zu ändern verlangt
    /// <see cref="AccessLevel.Manage"/> am Konto, nicht bloß Schreibrecht. Sonst setzte sich
    /// der Freigegebene seine eigene Stufe herauf.
    /// </remarks>
    [Fact]
    public async Task Wer_das_Konto_nicht_verwaltet_setzt_keine_Stufe()
    {
        await Freigeben();

        var fehler = await Assert.ThrowsAsync<RuleViolationException>(() =>
            Konten(mitglied, HouseholdRole.Member)
                .SetShareLevelAsync(konto, mitglied, AccessLevel.Manage, CancellationToken.None));

        Assert.Contains("Verwalten", fehler.Message);

        using var c = db.Context(haushalt, eigner, HouseholdRole.Owner);
        Assert.Equal(AccessLevel.Write, Assert.Single(c.AccountShares).Level);
    }

    // ── Was den Freigabewechsel überlebt ───────────────────────────────────────────────────

    /// <summary>
    /// Ein Einzahlungssoll überlebt den Freigabewechsel — und fällt dabei auf Lesen.
    /// </summary>
    /// <remarks>
    /// <para><b>Das ist der Verlust vom 14.11.2026, nachgestellt.</b> Das Umstellen der
    /// Freigabe löschte ausnahmslos alle Beteiligungszeilen. An einem Gemeinschaftskonto
    /// standen darin die vereinbarten Monatsbeiträge — ein Klick auf „Haushalt“ nahm sie mit,
    /// und einen Weg zurück gab es nicht: Für das Soll gibt es keinen Schreibweg außer den
    /// Beispieldaten.</para>
    /// <para>Beide Hälften stehen hier. Dass die Zeile bleibt, ist die eine; dass sie auf
    /// <see cref="AccessLevel.Read"/> fällt, die andere. Wer aus der Namensliste genommen
    /// wurde, soll das Konto nicht weiter ändern dürfen — sehen muss er es, weil er darauf
    /// einzahlt.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_Einzahlungssoll_ueberlebt_den_Freigabewechsel()
    {
        await Freigeben();

        using (var c = db.Context(haushalt, eigner, HouseholdRole.Owner))
        {
            var zeile = c.AccountShares.Single();
            zeile.MonthlyTarget = 264.50m;
            zeile.DueDay = 1;
            c.SaveChanges();
        }

        await Konten(eigner).SetSharingAsync(
            konto, SharingMode.Household, [], CancellationToken.None);

        using (var c = db.Context(haushalt, eigner, HouseholdRole.Owner))
        {
            var zeile = Assert.Single(c.AccountShares);
            Assert.Equal(mitglied, zeile.UserId);
            Assert.Equal(264.50m, zeile.MonthlyTarget);
            Assert.Equal(1, zeile.DueDay);
            Assert.Equal(AccessLevel.Read, zeile.Level);
        }
    }

    /// <summary>
    /// Wer in der Namensliste bleibt, behält seine Stufe.
    /// </summary>
    /// <remarks>
    /// <b>Der zweite stille Verlust, und der unauffälligere.</b> Die Zeilen wurden beim
    /// Umstellen neu angelegt, also mit der Vorbelegung <see cref="AccessLevel.Write"/>. Wer
    /// auf <see cref="AccessLevel.Read"/> herabgestuft war, stand danach wieder auf
    /// <em>ändern</em> — und zwar, ohne dass sich an der Namensliste etwas geändert hätte.
    /// Dieselbe Liste noch einmal zu speichern genügte.
    /// </remarks>
    [Fact]
    public async Task Wer_benannt_bleibt_behaelt_seine_Stufe()
    {
        await Freigeben();
        await Konten(eigner).SetShareLevelAsync(
            konto, mitglied, AccessLevel.Read, CancellationToken.None);

        // Dieselbe Namensliste noch einmal.
        await Konten(eigner).SetSharingAsync(
            konto, SharingMode.Named, [mitglied], CancellationToken.None);

        using var c = db.Context(haushalt, eigner, HouseholdRole.Owner);
        Assert.Equal(AccessLevel.Read, Assert.Single(c.AccountShares).Level);
    }

    /// <summary>
    /// Eine reine Freigabezeile fällt mit der Freigabe.
    /// </summary>
    /// <remarks>
    /// Die Gegenprobe zu den beiden darüber: Wer nichts einzahlt, hinterlässt beim Entziehen
    /// auch nichts. Ohne diese Zusicherung wäre „alles stehen lassen“ ebenso grün — und ein
    /// entzogenes Konto bliebe sichtbar, weil der Abfragefilter jede Zeile als Freigabe liest.
    /// </remarks>
    [Fact]
    public async Task Eine_reine_Freigabezeile_faellt_mit_der_Freigabe()
    {
        await Freigeben();

        await Konten(eigner).SetSharingAsync(
            konto, SharingMode.Household, [], CancellationToken.None);

        using var c = db.Context(haushalt, eigner, HouseholdRole.Owner);
        Assert.Empty(c.AccountShares);
    }

    // ── Handreichungen ─────────────────────────────────────────────────────────────────────

    private Task<AccountDto> Freigeben()
        => Konten(eigner).SetSharingAsync(
            konto, SharingMode.Named, [mitglied], CancellationToken.None);

    private AccountService Konten(int benutzer, HouseholdRole rolle = HouseholdRole.Owner)
        => new(db.Context(haushalt, benutzer, rolle));

    private User Benutzer(string name, string email, HouseholdRole rolle) => new()
    {
        HouseholdId = haushalt,
        Name = name,
        Email = email,
        PasswordHash = "nicht geprüft",
        Role = rolle,
        CreatedAt = new DateTime(2026, 1, 1),
    };
}
