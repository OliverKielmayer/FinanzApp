using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Tests;

/// <summary>
/// Die Tabelle der Modulrechte — noch ohne Leser, aber nicht ohne Regeln.
/// </summary>
/// <remarks>
/// <para>Stufe 3 legt sie an und baut die Kaskade; eingehängt wird beides in Stufe 4. Geprüft
/// wird hier deshalb nicht, was jemand dadurch sieht, sondern was die Tabelle selbst zusichert:
/// höchstens ein Recht je Benutzer und Modul, und kein verwaistes Recht nach dem Löschen eines
/// Zugangs.</para>
/// <para>Die Kaskade selbst steht in <see cref="ZugriffTests"/>.</para>
/// </remarks>
public sealed class ModulrechtTests : IDisposable
{
    private readonly TestDatabase db = new();

    public ModulrechtTests()
        => Assert.Equal(db.HouseholdId, db.AddHousehold("Eigener Haushalt"));

    public void Dispose() => db.Dispose();

    /// <summary>
    /// Ein Benutzer hat je Modul höchstens ein Recht.
    /// </summary>
    /// <remarks>
    /// Zwei Einträge für dasselbe Modul wären zwei Antworten auf dieselbe Frage, und welche
    /// gewönne, hätten die Zeilen entschieden statt eines Menschen. Der eindeutige Index ist
    /// diese Regel; die Prüfung wird rot, sobald jemand ihn entfernt.
    /// </remarks>
    [Fact]
    public void Ein_Benutzer_hat_je_Modul_hoechstens_ein_Recht()
    {
        var benutzer = BenutzerAnlegen("doppelt@example.invalid");

        using var c = db.Context();
        c.ModulePermissions.Add(Recht(benutzer, AppModule.Finanzen, AccessLevel.Read));
        c.ModulePermissions.Add(Recht(benutzer, AppModule.Finanzen, AccessLevel.Manage));

        Assert.Throws<DbUpdateException>(() => c.SaveChanges());
    }

    /// <summary>
    /// Verschiedene Module stören einander nicht.
    /// </summary>
    /// <remarks>
    /// Die Gegenprobe. Ohne sie prüfte die Eindeutigkeit womöglich auf den Benutzer allein — und
    /// dann ließe sich niemandem für zwei Module etwas Verschiedenes einräumen, was der Zweck
    /// der ganzen Tabelle ist.
    /// </remarks>
    [Fact]
    public void Verschiedene_Module_stoeren_einander_nicht()
    {
        var benutzer = BenutzerAnlegen("zweimodulig@example.invalid");

        using var c = db.Context();
        c.ModulePermissions.Add(Recht(benutzer, AppModule.Steuern, AccessLevel.Read));
        c.ModulePermissions.Add(Recht(benutzer, AppModule.Gesundheit, AccessLevel.None));

        c.SaveChanges();

        Assert.Equal(2, c.ModulePermissions.Count());
    }

    /// <summary>
    /// Wird der Zugang gelöscht, geht das Recht mit.
    /// </summary>
    /// <remarks>
    /// Hier ist es umgekehrt als bei der Person: Ein Modulrecht ist eine Aussage über einen
    /// Zugang und ohne ihn sinnlos. Bliebe es stehen, bekäme der nächste Benutzer mit derselben
    /// Kennung ein Recht, das ihm nie jemand gegeben hat.
    /// </remarks>
    [Fact]
    public void Wird_der_Zugang_geloescht_geht_das_Recht_mit()
    {
        var benutzer = BenutzerAnlegen("geht@example.invalid");

        using (var c = db.Context())
        {
            c.ModulePermissions.Add(Recht(benutzer, AppModule.Dokumente, AccessLevel.Write));
            c.SaveChanges();
            Assert.Single(c.ModulePermissions);
        }

        using (var c = db.Context())
        {
            c.Users.Remove(c.Users.Single(u => u.Id == benutzer));
            c.SaveChanges();
        }

        using var lesen = db.Context();
        Assert.Empty(lesen.ModulePermissions);
    }

    /// <summary>
    /// Ein Recht des Nachbarhaushalts bleibt unsichtbar.
    /// </summary>
    /// <remarks>
    /// Die Tabelle trägt <see cref="IHouseholdOwned"/> und muss darum in der Einordnung stehen —
    /// täte sie es nicht, baute das Modell gar nicht erst. Geprüft wird, dass der Filter dadurch
    /// wirklich greift und nicht bloß so gemeint war.
    /// </remarks>
    [Fact]
    public void Ein_Recht_des_Nachbarhaushalts_bleibt_unsichtbar()
    {
        var fremder = db.AddHousehold("Nachbarhaushalt");
        int fremderBenutzer;

        using (var n = db.Context(fremder))
        {
            var benutzer = new User
            {
                HouseholdId = fremder,
                Name = "Nachbar",
                Email = "nachbar@example.invalid",
                PasswordHash = "nicht geprüft",
                Role = HouseholdRole.Owner,
                CreatedAt = new DateTime(2026, 1, 1),
            };

            n.Users.Add(benutzer);
            n.SaveChanges();
            fremderBenutzer = benutzer.Id;

            n.ModulePermissions.Add(Recht(fremderBenutzer, AppModule.Wohnen, AccessLevel.Manage));
            n.SaveChanges();
        }

        using var lesen = db.Context();
        Assert.Empty(lesen.ModulePermissions);

        // Gegenprobe: Im Nachbarhaushalt ist es da. Sonst prüfte die Zusicherung nur, dass die
        // Tabelle leer ist.
        using var nebenan = db.Context(fremder);
        Assert.Single(nebenan.ModulePermissions);
    }

    // ── Handreichungen ─────────────────────────────────────────────────────────────────────

    private static ModulePermission Recht(int benutzer, AppModule modul, AccessLevel stufe) => new()
    {
        UserId = benutzer,
        Module = modul,
        Level = stufe,
        GrantedAt = new DateTime(2026, 12, 7),
    };

    private int BenutzerAnlegen(string email)
    {
        using var c = db.Context();
        var benutzer = new User
        {
            HouseholdId = db.HouseholdId,
            Name = "Prüfzugang",
            Email = email,
            PasswordHash = "nicht geprüft",
            Role = HouseholdRole.Member,
            CreatedAt = new DateTime(2026, 1, 1),
        };

        c.Users.Add(benutzer);
        c.SaveChanges();
        return benutzer.Id;
    }
}
