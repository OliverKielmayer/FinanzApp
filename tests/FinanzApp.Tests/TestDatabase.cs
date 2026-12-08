using System.Security.Claims;
using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace FinanzApp.Tests;

/// <summary>
/// Eine SQLite-Datenbank im Arbeitsspeicher, frisch je Test.
/// </summary>
/// <remarks>
/// Bewusst SQLite und nicht der In-Memory-Anbieter von EF Core: die Anwendung legt Geldbeträge
/// über einen Wertkonverter als Cent ab und verlässt sich auf Indizes mit Filter. Beides prüft
/// nur ein echter relationaler Anbieter.
/// </remarks>
public sealed class TestDatabase : IDisposable
{
    private readonly SqliteConnection connection;

    public TestDatabase(int householdId = 1)
    {
        connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();

        Options = new DbContextOptionsBuilder<FinanzAppDbContext>()
            .UseSqlite(connection)
            .Options;

        using var context = new FinanzAppDbContext(Options);
        context.Database.EnsureCreated();

        HouseholdId = householdId;
    }

    public DbContextOptions<FinanzAppDbContext> Options { get; }

    public int HouseholdId { get; }

    /// <summary>
    /// Ein Kontext, der auf den angegebenen Haushalt und als der angegebene Benutzer sieht.
    /// </summary>
    /// <remarks>
    /// Ohne Benutzer bleibt die Kennung 0 — genau wie im Betrieb ohne Sitzung. Dann zeigt der
    /// Kontofilter nur, was auf „Haushalt“ steht: weniger, nie mehr. Für private, namentliche und
    /// Gemeinschaftskonten muss der Benutzer mitkommen.
    /// </remarks>
    public FinanzAppDbContext Context(
        int? householdId = null, int? userId = null, HouseholdRole? rolle = null)
        => new(Options)
        {
            CurrentHouseholdId = householdId ?? HouseholdId,
            CurrentUserId = userId ?? 0,

            // Ohne Rolle bleibt das Protokoll unsichtbar — wie im Betrieb ohne Anmeldung.
            // Wer es prüfen will, muss die Rolle also ausdrücklich mitgeben.
            CurrentUserRole = rolle,
        };

    /// <summary>Legt einen Haushalt an und gibt seine Id zurück.</summary>
    public int AddHousehold(string name)
    {
        using var context = new FinanzAppDbContext(Options);
        var household = new Household { Name = name, CreatedAt = new DateTime(2026, 1, 1) };
        context.Households.Add(household);
        context.SaveChanges();
        return household.Id;
    }

    /// <summary>
    /// Ein Durchseher ohne Sprachmodell dahinter — der eingebaute Stand.
    /// </summary>
    /// <remarks>
    /// Er meldet sich als nicht vorhanden und vermerkt deshalb auch nichts an den Belegen. Ein
    /// Test, der das Einliefern prüft, soll nicht nebenbei festlegen, was ein Modell findet.
    /// </remarks>
    public static DocumentActionService NoActions(FinanzAppDbContext context, IClock clock)
        => new(context, new NoDocumentActionFinder(), clock,
            NullLogger<DocumentActionService>.Instance);

    public static IClock ClockAt(int year, int month, int day, int hour = 8, int minute = 0)
        => new FixedClock(new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Local));

    /// <summary>
    /// Ein <see cref="PortfolioService"/> samt Kursdienst.
    /// </summary>
    /// <remarks>
    /// Bewertet wird aus der gespeicherten Kurszeitreihe; ohne Kurse gilt der Preis der letzten
    /// Ausführung. Die Verdrahtung steht hier einmal statt in jedem Test.
    /// </remarks>
    public static PortfolioService Portfolio(FinanzAppDbContext context, IClock? clock = null)
        => new(context, Quotes(context, clock));

    /// <summary>Der Kursdienst ohne angebundene Quelle — die Reihe kommt aus dem Bestand.</summary>
    public static QuoteService Quotes(
        FinanzAppDbContext context, IClock? clock = null, IQuoteSource? source = null)
        => new(
            context,
            source ?? new NoQuoteSource(),
            new QuoteOptions { DelayMilliseconds = 0 },
            clock ?? ClockAt(2026, 8, 29));

    public static DocumentPathService PathService(string root)
        => new(
            new DocumentStorageOptions { Root = root },
            new TestHostEnvironment(root),
            NullLogger<DocumentPathService>.Instance);

    /// <summary>
    /// Ein <see cref="ReportService"/> samt seiner Mitspieler.
    /// </summary>
    /// <remarks>
    /// Der Datenqualitätsbericht fragt, ob die hinterlegten Dateien wirklich liegen — das weiß
    /// nur der <see cref="DocumentService"/>, und der bringt eigene Abhängigkeiten mit. Sie hier
    /// einmal zu verdrahten ist besser, als sie in jedem Test noch einmal aufzuzählen.
    /// </remarks>
    public ReportService Reports(IClock clock, string? documentRoot = null, int? userId = null)
    {
        // Der Objektbericht sieht auf Buchungen des Gemeinschaftskontos — dafür muss der
        // Benutzer auch in den Kontext, nicht nur in den CurrentUser.
        var context = Context(userId: userId);
        var root = documentRoot
                   ?? Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

        return new ReportService(
            context,
            clock,
            new DocumentService(
                context,
                PathService(root),
                new ObjectLabelService(context),
                clock,
                new PdfPigTextReader(), NullLogger<DocumentService>.Instance),
            SignedIn(userId),
            Portfolio(context),
            new ParticipationService(context, SignedIn(userId)));
    }

    /// <summary>
    /// Ein <see cref="CurrentUser"/> mit oder ohne Anmeldung.
    /// </summary>
    /// <remarks>
    /// Gespeicherte Ansichten gehören einem Benutzer. Ohne einen angemeldeten fällt die
    /// Zuordnung auf 0 — genau wie im Betrieb, und genau das soll prüfbar sein.
    /// </remarks>
    /// <remarks>
    /// <para>Haushalt und Rolle sind freiwillig: Die meisten Prüfungen brauchen nur die Kennung.
    /// Wer einen Dienst prüft, der den Haushalt aus dem Anmeldeschein liest — die Rechtetafel
    /// etwa —, gibt ihn mit; sonst sieht der Dienst niemanden.</para>
    /// </remarks>
    public static CurrentUser SignedIn(
        int? userId, int? householdId = null, HouseholdRole? rolle = null)
    {
        var accessor = new HttpContextAccessor();

        if (userId is { } id)
        {
            List<Claim> ansprueche = [new(ClaimTypes.NameIdentifier, id.ToString())];

            if (householdId is { } haushalt)
            {
                ansprueche.Add(new Claim(AppClaims.HouseholdId, haushalt.ToString()));
            }

            if (rolle is { } welche)
            {
                ansprueche.Add(new Claim(ClaimTypes.Role, welche.ToString()));
            }

            accessor.HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(ansprueche, "test")),
            };
        }

        return new CurrentUser(accessor);
    }

    /// <summary>
    /// Eine stehende Uhr als <see cref="TimeProvider"/>.
    /// </summary>
    /// <remarks>
    /// Die Anwendung kennt zwei Uhren: <see cref="IClock"/> für die Fachdienste und
    /// <see cref="TimeProvider"/> dort, wo die Rahmenwerke sie ohnehin verlangen. Hier stehen
    /// beide, damit kein Test die zweite selbst bauen muss.
    /// </remarks>
    public static TimeProvider ZeitAm(int year, int month, int day, int hour = 8, int minute = 0)
        => new StehendeZeit(new DateTime(year, month, day, hour, minute, 0, DateTimeKind.Local));

    private sealed class StehendeZeit(DateTime jetzt) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new DateTimeOffset(jetzt).ToUniversalTime();

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Local;
    }

    public void Dispose() => connection.Dispose();

    private sealed class TestHostEnvironment(string root) : Microsoft.Extensions.Hosting.IHostEnvironment
    {
        public string ApplicationName { get; set; } = "FinanzApp.Tests";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
        public string ContentRootPath { get; set; } = root;
        public string EnvironmentName { get; set; } = "Test";
    }
}
