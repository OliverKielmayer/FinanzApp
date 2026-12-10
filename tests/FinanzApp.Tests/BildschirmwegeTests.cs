using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Client.Navigation;
using FinanzApp.Shared.Contracts;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.RegularExpressions;
using User = FinanzApp.Api.Data.Entities.User;

namespace FinanzApp.Tests;

/// <summary>
/// Die Wege zu den Bildschirmen — gemessen am Telefon, wo es keine Seitennavigation gibt.
/// </summary>
/// <remarks>
/// <para>Unter 768 Pixeln steht in <c>app.css</c> <c>.sidenav { display: none }</c>. Alles, was
/// nur dort verlinkt ist, ist am Telefon nicht vorhanden — nicht schwer zu finden, sondern gar
/// nicht da. Am 08.12.2026 traf das zwei Bildschirme: die Auswertungen waren nur über den Knopf
/// „Zur PKV-Bilanz“ auf dem Schirm eines einzelnen Vertrags zu erreichen, die Arztrechnungen als
/// Liste über gar keinen Knopf.</para>
/// <para>Die beiden Prüfungen greifen ineinander: Die erste zeigt, dass der Bestand — eine Zelle
/// der Tab-Leiste — in jede Objektklasse führt, die Absicherung eingeschlossen. Die zweite zeigt,
/// dass von dort ein Knopf zu den Arztrechnungen geht und von der Übersicht einer zu den
/// Auswertungen. Zusammen ist das der Weg, den ein Mensch mit einem Telefon gehen kann.</para>
/// </remarks>
public sealed class BildschirmwegeTests : IDisposable
{
    private readonly TestDatabase database = new();

    private readonly string root =
        Path.Combine(Path.GetTempPath(), "finanzapp-tests", Guid.NewGuid().ToString("N"));

    /// <summary>
    /// Der Bestand führt in jede Objektklasse, die die Navigation kennt.
    /// </summary>
    /// <remarks>
    /// Der Bildschirm „Alle Objekte“ ist auf dem Telefon der Klassenfilter derselben Liste. Das
    /// ist eine Zusage, und sie war gebrochen: <c>HoldingClass</c> kannte acht Klassen, die
    /// Navigation neun. Die gekauften Gegenstände standen in keiner Zeile, in keinem Chip und
    /// hinter keinem Verweis — erreichbar nur über Bestand, Wohnen, eine Immobilie und einen
    /// Verweis am Fuß des Objektschirms.
    ///
    /// <para>Die Liste kommt seit dem Umbau der Bereiche aus <c>ScreenCatalog.HoldingClasses</c>
    /// und nicht mehr aus einer Navigationsgruppe. Die Gruppe tat zwei Dinge auf einmal, und als
    /// die Bereiche neu geschnitten wurden, verteilten sich die Klassen auf drei von ihnen —
    /// diese Prüfung wäre dabei still leer gelaufen.</para>
    /// </remarks>
    [Fact]
    public async Task Der_Bestand_fuehrt_in_jede_Objektklasse_der_Navigation()
    {
        await SeedAsync();
        await EineAnschaffungAsync();

        var zeilen = (await Bestand().GetAsync()).Rows;

        // Der Bestand selbst steht nicht in der Liste: er ist sie, nicht einer ihrer Einträge.
        var klassen = ScreenCatalog.HoldingClasses.Select(s => s.Route).ToList();

        // Eine leer laufende Prüfung sagt nichts. Sie hing bis zum Umbau der Bereiche an der
        // Navigationsgruppe „Bestand" — die es nicht mehr gibt.
        Assert.True(klassen.Count >= 9, $"Nur {klassen.Count} Objektklassen im Katalog.");

        // Das Darlehen trägt seine Kennung mit — „/darlehen?id=3“ führt auf dieselbe Seite.
        var ohneZeile = klassen
            .Where(route => !zeilen.Any(z =>
                z.Route == route || z.Route.StartsWith(route + "?", StringComparison.Ordinal)))
            .ToList();

        Assert.True(
            ohneZeile.Count == 0,
            "Keine Zeile des Bestands führt auf: " + string.Join(", ", ohneZeile));
    }

    /// <summary>
    /// Die zwei Bildschirme ohne Navigationspunkt hängen an der Sache, zu der sie gehören.
    /// </summary>
    /// <remarks>
    /// Keine Sammelseite: Die Auswertungen vertiefen die Zahlen der Übersicht, die Arztrechnungen
    /// gehören zur privaten Krankenversicherung — dieselbe Regel, nach der der Ladestrom an Arbeit
    /// &amp; Beruf hängt. Die Übersicht ist eine Zelle der Tab-Leiste, die Absicherung erreicht die
    /// Prüfung darüber. Kommentare zählen nicht: ein Hinweis ist kein Knopf.
    /// </remarks>
    [Fact]
    public void Auswertungen_und_Arztrechnungen_haengen_an_einem_Knopf()
    {
        Assert.Contains(ScreenCatalog.Tabs, s => s.Route == "/");

        Assert.Contains(Ziel("/auswertungen"), Bildschirm("Pages", "Dashboard.razor"));
        Assert.Contains(Ziel("/gesundheit"), Bildschirm("Pages", "Policies.razor"));
    }

    // ── Werkzeug ───────────────────────────────────────────────────────────────────────────

    /// <summary>Ein Ziel, wie es im Quelltext steht — in Anführungszeichen, nicht als Teilwort.</summary>
    private static string Ziel(string route) => '"' + route + '"';

    /// <summary>Ein Bildschirm ohne seine Kommentare.</summary>
    private static string Bildschirm(params string[] pfad)
    {
        var datei = Path.Combine(
            new[] { AppContext.BaseDirectory, "Bildschirme" }.Concat(pfad).ToArray());

        return Regex.Replace(File.ReadAllText(datei), "@[*].*?[*]@", " ", RegexOptions.Singleline);
    }

    private HoldingsService Bestand()
    {
        var uhr = TestDatabase.ClockAt(2026, 12, 8);
        var context = database.Context();

        var dokumente = new DocumentService(
            context, TestDatabase.PathService(root), new ObjectLabelService(context), uhr,
            new PdfPigTextReader(), NullLogger<DocumentService>.Instance);

        return new HoldingsService(
            context,
            new DashboardService(
                context,
                new AccountService(context),
                TestDatabase.Portfolio(context),
                new LoanService(context),
                new BudgetService(context, uhr),
                uhr,
                new ParticipationService(context, TestDatabase.SignedIn(null))),
            new VehicleService(context, dokumente, uhr),
            TestDatabase.Portfolio(context),
            new AccountService(context),
            uhr);
    }

    private async Task SeedAsync()
    {
        using var context = database.Context();
        await SeedData.EnsureSeededAsync(
            context, new PasswordHasher<User>(), TestDatabase.PathService(root));
    }

    /// <remarks>
    /// Der Demo-Bestand führt keine Anschaffung — ohne diese Zeile prüfte der Test eine leere
    /// Klasse und bliebe grün, egal was der Dienst tut. Ohne Preis: Die Entität sagt, er werde
    /// nicht geraten, und der Bestand zeigt ihn ohnehin nicht.
    /// </remarks>
    private async Task EineAnschaffungAsync()
    {
        using var context = database.Context();

        context.Purchases.Add(new Purchase
        {
            HouseholdId = database.HouseholdId,
            Name = "Waschmaschine",
            PurchaseDate = new DateOnly(2026, 3, 14),
        });

        await context.SaveChangesAsync();
    }

    public void Dispose()
    {
        database.Dispose();

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
