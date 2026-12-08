using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Tests;

/// <summary>
/// Freigaben je Ressourcenart — Stufe 5.
/// </summary>
/// <remarks>
/// <para>Bis hierher ließen sich nur Konten und Belege einschränken. Jetzt auch Versicherung,
/// Fahrzeug, Darlehen, Depot, Anschaffung, Arbeitsverhältnis und Arztrechnung — über dieselbe
/// Kaskade und dieselben Regeln.</para>
/// <para><b>Was nichts ändert, muss sich auch so verhalten.</b> Alle vorhandenen Zeilen stehen
/// auf <see cref="SharingMode.Household"/>; die erste Prüfung hält fest, dass sie damit weiter
/// jeder sieht. Erst wer etwas einträgt, schränkt ein — und dann muss das <em>auch an dem
/// gelten, was daran hängt</em>. Das ist die eigentliche Falle dieser Stufe: Ein Depot auf
/// „nur ich“, dessen Auszüge weiter dastehen, ist keine Einschränkung, sondern eine, die
/// aussieht wie eine.</para>
/// </remarks>
public sealed class FreigabeTests : IDisposable
{
    private readonly TestDatabase db = new();
    private readonly int haushalt;
    private readonly int eigner;
    private readonly int mitglied;

    public FreigabeTests()
    {
        haushalt = db.AddHousehold("Eigener Haushalt");
        Assert.Equal(db.HouseholdId, haushalt);

        using var c = Ungeprueft();
        var a = Benutzer("Eigner", "eigner@example.invalid", HouseholdRole.Owner);
        var b = Benutzer("Mitglied", "mitglied@example.invalid", HouseholdRole.Member);
        c.Users.AddRange(a, b);
        c.SaveChanges();

        eigner = a.Id;
        mitglied = b.Id;
    }

    public void Dispose() => db.Dispose();

    // ── Was sich nicht ändern durfte ───────────────────────────────────────────────────────

    /// <summary>
    /// Ohne Eintrag sieht weiter jeder alles.
    /// </summary>
    /// <remarks>
    /// Die Zählprüfung dieser Stufe. Sieben Ressourcenarten haben neue Spalten bekommen; stünde
    /// dort etwas anderes als „Haushalt“, verschwänden Zeilen von Seiten, ohne dass jemand etwas
    /// eingestellt hätte. Gezählt wird aus zwei Augenpaaren, weil eine Zahl allein auch dann
    /// stimmte, wenn der Filter für alle gleich falsch wäre.
    /// </remarks>
    [Fact]
    public void Ohne_Eintrag_sieht_weiter_jeder_alles()
    {
        var depot = Depot();
        Police();
        Arbeitsverhaeltnis();

        foreach (var wer in new[] { eigner, mitglied })
        {
            using var c = Als(wer, HouseholdRole.Member);
            Assert.Single(c.Depots);
            Assert.Single(c.Policies);
            Assert.Single(c.Employments);
            Assert.Single(c.DepotStatements);
            Assert.Single(c.PortfolioPositions);
        }

        using var ohne = db.Context(haushalt);
        Assert.Single(ohne.Depots);
        Assert.Equal(depot, ohne.Depots.Single().Id);
    }

    // ── Einschränken ───────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Ein Depot auf „nur ich“ nimmt auch seine Auszüge, Posten und Geschäfte mit.
    /// </summary>
    /// <remarks>
    /// Die Prüfung, um die es in dieser Stufe geht. Die Einschränkung an der Sache allein wäre
    /// wertlos: Ein Auszug nennt Stand und Wert, ein Posten die Papiere, ein Geschäft, was
    /// wann gekauft wurde. Alle drei hängen fest am Depot und folgen ihm darum.
    /// </remarks>
    [Fact]
    public void Ein_privates_Depot_nimmt_was_daran_haengt_mit()
    {
        var depot = Depot();
        Privat<Depot>(depot, eigner);

        using (var seins = Als(eigner, HouseholdRole.Member))
        {
            Assert.Single(seins.Depots);
            Assert.Single(seins.DepotStatements);
            Assert.Single(seins.PortfolioPositions);
            Assert.Single(seins.DepotTrades);
            Assert.Single(seins.DepotStatementPositions);
        }

        using var fremd = Als(mitglied, HouseholdRole.Member);
        Assert.Empty(fremd.Depots);
        Assert.Empty(fremd.DepotStatements);
        Assert.Empty(fremd.PortfolioPositions);
        Assert.Empty(fremd.DepotTrades);
        Assert.Empty(fremd.DepotStatementPositions);
    }

    /// <summary>
    /// Eine namentliche Freigabe holt die Sache zurück — samt allem, was daran hängt.
    /// </summary>
    /// <remarks>
    /// Die Gegenprobe. Ohne sie spräche die Prüfung darüber auch dann, wenn nach einem Eintrag
    /// überhaupt niemand mehr etwas sähe.
    /// </remarks>
    [Fact]
    public void Eine_Freigabe_holt_die_Sache_zurueck()
    {
        var depot = Depot();
        Privat<Depot>(depot, eigner);

        using (var c = Ungeprueft())
        {
            c.DepotShares.Add(new DepotShare
            {
                DepotId = depot, UserId = mitglied, Level = AccessLevel.Read,
                GrantedAt = new DateTime(2026, 12, 8),
            });
            c.SaveChanges();
        }

        using var fremd = Als(mitglied, HouseholdRole.Member);
        Assert.Single(fremd.Depots);
        Assert.Single(fremd.DepotStatements);
        Assert.Single(fremd.PortfolioPositions);
    }

    /// <summary>
    /// Eine private Arztrechnung lässt sich trotzdem einem Einzelnen zeigen.
    /// </summary>
    /// <remarks>
    /// Regel 2 steht vor Regel 4: Wer eine private Sache ausdrücklich freigibt, hat sie
    /// freigegeben. „Privat“ heißt „niemand von allein“, nicht „niemand“. Ob Gesundheitsdaten
    /// darüber hinaus eine eigene Stufe brauchen, ist offen (Entwurf 7.1) — diese Prüfung nimmt
    /// die Entscheidung nicht vorweg, sie zeigt nur, dass der Weg offensteht.
    /// </remarks>
    [Fact]
    public void Eine_private_Arztrechnung_laesst_sich_einzeln_zeigen()
    {
        var rechnung = Arztrechnung();
        Privat<MedicalBill>(rechnung, eigner);

        using (var fremd = Als(mitglied, HouseholdRole.Member))
        {
            Assert.Empty(fremd.MedicalBills);
        }

        using (var c = Ungeprueft())
        {
            c.MedicalBillShares.Add(new MedicalBillShare
            {
                MedicalBillId = rechnung, UserId = mitglied, Level = AccessLevel.Read,
                GrantedAt = new DateTime(2026, 12, 8),
            });
            c.SaveChanges();
        }

        using var danach = Als(mitglied, HouseholdRole.Member);
        Assert.Single(danach.MedicalBills);
    }

    // ── Der freiwillige Verweis ────────────────────────────────────────────────────────────

    /// <summary>
    /// Ein Lohnzettel ohne Arbeitsverhältnis bleibt sichtbar.
    /// </summary>
    /// <remarks>
    /// Der Grund, warum es <c>AbhaengigWennGesetzt</c> gibt. Wäre der Lohnzettel fest
    /// eingeordnet, verschwände jeder, an dem niemand ein Arbeitsverhältnis vermerkt hat — und
    /// das wäre kein Schutz, sondern ein Verschwinden. Beide Hälften stehen hier: der ohne
    /// Verweis bleibt, der am privaten Arbeitsverhältnis geht.
    /// </remarks>
    [Fact]
    public void Ein_Lohnzettel_ohne_Arbeitsverhaeltnis_bleibt_sichtbar()
    {
        var stelle = Arbeitsverhaeltnis();
        Privat<Employment>(stelle, eigner);

        using (var c = Ungeprueft())
        {
            c.Payslips.Add(new Payslip
            {
                EmploymentId = stelle, Month = new DateOnly(2026, 11, 1),
                Gross = 1m, Payout = 1m,
            });
            c.Payslips.Add(new Payslip
            {
                EmploymentId = null, Month = new DateOnly(2026, 11, 1),
                Gross = 1m, Payout = 1m,
            });
            c.SaveChanges();
        }

        using var fremd = Als(mitglied, HouseholdRole.Member);
        var uebrig = fremd.Payslips.Single();
        Assert.Null(uebrig.EmploymentId);
    }

    /// <summary>
    /// Ladestrom hängt am Arbeitsverhältnis und nicht am Fahrzeug.
    /// </summary>
    /// <remarks>
    /// <para>An Ablesung und Abrechnung stehen beide Verweise, und bis zum 08.12.2026 trug sie
    /// der falsche. Der Zähler hängt an der Wand und nicht im Auto: Ein Wechsel des
    /// Dienstwagens bricht die Reihe der Stände nicht, und erstattet wird vom Arbeitgeber.
    /// Entwurf 7.2.</para>
    /// <para><b>Beide Hälften, und die erste ist die wichtigere.</b> Dass etwas verschwindet,
    /// wenn man irgendetwas verschließt, belegt nichts — es belegt erst etwas, wenn das
    /// <em>falsche</em> Schloss nichts bewirkt. Darum wird zuerst das Fahrzeug verschlossen und
    /// nachgezählt, dass alles dasteht.</para>
    /// <para>Der Satz zieht mit. Er stand bei den Stammdaten des Haushalts, bis auffiel, dass
    /// ein Satz je Kilowattstunde mit Geltungstag und Arbeitgeber daneben sagt, was jemand
    /// vereinbart hat.</para>
    /// </remarks>
    [Fact]
    public void Ladestrom_haengt_am_Arbeitsverhaeltnis_und_nicht_am_Fahrzeug()
    {
        var stelle = Arbeitsverhaeltnis();
        var wagen = Fahrzeug();

        using (var c = Ungeprueft())
        {
            c.ChargingReadings.Add(Ablesung(stelle, wagen, 1000m));
            c.ChargingReadings.Add(Ablesung(null, wagen, 1100m));
            c.ChargingStatements.Add(Abrechnung(stelle, wagen));
            c.ChargingRates.Add(new ChargingRate
            {
                EmploymentId = stelle, ValidFrom = new DateOnly(2026, 1, 1),
                EuroPerKwh = 0.2635m, CreatedAt = new DateTime(2026, 1, 1),
            });
            c.SaveChanges();
        }

        // Das falsche Schloss: Das Fahrzeug ist zu, der Ladestrom steht weiter da.
        Privat<Vehicle>(wagen, eigner);
        using (var fremd = Als(mitglied, HouseholdRole.Member))
        {
            Assert.Empty(fremd.Vehicles);
            Assert.Equal(2, fremd.ChargingReadings.Count());
            Assert.Single(fremd.ChargingStatements);
            Assert.Single(fremd.ChargingRates);
        }

        // Das richtige: Die Stelle ist zu, und alles mit Verweis geht mit.
        Privat<Employment>(stelle, eigner);
        using (var fremd = Als(mitglied, HouseholdRole.Member))
        {
            var ohneVerweis = fremd.ChargingReadings.Single();
            Assert.Null(ohneVerweis.EmploymentId);
            Assert.Empty(fremd.ChargingStatements);
            Assert.Empty(fremd.ChargingRates);
        }
    }

    /// <summary>
    /// Wer auf ein Konto einzahlt, sieht es — auch wenn es auf „nur ich“ steht.
    /// </summary>
    /// <remarks>
    /// <para><b>Die Verhaltensänderung aus 7.3.</b> Das Konto war bis zum 08.12.2026 die
    /// einzige der neun Sachen, die ihre Freigabeliste an eine Bedingung knüpfte: Sie zählte
    /// nur bei „benannt“ und beim vierten Wert „Gemeinschaft“. Mit dem vierten Wert ist auch
    /// die Bedingung gefallen, und eine Zeile in der Liste heißt jetzt dasselbe wie überall
    /// sonst — Regel 2 der Kaskade, die vor „privat“ steht.</para>
    /// <para>Für das Einzahlungssoll ist das keine Feinheit, sondern die Bedingung dafür, dass
    /// es überhaupt Sinn ergibt: Wer monatlich 700 € auf ein Konto überweist, muss das Konto
    /// sehen. Stünde es auf „nur ich“ und wäre damit unsichtbar, zahlte sie ins Dunkle.</para>
    /// <para>Beide Hälften stehen hier, denn die zweite trägt die erste: Ohne Zeile bleibt das
    /// private Konto unsichtbar. Sonst spräche die Prüfung auch dann, wenn der Filter alles
    /// durchließe.</para>
    /// </remarks>
    [Fact]
    public void Wer_einzahlt_sieht_das_Konto()
    {
        int konto;
        using (var c = Ungeprueft())
        {
            var k = new Account
            {
                Name = "Prüfgemeinschaftskonto", ShortName = "Prüf", BankName = "Prüfbank",
                OwnerUserId = eigner, Sharing = SharingMode.Private, IsJointAccount = true,
            };
            c.Accounts.Add(k);
            c.SaveChanges();
            konto = k.Id;
        }

        // Ohne Zeile: unsichtbar, obwohl es ein Gemeinschaftskonto ist.
        using (var fremd = Als(mitglied, HouseholdRole.Member))
        {
            Assert.Empty(fremd.Accounts.Where(a => a.Id == konto));
        }

        using (var c = Ungeprueft())
        {
            c.AccountShares.Add(new AccountShare
            {
                AccountId = konto, UserId = mitglied, MonthlyTarget = 264.50m, DueDay = 1,
            });
            c.SaveChanges();
        }

        using (var fremd = Als(mitglied, HouseholdRole.Member))
        {
            var sichtbar = fremd.Accounts.Single(a => a.Id == konto);
            Assert.Equal("Prüfgemeinschaftskonto", sichtbar.Name);
        }
    }

    // ── Ändern ─────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Wer eine Versicherung nur mitlesen darf, ändert sie nicht.
    /// </summary>
    /// <remarks>
    /// Der Wächter aus Stufe 4 greift ohne Zutun auch für die neuen Ressourcenarten — sie
    /// stehen in derselben Liste. Diese Prüfung hält fest, dass das wirklich so ist und nicht
    /// nur so aussieht.
    /// </remarks>
    [Fact]
    public void Wer_eine_Versicherung_nur_mitlesen_darf_aendert_sie_nicht()
    {
        var police = Police();
        Privat<Policy>(police, eigner);
        Freigeben(police, AccessLevel.Read);

        using var c = Als(mitglied, HouseholdRole.Member);
        c.Policies.Single().Premium = 99m;

        Assert.Throws<RuleViolationException>(() => c.SaveChanges());
    }

    /// <summary>
    /// Eine Versicherungsfreigabe zu vergeben verlangt Verwalten.
    /// </summary>
    /// <remarks>
    /// Dieselbe Regel wie am Konto, und aus demselben Grund: Sonst trüge sich jeder ein, der
    /// schreiben darf. Dass sie hier gilt, kommt nicht von einer zweiten Liste, sondern davon,
    /// dass die Freigabeliste im Protokoll steht.
    /// </remarks>
    [Fact]
    public void Eine_Versicherungsfreigabe_zu_vergeben_verlangt_Verwalten()
    {
        var police = Police();

        // Gegenprobe: An der Police selbst darf das Mitglied etwas ändern.
        using (var schreiben = Als(mitglied, HouseholdRole.Member))
        {
            schreiben.Policies.Single().Premium = 42m;
            schreiben.SaveChanges();
        }

        using var c = Als(mitglied, HouseholdRole.Member);
        c.PolicyShares.Add(new PolicyShare
        {
            PolicyId = police, UserId = mitglied, GrantedAt = new DateTime(2026, 12, 8),
        });

        Assert.Throws<RuleViolationException>(() => c.SaveChanges());
    }

    // ── Der Beleg, der seine Liste als einziger nicht fragt ───────────────────────────────

    /// <summary>
    /// Wer an einem Beleg namentlich benannt ist, sieht ihn auch.
    /// </summary>
    /// <remarks>
    /// <para><b>Aufgefallen am 08.12.2026, einen Tag nach dem Freigabeschirm.</b> Die Entität
    /// sagt es selbst: „privat“ heißt „niemand von allein“, nicht „niemand“ — eine Zeile in
    /// <see cref="DocumentShare"/> gibt den Beleg genau einer Person zusätzlich frei. Die sieben
    /// Sachen aus Stufe 5 halten das; ihre Sichtbarkeitsregel endet auf
    /// <c>Shares.Any(x =&gt; x.UserId == CurrentUserId)</c>. Der Beleg als einziger nicht.</para>
    /// <para><b>Warum es so lange niemandem auffiel.</b> Es gab keinen Weg, eine solche Zeile
    /// anzulegen — die Liste stand seit Stufe 5 leer da. Erst der Freigabeschirm macht sie
    /// füllbar, und damit wurde aus einer stillen Lücke eine Einstellung, die nichts tut.</para>
    /// <para>Zwei Belege stehen da, beide auf „nur ich“ und beide dem Eigner gehörend, und
    /// <em>beide</em> mit einer Freigabezeile — die eine auf das Mitglied, die andere auf den
    /// Eigner selbst. Gefragt wird der Titel. So fällt die Prüfung in beide Richtungen um: wenn
    /// die Regel die Liste gar nicht fragt, und ebenso, wenn sie sie fragt, ohne auf den Namen
    /// zu sehen.</para>
    /// </remarks>
    [Fact]
    public void Wer_an_einem_Beleg_benannt_ist_sieht_ihn()
    {
        using (var c = Ungeprueft())
        {
            var meiner = Beleg("Auf mich benannt");
            var fremder = Beleg("Auf einen anderen benannt");
            c.Documents.AddRange(meiner, fremder);
            c.SaveChanges();

            c.DocumentShares.AddRange(
                Freigabezeile(meiner.Id, mitglied),
                Freigabezeile(fremder.Id, eigner));
            c.SaveChanges();
        }

        using var m = Als(mitglied, HouseholdRole.Member);
        Assert.Equal(["Auf mich benannt"], m.Documents.Select(d => d.Title).ToList());
    }

    // ── Dass nichts halb eingebaut bleibt ──────────────────────────────────────────────────

    /// <summary>
    /// Jede Sache mit einer Freigabestufe hat auch eine Freigabeliste und einen Wächter.
    /// </summary>
    /// <remarks>
    /// <para>Eine Sache einschränkbar zu machen heißt drei Dinge auf einmal: die Spalten, die
    /// Liste und die Einordnung. Wer eine davon vergisst, bekommt eine Einstellung, die
    /// aussieht, als täte sie etwas. Diese Prüfung fragt das Modell und nicht eine Liste von
    /// Hand — eine neue Ressource fällt damit auf, sobald ihre Spalte steht.</para>
    /// <para>Gefragt wird über die Spalte <c>Sharing</c> vom Typ <see cref="SharingMode"/>.
    /// <b>Seit dem 08.12.2026 sind es acht statt sieben:</b> Das Konto führte eine eigene
    /// Aufzählung mit einem vierten Wert und fiel damit durch diese Abfrage; seit Entwurf 7.3
    /// trägt es dieselbe Zugriffsdimension wie alle anderen und wird mitgeprüft. Nur der
    /// Beleg hat noch seine eigene und hängt seit Stufe 1 von Hand mit drin.</para>
    /// </remarks>
    [Fact]
    public void Jede_einschraenkbare_Sache_hat_Liste_und_Waechter()
    {
        using var c = db.Context();

        var einschraenkbar = c.Model.GetEntityTypes()
            .Where(t => t.FindProperty("Sharing")?.ClrType == typeof(SharingMode))
            .Select(t => t.ClrType)
            .Distinct()
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ToList();

        Assert.Equal(8, einschraenkbar.Count);

        var einordnung = c.Einordnung();

        foreach (var art in einschraenkbar)
        {
            Assert.True(
                c.Model.FindEntityType(art.Name + "Share") is not null
                || c.Model.GetEntityTypes().Any(t => t.ClrType.Name == art.Name + "Share"),
                $"{art.Name} lässt sich einschränken, hat aber keine Freigabeliste.");

            Assert.True(
                einordnung.Bedingung(art) is not null,
                $"{art.Name} lässt sich einschränken, steht in der Einordnung aber als "
                + "haushaltsweit — die Spalte täte dann nichts.");

            Assert.True(
                Zugriffswaechter.Regierte.Contains(art),
                $"{art.Name} lässt sich einschränken, der Wächter kennt sie aber nicht.");
        }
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

    private FinanzAppDbContext Ungeprueft() => db.Context(haushalt, eigner);

    private FinanzAppDbContext Als(int benutzer, HouseholdRole rolle)
        => db.Context(haushalt, benutzer, rolle);

    /// <summary>Stellt eine Sache auf „nur ich“ — ungeprüft, wie eine Einrichtung es täte.</summary>
    private void Privat<T>(int id, int eigentuemer)
        where T : class
    {
        using var c = Ungeprueft();
        var sache = c.Set<T>().Find(id);
        Assert.NotNull(sache);

        c.Entry(sache).Property("Sharing").CurrentValue = SharingMode.Private;
        c.Entry(sache).Property("OwnerUserId").CurrentValue = eigentuemer;
        c.SaveChanges();
    }

    private void Freigeben(int police, AccessLevel stufe)
    {
        using var c = Ungeprueft();
        c.PolicyShares.Add(new PolicyShare
        {
            PolicyId = police, UserId = mitglied, Level = stufe,
            GrantedAt = new DateTime(2026, 12, 8),
        });
        c.SaveChanges();
    }

    /// <summary>Ein Depot mit allem, was fest daran hängt.</summary>
    private int Depot()
    {
        using var c = Ungeprueft();
        var depot = new Depot { Name = "Prüfdepot" };
        c.Depots.Add(depot);
        c.SaveChanges();

        var auszug = new DepotStatement { DepotId = depot.Id, AsOf = new DateOnly(2026, 11, 30) };
        c.DepotStatements.Add(auszug);
        c.PortfolioPositions.Add(new PortfolioPosition
        {
            DepotId = depot.Id, Name = "Prüfpapier", Isin = "XX0000000000",
            Quantity = 1m, Price = 1m, CostBasis = 1m, PriceAsOf = new DateTime(2026, 11, 30),
        });
        c.DepotTrades.Add(new DepotTrade
        {
            DepotId = depot.Id, SecurityName = "Prüfpapier", Isin = "XX0000000000",
            ImportReference = "prüf-1", ExecutedAt = new DateTime(2026, 11, 2),
            Quantity = 1m, Price = 1m, Value = 1m, Fee = 0m,
        });
        c.SaveChanges();

        c.DepotStatementPositions.Add(new DepotStatementPosition
        {
            StatementId = auszug.Id, SecurityName = "Prüfpapier", Isin = "XX0000000000",
            Quantity = 1m, Price = 1m, Value = 1m,
        });
        c.SaveChanges();

        return depot.Id;
    }

    private static DocumentShare Freigabezeile(int beleg, int benannter) => new()
    {
        DocumentId = beleg,
        UserId = benannter,
        Level = AccessLevel.Read,
        GrantedAt = new DateTime(2026, 12, 8),
    };

    /// <summary>Ein Beleg auf „nur ich“, dem Eigner gehörend.</summary>
    private Document Beleg(string titel) => new()
    {
        Title = titel,
        RelativePath = "pruefung/" + titel + ".pdf",
        FileName = titel + ".pdf",
        Area = DocumentArea.Other,
        Sharing = DocumentSharing.Private,
        OwnerUserId = eigner,
        CreatedAt = new DateTime(2026, 12, 8),
    };

    private int Police()
    {
        using var c = Ungeprueft();
        var police = new Policy { Name = "Prüfpolice", Provider = "Prüfversicherer" };
        c.Policies.Add(police);
        c.SaveChanges();
        return police.Id;
    }

    private int Arbeitsverhaeltnis()
    {
        using var c = Ungeprueft();
        var stelle = new Employment
        {
            Employer = "Prüfarbeitgeber", StartsOn = new DateOnly(2020, 1, 1),
            GrossMonthly = 1m, NoticePeriodMonths = 3,
        };
        c.Employments.Add(stelle);
        c.SaveChanges();
        return stelle.Id;
    }

    private int Arztrechnung()
    {
        using var c = Ungeprueft();
        var rechnung = new MedicalBill
        {
            Provider = "Prüfpraxis", BillDate = new DateOnly(2026, 11, 2),
            GrossAmount = 1m, OwnShare = 1m, ExpectedReimbursement = 0m,
            CreatedAt = new DateTime(2026, 11, 2),
        };
        c.MedicalBills.Add(rechnung);
        c.SaveChanges();
        return rechnung.Id;
    }

    private int Fahrzeug()
    {
        using var c = Ungeprueft();
        var wagen = new Vehicle { Name = "Prüfwagen", Plate = "HD-PW 1" };
        c.Vehicles.Add(wagen);
        c.SaveChanges();
        return wagen.Id;
    }

    private static ChargingReading Ablesung(int? stelle, int wagen, decimal stand) => new()
    {
        EmploymentId = stelle, VehicleId = wagen,
        ReadOn = new DateOnly(2026, 11, 1), MeterKwh = stand,
        CreatedAt = new DateTime(2026, 11, 1),
    };

    private static ChargingStatement Abrechnung(int stelle, int wagen) => new()
    {
        EmploymentId = stelle, VehicleId = wagen,
        FromOn = new DateOnly(2026, 10, 1), FromMeterKwh = 900m,
        ToOn = new DateOnly(2026, 11, 1), ToMeterKwh = 1000m,
        Kwh = 100m, EuroPerKwh = 0.2635m, Amount = 26.35m,
        Status = ChargingStatementStatus.Recorded,
        CreatedAt = new DateTime(2026, 11, 1),
    };
}
