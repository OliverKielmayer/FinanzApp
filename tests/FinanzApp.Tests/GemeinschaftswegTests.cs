using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Tests;

/// <summary>
/// Der Weg, ein Einzahlungssoll einzutragen.
/// </summary>
/// <remarks>
/// <para><b>Es gab ihn bis zum 08.12.2026 nicht.</b> Der Block unter <em>Konten</em> stellte
/// Soll und Eingang seit dem Handoff „Gemeinsame Immobilie“ vollständig gegenüber — Monat,
/// Jahresstand, Termin, Abweichung. Gesetzt wurde <see cref="AccountShare.MonthlyTarget"/>
/// aber nirgends außer in den Beispieldaten. Die beiden Beträge, die im Bestand standen,
/// müssen von Hand in die Datenbank geschrieben worden sein.</para>
/// <para>Aufgefallen ist das erst, als sie am 14.11.2026 verloren gingen und sich zeigte,
/// dass sie sich nicht wieder eintragen ließen. <b>Eine fertige Anzeige verbirgt einen
/// fehlenden Eingabeweg vollständig</b>, solange die Daten einmal von Hand dastanden.</para>
/// <para>Geprüft wird über den Dienst und damit über das, was die Maske aufruft.</para>
/// </remarks>
public sealed class GemeinschaftswegTests : IDisposable
{
    private readonly TestDatabase db = new();
    private readonly int haushalt;
    private readonly int eigner;
    private readonly int mitglied;
    private readonly int konto;

    public GemeinschaftswegTests()
    {
        haushalt = db.AddHousehold("Prüfhaushalt");

        using var c = db.Context(haushalt);
        var a = Benutzer(haushalt, "Eignerin", "eignerin@example.invalid", HouseholdRole.Owner);
        var b = Benutzer(haushalt, "Mitglied", "mitglied@example.invalid", HouseholdRole.Member);
        c.Users.AddRange(a, b);
        c.SaveChanges();

        eigner = a.Id;
        mitglied = b.Id;

        var k = new Account
        {
            Name = "Haushaltskasse", ShortName = "Kasse", BankName = "Prüfbank",
            Kind = AccountKind.Checking, BalanceAsOf = new DateOnly(2026, 12, 1),
            OwnerUserId = eigner, Sharing = SharingMode.Household,
        };

        c.Accounts.Add(k);
        c.SaveChanges();
        konto = k.Id;
    }

    public void Dispose() => db.Dispose();

    /// <summary>
    /// Ein Einzahlungssoll lässt sich eintragen und steht danach am Konto.
    /// </summary>
    /// <remarks>
    /// Die Prüfung, die es vorher nicht geben konnte. Sie geht den ganzen Weg: erst das Konto
    /// zum Gemeinschaftskonto machen, dann den Betrag setzen, dann nachsehen, was der Schirm
    /// bekommt.
    /// </remarks>
    [Fact]
    public async Task Ein_Einzahlungssoll_laesst_sich_eintragen()
    {
        await Konten(eigner).SetJointAccountAsync(konto, true, CancellationToken.None);

        var geaendert = await Konten(eigner).SetContributionAsync(
            konto, mitglied, 264.50m, 1, CancellationToken.None);

        Assert.True(geaendert.IsJointAccount);

        var zeile = Assert.Single(geaendert.SharedWith);
        Assert.Equal(mitglied, zeile.UserId);
        Assert.Equal(264.50m, zeile.MonthlyTarget);
        Assert.Equal(1, zeile.DueDay);
    }

    /// <summary>
    /// Wer einzahlt, bekommt eine Zeile — und die steht auf Lesen.
    /// </summary>
    /// <remarks>
    /// <para>Beide Hälften. <b>Dass die Zeile entsteht</b>, ist nötig, damit die Person das
    /// Konto überhaupt sieht, auf das sie einzahlt; sonst zahlte sie ins Dunkle.</para>
    /// <para><b>Dass sie auf <see cref="AccessLevel.Read"/> steht</b>, ist die andere: Ein
    /// Einzahlungssoll ist keine Vollmacht. Stünde sie auf der Vorbelegung
    /// <see cref="AccessLevel.Write"/>, verschaffte das Eintragen eines Betrags nebenbei
    /// Schreibrecht an einem Bankkonto — und niemand hätte es vergeben.</para>
    /// </remarks>
    [Fact]
    public async Task Wer_einzahlt_bekommt_eine_Zeile_auf_Lesen()
    {
        await Konten(eigner).SetJointAccountAsync(konto, true, CancellationToken.None);

        using (var c = db.Context(haushalt, eigner, HouseholdRole.Owner))
        {
            Assert.Empty(c.AccountShares);
        }

        await Konten(eigner).SetContributionAsync(konto, mitglied, 264.50m, null, CancellationToken.None);

        using (var c = db.Context(haushalt, eigner, HouseholdRole.Owner))
        {
            var zeile = Assert.Single(c.AccountShares);
            Assert.Equal(AccessLevel.Read, zeile.Level);
        }

        // Und sie trägt: Das Mitglied sieht das Konto, obwohl die Freigabe auf Haushalt steht
        // und es keine Namensliste gibt.
        using (var c = db.Context(haushalt, mitglied, HouseholdRole.Member))
        {
            Assert.Single(c.Accounts.Where(a => a.Id == konto));
        }
    }

    /// <summary>
    /// Das Merkmal abzuschalten löscht kein Soll.
    /// </summary>
    /// <remarks>
    /// <b>Das Gegenteil dessen, was am 14.11.2026 geschah.</b> Damals nahm ein Klick auf die
    /// Freigabe dem Konto die Eigenschaft <em>und</em> die vereinbarten Beträge. Jetzt bleibt
    /// die Zeile stehen: Wer das Merkmal versehentlich abschaltet, findet nach dem
    /// Wiederanschalten vor, was er eingetragen hatte.
    /// </remarks>
    [Fact]
    public async Task Das_Merkmal_abzuschalten_loescht_kein_Soll()
    {
        await Konten(eigner).SetJointAccountAsync(konto, true, CancellationToken.None);
        await Konten(eigner).SetContributionAsync(konto, mitglied, 264.50m, 1, CancellationToken.None);

        var aus = await Konten(eigner).SetJointAccountAsync(konto, false, CancellationToken.None);

        Assert.False(aus.IsJointAccount);
        Assert.Equal(264.50m, Assert.Single(aus.SharedWith).MonthlyTarget);

        var wieder = await Konten(eigner).SetJointAccountAsync(konto, true, CancellationToken.None);

        Assert.True(wieder.IsJointAccount);
        Assert.Equal(264.50m, Assert.Single(wieder.SharedWith).MonthlyTarget);
    }

    /// <summary>Beides leer räumt die Zeile ab, wo sie keine Freigabe ist.</summary>
    /// <remarks>
    /// Dieselbe Unterscheidung wie beim Umstellen der Freigabe: Eine Zeile ohne Soll und ohne
    /// Termin sagt nichts mehr — es sei denn, sie steht in der Namensliste.
    /// </remarks>
    [Fact]
    public async Task Beides_leer_raeumt_die_Zeile_ab()
    {
        await Konten(eigner).SetJointAccountAsync(konto, true, CancellationToken.None);
        await Konten(eigner).SetContributionAsync(konto, mitglied, 264.50m, 1, CancellationToken.None);

        var leer = await Konten(eigner).SetContributionAsync(
            konto, mitglied, null, null, CancellationToken.None);

        Assert.Empty(leer.SharedWith);

        using var c = db.Context(haushalt, eigner, HouseholdRole.Owner);
        Assert.Empty(c.AccountShares);
    }

    /// <summary>
    /// Am benannten Konto bleibt die Zeile stehen, auch ohne Soll.
    /// </summary>
    /// <remarks>
    /// Die Gegenprobe zur vorigen Prüfung. Ohne sie wäre „immer löschen“ ebenso grün, und wer
    /// ein versehentlich eingetragenes Soll wieder entfernt, hätte dabei still eine Freigabe
    /// zurückgenommen.
    /// </remarks>
    [Fact]
    public async Task Am_benannten_Konto_bleibt_die_Zeile_stehen()
    {
        await Konten(eigner).SetSharingAsync(
            konto, SharingMode.Named, [mitglied], CancellationToken.None);
        await Konten(eigner).SetJointAccountAsync(konto, true, CancellationToken.None);
        await Konten(eigner).SetContributionAsync(konto, mitglied, 264.50m, 1, CancellationToken.None);

        var leer = await Konten(eigner).SetContributionAsync(
            konto, mitglied, null, null, CancellationToken.None);

        var zeile = Assert.Single(leer.SharedWith);
        Assert.Null(zeile.MonthlyTarget);
        Assert.Equal(mitglied, zeile.UserId);
    }

    /// <summary>Ohne Gemeinschaftskonto gibt es kein Soll.</summary>
    /// <remarks>
    /// Sonst stünde im Bestand ein vereinbarter Betrag an einem Konto, das ihn nirgends
    /// anzeigt — eine Zahl, die niemand mehr findet und niemand mehr löscht.
    /// </remarks>
    [Fact]
    public async Task Ohne_Gemeinschaftskonto_gibt_es_kein_Soll()
    {
        var fehler = await Assert.ThrowsAsync<RuleViolationException>(() =>
            Konten(eigner).SetContributionAsync(konto, mitglied, 264.50m, 1, CancellationToken.None));

        Assert.Contains("Gemeinschaftskonto", fehler.Message);

        using var c = db.Context(haushalt, eigner, HouseholdRole.Owner);
        Assert.Empty(c.AccountShares);
    }

    /// <summary>
    /// Ein Soll von null wird abgewiesen, und es steht danach nichts da.
    /// </summary>
    /// <remarks>
    /// Null heißt an dieser Stelle etwas anderes als leer: leer ist <em>nichts vereinbart</em>,
    /// null wäre <em>vereinbart, und zwar nichts</em>. Der Schirm zöge daraus einen Rückstand
    /// von null und eine erfüllte Vereinbarung, wo keine besteht. Die zweite Hälfte ist die
    /// wichtigere: Eine Absage, die unterwegs schon geschrieben hat, ist schlimmer als keine.
    /// </remarks>
    [Theory]
    [InlineData(0)]
    [InlineData(-50)]
    public async Task Ein_Soll_von_null_oder_weniger_wird_abgewiesen(int betrag)
    {
        await Konten(eigner).SetJointAccountAsync(konto, true, CancellationToken.None);

        await Assert.ThrowsAsync<RuleViolationException>(() =>
            Konten(eigner).SetContributionAsync(konto, mitglied, betrag, null, CancellationToken.None));

        using var c = db.Context(haushalt, eigner, HouseholdRole.Owner);
        Assert.Empty(c.AccountShares);
    }

    /// <summary>Der Tag liegt im Monat.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(32)]
    public async Task Der_Tag_muss_im_Monat_liegen(int tag)
    {
        await Konten(eigner).SetJointAccountAsync(konto, true, CancellationToken.None);

        var fehler = await Assert.ThrowsAsync<RuleViolationException>(() =>
            Konten(eigner).SetContributionAsync(konto, mitglied, 264.50m, tag, CancellationToken.None));

        Assert.Contains("1 und 31", fehler.Message);
    }

    /// <summary>
    /// Ein Fremder bekommt kein Soll.
    /// </summary>
    /// <remarks>
    /// Benutzer sind nicht haushaltsgefiltert — die Anmeldedaten bleiben ungefiltert, sonst
    /// käme niemand an seinen eigenen Datensatz. Die Zugehörigkeit gehört darum in die Frage;
    /// ohne sie hinge eine Zeile am Konto des einen Haushalts und am Benutzer eines anderen,
    /// und der Fremdschlüssel hielte sie.
    /// </remarks>
    [Fact]
    public async Task Ein_Fremder_bekommt_kein_Soll()
    {
        var fremderHaushalt = db.AddHousehold("Nachbarn");
        int fremder;

        using (var c = db.Context(fremderHaushalt))
        {
            var f = Benutzer(fremderHaushalt, "Nachbar", "nachbar@example.invalid",
                HouseholdRole.Owner);
            c.Users.Add(f);
            c.SaveChanges();
            fremder = f.Id;
        }

        await Konten(eigner).SetJointAccountAsync(konto, true, CancellationToken.None);

        var fehler = await Assert.ThrowsAsync<RuleViolationException>(() =>
            Konten(eigner).SetContributionAsync(konto, fremder, 264.50m, 1, CancellationToken.None));

        Assert.Contains("Haushalt", fehler.Message);

        using var nach = db.Context(haushalt, eigner, HouseholdRole.Owner);
        Assert.Empty(nach.AccountShares);
    }

    /// <summary>Wem das Konto nicht gehört, der führt es auch nicht.</summary>
    [Fact]
    public async Task Wem_das_Konto_nicht_gehoert_setzt_kein_Soll()
    {
        await Konten(eigner).SetJointAccountAsync(konto, true, CancellationToken.None);

        await Assert.ThrowsAsync<RuleViolationException>(() =>
            Konten(mitglied, HouseholdRole.Member)
                .SetContributionAsync(konto, mitglied, 264.50m, 1, CancellationToken.None));

        await Assert.ThrowsAsync<RuleViolationException>(() =>
            Konten(mitglied, HouseholdRole.Member)
                .SetJointAccountAsync(konto, false, CancellationToken.None));

        using var c = db.Context(haushalt, eigner, HouseholdRole.Owner);
        Assert.Empty(c.AccountShares);
        Assert.True(c.Accounts.Single(a => a.Id == konto).IsJointAccount);
    }

    // ── Handreichungen ─────────────────────────────────────────────────────────────────────

    private AccountService Konten(int benutzer, HouseholdRole rolle = HouseholdRole.Owner)
        => new(db.Context(haushalt, benutzer, rolle));

    private static User Benutzer(int haus, string name, string email, HouseholdRole rolle) => new()
    {
        HouseholdId = haus,
        Name = name,
        Email = email,
        PasswordHash = "nicht geprüft",
        Role = rolle,
        CreatedAt = new DateTime(2026, 1, 1),
    };
}
