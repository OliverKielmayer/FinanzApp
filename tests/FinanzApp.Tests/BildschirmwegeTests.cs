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

        // Vertrag und Katalog müssen dasselbe meinen. Genau hier riss es am 08.12.2026:
        // acht Klassen gegen neun.
        Assert.Equal(Enum.GetValues<HoldingClass>().Length, klassen.Count);

        // Jede Klasse trägt wirklich eine Zeile. Ohne diese Hälfte bliebe die Prüfung grün,
        // wenn eine Klasse zwar im Katalog stünde, aber nie eine Zeile erzeugte.
        var ohneZeile = Enum.GetValues<HoldingClass>()
            .Where(k => !zeilen.Any(z => z.Class == k))
            .ToList();

        Assert.True(
            ohneZeile.Count == 0,
            "Keine Zeile im Bestand für: " + string.Join(", ", ohneZeile));

        // Und jede Klassenseite steht in einem Bereich, also im Blatt „Alle Bereiche“.
        //
        // Diese Hälfte trug früher die Zeile selbst: Sie führte auf die Klassenseite, und
        // damit war die Seite erreichbar. Seit eine Zeile zu ihrem Gegenstand führt
        // („/police/23“ statt „/absicherung“), tut sie das nicht mehr — die Erreichbarkeit
        // hängt jetzt am Blatt, das die Tab-Leiste öffnet. Ohne diese Zeilen hätte der
        // Umbau die Zusage still ausgehöhlt, und die Prüfung hätte weiter grün gemeldet.
        var inKeinemBereich = ScreenCatalog.HoldingClasses
            .Where(s => !ScreenCatalog.NavGroups.Any(g => g.Item3.Contains(s)))
            .Select(s => s.Route)
            .ToList();

        Assert.True(
            inKeinemBereich.Count == 0,
            "In keinem Bereich und damit am Telefon nicht erreichbar: "
            + string.Join(", ", inKeinemBereich));
    }

    /// <summary>
    /// Eine Zeile führt zu ihrem Gegenstand und nicht zur Liste aller.
    /// </summary>
    /// <remarks>
    /// <para>Bis zum 12.12.2026 trug jede Zeile die Route ihrer Klasse: Ein Klick auf ein
    /// benanntes Konto öffnete <c>/konten</c>, einer auf eine benannte Police
    /// <c>/absicherung</c>. Die Zeile nannte eines und öffnete alle. Beim Darlehen war es
    /// schon einmal aufgefallen und dort einzeln behoben worden — der Kommentar steht noch
    /// im Dienst.</para>
    /// <para>Geprüft wird nicht, wie die Route geschrieben ist, sondern dass zwei Dinge
    /// derselben Klasse <b>verschiedene</b> Ziele haben. Eine Prüfung auf feste Zeichenketten
    /// bestünde auch dann, wenn jemand alle Zeilen auf dieselbe neue Adresse legt.</para>
    /// </remarks>
    [Fact]
    public async Task Eine_Zeile_fuehrt_zum_Gegenstand_und_nicht_zur_Liste()
    {
        await SeedAsync();
        await EineAnschaffungAsync();
        await NochEinesJeKlasseAsync();

        var zeilen = (await Bestand().GetAsync()).Rows;

        var mehrfach = zeilen
            .Where(z => !OhneEigeneSeite.Contains(z.Class))
            .GroupBy(z => z.Class)
            .Where(g => g.Count() > 1)
            .ToList();

        // Eine Klasse mit einer einzigen Zeile kann gar nicht kollidieren — dort liefe die
        // Prüfung leer. Beim Eichen hat genau das zugeschlagen: Konten und Anschaffungen
        // führten im Demo-Bestand je eine Sache, und beide bestanden den Rückbau auf die
        // Klassenroute. Deshalb muss jede Klasse zwei tragen, und ein Zweites wird eigens
        // angelegt, wo der Bestand nur eines hat.
        var zuDuenn = Enum.GetValues<HoldingClass>()
            .Where(k => !OhneEigeneSeite.Contains(k))
            .Where(k => zeilen.Count(z => z.Class == k) < 2)
            .ToList();

        Assert.True(
            zuDuenn.Count == 0,
            "Nur eine Zeile, die Prüfung liefe dort leer: " + string.Join(", ", zuDuenn));

        foreach (var gruppe in mehrfach)
        {
            var ziele = gruppe.Select(z => z.Route).ToList();

            Assert.True(
                ziele.Distinct().Count() == ziele.Count,
                $"{gruppe.Key}: {ziele.Count} Zeilen, aber nur {ziele.Distinct().Count()} "
                + "verschiedene Ziele — " + string.Join(", ", ziele.Distinct()));
        }
    }

    /// <summary>
    /// Jedes Ziel einer Zeile gibt es wirklich.
    /// </summary>
    /// <remarks>
    /// Eine Route wird im Dienst als Zeichenkette gebaut; ob am anderen Ende ein Bildschirm
    /// steht, sagt dort nichts. Diese Prüfung liest die <c>@@page</c>-Angaben aller Masken und
    /// hält die Ziele dagegen. Ein Tippfehler oder eine erfundene Adresse fällt damit beim
    /// Bauen auf statt bei einem Klick ins Leere.
    /// </remarks>
    [Fact]
    public async Task Jedes_Ziel_einer_Zeile_gibt_es_wirklich()
    {
        await SeedAsync();
        await EineAnschaffungAsync();

        var seiten = Seitenrouten();
        Assert.True(seiten.Count >= 20, $"Nur {seiten.Count} Masken gefunden — Kopie fehlt?");

        var zeilen = (await Bestand().GetAsync()).Rows;

        var insLeere = zeilen
            .Select(z => z.Route.Split('?')[0])
            .Distinct()
            .Where(pfad => !seiten.Any(m => m.IsMatch(pfad)))
            .ToList();

        Assert.True(insLeere.Count == 0, "Kein Bildschirm hört auf: " + string.Join(", ", insLeere));
    }

    /// <summary>
    /// Die Kennung in der Kontozeile wird am anderen Ende auch gelesen.
    /// </summary>
    /// <remarks>
    /// <para>Für ein Konto gibt es keine eigene Seite; die Zeile führt deshalb auf
    /// <c>/konten?konto=3</c>, und der Filter übernimmt die Rolle der Detailseite. Die
    /// Prüfungen darüber sehen das nicht: Dort sind die Ziele verschieden und
    /// <c>/konten</c> gibt es — ein Parameter, den niemand liest, bestünde beide.</para>
    /// <para>Das wäre keine kleine Unsauberkeit, sondern derselbe Fehler wie zuvor: Die
    /// Zeile nennt ein Konto und öffnet alle, nur steht diesmal eine Kennung in der Adresse,
    /// die das Gegenteil behauptet.</para>
    /// </remarks>
    [Fact]
    public void Die_Kennung_der_Kontozeile_wird_gelesen()
    {
        var maske = Bildschirm("Pages", "Accounts.razor");

        Assert.Contains("[SupplyParameterFromQuery(Name = \"konto\")]", maske);
        Assert.Contains("accountFilter = AccountFromQuery;", maske);
    }

    /// <summary>
    /// Klassen ohne Seite je Gegenstand — dort <em>ist</em> der Bereich das Ziel.
    /// </summary>
    /// <remarks>
    /// Keine Nachlässigkeit, sondern eine Entscheidung: Es gibt keinen Bildschirm für ein
    /// einzelnes Depot und keinen für ein einzelnes Arbeitsverhältnis. Steht einer davon
    /// eines Tages da, gehört die Klasse hier heraus — und die Prüfung darüber verlangt es
    /// dann von selbst.
    /// </remarks>
    private static readonly HoldingClass[] OhneEigeneSeite = [HoldingClass.Depot, HoldingClass.Work];

    /// <summary>Die Adressen aller Masken, als Muster — <c>{Id:int}</c> wird zum Platzhalter.</summary>
    private static List<Regex> Seitenrouten()
    {
        var muster = new List<Regex>();

        foreach (var datei in Directory.GetFiles(
            Path.Combine(AppContext.BaseDirectory, "Bildschirme"), "*.razor",
            SearchOption.AllDirectories))
        {
            foreach (Match treffer in Regex.Matches(
                File.ReadAllText(datei), @"^@page\s+""([^""]+)""", RegexOptions.Multiline))
            {
                // Erst die geschweiften Teile durch ein Zeichen ersetzen, das Escape nicht
                // anfasst — sonst müsste man hinterher geschütztem Text ansehen, was einmal
                // ein Platzhalter war.
                var roh = Regex.Replace(treffer.Groups[1].Value, @"\{[^}]*\}", "\u0001");

                muster.Add(new Regex(
                    "^" + Regex.Escape(roh).Replace("\u0001", "[^/]+") + "$",
                    RegexOptions.IgnoreCase));
            }
        }

        return muster;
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

    /// <summary>Ein zweites Stück in den dünnen Klassen.</summary>
    /// <remarks>
    /// Konto, Anschaffung und Darlehen führt der Demo-Bestand nur je einmal. Eine Klasse mit
    /// einer Zeile kann nicht zeigen, ob zwei Zeilen auseinandergehen — Konto und
    /// Anschaffung bestanden den Rückbau auf die Klassenroute, bis es hier ein Zweites gab.
    /// </remarks>
    private async Task NochEinesJeKlasseAsync()
    {
        using var context = database.Context();

        context.Accounts.Add(new Account
        {
            HouseholdId = database.HouseholdId,
            Name = "Zweitkonto", ShortName = "Zweit", BankName = "Musterbank",
            Kind = AccountKind.Savings, BalanceAsOf = new DateOnly(2026, 12, 8),
        });

        context.Purchases.Add(new Purchase
        {
            HouseholdId = database.HouseholdId,
            Name = "Trockner",
            PurchaseDate = new DateOnly(2026, 4, 2),
        });

        context.Loans.Add(new Loan
        {
            HouseholdId = database.HouseholdId,
            Name = "Zweitdarlehen", Lender = "Musterbank", RemainingDebt = 40_000m,
            InterestRatePercent = 2.9m, Installment = 310m,
            NextPaymentDate = new DateOnly(2027, 1, 5),
        });

        // „Wohnen" trägt Immobilien und Verträge zugleich. Bei einer einzigen Immobilie
        // blieben alle Ziele der Klasse verschieden, auch wenn ihres auf die Liste zeigte —
        // die Verträge allein hielten die Prüfung grün. Erst eine zweite Immobilie stellt
        // die Frage, die hier gestellt werden soll.
        context.Properties.Add(new Property
        {
            HouseholdId = database.HouseholdId,
            Name = "Zweithaus", Kind = PropertyKind.House, MarketValue = 210_000m,
            Address = "Nebenweg 2",
        });

        await context.SaveChangesAsync();
    }

    /// <summary>
    /// Jeder Schirm im Rahmen steht im Katalog — sonst traegt er den Kopf eines anderen.
    /// </summary>
    /// <remarks>
    /// <para><b>Der Fehler ist still.</b> <c>Resolve</c> faellt auf <c>All[0]</c> zurueck, wenn
    /// es den Weg nicht kennt. Dann steht ueber dem Schirm der Kicker und der Titel der
    /// Uebersicht, und niemand merkt es, ausser er sieht hin: Der Sicherheitsschirm trug bis
    /// zum 20.12.2026 „Heute / Uebersicht“ ueber der Zwei-Faktor-Anmeldung.</para>
    /// <para>Ausgenommen sind nur die Schirme vor der Anmeldung: Sie tragen
    /// <c>@layout AuthLayout</c> und stehen gar nicht im Rahmen.</para>
    /// </remarks>
    [Fact]
    public void Jeder_Schirm_im_Rahmen_steht_im_Katalog()
    {
        var wurzel = Path.Combine(AppContext.BaseDirectory, "Bildschirme", "Pages");
        var ohne = new List<string>();
        var gesehen = 0;

        foreach (var datei in Directory.EnumerateFiles(wurzel, "*.razor", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(datei);

            // Vor der Anmeldung gibt es keinen Rahmen und keinen Kopf.
            if (text.Contains("@layout AuthLayout", StringComparison.Ordinal)) { continue; }

            foreach (Match m in Regex.Matches(text, "(?m)^@page\\s+\"([^\"]+)\""))
            {
                gesehen++;

                // Platzhalter durch eine Zahl ersetzen: Detailwege loest der Katalog
                // ueber den laengsten passenden Praefix auf.
                var weg = Regex.Replace(m.Groups[1].Value, "\\{[^}]*\\}", "1");

                if (ReferenceEquals(ScreenCatalog.Resolve(weg), ScreenCatalog.All[0])
                    && !string.Equals(weg, ScreenCatalog.All[0].Route, StringComparison.OrdinalIgnoreCase))
                {
                    ohne.Add($"{Path.GetFileName(datei)}: {m.Groups[1].Value}");
                }
            }
        }

        Assert.True(gesehen >= 40, $"Nur {gesehen} Wege gefunden — der Griff greift nicht mehr.");

        Assert.True(ohne.Count == 0,
            "Diese Schirme fallen auf den Kopf der Uebersicht zurueck:"
            + Environment.NewLine + string.Join(Environment.NewLine, ohne));
    }

    public void Dispose()
    {
        database.Dispose();

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
    /// <summary>
    /// Kein Bildschirm nimmt ein Ja/Nein unmittelbar aus der Adresse.
    /// </summary>
    /// <remarks>
    /// <para>Blazor wandelt einen Abfrageparameter beim Rendern um. Passt der Wert nicht zum
    /// Feldtyp, wirft es — und zwar nicht als Feldfehler, sondern als unbehandelte Ausnahme:
    /// Die ganze Seite steht dann auf „Es ist ein Fehler aufgetreten“. Bei <c>bool</c> ist
    /// alles außer „true“ und „false“ ein solcher Wert, <c>?neu=ja</c> eingeschlossen.</para>
    /// <para>Eine Adresse kommt aus einem Lesezeichen, einer Verknüpfung, einem Tippfehler.
    /// Sie darf eine Seite nicht umbringen. Die Kontenseite hat das 2026 aufgeschrieben und
    /// ihren Schalter als Zeichenkette geführt; beim Prüfschritt wäre es beinahe wieder ein
    /// <c>bool</c> geworden — und dort hätte es jemanden getroffen, der gerade einen Beleg
    /// vor sich hat.</para>
    /// <para><b>Zahlen stehen hier bewusst nicht.</b> <c>int?</c> wirft genauso, aber eine
    /// Kennung in einer Adresse schreibt eine Maschine und kein Mensch. Die Regel hier ist die,
    /// für die es einen Anlass gab — und nicht die größte, die sich begründen ließe.</para>
    /// </remarks>
    [Fact]
    public void Kein_Bildschirm_nimmt_ein_Ja_Nein_aus_der_Adresse()
    {
        var dateien = Directory.GetFiles(
            Path.Combine(AppContext.BaseDirectory, "Bildschirme"), "*.razor",
            SearchOption.AllDirectories);

        Assert.True(dateien.Length > 40, $"Nur {dateien.Length} Bildschirme gefunden — die Auslese greift nicht mehr.");

        var gefunden = 0;
        var daneben = new List<string>();

        foreach (var datei in dateien)
        {
            foreach (Match treffer in Regex.Matches(
                File.ReadAllText(datei),
                @"\[SupplyParameterFromQuery[^\]]*\]\s*public\s+(?<typ>[A-Za-z0-9_?<>]+)\s+(?<name>\w+)",
                RegexOptions.Singleline))
            {
                gefunden++;

                if (treffer.Groups["typ"].Value is "bool" or "bool?")
                {
                    daneben.Add($"{Path.GetFileName(datei)}: {treffer.Groups["name"].Value}");
                }
            }
        }

        Assert.True(gefunden > 5, $"Nur {gefunden} Abfrageparameter gefunden — die Auslese greift nicht mehr.");

        Assert.True(
            daneben.Count == 0,
            "Diese Bildschirme sterben an einem falsch getippten Abfragewert:\n  "
            + string.Join("\n  ", daneben)
            + "\nAls Zeichenkette lesen und selbst entscheiden, was „an“ heißt.");
    }
}
