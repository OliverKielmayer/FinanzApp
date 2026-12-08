using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Tests;

/// <summary>
/// Wie viele Zeilen jeder Benutzer sieht — in Zahlen festgehalten.
/// </summary>
/// <remarks>
/// <para><b>Wozu das neben den vorhandenen Freigabeprüfungen.</b> Jene fragen über die Dienste,
/// ob ein fremdes Konto auftaucht. Diese hier zählt unmittelbar durch den Abfragefilter und hält
/// die Zahlen fest. Wird der Filter umgebaut — und sei es nur in seiner Bauart —, muss jede
/// einzelne Zahl gleich bleiben. Ein Umbau, der aus Versehen etwas mehr oder weniger zeigt, fällt
/// damit auf, bevor ihn jemand bemerkt.</para>
/// <para><b>Hier wird absichtlich in die Tabelle gesehen</b>, anders als in
/// <see cref="AccountSharingTests"/>. Dort wäre es falsch, weil der Filter umgangen würde; hier
/// ist der Filter der Prüfgegenstand.</para>
/// <para><b>Eine Zahl ist kein Ziel, sondern ein Befund.</b> Die Freigabelisten hängen an einer
/// Sache, die nicht jeder sehen darf, sind aber selbst haushaltsweit sichtbar. Das steht hier
/// als Zahl, damit die Änderung, wenn sie kommt, eine bewusste ist und keine stille. Die
/// ausgelesenen Belegtexte standen bis zum 08.12.2026 daneben; sie hängen jetzt am Beleg.</para>
/// </remarks>
public sealed class ZaehlpruefungTests : IDisposable
{
    private readonly TestDatabase db = new();

    private readonly int haushalt;
    private readonly int nachbarhaushalt;

    private readonly int eigner;
    private readonly int mitglied;
    private readonly int gast;

    public ZaehlpruefungTests()
    {
        haushalt = db.AddHousehold("Eigener Haushalt");
        nachbarhaushalt = db.AddHousehold("Nachbarhaushalt");
        Assert.Equal(db.HouseholdId, haushalt);

        using var c = db.Context(haushalt);

        var a = Benutzer("Eigner", "eigner@example.invalid", HouseholdRole.Owner);
        var b = Benutzer("Mitglied", "mitglied@example.invalid", HouseholdRole.Member);
        var d = Benutzer("Gast", "gast@example.invalid", HouseholdRole.ReadOnly);
        c.Users.AddRange(a, b, d);
        c.SaveChanges();

        eigner = a.Id;
        mitglied = b.Id;
        gast = d.Id;

        var privat = Konto("Privat", SharingMode.Private);
        var offen = Konto("Haushalt", SharingMode.Household);
        var namentlich = Konto("Namentlich", SharingMode.Named);
        var gemeinschaft = Konto("Gemeinschaft", SharingMode.Named);
        gemeinschaft.IsJointAccount = true;
        c.Accounts.AddRange(privat, offen, namentlich, gemeinschaft);
        c.SaveChanges();

        // Das Mitglied steht bei zwei Konten in der Liste, der Gast bei keinem.
        c.AccountShares.AddRange(
            new AccountShare { AccountId = namentlich.Id, UserId = mitglied },
            new AccountShare { AccountId = gemeinschaft.Id, UserId = mitglied });

        foreach (var konto in new[] { privat, offen, namentlich, gemeinschaft })
        {
            c.Transactions.Add(Buchung(konto.Id));
            c.BalanceCheckpoints.Add(Kontrollpunkt(konto.Id));
        }

        c.Documents.AddRange(
            Beleg("Offen eins", DocumentSharing.Household, null),
            Beleg("Offen zwei", DocumentSharing.Household, null),
            Beleg("Nur der Eigner", DocumentSharing.Private, eigner),
            Beleg("Nur das Mitglied", DocumentSharing.Private, mitglied));

        c.Categories.AddRange(Sparte("Wohnen"), Sparte("Auto"), Sparte("Gesundheit"));
        c.Vehicles.AddRange(Fahrzeug("Erstwagen", "AA-AA 1"), Fahrzeug("Zweitwagen", "AA-AA 2"));

        // Je eine gespeicherte Auswertung für den Eigner und für das Mitglied. Der Gast hat
        // keine — und soll darum auch keine sehen.
        c.ReportViews.AddRange(
            Ansicht("Jahr des Eigners", eigner),
            Ansicht("Jahr des Mitglieds", mitglied));
        c.SaveChanges();

        // Der Nachbarhaushalt bekommt von allem etwas. Nichts davon darf je mitgezählt werden.
        using var n = db.Context(nachbarhaushalt);
        var fremdesKonto = Konto("Nachbarkonto", SharingMode.Household);
        n.Accounts.Add(fremdesKonto);
        n.SaveChanges();

        n.Transactions.Add(Buchung(fremdesKonto.Id));
        n.BalanceCheckpoints.Add(Kontrollpunkt(fremdesKonto.Id));
        n.Documents.Add(Beleg("Nachbarbeleg", DocumentSharing.Household, null));
        n.Categories.Add(Sparte("Nachbarsparte"));
        n.Vehicles.Add(Fahrzeug("Nachbarwagen", "BB-BB 1"));

        // Mit der Kennung des *eigenen* Eigners: der schärfste Gegenversuch. Die neue Regel
        // fragt den Eigentümer — der Haushalt muss trotzdem davorstehen bleiben.
        n.ReportViews.Add(Ansicht("Nachbarsicht", eigner));
        n.SaveChanges();
    }

    public void Dispose() => db.Dispose();

    // ── Die Zahlen ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Was der Eigner sieht: alles Eigene, nichts vom Nachbarn.
    /// </summary>
    /// <remarks>
    /// <para>Ihm gehören alle vier Konten, also auch die Buchungen und Kontrollpunkte aller
    /// vier. Beim Beleg des Mitglieds hört es auf — „nur ich“ gilt auch gegenüber dem Eigner.
    /// Das ist der Unterschied zwischen Eigentum und Rolle.</para>
    /// <para>Bei der gespeicherten Auswertung gilt dasselbe, und sie prüft zugleich den
    /// Haushalt mit: Im Nachbarhaushalt liegt eine Ansicht mit <em>seiner</em> Kennung. Zählte
    /// der Filter sie mit, stünde hier eine 2.</para>
    /// <para>Gefragt wird der <em>Name</em> und nicht die Anzahl. Eine Eins käme auch heraus,
    /// wenn die Bedingung verkehrt herum stünde — dann sähe jeder genau die eine Ansicht des
    /// anderen. Beim Eichen am 08.12.2026 war das die zweite Probe.</para>
    /// </remarks>
    [Fact]
    public void Der_Eigner_sieht_seine_vier_Konten()
    {
        using var c = db.Context(haushalt, eigner);

        Assert.Equal(4, c.Accounts.Count());
        Assert.Equal(4, c.Transactions.Count());
        Assert.Equal(4, c.BalanceCheckpoints.Count());
        Assert.Equal(3, c.Documents.Count());
        Assert.Equal(3, c.Categories.Count());
        Assert.Equal(2, c.Vehicles.Count());
        Assert.Equal("Jahr des Eigners", c.ReportViews.Single().Name);
    }

    /// <summary>
    /// Was das Mitglied sieht: drei der vier Konten.
    /// </summary>
    /// <remarks>
    /// Das Haushaltskonto über die Freigabestufe, das namentliche und das Gemeinschaftskonto über
    /// die Liste. Das private Konto des Eigners fehlt — samt seiner Buchung und seinem
    /// Kontrollpunkt. Von den Belegen sieht es die beiden offenen und seinen eigenen, und von
    /// den gespeicherten Auswertungen die eigene — die des Eigners nicht.
    /// </remarks>
    [Fact]
    public void Das_Mitglied_sieht_drei_der_vier_Konten()
    {
        using var c = db.Context(haushalt, mitglied);

        Assert.Equal(3, c.Accounts.Count());
        Assert.Equal(3, c.Transactions.Count());
        Assert.Equal(3, c.BalanceCheckpoints.Count());
        Assert.Equal(3, c.Documents.Count());
        Assert.Equal(3, c.Categories.Count());
        Assert.Equal(2, c.Vehicles.Count());
        Assert.Equal("Jahr des Mitglieds", c.ReportViews.Single().Name);
    }

    /// <summary>
    /// Was der Gast sieht: nur das Haushaltskonto.
    /// </summary>
    /// <remarks>
    /// Er steht bei keinem Konto in der Liste. Stammdaten sieht er trotzdem vollständig — die
    /// Sparten und die Fahrzeuge beschreiben den Haushalt und nicht eine Person. Eine
    /// gespeicherte Auswertung tut das nicht: Sie gehört einem Menschen, und er hat keine.
    /// </remarks>
    [Fact]
    public void Der_Gast_sieht_nur_das_Haushaltskonto()
    {
        using var c = db.Context(haushalt, gast);

        Assert.Equal(1, c.Accounts.Count());
        Assert.Equal(1, c.Transactions.Count());
        Assert.Equal(1, c.BalanceCheckpoints.Count());
        Assert.Equal(2, c.Documents.Count());
        Assert.Equal(3, c.Categories.Count());
        Assert.Equal(2, c.Vehicles.Count());
        Assert.Empty(c.ReportViews);
    }

    /// <summary>
    /// Ohne angemeldeten Benutzer bleibt nur, was auf „Haushalt“ steht.
    /// </summary>
    /// <remarks>
    /// Der Betriebsfall ohne Sitzung. Gefordert ist: weniger, nie mehr. Ein vergessenes Setzen
    /// der Benutzerkennung darf keine fremden Zeilen zeigen — auch keine gespeicherte
    /// Auswertung, denn ohne Sitzung ist niemand ihr Eigentümer.
    /// </remarks>
    [Fact]
    public void Ohne_Benutzer_bleibt_nur_das_Offene()
    {
        using var c = db.Context(haushalt);

        Assert.Equal(1, c.Accounts.Count());
        Assert.Equal(1, c.Transactions.Count());
        Assert.Equal(1, c.BalanceCheckpoints.Count());
        Assert.Equal(2, c.Documents.Count());
        Assert.Empty(c.ReportViews);
    }

    /// <summary>
    /// Der Nachbarhaushalt sieht ausschließlich das Seine.
    /// </summary>
    /// <remarks>
    /// Die Gegenprobe zu allen Zahlen darüber. Ohne sie prüften sie womöglich nur, dass der
    /// Bestand klein ist.
    /// </remarks>
    [Fact]
    public void Der_Nachbarhaushalt_bleibt_fuer_sich()
    {
        using var c = db.Context(nachbarhaushalt);

        Assert.Equal(1, c.Accounts.Count());
        Assert.Equal(1, c.Transactions.Count());
        Assert.Equal(1, c.BalanceCheckpoints.Count());
        Assert.Equal(1, c.Documents.Count());
        Assert.Equal(1, c.Categories.Count());
        Assert.Equal(1, c.Vehicles.Count());
    }

    // ── Der Befund ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Der Gast sieht beide Freigabelisten — obwohl er keines der beiden Konten sehen darf.
    /// </summary>
    /// <remarks>
    /// <para><b>Das ist heutiges Verhalten und kein gewünschtes.</b> Eine Freigabeliste hängt über
    /// einen Pflichtverweis am Konto, ist aber selbst haushaltsweit sichtbar. Wer sie liest,
    /// erfährt, dass es ein Konto gibt, das er nicht sehen darf, und wer es sehen darf.</para>
    /// <para><b>Drei der vier sind am 08.12.2026 geschlossen worden</b> — Überweisungen eines
    /// Kontos sowie der ausgelesene Text und die Verknüpfungen eines Belegs hängen jetzt an der
    /// Sache, zu der sie gehören. Was sie jetzt tun, steht in
    /// <see cref="SichtbarkeitImBetriebTests"/>.</para>
    /// <para>Die Freigabeliste blieb als einzige stehen, und das ist kein Versäumnis: Wer Rechte
    /// einstellen soll, muss sie sehen. Die Frage ist Abschnitt 7.4 des Entwurfs und gehört dem
    /// Haushalt, nicht dem Umbau. Seit Stufe 5 stehen neun Freigabelisten gleich — eine
    /// Entscheidung betrifft damit eine Stelle und nicht neun.</para>
    /// <para>Die Zahl steht hier, damit die Änderung eine bewusste wird: Wer die Liste an das
    /// Konto hängt, macht diesen Test rot und muss dann sagen, welche Seite dadurch leer bleibt.
    /// Aufgefallen am 07.12.2026 beim Aufschreiben der Einordnung.</para>
    /// </remarks>
    [Fact]
    public void Befund_Freigabelisten_sieht_heute_jeder()
    {
        using var c = db.Context(haushalt, gast);

        Assert.Single(c.Accounts);
        Assert.Equal(2, c.AccountShares.Count());
    }

    // ── Handreichungen ─────────────────────────────────────────────────────────────────────

    private User Benutzer(string name, string email, HouseholdRole rolle) => new()
    {
        HouseholdId = haushalt,
        Name = name,
        Email = email,
        PasswordHash = "nicht geprüft",
        Role = rolle,
        CreatedAt = new DateTime(2026, 1, 1),
    };

    private Account Konto(string name, SharingMode freigabe) => new()
    {
        Name = name,
        ShortName = name,
        BankName = "Prüfbank",
        Kind = AccountKind.Checking,
        BalanceAsOf = new DateOnly(2026, 1, 1),
        OwnerUserId = eigner,
        Sharing = freigabe,
    };

    private static Transaction Buchung(int konto) => new()
    {
        BookingDate = new DateOnly(2026, 1, 2),
        Payee = "Prüfempfänger",
        Kind = TransactionKind.Expense,
        Amount = -1m,
        AccountId = konto,
        CreatedAt = new DateTime(2026, 1, 2),
    };

    private static BalanceCheckpoint Kontrollpunkt(int konto) => new()
    {
        AccountId = konto,
        AsOf = new DateOnly(2026, 1, 2),
        Balance = 1m,
        LedgerBalance = 1m,
        Source = BalanceCheckpointSource.Manual,
        CreatedAt = new DateTime(2026, 1, 2),
    };

    private static Document Beleg(string titel, DocumentSharing freigabe, int? eigentuemer) => new()
    {
        Title = titel,
        RelativePath = "pruefung/" + titel + ".pdf",
        FileName = titel + ".pdf",
        Area = DocumentArea.Other,
        Sharing = freigabe,
        OwnerUserId = eigentuemer,
        CreatedAt = new DateTime(2026, 1, 3),
    };

    private static ReportView Ansicht(string name, int eigentuemer) => new()
    {
        Name = name,
        OwnerUserId = eigentuemer,
        CreatedAt = new DateTime(2026, 1, 4),
    };

    private static Category Sparte(string name) => new()
    {
        Name = name,
        Direction = CategoryDirection.Expense,
    };

    private static Vehicle Fahrzeug(string name, string kennzeichen) => new()
    {
        Name = name,
        Plate = kennzeichen,
    };
}
