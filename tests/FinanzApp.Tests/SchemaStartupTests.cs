using FinanzApp.Api.Data;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Der Start gegen eine Datenbank aus der Zeit vor den Migrationen.
/// </summary>
/// <remarks>
/// Ohne Schutz endet dieser Fall in „SQLite Error 1: table Accounts already exists“ — einer
/// Meldung, aus der niemand ableiten kann, was zu tun ist. Der Test hält fest, dass stattdessen
/// eine Anweisung kommt.
/// </remarks>
public sealed class SchemaStartupTests : IDisposable
{
    private readonly string file = Path.Combine(
        Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N") + ".db");

    public SchemaStartupTests()
        => Directory.CreateDirectory(Path.GetDirectoryName(file)!);

    [Fact]
    public async Task Leere_Datenbank_wird_migriert()
    {
        await using var db = Create();

        await SchemaStartup.MigrateAsync(db, NullLogger.Instance);

        Assert.NotEmpty(await db.Database.GetAppliedMigrationsAsync());
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
    }

    [Fact]
    public async Task Zweiter_Start_laeuft_ohne_Aenderung_durch()
    {
        await using (var first = Create())
        {
            await SchemaStartup.MigrateAsync(first, NullLogger.Instance);
        }

        await using var second = Create();
        await SchemaStartup.MigrateAsync(second, NullLogger.Instance);

        Assert.Empty(await second.Database.GetPendingMigrationsAsync());
    }

    [Fact]
    public async Task Datenbank_ohne_Migrationshistorie_meldet_was_zu_tun_ist()
    {
        // So sah es aus, als das Schema noch mit EnsureCreated entstand: alle Tabellen da,
        // keine Historie.
        await using (var legacy = Create())
        {
            await legacy.Database.EnsureCreatedAsync();
        }

        await using var db = Create();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => SchemaStartup.MigrateAsync(db, NullLogger.Instance));

        // Die Meldung nennt das Problem, den Dateipfad und den Ausweg.
        Assert.Contains("Migrationshistorie", error.Message, StringComparison.Ordinal);
        Assert.Contains(Path.GetFileName(file), error.Message, StringComparison.Ordinal);
        Assert.Contains("löschen", error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Ein Gemeinschaftskonto übersteht die Wanderung.
    /// </summary>
    /// <remarks>
    /// <para><b>Die erste Prüfung, die eine Wanderung gegen vorhandene Daten laufen lässt.</b>
    /// Bis zum 08.12.2026 liefen alle drei hier gegen eine <em>leere</em> Datenbank — ein
    /// Datenschritt, der Zeilen umschreibt, war damit ungedeckt. Aufgefallen beim Eichen von
    /// Entwurf 7.3, dessen Wanderung genau so einen Schritt trägt.</para>
    /// <para><c>Accounts.Sharing</c> trug einen vierten Wert <c>3</c> für
    /// „Gemeinschaftskonto“. Er wird zu <c>IsJointAccount</c>, und der Zugriffswert fällt auf
    /// <c>Named</c> (2) — so, wie der Abfragefilter ihn seit jeher behandelte. Unterbliebe der
    /// Schritt, stünde im Bestand ein Konto mit einem Wert, den die Aufzählung nicht mehr
    /// kennt, und sein Einzahlungssoll wäre unerreichbar.</para>
    /// <para>Beide Hälften stehen hier: Ein Konto, das schon auf <c>Named</c> stand, darf das
    /// Merkmal <em>nicht</em> bekommen. Sonst wäre ein Schritt, der schlicht alle Konten
    /// anfasst, ebenso grün.</para>
    /// </remarks>
    [Fact]
    public async Task Ein_Gemeinschaftskonto_uebersteht_die_Wanderung()
    {
        await using (var alt = Create())
        {
            // Bis zu der Wanderung, die unmittelbar vor dem Umbau liegt.
            await alt.GetService<IMigrator>().MigrateAsync("20261207232740_Freigaben");

            await alt.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO Households (Id, Name, CreatedAt)
                VALUES (1, 'Prüfhaushalt', '2026-01-01 00:00:00');

                INSERT INTO Accounts
                    (HouseholdId, Name, ShortName, BankName, Kind, OpeningBalance,
                     BalanceAsOf, Sharing)
                VALUES
                    (1, 'Gemeinschaft', 'Gem', 'Prüfbank', 0, 0, '2026-01-01', 3),
                    (1, 'Benannt',      'Ben', 'Prüfbank', 0, 0, '2026-01-01', 2);
                """);
        }

        await using var db = Create();
        await SchemaStartup.MigrateAsync(db, NullLogger.Instance);

        var konten = await db.Accounts.IgnoreQueryFilters()
            .OrderBy(a => a.Name)
            .ToListAsync();

        var benannt = konten[0];
        var gemeinschaft = konten[1];

        Assert.Equal("Benannt", benannt.Name);
        Assert.False(benannt.IsJointAccount);
        Assert.Equal(SharingMode.Named, benannt.Sharing);

        Assert.Equal("Gemeinschaft", gemeinschaft.Name);
        Assert.True(gemeinschaft.IsJointAccount);
        Assert.Equal(SharingMode.Named, gemeinschaft.Sharing);
    }

    private FinanzAppDbContext Create()
        => new(new DbContextOptionsBuilder<FinanzAppDbContext>()
            .UseSqlite($"Data Source={file}")
            .Options);

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(file))
        {
            File.Delete(file);
        }
    }
}
