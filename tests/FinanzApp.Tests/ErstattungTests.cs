using System.Text.RegularExpressions;
using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Tests;

/// <summary>
/// Was eine Kategorie gekostet hat — und dass jeder Bericht dieselbe Zahl nennt.
/// </summary>
/// <remarks>
/// <para><b>Der Fehler, gegen den das steht.</b> Vier Stellen summierten über dieselbe
/// Kategorie, und jede filterte anders. Drei sahen nur auf die Buchungsart und zählten
/// Rückzahlungen gar nicht mit; eine sah auf die Richtung der Kategorie und rechnete sie
/// gegen. Dieselbe Kategorie stand damit auf zwei Bildschirmen weit auseinander, und keiner
/// der beiden sagte, welche Menge er meint. Jede Stelle für sich war fehlerfrei — und genau
/// darum fiel es keiner Prüfung auf.</para>
/// <para><b>Was eine Erstattung ist.</b> Keine eigene Buchungsart, sondern ein Zufluss an
/// einer Ausgabenkategorie. Die Form trägt die Bedeutung: Eine Einnahme an einer
/// Einnahmenkategorie ist Verdienst, dieselbe Einnahme an einer Ausgabenkategorie ist
/// zurückgeflossenes Geld. Weil Ausgaben negativ im Bestand stehen und Einnahmen positiv,
/// genügt dafür ein umgedrehtes Vorzeichen — ohne Fallunterscheidung und ohne Wanderung des
/// Bestands.</para>
/// <para><b>Die Grenze nach oben.</b> Ein Verdienst darf nicht mitrechnen. Zöge er mit, stünde
/// ein Gehalt als große negative Kostenzeile da und machte die Summe aller Kosten kleiner, je
/// mehr jemand verdient.</para>
/// <para>Die letzte Prüfung ist die Form gegen den Rückfall: Sie sieht jeden Dienst an, der
/// nach Kategorie summiert, und verlangt die gemeinsame Regel. Eine neue Summierstelle fällt
/// damit auf, bevor sie auseinanderläuft.</para>
/// </remarks>
public sealed class ErstattungTests : IDisposable
{
    private readonly TestDatabase database = new();
    private readonly IClock clock = TestDatabase.ClockAt(2026, 8, 20);

    private readonly int konto;
    private readonly int versicherung;
    private readonly int gehalt;

    public ErstattungTests()
    {
        using var context = database.Context();

        var giro = new Account
        {
            Name = "Musterbank Giro", ShortName = "Musterbank", BankName = "Musterbank",
            Kind = AccountKind.Checking, BalanceAsOf = new DateOnly(2026, 8, 20),
        };
        var aus = new Category { Name = "Versicherung", Direction = CategoryDirection.Expense };
        var ein = new Category { Name = "Gehalt", Direction = CategoryDirection.Income };

        context.Accounts.Add(giro);
        context.Categories.AddRange(aus, ein);
        context.SaveChanges();

        konto = giro.Id;
        versicherung = aus.Id;
        gehalt = ein.Id;
    }

    // ── Die Regel ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Eine_Ausgabe_erhoeht_die_Kosten_ihrer_Kategorie()
    {
        Assert.True(Categorization.CountsTowardCost(
            TransactionKind.Expense, CategoryDirection.Expense));

        // Negativ im Bestand, positiv in den Kosten.
        Assert.Equal(44.90m, Categorization.CostShare(
            TransactionKind.Expense, CategoryDirection.Expense, -44.90m));
    }

    [Fact]
    public void Eine_Erstattung_senkt_die_Kosten_ihrer_Kategorie()
    {
        Assert.True(Categorization.CountsTowardCost(
            TransactionKind.Income, CategoryDirection.Expense));

        Assert.Equal(-44.90m, Categorization.CostShare(
            TransactionKind.Income, CategoryDirection.Expense, 44.90m));
    }

    [Fact]
    public void Ein_Verdienst_zaehlt_nicht_zu_den_Kosten()
    {
        Assert.False(Categorization.CountsTowardCost(
            TransactionKind.Income, CategoryDirection.Income));

        Assert.Equal(0m, Categorization.CostShare(
            TransactionKind.Income, CategoryDirection.Income, 3200m));
    }

    /// <summary>
    /// Eine Ausgabe an einer Einnahmenkategorie ist nicht vorgesehen, entsteht aber über eine
    /// geerbte Regel. Sie fiele sonst aus den Zeilen, während sie in der Monatsbasis steht.
    /// </summary>
    [Fact]
    public void Eine_Ausgabe_an_einer_Einnahmenkategorie_zaehlt_trotzdem()
    {
        Assert.True(Categorization.CountsTowardCost(
            TransactionKind.Expense, CategoryDirection.Income));

        Assert.Equal(12m, Categorization.CostShare(
            TransactionKind.Expense, CategoryDirection.Income, -12m));
    }

    [Theory]
    [InlineData(TransactionKind.Transfer)]
    [InlineData(TransactionKind.Deposit)]
    public void Umbuchung_und_Einlage_zaehlen_nirgends(TransactionKind art)
    {
        foreach (var richtung in new[] { CategoryDirection.Expense, CategoryDirection.Income })
        {
            Assert.False(Categorization.CountsTowardCost(art, richtung));
            Assert.Equal(0m, Categorization.CostShare(art, richtung, 500m));
        }
    }

    [Fact]
    public void Eine_Erstattung_erkennt_man_an_Art_und_Richtung()
    {
        Assert.True(Categorization.IsRefund(TransactionKind.Income, CategoryDirection.Expense));

        Assert.False(Categorization.IsRefund(TransactionKind.Income, CategoryDirection.Income));
        Assert.False(Categorization.IsRefund(TransactionKind.Expense, CategoryDirection.Expense));
        Assert.False(Categorization.IsRefund(TransactionKind.Transfer, CategoryDirection.Expense));
    }

    // ── Dieselbe Zahl auf jedem Schirm ─────────────────────────────────────────────────────

    /// <summary>
    /// Drei Auswertungen, eine Zahl. Vorher nannten dieselbe Kategorie zwei Schirme
    /// verschieden, weil der eine die Rückzahlung zählte und der andere nicht.
    /// </summary>
    [Fact]
    public async Task Budget_Geldfluss_und_Kostentrend_rechnen_dieselbe_Erstattung_gegen()
    {
        Ausgabe(new DateOnly(2026, 8, 3), versicherung, 300m);
        Erstattung(new DateOnly(2026, 8, 17), versicherung, 100m);

        Budget(versicherung, 400m);

        using var context = database.Context();

        var budget = await new BudgetService(context, clock).GetOverviewAsync(PeriodScope.Month);
        var fluss = await new LiquidityService(context, clock).GetCashFlowAsync(months: 1);
        var trend = await TrendAsync();

        Assert.Equal(200m, budget.Items.Single().Spent);
        Assert.Equal(200m, fluss.Categories.Single(c => c.CategoryId == versicherung).Amount);
        Assert.Equal(200m, trend.Rows.Single(z => z.CategoryId == versicherung).Amount);
    }

    /// <summary>
    /// Die Monatsbasis speist Kostentrend und Fixkosten. Zählte sie die Rückzahlung nicht mit,
    /// stünden die Zeilen unter einer Summe, die nicht ihre eigene ist.
    /// </summary>
    [Fact]
    public async Task Die_Monatsbasis_zaehlt_die_Erstattung_mit()
    {
        Ausgabe(new DateOnly(2026, 8, 3), versicherung, 300m);
        Erstattung(new DateOnly(2026, 8, 17), versicherung, 100m);

        var fix = await Service().GetFixedCostsAsync(
            new FixedCostsRequest(PeriodScope.Month, ComparisonBasis.PreviousYear));

        Assert.Equal(200m, fix.Range.MonthlyExpenseBase);
    }

    /// <summary>
    /// Eine Einnahmenkategorie bekommt in keiner Ausgabenauswertung eine Zeile — auch keine
    /// stumme über null Euro.
    /// </summary>
    /// <remarks>
    /// Die Nullzeile ist die heimtückischere Hälfte. Sie faellt beim Rechnen nicht auf, weil
    /// sie nichts zur Summe beiträgt. Auf dem Schirm steht sie trotzdem — und weil zwei
    /// Kategorien denselben Namen tragen dürfen, einmal für Zuflüsse und einmal für Abflüsse,
    /// steht derselbe Name dann zweimal in der Liste: einmal mit Betrag, einmal ohne.
    /// </remarks>
    [Fact]
    public async Task Ein_Gehalt_wird_keine_negative_Kostenzeile()
    {
        Ausgabe(new DateOnly(2026, 8, 3), versicherung, 300m);
        // Vor dem Stichtag der Uhr, sonst faellt die Buchung aus dem Zeitraum und die
        // Pruefung ist gruen, ohne den Fall ueberhaupt anzusehen.
        Einnahme(new DateOnly(2026, 8, 18), gehalt, 3200m);

        var trend = await TrendAsync();

        // Keine Zeile, nicht einmal eine ueber null Euro: Zwei Kategorien duerfen gleich
        // heissen, und eine stumme Nullzeile stuende dann als zweiter gleicher Name da.
        Assert.DoesNotContain(trend.Rows, z => z.CategoryId == gehalt);
        Assert.Equal(300m, trend.Total);

        // Derselbe Schirm eine Tür weiter: „Wohin fließt es“ zählt nach denselben Regeln.
        using var context = database.Context();
        var fluss = await new LiquidityService(context, clock).GetCashFlowAsync(months: 1);

        Assert.DoesNotContain(fluss.Categories, c => c.CategoryId == gehalt);
        Assert.Equal(300m, fluss.Categories.Single().Amount);
    }

    /// <summary>
    /// Die aufgeklappte Liste muss dieselbe Menge zeigen wie die Zeile, die sie aufklappt —
    /// sonst erklärt sie die Zahl nicht, sondern widerspricht ihr.
    /// </summary>
    [Fact]
    public async Task Die_aufgeklappte_Liste_zeigt_die_Erstattung_mit()
    {
        Ausgabe(new DateOnly(2026, 8, 3), versicherung, 300m);
        Erstattung(new DateOnly(2026, 8, 17), versicherung, 100m);

        var trend = await TrendAsync(offen: versicherung);
        var zeile = trend.Rows.Single(z => z.CategoryId == versicherung);

        Assert.Equal(2, zeile.Entries.Count);
        Assert.Contains(zeile.Entries, e => e.Amount > 0m);
        Assert.Equal(200m, zeile.Entries.Sum(e => -e.Amount));
    }

    // ── Der Weg in den Masken ──────────────────────────────────────────────────────────────

    private static string Bildschirm(params string[] teile)
        => File.ReadAllText(Path.Combine(
            [AppContext.BaseDirectory, "Bildschirme", .. teile]));

    [Fact]
    public void Das_Zuordnungsblatt_kennt_den_Erstattungsweg()
    {
        var blatt = Regex.Replace(Bildschirm("Components", "CategorySheet.razor"), @"\s+", " ");

        // Ohne Gegenstück kein Schalter: Bei einer Ausgabe gibt es nichts gegenzurechnen.
        Assert.Contains("@if (RefundCategories.Count > 0)", blatt, StringComparison.Ordinal);

        // Die Wolke zeigt die eine oder die andere Liste, nie beide.
        Assert.Contains("erstattung ? RefundCategories : Categories", blatt, StringComparison.Ordinal);
    }

    [Fact]
    public void Beide_Blattaufrufe_reichen_die_Erstattungsliste_durch()
    {
        var schirm = Regex.Replace(Bildschirm("Pages", "Accounts.razor"), @"\s+", " ");

        Assert.Contains("RefundCategories=\"BatchRefundCategories()\"", schirm, StringComparison.Ordinal);
        Assert.Contains("RefundCategories=\"RefundCategories(sheet)\"", schirm, StringComparison.Ordinal);
    }

    [Fact]
    public void Die_Detailspalte_kennzeichnet_die_Erstattungszeilen()
    {
        var spalte = Regex.Replace(
            Bildschirm("Components", "TransactionDetail.razor"), @"\s+", " ");

        Assert.Contains("· Erstattung", spalte, StringComparison.Ordinal);

        // Keine Gruppenklammer im Auswahlfeld: Das Zeichen gibt es im ganzen Haus nicht, und
        // seine Beschriftung zeichnet der Browser nach eigenem Geschmack. Gesucht wird die
        // Marke, nicht das Wort — sonst schlüge der eigene Kommentar daneben an.
        Assert.DoesNotContain("<optgroup", spalte, StringComparison.OrdinalIgnoreCase);
    }

    // ── Die Form gegen den Rueckfall ───────────────────────────────────────────────────────

    /// <summary>
    /// Wer nach Kategorie summiert, benutzt die gemeinsame Regel.
    /// </summary>
    /// <remarks>
    /// Der eigentliche Waechter. Vier Dienste rechneten dieselbe Groesse verschieden, jeder
    /// fuer sich fehlerfrei — eine Pruefung ueber Werte haette das nie gefunden, weil keiner
    /// von ihnen falsch rechnete. Gefunden wird es nur an der Form: Wer gruppiert, muss die
    /// Regel nennen.
    /// </remarks>
    [Fact]
    public void Wer_nach_Kategorie_summiert_benutzt_die_gemeinsame_Regel()
    {
        var wurzel = Path.Combine(AppContext.BaseDirectory, "Dienste");
        Assert.True(Directory.Exists(wurzel), "Die Dienste liegen nicht neben der Pruefung.");

        List<string> ohneRegel = [];
        var gesehen = 0;

        foreach (var datei in Directory.EnumerateFiles(wurzel, "*.cs"))
        {
            var text = Regex.Replace(File.ReadAllText(datei), @"\s+", " ");

            // Eine Gruppierung ueber die Kategoriekennung, gleich wie der Satzname heisst.
            if (!Regex.IsMatch(text, @"GroupBy\(\w+ => (new \{ )?\w+\.CategoryId"))
            {
                continue;
            }

            gesehen++;
            if (!text.Contains("Categorization.CostShare", StringComparison.Ordinal))
            {
                ohneRegel.Add(Path.GetFileName(datei));
            }
        }

        Assert.True(gesehen >= 3, $"Nur {gesehen} Summierstellen gefunden — die Suche greift nicht.");
        Assert.Empty(ohneRegel);
    }

    // ── Gerüst ─────────────────────────────────────────────────────────────────────────────

    private ReportService Service() => database.Reports(clock);

    private Task<CostTrendDto> TrendAsync(int? offen = null)
        => Service().GetCostTrendAsync(new CostTrendRequest(
            PeriodScope.Month, ComparisonBasis.PreviousYear, CostTrendSort.Increase, null, offen));

    private void Budget(int kategorie, decimal proMonat)
    {
        using var context = database.Context();
        context.Budgets.Add(new Budget
        {
            Name = "Versicherung", CategoryId = kategorie, PlannedPerMonth = proMonat,
        });
        context.SaveChanges();
    }

    /// <summary>Eine Ausgabe. Negativ abgelegt, wie überall im Bestand.</summary>
    private void Ausgabe(DateOnly tag, int kategorie, decimal betrag)
        => Buchen(tag, kategorie, -betrag, TransactionKind.Expense);

    /// <summary>Ein Zufluss an einer Ausgabenkategorie — die Erstattung.</summary>
    private void Erstattung(DateOnly tag, int kategorie, decimal betrag)
        => Buchen(tag, kategorie, betrag, TransactionKind.Income);

    /// <summary>Ein Zufluss an einer Einnahmenkategorie — Verdienst.</summary>
    private void Einnahme(DateOnly tag, int kategorie, decimal betrag)
        => Buchen(tag, kategorie, betrag, TransactionKind.Income);

    private void Buchen(DateOnly tag, int kategorie, decimal betrag, TransactionKind art)
    {
        using var context = database.Context();
        context.Transactions.Add(new Transaction
        {
            BookingDate = tag,
            Payee = "Musterversicherung AG",
            Kind = art,
            Amount = betrag,
            AccountId = konto,
            CategoryId = kategorie,
            CreatedAt = new DateTime(tag.Year, tag.Month, tag.Day, 6, 0, 0, DateTimeKind.Local),
        });
        context.SaveChanges();
    }

    public void Dispose() => database.Dispose();
}
