using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Tests;

/// <summary>
/// Das Protokoll der Rechteänderungen.
/// </summary>
/// <remarks>
/// <para>Es trägt die Entscheidung vom 07.12.2026: Gesundheitsdaten bleiben freigebbar, weil
/// nachlesbar ist, wer sie freigegeben hat. Fällt das Protokoll aus, ist die Entscheidung eine
/// andere als die getroffene — darum wird hier nicht nur geprüft, <em>dass</em> etwas
/// festgehalten wird, sondern auch, dass die richtigen Dinge <em>nicht</em> darin landen.</para>
/// <para>Geschrieben wird beim Speichern und nicht von den Diensten. 35 Dienste ändern Daten;
/// einer würde den Aufruf vergessen, und niemand merkte es.</para>
/// </remarks>
public sealed class ProtokollTests : IDisposable
{
    private static readonly DateTime Zeitpunkt = new(2026, 12, 7, 20, 30, 0, DateTimeKind.Local);

    private readonly TestDatabase db = new();
    private readonly int haushalt;
    private readonly int eigner;
    private readonly int mitglied;

    public ProtokollTests()
    {
        haushalt = db.AddHousehold("Eigener Haushalt");
        Assert.Equal(db.HouseholdId, haushalt);

        using var c = Schreiben();
        var a = Benutzer("Eigner", "eigner@example.invalid", HouseholdRole.Owner);
        var b = Benutzer("Mitglied", "mitglied@example.invalid", HouseholdRole.Member);
        c.Users.AddRange(a, b);
        c.SaveChanges();

        eigner = a.Id;
        mitglied = b.Id;
    }

    public void Dispose() => db.Dispose();

    // ── Was festgehalten wird ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Eine neue Kontofreigabe steht im Protokoll — mit Urheber, Zeit und Inhalt.
    /// </summary>
    /// <remarks>
    /// Die Kennung der neuen Zeile wird erst beim Speichern vergeben. Dass sie trotzdem im
    /// Eintrag steht, ist der Grund für den Nachtrag nach dem Speichern — ohne ihn stünde dort
    /// eine 0 und niemand wüsste, welche Freigabe gemeint war.
    /// </remarks>
    [Fact]
    public void Eine_neue_Kontofreigabe_steht_im_Protokoll()
    {
        var konto = KontoAnlegen(AccountSharing.Named);
        int freigabe;

        using (var c = Schreiben(eigner))
        {
            var zeile = new AccountShare { AccountId = konto, UserId = mitglied };
            c.AccountShares.Add(zeile);
            c.SaveChanges();
            freigabe = zeile.Id;
        }

        var eintrag = Assert.Single(Protokoll());

        Assert.Equal(AuditAction.Created, eintrag.Action);
        Assert.Equal(nameof(AccountShare), eintrag.Subject);
        Assert.Equal(freigabe, eintrag.SubjectId);
        Assert.Equal(eigner, eintrag.ActorUserId);
        Assert.Equal(Zeitpunkt, eintrag.At);
        Assert.Contains($"UserId: {mitglied}", eintrag.Detail);
    }

    /// <summary>
    /// Eine entzogene Freigabe steht ebenfalls im Protokoll.
    /// </summary>
    /// <remarks>
    /// Der wichtigere der beiden Fälle. Wer etwas wegnimmt, hinterlässt sonst keine Spur — die
    /// Zeile, die es belegen würde, ist ja gerade die gelöschte.
    /// </remarks>
    [Fact]
    public void Eine_entzogene_Freigabe_steht_im_Protokoll()
    {
        var konto = KontoAnlegen(AccountSharing.Named);

        using (var c = Schreiben(eigner))
        {
            c.AccountShares.Add(new AccountShare { AccountId = konto, UserId = mitglied });
            c.SaveChanges();
        }

        using (var c = Schreiben(eigner))
        {
            c.AccountShares.Remove(c.AccountShares.Single());
            c.SaveChanges();
        }

        var eintraege = Protokoll();

        Assert.Equal(2, eintraege.Count);
        Assert.Equal(AuditAction.Removed, eintraege[^1].Action);
        Assert.Contains($"UserId: {mitglied}", eintraege[^1].Detail);
    }

    /// <summary>
    /// Wird ein Konto auf „privat“ gestellt, steht es im Protokoll — mit altem und neuem Wert.
    /// </summary>
    /// <remarks>
    /// Eine Freigabestufe umzustellen nimmt anderen den Zugriff, ohne dass eine Freigabezeile
    /// angefasst würde. Stünde das nicht im Protokoll, wäre das der stillste Weg, jemanden
    /// auszusperren.
    /// </remarks>
    [Fact]
    public void Wird_ein_Konto_auf_privat_gestellt_steht_es_im_Protokoll()
    {
        var konto = KontoAnlegen(AccountSharing.Household);

        using (var c = Schreiben(eigner))
        {
            c.Accounts.Single(k => k.Id == konto).Sharing = AccountSharing.Private;
            c.SaveChanges();
        }

        var eintrag = Assert.Single(Protokoll());

        Assert.Equal(AuditAction.Changed, eintrag.Action);
        Assert.Equal(nameof(Account), eintrag.Subject);
        Assert.Equal(konto, eintrag.SubjectId);
        Assert.Equal("Sharing: Household → Private", eintrag.Detail);
    }

    /// <summary>
    /// Zwei Änderungen in einem Speichervorgang ergeben zwei Einträge.
    /// </summary>
    /// <remarks>
    /// Sonst verschwände beim Mehrfachändern alles bis auf das erste — und genau so ändert ein
    /// Dienst üblicherweise: alles sammeln, einmal speichern.
    /// </remarks>
    [Fact]
    public void Zwei_Aenderungen_in_einem_Speichern_ergeben_zwei_Eintraege()
    {
        var konto = KontoAnlegen(AccountSharing.Named);

        using (var c = Schreiben(eigner))
        {
            c.AccountShares.Add(new AccountShare { AccountId = konto, UserId = mitglied });
            c.AccountShares.Add(new AccountShare { AccountId = konto, UserId = eigner });
            c.SaveChanges();
        }

        Assert.Equal(2, Protokoll().Count);
    }

    // ── Was nicht hineingehört ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Ein neues Konto allein ist keine Rechteänderung.
    /// </summary>
    /// <remarks>
    /// Konten anzulegen ist Alltag. Stünde jedes im Protokoll, ersöffe darin das, worum es geht.
    /// </remarks>
    [Fact]
    public void Ein_neues_Konto_allein_ist_keine_Rechteaenderung()
    {
        KontoAnlegen(AccountSharing.Household);

        Assert.Empty(Protokoll());
    }

    /// <summary>
    /// Ein Konto umzubenennen ist keine Rechteänderung.
    /// </summary>
    /// <remarks>
    /// <b>Die Eichung der beobachteten Felder.</b> Am Konto werden nur <c>Sharing</c> und
    /// <c>OwnerUserId</c> beobachtet. Wer die Einschränkung entfernt und die ganze Zeile
    /// beobachtet, macht diese Prüfung rot — und hätte dann jede Umbenennung, jeden neuen
    /// Kontostand und jede Bankverbindung im Protokoll stehen.
    /// </remarks>
    [Fact]
    public void Ein_Konto_umzubenennen_ist_keine_Rechteaenderung()
    {
        var konto = KontoAnlegen(AccountSharing.Household);

        using (var c = Schreiben(eigner))
        {
            c.Accounts.Single(k => k.Id == konto).Name = "Anders benannt";
            c.SaveChanges();
        }

        Assert.Empty(Protokoll());
    }

    /// <summary>
    /// Eine Buchung steht nicht im Protokoll.
    /// </summary>
    /// <remarks>
    /// Die Zusage, auf der die Lesbarkeit beruht. Im echten Bestand laufen Buchungen zu
    /// Tausenden auf; ein Protokoll mit ihnen darin läse niemand mehr.
    /// </remarks>
    [Fact]
    public void Eine_Buchung_steht_nicht_im_Protokoll()
    {
        var konto = KontoAnlegen(AccountSharing.Household);

        using (var c = Schreiben(eigner))
        {
            c.Transactions.Add(new Transaction
            {
                AccountId = konto,
                BookingDate = new DateOnly(2026, 12, 7),
                Payee = "Prüfempfänger",
                Kind = TransactionKind.Expense,
                Amount = -1m,
                CreatedAt = Zeitpunkt,
            });
            c.SaveChanges();
        }

        Assert.Empty(Protokoll());
    }

    /// <summary>
    /// Die Liste der Tabellen, deren ganze Zeile protokolliert wird, ist kurz und namentlich.
    /// </summary>
    /// <remarks>
    /// Bei diesen Tabellen landet <em>jedes</em> Feld im Protokolltext. Das ist unbedenklich,
    /// solange es Kennungen und Stufen sind. Käme eine Tabelle mit Freitext oder Beträgen dazu,
    /// stünde deren Inhalt im Klartext in der Protokollzeile — diese Prüfung erzwingt, dass
    /// jemand das bemerkt.
    /// </remarks>
    [Fact]
    public void Die_Liste_der_ganzen_Zeilen_ist_kurz_und_namentlich()
        => Assert.Equal(
            [typeof(AccountShare), typeof(ModulePermission), typeof(PropertyShare)],
            Protokoll_GanzeZeile());

    // ── Wer es lesen darf ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// Nur der Inhaber sieht das Protokoll.
    /// </summary>
    /// <remarks>
    /// Beide Hälften in einer Prüfung: Das Mitglied sieht nichts, der Inhaber sieht den Eintrag.
    /// Ohne die zweite Hälfte spräche die erste auch dann, wenn gar nichts geschrieben worden
    /// wäre. Ein Protokoll, das jeder lesen kann, verrät selbst, was es schützen soll.
    /// </remarks>
    [Fact]
    public void Nur_der_Inhaber_sieht_das_Protokoll()
    {
        var konto = KontoAnlegen(AccountSharing.Named);

        using (var c = Schreiben(eigner))
        {
            c.AccountShares.Add(new AccountShare { AccountId = konto, UserId = mitglied });
            c.SaveChanges();
        }

        using var alsMitglied = db.Context(haushalt, mitglied, HouseholdRole.Member);
        Assert.Empty(alsMitglied.AuditEntries);

        using var alsEigner = db.Context(haushalt, eigner, HouseholdRole.Owner);
        Assert.Single(alsEigner.AuditEntries);
    }

    /// <summary>
    /// Ohne angemeldeten Benutzer bleibt der Handelnde leer.
    /// </summary>
    /// <remarks>
    /// Der Fall der Einrichtung, einer Wanderung und der Hintergrunddienste. Die Kennung 0 als
    /// „Benutzer Nummer 0“ einzutragen wäre eine Erfindung — und eine, die später jemand für
    /// bare Münze nähme.
    /// </remarks>
    [Fact]
    public void Ohne_angemeldeten_Benutzer_bleibt_der_Handelnde_leer()
    {
        var konto = KontoAnlegen(AccountSharing.Named);

        using (var c = Schreiben())
        {
            c.AccountShares.Add(new AccountShare { AccountId = konto, UserId = mitglied });
            c.SaveChanges();
        }

        Assert.Null(Assert.Single(Protokoll()).ActorUserId);
    }

    /// <summary>
    /// Wird der Zugang gelöscht, bleibt die Spur.
    /// </summary>
    /// <remarks>
    /// Der Grund, warum es keinen Fremdschlüssel auf den Handelnden gibt. Mit <c>Cascade</c>
    /// löschte das Entfernen eines Zugangs ausgerechnet die Belege seiner Handlungen; mit
    /// <c>SetNull</c> bliebe die Zeile ohne Namen. Wer etwas getan hat, hat es getan, auch wenn
    /// er später geht.
    /// </remarks>
    [Fact]
    public void Wird_der_Zugang_geloescht_bleibt_die_Spur()
    {
        var konto = KontoAnlegen(AccountSharing.Named);

        // Das Mitglied vergibt die Freigabe — es ist der Handelnde, um den es hier geht.
        using (var c = Schreiben(mitglied))
        {
            c.AccountShares.Add(new AccountShare { AccountId = konto, UserId = eigner });
            c.SaveChanges();
        }

        using (var c = Schreiben(eigner))
        {
            c.Users.Remove(c.Users.Single(u => u.Id == mitglied));
            c.SaveChanges();
        }

        using var danach = db.Context(haushalt, eigner, HouseholdRole.Owner);
        Assert.Empty(danach.Users.Where(u => u.Id == mitglied));

        var vergeben = Assert.Single(Protokoll(), e => e.Action == AuditAction.Created);
        Assert.Equal(mitglied, vergeben.ActorUserId);
    }

    // ── Alles oder nichts ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// Wird die Änderung zurückgenommen, verschwindet auch ihr Eintrag.
    /// </summary>
    /// <remarks>
    /// <para>Der Eintrag wird in einem zweiten Speichervorgang geschrieben. Liefe der außerhalb
    /// der Transaktion des Aufrufers, stünde nach einem Rücknehmen ein Protokolleintrag über
    /// etwas, das nie geschehen ist — die schlimmste Art von Protokollfehler, weil sie nicht wie
    /// ein Fehler aussieht.</para>
    /// <para>Umgekehrt gilt dasselbe: Scheitert das Schreiben des Eintrags, nimmt die
    /// Transaktion die Änderung mit zurück. Das deckt diese Prüfung nicht ab — ein Fehlschlag
    /// beim Einfügen ließ sich nicht herbeiführen.</para>
    /// </remarks>
    [Fact]
    public void Wird_die_Aenderung_zurueckgenommen_verschwindet_auch_ihr_Eintrag()
    {
        var konto = KontoAnlegen(AccountSharing.Named);

        using (var c = Schreiben(eigner))
        {
            using var zurueck = c.Database.BeginTransaction();
            c.AccountShares.Add(new AccountShare { AccountId = konto, UserId = mitglied });
            c.SaveChanges();

            // Gegenprobe im selben Vorgang: Vor dem Rücknehmen ist beides da.
            Assert.Single(c.AccountShares);
            Assert.Single(c.AuditEntries.IgnoreQueryFilters());

            zurueck.Rollback();
        }

        using var danach = db.Context(haushalt, eigner, HouseholdRole.Owner);
        Assert.Empty(danach.AccountShares);
        Assert.Empty(danach.AuditEntries);
    }

    /// <summary>
    /// Lässt sich der Eintrag nicht schreiben, unterbleibt auch die Änderung.
    /// </summary>
    /// <remarks>
    /// <para><b>Die wichtigste Zusicherung des ganzen Protokolls.</b> Ohne sie gäbe es einen
    /// Weg, ein Recht zu ändern, ohne dass es irgendwo stünde — und zwar ausgerechnet dann,
    /// wenn mit dem Protokoll etwas nicht stimmt. Ein Protokoll mit Lücken ist schlimmer als
    /// keines, weil man ihm glaubt.</para>
    /// <para>Der Fehlschlag wird hier erzwungen, indem die Protokolltabelle verschwindet. Das
    /// ist grob, aber es ist der einzige Weg, den zweiten Speichervorgang scheitern zu lassen —
    /// und genau darum geht es: Die Änderung ist da schon geschrieben und muss zurück.</para>
    /// <para>Geeicht am 07.12.2026: Ohne die selbst geöffnete Transaktion bleibt die Freigabe
    /// stehen und diese Prüfung wird rot. Sie war vorher die einzige Zusicherung ohne Deckung.</para>
    /// </remarks>
    [Fact]
    public void Laesst_sich_der_Eintrag_nicht_schreiben_unterbleibt_die_Aenderung()
    {
        var konto = KontoAnlegen(AccountSharing.Named);

        using (var c = Schreiben(eigner))
        {
            c.Database.ExecuteSqlRaw("DROP TABLE AuditEntries");
            c.AccountShares.Add(new AccountShare { AccountId = konto, UserId = mitglied });

            Assert.ThrowsAny<Exception>(() => c.SaveChanges());
        }

        using var danach = db.Context(haushalt, eigner, HouseholdRole.Owner);
        Assert.Empty(danach.AccountShares);
    }

    // ── Handreichungen ─────────────────────────────────────────────────────────────────────

    private FinanzAppDbContext Schreiben(int? benutzer = null)
        => new(db.Options)
        {
            CurrentHouseholdId = haushalt,
            CurrentUserId = benutzer ?? 0,
            CurrentUserRole = HouseholdRole.Owner,
            Jetzt = () => Zeitpunkt,
        };

    private List<AuditEntry> Protokoll()
    {
        using var c = db.Context(haushalt, eigner, HouseholdRole.Owner);
        return [.. c.AuditEntries.OrderBy(a => a.Id)];
    }

    private static List<Type> Protokoll_GanzeZeile()
        => [.. Api.Data.Protokoll.GanzeZeile.OrderBy(t => t.Name, StringComparer.Ordinal)];

    private int KontoAnlegen(AccountSharing freigabe)
    {
        using var c = Schreiben();
        var konto = new Account
        {
            Name = "Prüfkonto",
            ShortName = "Prüf",
            BankName = "Prüfbank",
            Kind = AccountKind.Checking,
            BalanceAsOf = new DateOnly(2026, 1, 1),
            OwnerUserId = eigner,
            Sharing = freigabe,
        };

        c.Accounts.Add(konto);
        c.SaveChanges();
        return konto.Id;
    }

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
