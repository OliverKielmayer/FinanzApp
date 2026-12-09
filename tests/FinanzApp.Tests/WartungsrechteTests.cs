using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Tests;

/// <summary>
/// Wer eine Wartung sehen und eintragen darf.
/// </summary>
/// <remarks>
/// <para>Eine Wartung zeigt über Artgrenzen: Dieselbe Tabelle trägt die Jahreswartung der
/// Heizung und die Hauptuntersuchung des Autos. Damit hat sie keine eine Seite, an der ihre
/// Rechte hängen könnten — und genau das ist die Stelle, an der ein Leck entsteht.</para>
/// <para><b>Gelöst im Lesefilter, nicht in einem Dienst.</b> Der Filter zählt die erlaubten
/// Trägerarten einzeln auf und fragt je Art in deren Tabelle nach; weil jede dieser Tabellen
/// ihren eigenen Filter trägt, erbt die Wartung ihn. Ein Dienstfilter wäre schwächer: Er gilt
/// nur für den Weg, der ihn aufruft, und der zweite Weg auf dieselbe Tabelle kennt ihn nicht.
/// Diese Form hat am 08. und 09.12.2026 dreimal zu einem Befund geführt.</para>
/// <para><b>Dass der Filter wirklich erbt, wird gemessen und nicht angenommen.</b> Ob EF den
/// Filter einer Tabelle in eine Unterabfrage mitnimmt, ist eine Zusicherung des Übersetzers —
/// und eine Annahme über fremden Code ist genau die Art Annahme, aus der ein Leck wird.</para>
/// </remarks>
public sealed class WartungsrechteTests : IDisposable
{
    private readonly TestDatabase db = new();
    private readonly int haushalt;
    private readonly int inhaberin;
    private readonly int mitglied;
    private readonly int objekt;
    private readonly int anlage;
    private readonly int wagen;

    public WartungsrechteTests()
    {
        haushalt = db.AddHousehold("Eigener Haushalt");

        using var c = db.Context(haushalt);

        var a = Benutzer("Inhaberin", "inhaberin@example.invalid", HouseholdRole.Owner);
        var b = Benutzer("Mitglied", "mitglied@example.invalid", HouseholdRole.Member);
        c.Users.AddRange(a, b);
        c.SaveChanges();

        inhaberin = a.Id;
        mitglied = b.Id;

        var haus = new Property
        {
            HouseholdId = haushalt,
            Name = "Musterhaus",
            Kind = PropertyKind.House,
        };

        c.Properties.Add(haus);
        c.SaveChanges();
        objekt = haus.Id;

        var heizung = new BuildingComponent
        {
            HouseholdId = haushalt,
            PropertyId = objekt,
            Name = "Musterheizung",
            Kind = BuildingComponentKind.Heating,
            Manufacturer = "Musterkessel",
            SerialNumber = "MK-000-000",
            Location = "Heizraum",
        };

        var fahrzeug = new Vehicle
        {
            HouseholdId = haushalt,
            Name = "Musterwagen",
            Plate = "XX-YY 1",
        };

        c.BuildingComponents.Add(heizung);
        c.Vehicles.Add(fahrzeug);
        c.SaveChanges();

        anlage = heizung.Id;
        wagen = fahrzeug.Id;

        c.MaintenanceRecords.AddRange(
            Wartung(LinkTargetType.BuildingComponent, anlage, "Jahreswartung Brenner"),
            Wartung(LinkTargetType.Vehicle, wagen, "Hauptuntersuchung"),
            Wartung(LinkTargetType.Property, objekt, "Dach neu eingedeckt"));

        c.SaveChanges();
    }

    // ── Dass die Wartung die Rechte ihres Trägers erbt ─────────────────────────────────────

    /// <summary>Ohne zugedrehtes Modul sieht ein Mitglied alle drei.</summary>
    [Fact]
    public void Ein_Mitglied_sieht_zunaechst_jede_Wartung()
    {
        using var c = db.Context(haushalt, mitglied, HouseholdRole.Member);
        Assert.Equal(3, c.MaintenanceRecords.Count());
    }

    /// <summary>
    /// Ein zugedrehtes Wohnen nimmt die Wartung an der Anlage mit.
    /// </summary>
    /// <remarks>
    /// <para><b>Das ist die eigentliche Messung.</b> Im Filter der Wartung steht kein Modul —
    /// dort steht nur, dass es die Anlage geben muss. Verschwindet die Wartung trotzdem, dann
    /// hat die Unterabfrage den Filter der Anlage wirklich mitgenommen.</para>
    /// <para>Die Wartung am Fahrzeug bleibt stehen: Sie hängt an einem anderen Modul, und ein
    /// Filter, der alles auf einmal nähme, wäre kein Beweis, sondern ein zweiter Fehler.</para>
    /// </remarks>
    [Fact]
    public void Ein_zugedrehtes_Wohnen_verbirgt_die_Wartung_an_der_Anlage()
    {
        Zudrehen(mitglied, AppModule.Wohnen);

        using var c = db.Context(haushalt, mitglied, HouseholdRole.Member);

        Assert.Equal(["Hauptuntersuchung"], Titel(c));

        // Und die Inhaberin, die kein Recht bekommen hat, sieht weiter alle drei.
        using var andere = db.Context(haushalt, inhaberin, HouseholdRole.Owner);
        Assert.Equal(3, andere.MaintenanceRecords.Count());
    }

    /// <summary>
    /// Ein zugedrehtes Fahrzeuge nimmt die Wartung am Wagen mit — und nur die.
    /// </summary>
    /// <remarks>
    /// Die Gegenprobe zur Prüfung darüber. Zusammen zeigen sie, dass je Art der richtige Filter
    /// greift und nicht irgendeiner: Eine Wartung, die bei jedem zugedrehten Modul verschwände,
    /// wäre genauso falsch wie eine, die bei keinem verschwindet.
    /// </remarks>
    [Fact]
    public void Ein_zugedrehtes_Fahrzeuge_verbirgt_nur_die_Wartung_am_Wagen()
    {
        Zudrehen(mitglied, AppModule.Fahrzeuge);

        using var c = db.Context(haushalt, mitglied, HouseholdRole.Member);

        Assert.Equal(["Dach neu eingedeckt", "Jahreswartung Brenner"], Titel(c));
    }

    /// <summary>
    /// Eine Wartung an etwas, das es nicht gibt, ist unsichtbar.
    /// </summary>
    /// <remarks>
    /// Die Zweige im Filter sind mit ODER verknüpft. Eine Zeile, deren Art in keinem steht oder
    /// deren Träger fehlt, fällt durch alle — unsichtbar, nicht offen. Das ist die sichere
    /// Richtung, und sie gilt auch für eine Art, die jemand künftig einträgt, ohne den Filter
    /// zu erweitern.
    /// </remarks>
    [Fact]
    public void Eine_Wartung_ohne_Traeger_ist_unsichtbar()
    {
        using (var vorbereiten = db.Context(haushalt))
        {
            vorbereiten.MaintenanceRecords.Add(
                Wartung(LinkTargetType.Document, 9999, "Wartung ins Leere"));
            vorbereiten.SaveChanges();
        }

        using var c = db.Context(haushalt, mitglied, HouseholdRole.Member);

        Assert.DoesNotContain("Wartung ins Leere", Titel(c));
        Assert.Equal(3, c.MaintenanceRecords.Count());
    }

    /// <summary>
    /// Der Lesefilter und die Schreibprüfung kennen dieselben Arten.
    /// </summary>
    /// <remarks>
    /// Zwei Listen laufen auseinander. Fehlt eine Art im Filter, ist ihre Zeile unsichtbar und
    /// trotzdem änderbar; fehlt sie in der Schreibprüfung, ist sie sichtbar eingeschränkt und
    /// ungeprüft. Gelesen wird der Filter als Wortlaut — eine grobe Probe, die aber genau das
    /// Vergessen fängt, um das es geht.
    /// </remarks>
    [Fact]
    public void Beide_Seiten_kennen_dieselben_Traegerarten()
    {
        using var c = db.Context(haushalt);
        var filter = c.Einordnung().Bedingung(typeof(MaintenanceRecord))!.ToString();

        var ausDerSchreibpruefung = Zugriffswaechter.ErlaubteArten(typeof(MaintenanceRecord))
            .Order()
            .ToList();

        Assert.NotEmpty(ausDerSchreibpruefung);

        // Im Ausdruck steht die Aufzählung als Zahl — derselbe Grund wie bei der Prüfung über
        // das Modulrecht.
        var fehlen = ausDerSchreibpruefung
            .Where(art => !filter.Contains($"= {(int)art})", StringComparison.Ordinal))
            .ToList();

        Assert.Empty(fehlen);
    }

    // ── Dass niemand an fremdem Gerät schreibt ─────────────────────────────────────────────

    /// <summary>
    /// Eine Wartung an einer Anlage, die man nicht sehen darf, lässt sich nicht eintragen.
    /// </summary>
    /// <remarks>
    /// <para>Der Lesefilter allein genügte nicht: Er verbirgt, was schon dasteht, und hindert
    /// niemanden daran, eine Zeile hinzuzufügen. Wer die Heizung nicht ändern darf, trägt auch
    /// keine Wartung an ihr ein — sonst stünde im Lebenslauf einer Anlage etwas, das ihr
    /// Eigentümer nie gesehen hat.</para>
    /// <para>Geprüft wird beim Speichern und nicht in einem Dienst, aus demselben Grund wie
    /// überall sonst: Der Dienst, der die Prüfung vergisst, fällt niemandem auf.</para>
    /// </remarks>
    [Fact]
    public void An_einer_verborgenen_Anlage_laesst_sich_nichts_eintragen()
    {
        Zudrehen(mitglied, AppModule.Wohnen);

        using var c = db.Context(haushalt, mitglied, HouseholdRole.Member);

        c.MaintenanceRecords.Add(Wartung(LinkTargetType.BuildingComponent, anlage, "Heimlich"));

        Assert.Throws<RuleViolationException>(() => c.SaveChanges());
    }

    /// <summary>Dasselbe am Fahrzeug — der zweite Zweig derselben Regel.</summary>
    [Fact]
    public void An_einem_verborgenen_Fahrzeug_laesst_sich_nichts_eintragen()
    {
        Zudrehen(mitglied, AppModule.Fahrzeuge);

        using var c = db.Context(haushalt, mitglied, HouseholdRole.Member);

        c.MaintenanceRecords.Add(Wartung(LinkTargetType.Vehicle, wagen, "Heimlich"));

        Assert.Throws<RuleViolationException>(() => c.SaveChanges());
    }

    /// <summary>
    /// Wer die Anlage sehen darf, trägt auch ein — Schreiben ist Alltag.
    /// </summary>
    /// <remarks>
    /// Die Gegenprobe. Eine Prüfung, die nur das Verbot misst, bliebe grün, wenn die Regel
    /// alles verböte.
    /// </remarks>
    [Fact]
    public void Wer_die_Anlage_sieht_traegt_eine_Wartung_ein()
    {
        using var c = db.Context(haushalt, mitglied, HouseholdRole.Member);

        c.MaintenanceRecords.Add(Wartung(LinkTargetType.BuildingComponent, anlage, "Erlaubt"));
        c.SaveChanges();

        Assert.Contains("Erlaubt", Titel(c));
    }

    /// <summary>
    /// Ein Nur-Lesen-Zugang trägt nichts ein.
    /// </summary>
    /// <remarks>
    /// Die Rolle steht am Ende der Kaskade, hinter Eigentum, Freigabe und Modulrecht. Ohne
    /// diese Prüfung hinge der Schutz der Wartung allein an den Modulrechten, und die vergibt
    /// niemand, solange alle dasselbe sehen sollen.
    /// </remarks>
    [Fact]
    public void Ein_Nur_Lesen_Zugang_traegt_keine_Wartung_ein()
    {
        using var c = db.Context(haushalt, mitglied, HouseholdRole.ReadOnly);

        c.MaintenanceRecords.Add(Wartung(LinkTargetType.BuildingComponent, anlage, "Von außen"));

        Assert.Throws<RuleViolationException>(() => c.SaveChanges());
    }

    // ── Die Anlage selbst ──────────────────────────────────────────────────────────────────

    /// <summary>Ein zugedrehtes Wohnen verbirgt auch die Anlage.</summary>
    [Fact]
    public void Ein_zugedrehtes_Wohnen_verbirgt_die_Anlage()
    {
        using (var vorher = db.Context(haushalt, mitglied, HouseholdRole.Member))
        {
            Assert.Single(vorher.BuildingComponents);
        }

        Zudrehen(mitglied, AppModule.Wohnen);

        using var c = db.Context(haushalt, mitglied, HouseholdRole.Member);
        Assert.Empty(c.BuildingComponents);
    }

    /// <summary>
    /// Mit dem Haus verschwinden seine Anlagen.
    /// </summary>
    /// <remarks>
    /// Anders als bei der Anschaffung, die den Verlust ihres Objekts übersteht: Eine
    /// Anschaffung ist ein gekaufter Gegenstand und bleibt einer, auch wenn die Schublade
    /// wegfällt. Eine Heizung ohne Gebäude gibt es nicht.
    /// </remarks>
    [Fact]
    public void Mit_dem_Haus_verschwinden_seine_Anlagen()
    {
        using var c = db.Context(haushalt);

        c.Properties.Remove(c.Properties.Single(o => o.Id == objekt));
        c.SaveChanges();

        Assert.Empty(c.BuildingComponents.IgnoreQueryFilters().Where(a => a.Id == anlage));
    }

    // ── Aufbau ─────────────────────────────────────────────────────────────────────────────

    /// <remarks>
    /// Sortiert wird im Speicher: <c>StringComparer.Ordinal</c> lässt sich nicht nach SQL
    /// übersetzen, und eine Sortierung, die die Datenbank nach ihren eigenen Regeln vornimmt,
    /// wäre eine zweite Unbekannte in einer Prüfung über Rechte.
    /// </remarks>
    private static List<string> Titel(FinanzAppDbContext c)
        => [.. c.MaintenanceRecords.Select(w => w.Title).AsEnumerable()
            .OrderBy(t => t, StringComparer.Ordinal)];

    private MaintenanceRecord Wartung(LinkTargetType art, int ziel, string titel) => new()
    {
        HouseholdId = haushalt,
        TargetType = art,
        TargetId = ziel,
        Title = titel,
        PerformedOn = new DateOnly(2026, 6, 1),
        Kind = MaintenanceKind.Service,
        CreatedAt = new DateTime(2026, 6, 1, 9, 0, 0, DateTimeKind.Utc),
        UpdatedAt = new DateTime(2026, 6, 1, 9, 0, 0, DateTimeKind.Utc),
    };

    private void Zudrehen(int benutzer, AppModule modul)
    {
        using var c = db.Context(haushalt);

        c.ModulePermissions.Add(new ModulePermission
        {
            HouseholdId = haushalt,
            UserId = benutzer,
            Module = modul,
            Level = AccessLevel.None,
        });

        c.SaveChanges();
    }

    private User Benutzer(string name, string email, HouseholdRole rolle) => new()
    {
        HouseholdId = haushalt,
        Name = name,
        Email = email,
        Role = rolle,
        PasswordHash = "x",
        CreatedAt = new DateTime(2026, 12, 9, 9, 0, 0, DateTimeKind.Utc),
    };

    public void Dispose() => db.Dispose();
}
