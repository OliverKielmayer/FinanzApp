using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using FinanzApp.Shared.Formatting;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Application;

/// <summary>
/// Auswertungen — Abschnitt 10b.
/// </summary>
/// <remarks>
/// <para>Die Aggregation liegt hier und nicht im Client. Der Client zeigt nur; er rechnet nichts
/// nach. Sonst gäbe es zwei Rechnungen für dieselbe Zahl, und die dritte Regel des Handoffs
/// berichtet, wie das ausgeht: zwei Angaben über dieselbe Menge, die verschieden zählen.</para>
/// <para>Der <b>Ausschluss einzelner Buchungen</b> kommt als Parameter herein und geht nirgends
/// in den Bestand: er ist eine Eigenschaft der Auswertung, keine der Buchung.</para>
/// <para>Die Kontosichtbarkeit wirkt vor jeder Aggregation, weil sie als Abfragefilter im
/// <c>DbContext</c> sitzt. Hier steht deshalb <b>kein</b> <c>IgnoreQueryFilters</c> — ein Bericht
/// darf keine Beträge aus nicht freigegebenen Konten enthalten, auch nicht summiert.</para>
/// </remarks>
public sealed class ReportService(
    FinanzAppDbContext db, IClock clock, DocumentService documents, CurrentUser current,
    PortfolioService portfolio, ParticipationService participation)
{
    /// <summary>Ab hier gilt eine Kategorie als steigend oder sinkend.</summary>
    private const decimal Threshold = 5m;

    /// <summary>So viele Monate zeigt die Sparkline.</summary>
    private const int SparkMonths = 24;

    /// <summary>So viele Namen nennt die Riser-Zeile.</summary>
    private const int NamedRisers = 3;

    /// <summary>Ein Satz aus der Datenbank, auf das Nötige verkürzt.</summary>
    /// <remarks>
    /// Art und Richtung reisen mit, weil <see cref="Sum"/> beide braucht: Eine Erstattung ist
    /// eine Einnahme an einer Ausgabenkategorie und senkt deren Kosten. Ohne die zwei Felder
    /// müsste jede Rechenstelle sie einzeln nachladen — und würde es verschieden tun.
    /// </remarks>
    private sealed record Entry(
        int Id,
        DateOnly Day,
        int CategoryId,
        TransactionKind Kind,
        CategoryDirection Direction,
        decimal Amount);

    public async Task<CostTrendDto> GetCostTrendAsync(
        CostTrendRequest request, CancellationToken ct = default)
    {
        var fenster = await ResolveAsync(request.Period, request.Comparison, ct);
        var excluded = request.ExcludedTransactionIds?.ToHashSet() ?? [];

        // Ein Zug für alles: Zeitraum, Vergleichszeitraum, Zwölfmonatsmittel und Sparkline lesen
        // dieselben Sätze, nur über verschiedene Ausschnitte. Vier Abfragen für vier Ausschnitte
        // derselben Menge wären vier Gelegenheiten, sie verschieden zu filtern.
        var alle = await db.Transactions.AsNoTracking()
            .Where(BookingKinds.Counting)
            .Where(t => t.CategoryId != null
                        && t.BookingDate >= fenster.WindowFrom
                        && t.BookingDate <= fenster.WindowTo)
            .Select(t => new Entry(
                t.Id, t.BookingDate, t.CategoryId!.Value,
                t.Kind, t.Category!.Direction, t.Amount))
            .ToListAsync(ct);

        // Was nicht zu den Kosten zaehlt, faellt hier heraus und nicht erst beim Summieren.
        // Bliebe es drin, baute die Schleife unten fuer jede Einnahmenkategorie eine Zeile
        // ueber null Euro — und zwei Kategorien duerfen gleich heissen, also stuende derselbe
        // Name zweimal in der Liste, einmal mit Betrag und einmal ohne.
        alle = [.. alle.Where(e => Categorization.CountsTowardCost(e.Kind, e.Direction))];

        var gezaehlt = alle.Where(e => !excluded.Contains(e.Id)).ToList();

        // Alle Kategorien, nicht nur die der Ausgabenrichtung. Eine Ausgabe auf einer
        // Einnahmekategorie ist nicht vorgesehen, kommt aber vor — und fiele sonst aus den
        // Zeilen, während sie in der Monatsbasis steht. Zwei Zahlen über dieselbe Menge.
        var namen = await db.Categories.AsNoTracking()
            .ToDictionaryAsync(c => c.Id, c => c.Name, ct);

        var budgets = (await db.Budgets.AsNoTracking().Select(b => b.CategoryId).ToListAsync(ct))
            .ToHashSet();

        var zeilen = new List<CostTrendRowDto>();

        foreach (var gruppe in gezaehlt
                     .Where(e => e.Day >= fenster.From && e.Day <= fenster.To)
                     .GroupBy(e => e.CategoryId))
        {
            if (!namen.TryGetValue(gruppe.Key, out var name))
            {
                // Eine Einnahmekategorie an einer Ausgabe: nicht vorgesehen, aber auch kein
                // Grund, den ganzen Bericht zu verweigern.
                continue;
            }

            var betrag = Sum(gruppe);
            var mittel = Average(gezaehlt, gruppe.Key, fenster.AverageFrom, fenster.AverageTo);

            var vergleich = fenster.Comparison == ComparisonBasis.TwelveMonthAverage
                ? mittel * fenster.Months
                : Sum(gezaehlt.Where(e => e.CategoryId == gruppe.Key
                                          && e.Day >= fenster.ComparisonFrom
                                          && e.Day <= fenster.ComparisonTo));

            var prozent = Change(betrag, vergleich);
            var imZeitraum = alle.Count(e => e.CategoryId == gruppe.Key
                                             && e.Day >= fenster.From && e.Day <= fenster.To);

            zeilen.Add(new CostTrendRowDto
            {
                CategoryId = gruppe.Key,
                Name = name,
                Amount = betrag,
                ComparisonAmount = vergleich,
                TwelveMonthAverage = mittel,
                ChangePercent = prozent,
                Status = Status(fenster.HasComparison, betrag, prozent),
                Spark = Spark(gezaehlt, gruppe.Key, fenster.SparkFrom),
                HasBudget = budgets.Contains(gruppe.Key),
                TransactionCount = imZeitraum,
                ExcludedCount = imZeitraum - gruppe.Count(),
                Payees = [],
                Entries = [],
            });
        }

        var sortiert = Sort(zeilen, request.Sort);

        if (request.OpenCategoryId is { } offen)
        {
            sortiert = await WithDrilldownAsync(sortiert, offen, fenster, excluded, ct);
        }

        var summe = sortiert.Sum(z => z.Amount);
        var steigend = sortiert.Where(z => z.Status == CostTrendStatus.Rising).ToList();
        var ohne = await UncategorisedAsync(fenster, excluded, ct);

        return new CostTrendDto
        {
            Range = await RangeAsync(fenster, summe, ct),
            Total = summe,
            ComparisonTotal = sortiert.Sum(z => z.ComparisonAmount),
            ChangePercent = Change(summe, sortiert.Sum(z => z.ComparisonAmount)),
            RisingCount = steigend.Count,
            RisingLine = RisingLine(fenster, steigend),
            ExcludedCount = sortiert.Sum(z => z.ExcludedCount),
            UncategorisedCount = ohne.Count,
            UncategorisedAmount = ohne.Amount,
            Rows = sortiert,
        };
    }

    // ── Zeitraum und Vergleichszeitraum ────────────────────────────────────────────────────

    /// <summary>Alle Grenzen, die ein Bericht braucht.</summary>
    /// <param name="To">
    /// Das Ende des Zeitraums, <b>gekappt auf heute</b>. Ohne die Kappung hielte der
    /// Jahreszeitraum acht gelaufene Monate gegen zwölf des Vorjahres, und jede Kategorie sänke.
    /// </param>
    private sealed record Window(
        PeriodScope Period, ComparisonBasis Comparison,
        DateOnly From, DateOnly To, int Months, string Label,
        DateOnly ComparisonFrom, DateOnly ComparisonTo, string ComparisonLabel,
        DateOnly AverageFrom, DateOnly AverageTo, DateOnly SparkFrom,
        DateOnly WindowFrom, DateOnly WindowTo, bool Truncated, bool HasComparison);

    private async Task<Window> ResolveAsync(
        PeriodScope period, ComparisonBasis comparison, CancellationToken ct)
    {
        var heute = clock.Today;
        var (from, to, months, label) = Periods.Resolve(period, heute);

        // Ein laufender Zeitraum reicht nur bis heute, und der Vergleich muss denselben
        // Ausschnitt treffen — sonst misst er die Länge und nicht die Kosten.
        var truncated = to > heute;
        var bis = truncated ? heute : to;

        // Die gelaufenen Monate, nicht die nominellen. Ein Quartal, von dem sechs Wochen um
        // sind, durch drei zu teilen ergaebe eine Monatsbasis, die es nie gab — und dieselbe
        // Zahl haelt beim Zwoelfmonatsmittel den Vergleich gerade.
        var monate = ((bis.Year - from.Year) * 12) + bis.Month - from.Month + 1;

        var (vonV, bisV, labelV) = comparison switch
        {
            ComparisonBasis.PreviousPeriod
                => (from.AddMonths(-months), bis.AddMonths(-months),
                    Periods.Resolve(period, from.AddDays(-1)).Label),

            ComparisonBasis.PreviousYear
                => (from.AddYears(-1), bis.AddYears(-1),
                    Periods.Resolve(period, from.AddYears(-1)).Label),

            _ => (Periods.FirstOfMonth(from).AddMonths(-12), from.AddDays(-1), "Ø 12 Monate"),
        };

        // Das Mittel nimmt die zwölf Monate vor dem Zeitraum. Ihn selbst mitzurechnen hieße,
        // ihn gegen sich selbst zu halten.
        var mittelVon = Periods.FirstOfMonth(from).AddMonths(-12);
        var mittelBis = Periods.FirstOfMonth(from).AddDays(-1);

        var sparkVon = Periods.FirstOfMonth(bis).AddMonths(-(SparkMonths - 1));

        // Liegt im Vergleichsfenster überhaupt etwas? Gefragt wird nach Buchungen jeder Art:
        // „damals nichts ausgegeben“ und „damals die Anwendung noch nicht benutzt“ sind
        // verschiedene Auskünfte, und nur die zweite verbietet einen Trend.
        var hat = await db.Transactions.AsNoTracking()
            .AnyAsync(t => t.BookingDate >= vonV && t.BookingDate <= bisV, ct);

        return new Window(
            period, comparison, from, bis, monate, label,
            vonV, bisV, labelV,
            mittelVon, mittelBis, sparkVon,
            new[] { sparkVon, vonV, mittelVon }.Min(), bis, truncated, hat);
    }

    private async Task<ReportRangeDto> RangeAsync(Window fenster, decimal summe, CancellationToken ct)
    {
        var konten = await db.Accounts.AsNoTracking().CountAsync(ct);

        var zeitraum = fenster.Truncated
            ? $"{fenster.Label} (bis {GermanFormat.Date(fenster.To)})"
            : fenster.Label;

        var gegen = fenster.Comparison == ComparisonBasis.TwelveMonthAverage || !fenster.Truncated
            ? fenster.ComparisonLabel
            : $"{fenster.ComparisonLabel} (bis {GermanFormat.Date(fenster.ComparisonTo)})";

        return new ReportRangeDto
        {
            Period = fenster.Period,
            Comparison = fenster.Comparison,
            From = fenster.From,
            To = fenster.To,
            Months = fenster.Months,
            PeriodLabel = zeitraum,
            ComparisonLabel = gegen,
            Line = $"{zeitraum} gegen {gegen} · {konten} "
                   + (konten == 1 ? "sichtbares Konto" : "sichtbare Konten"),
            VisibleAccountCount = konten,
            HasComparison = fenster.HasComparison,
            MonthlyExpenseBase = fenster.Months == 0 ? 0m : Math.Round(summe / fenster.Months, 2),
        };
    }

    /// <summary>
    /// Die Ausgaben des Zeitraums mit Kategorie, ohne die ausgeschlossenen.
    /// </summary>
    /// <remarks>
    /// Die eine Zahl, aus der die Monatsbasis wird. Kostentrend und Fixkosten holen sie hier
    /// und rechnen sie nicht jeder für sich — das ist die erste Regel des Handoffs, und sie
    /// fällt sonst genau zwischen diesen beiden Berichten auseinander.
    /// </remarks>
    private async Task<decimal> PeriodExpensesAsync(
        Window fenster, HashSet<int> excluded, CancellationToken ct)
    {
        var saetze = await db.Transactions.AsNoTracking()
            .Where(BookingKinds.Counting)
            .Where(t => t.CategoryId != null
                        && t.BookingDate >= fenster.From
                        && t.BookingDate <= fenster.To)
            .Select(t => new { t.Id, t.Kind, Richtung = t.Category!.Direction, t.Amount })
            .ToListAsync(ct);

        return saetze
            .Where(t => !excluded.Contains(t.Id))
            .Sum(t => Categorization.CostShare(t.Kind, t.Richtung, t.Amount));
    }

    // ── Fixkosten & vertragliche Bindung ───────────────────────────────────────────────────

    /// <summary>
    /// Was fest liegt, gegen das, was frei ist.
    /// </summary>
    /// <remarks>
    /// <para>Die gebundenen Posten kommen aus Darlehen, Verträgen und Policen — aus den
    /// <b>Rohfeldern</b>, nie aus einer Anzeigezeile. Ein Takt ist ein Aufzählungswert und
    /// keine Zeichenkette, aus der man „vierteljährlich“ herauslesen müsste.</para>
    /// <para>Die freie Seite ist ein Restwert: Monatsbasis minus gebunden. Beide Seiten stammen
    /// aus verschiedenen Quellen — die eine aus Verträgen, die andere aus Buchungen — und
    /// müssen darum nicht aufgehen. Wo sie es nicht tun, sagt es die Anmerkung, statt eine
    /// negative Zahl als „frei verfügbar“ auszugeben.</para>
    /// </remarks>
    public async Task<FixedCostsDto> GetFixedCostsAsync(
        FixedCostsRequest request, CancellationToken ct = default)
    {
        var fenster = await ResolveAsync(request.Period, request.Comparison, ct);
        var excluded = request.ExcludedTransactionIds?.ToHashSet() ?? [];

        var basis = await PeriodExpensesAsync(fenster, excluded, ct);
        var range = await RangeAsync(fenster, basis, ct);

        var zeilen = new List<FixedCostRowDto>();

        // Die Kontonamen in einem Zug. Nicht sichtbare Konten stehen nicht darin — ihre
        // Posten fallen damit in dieselbe Gruppe wie die ohne eingetragenes Konto, und der
        // Bericht verrät durch eine Gruppe weniger nicht, dass es dieses Konto gibt.
        var kontonamen = await db.Accounts.AsNoTracking()
            .ToDictionaryAsync(a => a.Id, a => a.ShortName, ct);

        string? Kontoname(int? id)
            => id is { } nummer ? kontonamen.GetValueOrDefault(nummer) : null;

        foreach (var darlehen in await db.Loans.AsNoTracking().OrderBy(l => l.Id).ToListAsync(ct))
        {
            zeilen.Add(new FixedCostRowDto
            {
                Name = darlehen.Name,
                Group = "Finanzierung",
                MonthlyAmount = darlehen.Installment,
                Note = $"{darlehen.Lender} · "
                       + $"{GermanFormat.Percent(darlehen.InterestRatePercent, 2)} · nicht kündbar",
                Binding = FixedCostBinding.Fixed,
                NoticeDue = false,
                AccountId = Kontoname(darlehen.AccountId) is null ? null : darlehen.AccountId,
                AccountName = Kontoname(darlehen.AccountId),
            });
        }

        foreach (var vertrag in await db.Contracts.AsNoTracking().OrderBy(c => c.Id).ToListAsync(ct))
        {
            // Ein beendeter Vertrag ist keine Fixkosten mehr. Er stünde sonst in jedem
            // künftigen Bericht mit seinem alten Monatsbetrag, und die Summe des Berichts
            // liefe der Wirklichkeit davon, ohne dass jemand eine Zahl eingetragen hätte.
            if (!vertrag.IsRunning(clock.Today))
            {
                continue;
            }

            zeilen.Add(new FixedCostRowDto
            {
                Name = vertrag.Name,
                Group = Kostenart(vertrag),
                MonthlyAmount = vertrag.MonthlyAmount,
                Note = $"{AreaLabel(vertrag.Area)} · "
                       + Notice(vertrag.NoticePeriodMonths, "Monat", "Monate", vertrag.NoticeToDate),
                Binding = FixedCostBinding.Cancellable,
                NoticeDue = false,
                AccountId = Kontoname(vertrag.AccountId) is null ? null : vertrag.AccountId,
                AccountName = Kontoname(vertrag.AccountId),
            });
        }

        foreach (var police in await db.Policies.AsNoTracking().OrderBy(p => p.Id).ToListAsync(ct))
        {
            zeilen.Add(new FixedCostRowDto
            {
                Name = police.Name,
                Group = Kostenart(police),
                MonthlyAmount = PaymentIntervals.PerMonth(police.Premium, police.PremiumInterval),

                // Ein kapitalbildender Beitrag fließt ab wie jeder andere, verschwindet aber
                // nicht: er wird Vermögen. Ihn unter „Kündigungsfrist“ zu führen, hieße ihn
                // als Kostenposten auszugeben.
                Note = police.IsCapitalForming
                    ? "kapitalbildend · zählt als Sparen"
                    : "Absicherung · "
                      + Notice(police.NoticePeriodMonths, "Monat", "Monate", police.EndsOn),
                Binding = police.IsCapitalForming
                    ? FixedCostBinding.Saving
                    : FixedCostBinding.Cancellable,
                NoticeDue = police.NoticeReminderOn is { } tag && tag <= clock.Today,
                AccountId = Kontoname(police.AccountId) is null ? null : police.AccountId,
                AccountName = Kontoname(police.AccountId),
            });
        }

        // Posten ohne Beitrag stehen in keiner Zeile. Eine Null in einer Kostenliste ist kein
        // Eintrag, sondern eine Lücke im Bestand — sie wird gezählt, nicht gezeigt.
        var mitBetrag = zeilen.Where(z => z.MonthlyAmount != 0m).ToList();

        var fix = decimal.Round(mitBetrag.Sum(z => z.MonthlyAmount), 2);
        var monatsbasis = range.MonthlyExpenseBase;

        return new FixedCostsDto
        {
            Range = range,
            MonthlyFixed = fix,
            MonthlyFree = decimal.Round(monatsbasis - fix, 2),
            FixedSharePercent = monatsbasis <= 0m
                ? 0m
                : decimal.Round(fix / monatsbasis * 100m, 1),
            Note = Bound(fix, monatsbasis),
            Rows = [.. mitBetrag.OrderByDescending(z => z.MonthlyAmount)],
            Groups = Gruppen(mitBetrag, fix),
            Accounts = NachKonto(mitBetrag, fix),
            WithoutAmountCount = zeilen.Count - mitBetrag.Count,
        };
    }

    /// <summary>
    /// Die Kostenart eines Vertrags.
    /// </summary>
    /// <remarks>
    /// Was gepflegt ist, gilt. Sonst der Bereich — er trifft es in den meisten Fällen, und ein
    /// Bestand, der nach dieser Erweiterung lauter Einzelzeilen zeigte, wäre schlechter als
    /// vorher. Wer „Streaming“ will, trägt es ein; die Ableitung kennt keine Gruppe, die in
    /// keinem Bereich steht.
    /// </remarks>
    private static string Kostenart(Contract vertrag)
        => vertrag.CostGroup is { Length: > 0 } gepflegt
            ? gepflegt.Trim()
            : AreaLabel(vertrag.Area);

    /// <summary>
    /// Die Kostenart einer Police.
    /// </summary>
    /// <remarks>
    /// Ein kapitalbildender Beitrag ist Vorsorge, auch wenn er von der Absicherungsseite kommt:
    /// Er fließt ab und wird Vermögen. Gebäude und Hausrat gehören zum Wohnen, eine
    /// Krankenversicherung zur Gesundheit — alles andere bleibt Absicherung.
    /// </remarks>
    private static string Kostenart(Policy police)
    {
        if (police.CostGroup is { Length: > 0 } gepflegt)
        {
            return gepflegt.Trim();
        }

        if (police.IsCapitalForming)
        {
            return "Vorsorge";
        }

        return police.Kind switch
        {
            PolicyKind.Building or PolicyKind.HouseholdContents => "Wohnen",
            PolicyKind.Health => "Gesundheit",
            PolicyKind.Vehicle => "Mobilität",
            _ => "Absicherung",
        };
    }

    /// <summary>
    /// Die Posten nach Kostenart gebündelt, die schwerste Gruppe zuerst.
    /// </summary>
    /// <remarks>
    /// Der Anteil bezieht sich auf die <em>gebundenen</em> Kosten und nicht auf die Monatsbasis:
    /// Die Gruppen teilen die Fixkosten unter sich auf, und ihre Anteile ergeben hundert
    /// Prozent. Gegen die Monatsbasis gerechnet täten sie es nicht, und ein Kreis, dessen
    /// Stücke nicht aufgehen, ist eine falsche Zeichnung.
    /// </remarks>
    private static List<FixedCostGroupDto> Gruppen(IReadOnlyList<FixedCostRowDto> zeilen, decimal fix)
        => [.. zeilen
            .GroupBy(z => z.Group, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new
            {
                Name = g.First().Group,
                Summe = decimal.Round(g.Sum(z => z.MonthlyAmount), 2),
                Zeilen = g.OrderByDescending(z => z.MonthlyAmount).ToList(),
            })
            .OrderByDescending(g => g.Summe)
            .ThenBy(g => g.Name)
            .Select(g => new FixedCostGroupDto
            {
                Name = g.Name,
                MonthlyAmount = g.Summe,
                SharePercent = fix <= 0m ? 0m : decimal.Round(g.Summe / fix * 100m, 1),
                Rows = g.Zeilen,
            })];

    /// <summary>
    /// Die Posten nach Konto gebündelt, das schwerste Konto zuerst.
    /// </summary>
    /// <remarks>
    /// <para>Die andere Frage an dieselbe Liste: nicht wofür das Geld geht, sondern von wo.
    /// Wie bei den Kostenarten teilen die Konten die gebundenen Kosten unter sich auf, und
    /// ihre Anteile ergeben hundert Prozent.</para>
    /// <para><b>Ohne Konto ist eine eigene Gruppe und steht am Ende</b>, auch wenn sie
    /// schwerer wöge als manches Konto: Sie ist keine Antwort auf die Frage, sondern die
    /// Stelle, an der die Antwort noch fehlt. Sie zu verteilen hieße raten, sie wegzulassen
    /// hieße, dass die Kontosummen nicht mehr die Gesamtsumme ergeben.</para>
    /// </remarks>
    private static List<FixedCostAccountDto> NachKonto(
        IReadOnlyList<FixedCostRowDto> zeilen, decimal fix)
    {
        var gruppen = zeilen
            .GroupBy(z => z.AccountId)
            .Select(g => new FixedCostAccountDto
            {
                AccountId = g.Key,
                Name = g.Key is null
                    ? "Ohne Konto"
                    : g.First().AccountName ?? "Ohne Konto",
                MonthlyAmount = decimal.Round(g.Sum(z => z.MonthlyAmount), 2),
                SharePercent = fix <= 0m
                    ? 0m
                    : decimal.Round(g.Sum(z => z.MonthlyAmount) / fix * 100m, 1),
                Rows = [.. g.OrderByDescending(z => z.MonthlyAmount)],
            })
            .ToList();

        return
        [
            .. gruppen.Where(g => g.AccountId is not null)
                .OrderByDescending(g => g.MonthlyAmount)
                .ThenBy(g => g.Name, StringComparer.CurrentCulture),
            .. gruppen.Where(g => g.AccountId is null),
        ];
    }

    /// <summary>
    /// Die Kündigungsfrist im Klartext.
    /// </summary>
    /// <remarks>
    /// Steht keine Frist im Vertrag, heißt das „unbekannt“ und nicht „null Monate“ — sonst
    /// läse sich eine fehlende Angabe wie eine jederzeitige Kündbarkeit. Ist dann trotzdem ein
    /// Datum hinterlegt, ist es das <em>Vertragsende</em> und keine Frist: „unbekannt zum
    /// 31.12.2027“ wäre ein Satz, der sich selbst widerspricht.
    /// </remarks>
    private static string Notice(int laenge, string einzahl, string mehrzahl, DateOnly? termin)
    {
        if (laenge <= 0)
        {
            return termin is { } ende
                ? $"Kündigungsfrist unbekannt · Ende {GermanFormat.Date(ende)}"
                : "Kündigungsfrist unbekannt";
        }

        var frist = $"Kündigungsfrist {laenge} {(laenge == 1 ? einzahl : mehrzahl)}";

        return termin is { } tag ? $"{frist} zum {GermanFormat.Date(tag)}" : frist;
    }

    /// <summary>
    /// Der Bereich eines Vertrags im Klartext.
    /// </summary>
    private static string AreaLabel(DocumentArea area) => DocumentAreaNames.Label(area);

    private static string Bound(decimal fix, decimal basis)
    {
        const string kern = "Gebunden = erst nach der Kündigungsfrist veränderbar · "
                            + "Fristen aus den Verträgen";

        if (basis <= 0m)
        {
            return kern + " · keine Ausgaben gebucht, kein Anteil zu rechnen";
        }

        return fix <= basis
            ? kern
            : kern + " · gebunden übersteigt gebucht: aus Verträgen, nicht aus dem Auszug";
    }

    // ── Haushaltskonto ─────────────────────────────────────────────────────────────────────

    /// <summary>So viele Ausgabenkategorien nennt der Bericht einzeln.</summary>
    private const int NamedSpendRows = 12;

    /// <summary>
    /// Wer bringt was auf das Gemeinschaftskonto ein, und wofür geht es wieder ab.
    /// </summary>
    /// <remarks>
    /// <para><b>Die Zuordnung wird nicht hier gerechnet.</b> Wessen Beitrag ein Zufluss ist,
    /// entscheidet <see cref="ParticipationService.ContributionsAsync"/> — dieselbe Stelle, aus
    /// der der Monatsvergleich am Konto liest. Zwei Fassungen derselben Regel wären zwei
    /// Antworten auf eine Frage.</para>
    /// <para><b>Drei Größen mit drei Namen.</b> Eingebracht ist gemessen: zugeordnete Zuflüsse
    /// im Zeitraum. Abgeflossen ist gemessen: was das Konto verlassen hat. Gebunden ist
    /// fortgeschrieben: was Verträge, Policen und Darlehen dieses Kontos je Monat ausweisen.
    /// Die letzte kommt aus dem Bestand und nicht aus dem Auszug; sie darf von den ersten
    /// beiden abweichen, und keine darf den Namen einer anderen tragen.</para>
    /// <para><b>Die Lücken gehören dazu.</b> Ein Zufluss ohne Person und eine Buchung ohne
    /// Kategorie stehen mit Anzahl und Betrag daneben. Ohne sie läse sich eine halb gepflegte
    /// Zuordnung wie ein Befund über zwei Menschen.</para>
    /// </remarks>
    public async Task<JointReportDto> GetJointReportAsync(
        JointReportRequest request, CancellationToken ct = default)
    {
        var fenster = await ResolveAsync(request.Period, request.Comparison, ct);

        var konten = await db.Accounts.AsNoTracking()
            .Where(a => a.IsJointAccount)
            .Include(a => a.Shares).ThenInclude(s => s.User)
            .OrderBy(a => a.Name)
            .ToListAsync(ct);

        var auswahl = konten.Select(k => new JointChoiceDto(k.Id, k.ShortName)).ToList();

        // Das gewählte Konto, sonst das erste. Eine Id, die es nicht (mehr) gibt, führt nicht
        // auf einen leeren Bericht, sondern auf das erste Konto — ein gespeicherter Link soll
        // nicht dadurch unbrauchbar werden, dass sich eine Freigabe geändert hat.
        var konto = konten.FirstOrDefault(k => k.Id == request.AccountId) ?? konten.FirstOrDefault();

        if (konto is null)
        {
            return new JointReportDto
            {
                Range = await RangeAsync(fenster, 0m, ct),
                Choices = auswahl,
                Contributions = [],
                ContributionTotal = 0m,
                UnassignedInflow = 0m,
                UnassignedInflowCount = 0,
                Spending = [],
                SpendingTotal = 0m,
                MonthlyFixed = 0m,
                FixedCount = 0,
                UncategorisedCount = 0,
                UncategorisedAmount = 0m,
            };
        }

        // Das Fenster ist links einschließlich und rechts ausschließlich — so erwartet es
        // ContributionsAsync, und so fällt der letzte Tag nicht heraus.
        var bisAusschliesslich = fenster.To.AddDays(1);

        var beitraege = await participation.ContributionsAsync(
            [konto.Id], fenster.From, bisAusschliesslich, ct);

        // Alles, was im Zeitraum auf dem Konto ankam — die Bezugsgröße für die Lücke.
        var zufluss = await db.Transactions.AsNoTracking()
            .Where(t => t.AccountId == konto.Id
                        && t.Amount > 0
                        && t.BookingDate >= fenster.From
                        && t.BookingDate <= fenster.To)
            .Select(t => t.Amount)
            .ToListAsync(ct);

        var zugeordnet = beitraege.Sum(b => b.Amount);

        var zeilen = konto.Shares
            .Select(anteil => new Beitragszeile(
                anteil.UserId,
                anteil.User?.Name ?? "Unbekannt",
                anteil.MonthlyTarget,
                beitraege.Where(b => b.UserId == anteil.UserId).Sum(b => b.Amount),
                beitraege.Count(b => b.UserId == anteil.UserId)))
            .ToList();

        // Wer eingezahlt hat, ohne am Konto als Beteiligter geführt zu sein, fiele sonst aus
        // der Liste — und seine Summe hübe die Anteile der übrigen fälschlich an.
        var ausserhalb = beitraege
            .Select(b => b.UserId)
            .Distinct()
            .Where(id => konto.Shares.All(s => s.UserId != id))
            .ToList();

        if (ausserhalb.Count > 0)
        {
            var namen = await db.Users
                .Where(u => ausserhalb.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.Name, ct);

            zeilen.AddRange(ausserhalb.Select(wer => new Beitragszeile(
                wer,
                namen.GetValueOrDefault(wer, "Unbekannt"),
                null,
                beitraege.Where(b => b.UserId == wer).Sum(b => b.Amount),
                beitraege.Count(b => b.UserId == wer))));
        }

        // ── Wofür es abgeht ────────────────────────────────────────────────────────────────

        var abgang = await db.Transactions.AsNoTracking()
            .Where(t => t.AccountId == konto.Id
                        && t.Amount < 0
                        && t.BookingDate >= fenster.From
                        && t.BookingDate <= fenster.To)
            .Select(t => new
            {
                t.Amount,
                t.CategoryId,
                Kategorie = t.Category!.Name,

                // Nullbar, und das ist nicht Zierde: Eine Buchung ohne Kategorie hat keine
                // Richtung, und EF Core bricht beim Materialisieren ab, wenn es null in ein
                // nicht nullbares Enum legen soll.
                Richtung = (CategoryDirection?)t.Category!.Direction,
            })
            .ToListAsync(ct);

        // Derselbe Name darf bei Ausgaben und Einnahmen stehen — das ist Absicht und im
        // echten Bestand der Normalfall. Hier landen beide in derselben Liste, und zwei
        // gleich benannte Zeilen mit verschiedenen Beträgen sehen aus wie ein Fehler. Die
        // Richtung steht deshalb dabei, aber nur dort, wo sie etwas unterscheidet.
        var doppelt = abgang
            .Where(a => a.CategoryId is not null)
            .GroupBy(a => a.Kategorie, StringComparer.CurrentCultureIgnoreCase)
            .Where(g => g.Select(a => a.CategoryId).Distinct().Count() > 1)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.CurrentCultureIgnoreCase);

        var abgangSumme = Math.Abs(abgang.Sum(a => a.Amount));

        decimal Anteil(decimal betrag)
            => abgangSumme <= 0m ? 0m : decimal.Round(betrag / abgangSumme * 100m, 1);

        // Durch die gelaufenen Monate, nicht durch die nominellen — dieselbe Zahl, mit der
        // der Kostentrend seine Monatsbasis rechnet.
        var monate = Math.Max(1, fenster.Months);

        decimal JeMonat(decimal betrag) => decimal.Round(betrag / monate, 2);

        var nachKategorie = abgang
            .GroupBy(a => a.CategoryId)
            .Select(g => new JointSpendDto
            {
                CategoryId = g.Key,
                Name = g.Key is null
                    ? "Ohne Kategorie"
                    : doppelt.Contains(g.First().Kategorie)
                        ? $"{g.First().Kategorie} ({(g.First().Richtung == CategoryDirection.Income
                            ? "Einnahmekategorie" : "Ausgabenkategorie")})"
                        : g.First().Kategorie,
                Amount = decimal.Round(Math.Abs(g.Sum(a => a.Amount)), 2),
                SharePercent = Anteil(Math.Abs(g.Sum(a => a.Amount))),
                PerMonth = JeMonat(Math.Abs(g.Sum(a => a.Amount))),
                Count = g.Count(),
            })
            .ToList();

        var benannt = nachKategorie
            .Where(z => z.CategoryId is not null)
            .OrderByDescending(z => z.Amount)
            .ToList();

        var ausgaben = new List<JointSpendDto>();
        ausgaben.AddRange(benannt.Take(NamedSpendRows));

        // Was nicht mehr einzeln passt, wird zusammengefasst und nicht weggelassen: sonst
        // ergäben die Zeilen nicht mehr die Summe darunter.
        var rest = benannt.Skip(NamedSpendRows).ToList();

        if (rest.Count > 0)
        {
            ausgaben.Add(new JointSpendDto
            {
                CategoryId = null,
                Name = $"{rest.Count} weitere Kategorien",
                Amount = decimal.Round(rest.Sum(z => z.Amount), 2),
                SharePercent = Anteil(rest.Sum(z => z.Amount)),
                PerMonth = JeMonat(rest.Sum(z => z.Amount)),
                Count = rest.Sum(z => z.Count),
            });
        }

        // „Ohne Kategorie“ immer zuletzt, wie schwer sie auch wiegt: Sie ist keine Antwort auf
        // die Frage, wofür das Geld geht, sondern die Stelle, an der die Antwort fehlt.
        ausgaben.AddRange(nachKategorie.Where(z => z.CategoryId is null));

        // ── Was gebunden ist ───────────────────────────────────────────────────────────────

        // Aus derselben Rechnung wie der Fixkostenbericht und nicht aus einer zweiten: sonst
        // stünden in einem Bereich zwei Zahlen für dieselbe Größe.
        var fix = await GetFixedCostsAsync(
            new FixedCostsRequest(request.Period, request.Comparison), ct);

        var amKonto = fix.Accounts.FirstOrDefault(k => k.AccountId == konto.Id);

        // ── Was noch keine Kategorie hat ───────────────────────────────────────────────────

        // Umbuchungen und Einlagen tragen zu Recht keine — sie sind keine Lücke.
        var offen = await db.Transactions.AsNoTracking()
            .Where(BookingKinds.Counting)
            .Where(t => t.AccountId == konto.Id
                        && t.CategoryId == null
                        && t.BookingDate >= fenster.From
                        && t.BookingDate <= fenster.To)
            .Select(t => t.Amount)
            .ToListAsync(ct);

        return new JointReportDto
        {
            Range = await RangeAsync(fenster, abgangSumme, ct),
            Choices = auswahl,
            AccountId = konto.Id,
            AccountName = konto.ShortName,

            Contributions =
            [
                .. zeilen
                    .OrderByDescending(z => z.Summe)
                    .ThenBy(z => z.Name, StringComparer.CurrentCulture)
                    .Select(z => new JointContributionDto
                    {
                        UserId = z.UserId,
                        Name = z.Name,
                        Amount = decimal.Round(z.Summe, 2),
                        SharePercent = zugeordnet <= 0m
                            ? 0m
                            : decimal.Round(z.Summe / zugeordnet * 100m, 1),
                        MonthlyTarget = z.Soll,
                        Count = z.Anzahl,
                        IsSelf = z.UserId == current.UserId,
                    }),
            ],

            ContributionTotal = decimal.Round(zugeordnet, 2),
            UnassignedInflow = decimal.Round(zufluss.Sum() - zugeordnet, 2),
            UnassignedInflowCount = zufluss.Count - beitraege.Count,

            Spending = ausgaben,
            SpendingTotal = decimal.Round(abgangSumme, 2),

            MonthlyFixed = amKonto?.MonthlyAmount ?? 0m,
            FixedCount = amKonto?.Rows.Count ?? 0,

            UncategorisedCount = offen.Count,
            UncategorisedAmount = decimal.Round(offen.Sum(Math.Abs), 2),
        };
    }

    /// <summary>Eine Person mit dem, was sie im Zeitraum eingebracht hat.</summary>
    private sealed record Beitragszeile(
        int UserId, string Name, decimal? Soll, decimal Summe, int Anzahl);

    // ── Objekt & Beteiligung ───────────────────────────────────────────────────────────────

    /// <summary>So viele nicht objektbezogene Kategorien nennt der Ausschlussblock.</summary>
    private const int NamedExclusions = 6;

    /// <summary>
    /// Was das Objekt kostet, was davon objektbezogen ist und wer wie viel getragen hat —
    /// Handoff „Gemeinsame Immobilie“, 3.5.
    /// </summary>
    /// <remarks>
    /// <para><b>Zwei Kostenzahlen mit zwei Namen.</b> „Angefallen“ ist <em>gemessen</em>: Summe
    /// der Buchungen auf objektbezogene Kategorien im laufenden Jahr. „Aufs Jahr“ ist
    /// <em>fortgeschrieben</em>: Darlehen, Verträge, Policen und Rücklage aus dem Bestand. Sie
    /// müssen nicht übereinstimmen — die eine kommt aus dem Kontoauszug, die andere aus den
    /// Verträgen —, und keine darf den Namen der anderen tragen.</para>
    /// <para><b>Die Beteiligung wird nicht nachgerechnet.</b> Anteile, Eingebrachtes und
    /// Ausgleich kommen aus <see cref="ParticipationService"/>, der einzigen Stelle, die sie
    /// rechnet. Der Handoff hat sieben Runden gebraucht, um genau das durchzusetzen.</para>
    /// </remarks>
    public async Task<PropertyReportDto?> GetPropertyReportAsync(
        int? propertyId, CancellationToken ct = default)
    {
        var objekte = await db.Properties.AsNoTracking()
            .OrderBy(p => p.Id)
            .Select(p => new PropertyChoiceDto { Id = p.Id, Name = p.Name })
            .ToListAsync(ct);

        if (objekte.Count == 0)
        {
            return null;
        }

        // Eine unbekannte Kennung fällt auf das erste Objekt zurück statt auf einen Fehler: der
        // Bericht wird auch aus Adressen geöffnet, die aus einer älteren Sitzung stammen.
        var id = propertyId is { } gewaehlt && objekte.Any(o => o.Id == gewaehlt)
            ? gewaehlt
            : objekte[0].Id;

        var objekt = await db.Properties.AsNoTracking()
            .Include(p => p.Loan)
            .Include(p => p.Contracts)
            .FirstAsync(p => p.Id == id, ct);

        var (posten, darlehen) = await CostRowsAsync(objekt, ct);

        var jahr = decimal.Round(posten.Sum(p => p.YearAmount), 2);
        var monat = decimal.Round(jahr / 12m, 2);

        var zeilen = posten
            .Select(p => p with
            {
                SharePercent = jahr <= 0m ? 0 : (int)decimal.Round(p.YearAmount / jahr * 100m),
            })
            .ToList();

        var (angefallen, buchungen, angefallenZeilen) = await IncurredAsync(ct);
        var monatsAnfang = new DateOnly(clock.Today.Year, clock.Today.Month, 1);

        // Der Abfluss kommt aus derselben Rechnung wie der Kontoschirm — nicht aus einer zweiten.
        var gemeinschaft = await participation.JointAccountsAsync(clock.Today, ct);
        var ausschluss = await ExclusionsAsync(ct);

        return new PropertyReportDto
        {
            PropertyId = objekt.Id,
            Name = objekt.Name,
            Address = objekt.Address,
            Properties = objekte,

            Items = zeilen,
            YearTotal = jahr,
            MonthlyTotal = monat,
            SharePercentSum = zeilen.Sum(z => z.SharePercent),
            Loan = darlehen,

            Incurred = angefallen,
            IncurredMonths = clock.Today.Month,
            IncurredFrom = new DateOnly(clock.Today.Year, 1, 1),
            IncurredTo = clock.Today,
            IncurredBookings = buchungen,
            IncurredItems = angefallenZeilen,
            IncurredCoversHousehold = objekte.Count > 1,

            LivingArea = objekt.LivingArea,
            PerSquareMetre = objekt.LivingArea is { } flaeche && flaeche > 0m
                ? decimal.Round(monat / flaeche, 2)
                : null,
            MonthlyReserve = objekt.MonthlyReserve,

            Outflow = gemeinschaft.Count == 0 ? null : gemeinschaft.Sum(k => k.Outflow),
            OutflowPropertyRelated = gemeinschaft.Count == 0
                ? null
                : gemeinschaft.Sum(k => k.OutflowPropertyRelated),
            OutflowMonth = monatsAnfang,

            Excluded = ausschluss.Genannt,
            ExcludedMore = ausschluss.Weitere,

            Participation = await participation.ForPropertyAsync(objekt.Id, ct),
        };
    }

    /// <summary>
    /// Die Posten der Objektkosten, auf das Jahr gerechnet.
    /// </summary>
    /// <remarks>
    /// <para>Aus dem Bestand, nicht aus Buchungen: Darlehen, die objektbezogenen Verträge des
    /// Objekts, Gebäude- und Hausratversicherung und die Rücklage.</para>
    /// <para>Die Rate wird geteilt. Zins ist Aufwand, <b>Tilgung baut Vermögen auf</b> — sie
    /// steht als eigener Posten mit eigener Art, weil sie sonst als Kosten gelesen würde.</para>
    /// </remarks>
    private async Task<(List<PropertyCostRowDto> Rows, PropertyLoanSplitDto? Loan)> CostRowsAsync(
        Property objekt, CancellationToken ct)
    {
        var zeilen = new List<PropertyCostRowDto>();
        PropertyLoanSplitDto? split = null;

        if (objekt.Loan is { Installment: > 0m } kredit)
        {
            // Aus dem Tilgungsplan, nicht aus einer Faustregel: der Zinsanteil fällt mit der
            // Restschuld, und damit ist er im nächsten Jahr ein anderer.
            var plan = LoanService.BuildSchedule(
                kredit.RemainingDebt, kredit.InterestRatePercent, kredit.Installment,
                kredit.NextPaymentDate, 12);

            var zins = decimal.Round(plan.Sum(p => p.Interest), 2);
            var tilgung = decimal.Round(plan.Sum(p => p.Principal), 2);

            split = new PropertyLoanSplitDto
            {
                Name = kredit.Name,
                YearInstalment = decimal.Round(zins + tilgung, 2),
                YearInterest = zins,
                YearPrincipal = tilgung,
                MonthlyInstalment = kredit.Installment,
                MonthlyPrincipal = plan.Count == 0
                    ? 0m
                    : decimal.Round(tilgung / plan.Count, 2),
            };

            var quelle = $"{kredit.Lender} · {GermanFormat.Percent(kredit.InterestRatePercent, 2)}";

            zeilen.Add(new PropertyCostRowDto
            {
                Label = "Darlehen — Zins",
                Source = quelle,
                Kind = PropertyCostKind.Expense,
                YearAmount = zins,
                SharePercent = 0,
            });

            zeilen.Add(new PropertyCostRowDto
            {
                Label = "Darlehen — Tilgung",
                Source = quelle,
                Kind = PropertyCostKind.Equity,
                YearAmount = tilgung,
                SharePercent = 0,
            });
        }

        // Nur die objektbezogenen: der Internetanschluss hängt am Haus und zieht doch mit den
        // Leuten um — Handoff 3.4.
        foreach (var vertrag in objekt.Contracts
                     .Where(c => c.PropertyRelated && c.MonthlyAmount != 0m)
                     .OrderByDescending(c => c.MonthlyAmount))
        {
            zeilen.Add(new PropertyCostRowDto
            {
                Label = vertrag.Name,
                Source = vertrag.Provider,
                Kind = PropertyCostKind.Expense,
                YearAmount = decimal.Round(vertrag.YearAmount, 2),
                SharePercent = 0,
            });
        }

        // Nach Art, nicht nach Namen: wer seine Police „Haus“ nennt, soll sie behalten.
        var policen = await db.Policies.AsNoTracking()
            .Where(p => p.Kind == PolicyKind.Building || p.Kind == PolicyKind.HouseholdContents)
            .OrderBy(p => p.Name)
            .ToListAsync(ct);

        foreach (var police in policen.Where(p => p.Premium != 0m))
        {
            zeilen.Add(new PropertyCostRowDto
            {
                Label = police.Name,

                // Die Einschränkung steht in der Zeile und nicht in einer Fußnote: eine Police
                // hängt an keinem Objekt, und bei zwei Häusern zählte sie sonst stillschweigend
                // bei beiden.
                Source = $"{police.Provider} · keinem Objekt zugeordnet",
                Kind = PropertyCostKind.Expense,
                YearAmount = decimal.Round(PaymentIntervals.PerYear(police.Premium, police.PremiumInterval), 2),
                SharePercent = 0,
            });
        }

        if (objekt.MonthlyReserve is { } ruecklage && ruecklage > 0m)
        {
            zeilen.Add(new PropertyCostRowDto
            {
                Label = "Instandhaltung (Rücklage)",
                Source = "am Objekt hinterlegt · verlässt das Konto nicht",
                Kind = PropertyCostKind.Expense,
                YearAmount = decimal.Round(ruecklage * 12m, 2),
                SharePercent = 0,
            });
        }

        return (zeilen, split);
    }

    /// <summary>
    /// Was im laufenden Jahr auf objektbezogene Kategorien gebucht wurde.
    /// </summary>
    /// <remarks>
    /// Gemessen, nicht fortgeschrieben. Umbuchungen und Einlagen zählen nicht mit — sie
    /// verbrauchen nichts. Eine Rückzahlung auf dieselbe Kategorie mindert den Betrag, weil sie
    /// die Kosten wirklich mindert.
    /// </remarks>
    /// <summary>
    /// Was im laufenden Jahr wirklich angefallen ist — Summe und Herkunft je Kategorie.
    /// </summary>
    /// <remarks>
    /// <para><b>Summe und Zeilen aus einem Lauf.</b> Zwei Abfragen über dieselbe Menge wären
    /// zwei Gelegenheiten, sie verschieden zu filtern — und die Summe stünde dann über Zeilen,
    /// die sie nicht ergeben.</para>
    /// <para><b>Die Zahl gilt dem Haushalt, nicht dem einzelnen Objekt.</b> Das Kennzeichen
    /// <em>objektbezogen</em> sitzt an der <see cref="Category">Kategorie</see>, und eine
    /// Kategorie gehört keinem Objekt: „Handwerker“ ist Handwerker, gleich an welchem Haus.
    /// Eine Buchung trägt zwar <c>PropertyId</c>, aber nur als Einlage für die
    /// Beteiligungsrechnung — im echten Bestand keine einzige von Hunderten.
    /// </para>
    /// <para>Deshalb wird hier <b>nicht</b> nach Objekt gefiltert, obwohl die Kennung vorliegt.
    /// Ein Filter, der auf einem Feld fußt, das niemand füllt, lieferte bei zwei Objekten zwei
    /// leere Zahlen statt einer richtigen. Stattdessen sagt <paramref name="mehrereObjekte"/>
    /// dem Schirm, dass er die Zahl nicht dem gewählten Objekt zuschreiben darf — eine Zahl,
    /// die über ihre Reichweite schweigt, wird als die engere gelesen.</para>
    /// <para>Zu schließen wäre das nur mit einer Zuordnung an der Buchung selbst, und die
    /// entstünde nicht beim Rechnen, sondern beim Einordnen.</para>
    /// </remarks>
    private async Task<(decimal Amount, int Count, List<PropertyIncurredRowDto> Rows)>
        IncurredAsync(CancellationToken ct)
    {
        var von = new DateOnly(clock.Today.Year, 1, 1);

        var saetze = await db.Transactions.AsNoTracking()
            .Where(BookingKinds.Counting)
            .Where(t => t.Category != null
                        && t.Category.PropertyRelated
                        && t.BookingDate >= von
                        && t.BookingDate <= clock.Today)
            .Select(t => new { Name = t.Category!.Name, t.Amount })
            .ToListAsync(ct);

        var zeilen = saetze
            .GroupBy(s => s.Name, StringComparer.Ordinal)
            .Select(g => new PropertyIncurredRowDto
            {
                Name = g.Key,
                YearAmount = decimal.Round(-g.Sum(s => s.Amount), 2),
                Bookings = g.Count(),
            })
            .OrderByDescending(z => z.YearAmount)
            .ThenBy(z => z.Name, StringComparer.Ordinal)
            .ToList();

        return (decimal.Round(-saetze.Sum(s => s.Amount), 2), saetze.Count, zeilen);
    }

    /// <summary>
    /// Was bewusst nicht zu den Objektkosten zählt.
    /// </summary>
    /// <remarks>
    /// Die Ausgabenkategorien <em>ohne</em> Kennzeichen, die im laufenden Jahr Buchungen tragen —
    /// gezählt, nicht aufgezählt. Eine feste Liste („Lebensmittel, Freizeit, Mobilität“) nennte
    /// womöglich Posten, die es in diesem Haushalt nicht gibt, und verschwiege die, die es gibt.
    /// </remarks>
    private async Task<(List<PropertyExcludedDto> Genannt, int Weitere)> ExclusionsAsync(
        CancellationToken ct)
    {
        var von = new DateOnly(clock.Today.Year, 1, 1);

        var roh = await db.Transactions.AsNoTracking()
            .Where(BookingKinds.Counting)
            .Where(t => t.Category != null
                        && !t.Category.PropertyRelated
                        && t.BookingDate >= von
                        && t.BookingDate <= clock.Today)
            .Select(t => new
            {
                CategoryId = t.CategoryId!.Value,
                t.Category!.Name,
                t.Kind,
                Richtung = t.Category.Direction,
                t.Amount,
            })
            .ToListAsync(ct);

        // Nach Kennung, nicht nach Namen. Zwei Kategorien dürfen gleich heißen — eine für
        // Zuflüsse, eine für Abflüsse —, und eine Gruppierung über den Namen schiebt deren
        // Geld in eine Zeile zusammen. Die Zahl sähe plausibel aus und wäre von keiner der
        // beiden Kategorien. Wo der Name wirklich doppelt vorkommt, sagt die Zeile dazu,
        // welche gemeint ist; dieselbe Form wie im Bericht über das Gemeinschaftskonto.
        var doppelt = roh
            .GroupBy(z => z.Name, StringComparer.CurrentCultureIgnoreCase)
            .Where(g => g.Select(z => z.CategoryId).Distinct().Count() > 1)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.CurrentCultureIgnoreCase);

        var sortiert = roh
            .GroupBy(z => z.CategoryId)
            .Select(g => new PropertyExcludedDto
            {
                Name = doppelt.Contains(g.First().Name)
                    ? $"{g.First().Name} ({(g.First().Richtung == CategoryDirection.Income
                        ? "Einnahmekategorie" : "Ausgabenkategorie")})"
                    : g.First().Name,
                YearAmount = decimal.Round(
                    g.Sum(z => Categorization.CostShare(z.Kind, z.Richtung, z.Amount)), 2),
            })
            .Where(z => z.YearAmount > 0m)
            .OrderByDescending(z => z.YearAmount)
            .ToList();

        return (
            [.. sortiert.Take(NamedExclusions)],
            Math.Max(0, sortiert.Count - NamedExclusions));
    }

    // ── Depot: Gewinn und Verlust ──────────────────────────────────────────────────────────

    /// <summary>
    /// Gewinn und Verlust eines Depots — unrealisiert, ohne Steuern und Gebühren.
    /// </summary>
    /// <remarks>
    /// Ohne Depot im Bestand gibt es <c>null</c> und keine leere Hülle mit Nullwerten: „0 €
    /// Gewinn“ ist eine Aussage über ein Depot, und es gibt keines.
    /// </remarks>
    public async Task<PortfolioGainDto?> GetPortfolioGainAsync(
        int? depotId = null, CancellationToken ct = default)
    {
        var depots = await db.Depots.AsNoTracking()
            .OrderBy(d => d.Id)
            .Select(d => new DepotChoiceDto(d.Id, d.Name))
            .ToListAsync(ct);

        if (depots.Count == 0)
        {
            return null;
        }

        var gewaehlt = depots.FirstOrDefault(d => d.Id == depotId) ?? depots[0];

        // Vom Depotdienst: derselbe Bestand wie im Depot-Screen und in der Bestandsliste.
        var bestand = await portfolio.GetHoldingsAsync(gewaehlt.Id, ct);

        // Ungerundet gerechnet, gerundet erst beim Anzeigen. Vorher rundete jede Zeile für
        // sich, und der Hero wich um einen Euro von der einzigen Position darunter ab.
        var zeilen = bestand.Positions
            .OrderBy(p => p.Name)
            .Select(p => new PortfolioGainRowDto
            {
                Name = p.Name,
                Isin = p.Isin,
                Quantity = p.Quantity,
                CostPerUnit = p.Quantity == 0m ? null : p.CostBasis / p.Quantity,
                Price = p.Price,
                Value = p.Value,
                Gain = p.Value - p.CostBasis,
                GainPercent = Change(p.Value, p.CostBasis),
            })
            .ToList();

        var einstand = bestand.Cost;
        var wertJetzt = bestand.Value;

        return new PortfolioGainDto
        {
            Depots = depots,
            DepotId = gewaehlt.Id,
            DepotName = gewaehlt.Name,
            CostBasis = einstand,
            CurrentValue = wertJetzt,
            Gain = wertJetzt - einstand,
            GainPercent = Change(wertJetzt, einstand),

            // Stammt der Kurs aus der letzten Ausführung, ist es deren Zeitpunkt — belegbar,
            // aber kein Live-Kurs.
            PricesAsOf = bestand.Positions.Count == 0 ? null : bestand.PricedAt,
            Positions = zeilen,
        };
    }

    // ── Gespeicherte Ansichten ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Die Ansichten des angemeldeten Benutzers.
    /// </summary>
    /// <remarks>
    /// <para>Nur seine eigenen: ein Ausschluss ist eine persönliche Entscheidung, und die
    /// ausgeschlossenen Buchungen können auf Konten liegen, die ein anderes Mitglied gar nicht
    /// sieht. Eine geteilte Ansicht würde dort anders rechnen als hier.</para>
    /// <para>Seit 08.12.2026 sagt das Modell dasselbe: Der Abfragefilter gibt nur die eigenen
    /// Ansichten heraus. Die Bedingung hier bleibt trotzdem stehen — sie liest sich am Ort, und
    /// zwei Schlösser an einer Tür sind kein Fehler.</para>
    /// </remarks>
    public async Task<IReadOnlyList<ReportViewDto>> GetViewsAsync(CancellationToken ct = default)
        => [.. (await db.ReportViews.AsNoTracking()
                .Where(v => v.OwnerUserId == (current.UserId ?? 0))
                .OrderBy(v => v.Id)
                .ToListAsync(ct))
            .Select(Map)];

    public async Task<ReportViewDto> SaveViewAsync(
        SaveReportViewRequest request, CancellationToken ct = default)
    {
        var name = string.IsNullOrWhiteSpace(request.Name)
            ? DescribeView(request)
            : request.Name.Trim();

        if (name.Length > 80)
        {
            name = name[..80];
        }

        var besteht = await db.ReportViews
            .AnyAsync(v => v.OwnerUserId == (current.UserId ?? 0) && v.Name == name, ct);

        if (besteht)
        {
            throw new RuleViolationException($"Eine Ansicht „{name}“ gibt es schon.");
        }

        var ansicht = new ReportView
        {
            OwnerUserId = current.UserId ?? 0,
            Name = name,
            Report = request.Report,
            Period = request.Period,
            Comparison = request.Comparison,
            Sort = request.Sort,
            DepotId = request.DepotId,
            ExcludedTransactionIds = [.. request.ExcludedTransactionIds ?? []],
            CreatedAt = clock.Now,
        };

        db.ReportViews.Add(ansicht);
        await db.SaveChangesAsync(ct);

        return Map(ansicht);
    }

    /// <summary>Löscht eine eigene Ansicht. Eine fremde findet die Abfrage gar nicht erst.</summary>
    public async Task<bool> DeleteViewAsync(int id, CancellationToken ct = default)
    {
        var ansicht = await db.ReportViews
            .FirstOrDefaultAsync(v => v.Id == id && v.OwnerUserId == (current.UserId ?? 0), ct);

        if (ansicht is null)
        {
            return false;
        }

        db.ReportViews.Remove(ansicht);
        await db.SaveChangesAsync(ct);

        return true;
    }

    /// <summary>
    /// Benennt eine Ansicht nach dem, was sie einstellt.
    /// </summary>
    /// <remarks>
    /// „Kostentrend · Monat / Vorjahr“ sagt beim Wiedersehen, was der Chip tut. Eine laufende
    /// Nummer wäre kürzer und nützte niemandem.
    /// </remarks>
    private static string DescribeView(SaveReportViewRequest request)
    {
        var bericht = request.Report switch
        {
            ReportKind.FixedCosts => "Fixkosten",
            ReportKind.PortfolioGainLoss => "Depot G/V",
            ReportKind.DataQuality => "Datenqualität",
            ReportKind.HealthBalance => "PKV-Bilanz",
            ReportKind.TaxYear => "Steuerjahr",
            ReportKind.PropertyParticipation => "Objekt & Beteiligung",
            _ => "Kostentrend",
        };

        // Die Datenqualität kennt weder Zeitraum noch Vergleich — sie beide anzuhängen wäre
        // ein Name, der mehr verspricht, als die Ansicht einstellt.
        if (request.Report == ReportKind.DataQuality)
        {
            return bericht;
        }

        // Depot-G/V, PKV-Bilanz, Steuerjahr und Objekt & Beteiligung ebenso: das eine hängt am
        // Depot, die anderen am Kalenderjahr. Zeitraum und Vergleich der übrigen Berichte gelten
        // für sie nicht — angehängt behaupteten sie eine Einstellung, die es dort nicht gibt.
        if (request.Report is ReportKind.PortfolioGainLoss or ReportKind.HealthBalance
            or ReportKind.TaxYear or ReportKind.PropertyParticipation)
        {
            return bericht;
        }

        var zeitraum = request.Period switch
        {
            PeriodScope.Quarter => "Quartal",
            PeriodScope.Year => "Jahr",
            _ => "Monat",
        };

        var vergleich = request.Comparison switch
        {
            ComparisonBasis.PreviousPeriod => "Vorperiode",
            ComparisonBasis.TwelveMonthAverage => "Ø 12 Monate",
            _ => "Vorjahr",
        };

        return $"{bericht} · {zeitraum} / {vergleich}";
    }

    private static ReportViewDto Map(ReportView v) => new()
    {
        Id = v.Id,
        Name = v.Name,
        Report = v.Report,
        Period = v.Period,
        Comparison = v.Comparison,
        Sort = v.Sort,
        DepotId = v.DepotId,
        ExcludedTransactionIds = v.ExcludedTransactionIds,
    };

    // ── Datenqualität ──────────────────────────────────────────────────────────────────────

    /// <summary>Ab wann ein Kontostand als nicht mehr frisch gilt.</summary>
    private static readonly TimeSpan StaleAfter = TimeSpan.FromDays(3);

    /// <summary>
    /// Die Lücken, die jede Auswertung darüber verzerren.
    /// </summary>
    /// <remarks>
    /// Jede Zeile nennt eine Folge und ein Ziel. Eine Zahl ohne beides ist ein Vorwurf: sie
    /// sagt, dass etwas fehlt, aber nicht, was es anrichtet und wo man es abstellt.
    /// </remarks>
    public async Task<DataQualityDto> GetDataQualityAsync(CancellationToken ct = default)
    {
        var stichtag = clock.Today.AddDays(-(int)StaleAfter.TotalDays);

        // Umbuchungen tragen zu Recht keine Kategorie — sie sind keine Lücke.
        var ohneKategorie = await db.Transactions
            .Where(BookingKinds.Counting)
            .CountAsync(t => t.CategoryId == null, ct);

        // „Ohne Datei“ heißt: der gespeicherte Pfad zeigt ins Leere. Das weiß nur, wer gegen
        // die Platte prüft — in der Tabelle steht ein Pfad, und er sieht immer gleich aus.
        var ohneDatei = (await documents.GetPageAsync(ct: ct)).MissingFileCount;

        var belegt = await db.DocumentLinks
            .Select(l => new { l.TargetType, l.TargetId })
            .Distinct()
            .ToListAsync(ct);

        var vertraege = belegt.Where(l => l.TargetType == LinkTargetType.Contract)
            .Select(l => l.TargetId).ToHashSet();
        var policen = belegt.Where(l => l.TargetType == LinkTargetType.Policy)
            .Select(l => l.TargetId).ToHashSet();

        var vertraegeOhneBeleg = await db.Contracts
            .CountAsync(c => !vertraege.Contains(c.Id), ct);
        var policenOhneBeleg = await db.Policies
            .CountAsync(p => !policen.Contains(p.Id), ct);

        var policenOhneBeitrag = await db.Policies.CountAsync(p => p.Premium == 0m, ct);

        var alteStaende = await db.Accounts.CountAsync(a => a.BalanceAsOf < stichtag, ct);

        // Die Beschriftung richtet sich nach der Zahl daneben. „1 Dokumente ohne Datei“ ist
        // ein Zahlwort, das seinem eigenen Substantiv widerspricht.
        static DataQualityRowDto Gap(
            int anzahl, string einzahl, string mehrzahl, string folge, string tat, string ziel)
            => new(anzahl, anzahl == 1 ? einzahl : mehrzahl, folge, tat, ziel);

        List<DataQualityRowDto> zeilen =
        [
            Gap(ohneKategorie, "Buchung ohne Kategorie", "Buchungen ohne Kategorie",
                "fehlt in jeder Kategorieauswertung — gezählt über den ganzen Bestand, "
                + "nicht nur im gewählten Zeitraum",
                "zuordnen", "/konten?offen=true"),

            Gap(ohneDatei, "Dokument ohne Datei", "Dokumente ohne Datei",
                "der Pfad zeigt ins Leere", "prüfen", "/dokumente"),

            Gap(vertraegeOhneBeleg, "Vertrag ohne Beleg", "Verträge ohne Beleg",
                "die Kündigungsfrist ist nicht belegt", "ergänzen", "/wohnen"),

            Gap(policenOhneBeleg, "Police ohne Beleg", "Policen ohne Beleg",
                "die Kündigungsfrist ist nicht belegt", "ergänzen", "/absicherung"),

            // Eigene Zeile, nicht die des Fixkostenberichts: dort steht, was fehlt; hier steht,
            // dass es fehlt und wo man es einträgt.
            Gap(policenOhneBeitrag, "Police ohne Beitrag", "Policen ohne Beitrag",
                "fehlt in den Fixkosten", "erfassen", "/absicherung"),

            Gap(alteStaende, "Konto ohne frischen Stand", "Konten ohne frischen Stand",
                $"älter als {StaleAfter.TotalDays:0} Tage", "aktualisieren", "/konten"),
        ];

        var offen = zeilen.Sum(z => z.Count);

        return new DataQualityDto
        {
            OpenCount = offen,
            Headline = offen == 0 ? "vollständig" : $"{offen} {(offen == 1 ? "Lücke" : "Lücken")}",
            Line = offen == 0
                ? "Alle Auswertungen rechnen auf vollständigen Daten."
                : "Solange Lücken offen sind, bleiben die Summen darüber unvollständig.",

            // Volle Zeilen zuerst; die erledigten stehen hinten und bleiben trotzdem sichtbar.
            // Eine verschwundene Zeile sähe aus, als wäre nie danach gefragt worden.
            Rows = [.. zeilen.OrderByDescending(z => z.Count)],
        };
    }

    // ── Rechnen ────────────────────────────────────────────────────────────────────────────

    /// <summary>Was diese Sätze zusammen gekostet haben — Erstattungen abgezogen.</summary>
    /// <remarks>
    /// Die eine Stelle, an der der Kostentrend rechnet: Zeitraum, Vergleich, Zwölfmonatsmittel
    /// und Sparkline laufen alle hier durch. Wer das Vorzeichen hier ändert, ändert es überall
    /// — und genau darum steht die Regel selbst in <see cref="Categorization.CostShare"/>.
    /// </remarks>
    private static decimal Sum(IEnumerable<Entry> entries)
        => entries.Sum(e => Categorization.CostShare(e.Kind, e.Direction, e.Amount));

    /// <summary>Monatsmittel einer Kategorie über ein Fenster.</summary>
    private static decimal Average(List<Entry> entries, int categoryId, DateOnly from, DateOnly to)
    {
        var monate = ((to.Year - from.Year) * 12) + to.Month - from.Month + 1;
        if (monate <= 0)
        {
            return 0m;
        }

        return Math.Round(
            Sum(entries.Where(e => e.CategoryId == categoryId && e.Day >= from && e.Day <= to))
            / monate, 2);
    }

    /// <summary>
    /// Prozentuale Änderung, oder <c>null</c>.
    /// </summary>
    /// <remarks>
    /// Ohne Vergleichswert gibt es keinen Prozentsatz. „+100 %“ wäre eine Zahl, die niemand
    /// gerechnet hat, und „0 %“ eine Behauptung von Gleichstand.
    /// </remarks>
    private static decimal? Change(decimal now, decimal before)
        => before == 0m ? null : Math.Round((now / before - 1m) * 100m, 1);

    private static CostTrendStatus Status(bool hasComparison, decimal now, decimal? change)
    {
        if (!hasComparison)
        {
            return CostTrendStatus.Unknown;
        }

        if (change is null)
        {
            // Das Vergleichsfenster hat Daten, diese Kategorie darin aber keine: sie ist neu.
            return now > 0m ? CostTrendStatus.Rising : CostTrendStatus.Stable;
        }

        return change >= Threshold ? CostTrendStatus.Rising
            : change <= -Threshold ? CostTrendStatus.Falling
            : CostTrendStatus.Stable;
    }

    /// <summary>24 Monatssummen, älteste zuerst — auch die leeren, sonst verrutscht die Kurve.</summary>
    private static List<decimal> Spark(List<Entry> entries, int categoryId, DateOnly from)
    {
        var werte = new List<decimal>(SparkMonths);

        for (var i = 0; i < SparkMonths; i++)
        {
            var monat = from.AddMonths(i);
            werte.Add(Sum(entries.Where(e => e.CategoryId == categoryId
                                             && e.Day.Year == monat.Year
                                             && e.Day.Month == monat.Month)));
        }

        return werte;
    }

    private static List<CostTrendRowDto> Sort(List<CostTrendRowDto> rows, CostTrendSort sort)
        => sort switch
        {
            // Ohne Vergleich gibt es keinen Anstieg — solche Zeilen stehen hinten, nicht oben.
            CostTrendSort.Increase =>
            [
                .. rows.OrderByDescending(r => r.ChangePercent.HasValue)
                    .ThenByDescending(r => r.ChangePercent ?? 0m)
                    .ThenByDescending(r => r.Amount),
            ],

            CostTrendSort.Amount => [.. rows.OrderByDescending(r => r.Amount)],

            _ => [.. rows.OrderBy(r => r.Name, StringComparer.CurrentCulture)],
        };

    private static string RisingLine(Window fenster, List<CostTrendRowDto> rising)
    {
        if (!fenster.HasComparison)
        {
            return $"Keine Buchungen für {fenster.ComparisonLabel} · "
                   + "ohne Vergleichszeitraum kein Trend";
        }

        if (rising.Count == 0)
        {
            return $"Keine Kategorie steigt um mehr als {Threshold:0} %.";
        }

        // Eine neue Kategorie hat keinen Prozentsatz und steht trotzdem vorn: sie ist der
        // stärkste denkbare Anstieg.
        var namen = rising
            .OrderByDescending(r => r.ChangePercent ?? decimal.MaxValue)
            .Take(NamedRisers)
            .Select(r => r.Name);

        return $"{rising.Count} "
               + (rising.Count == 1 ? "Kategorie steigt" : "Kategorien steigen")
               + $" um mehr als {Threshold:0} % — {string.Join(", ", namen)}";
    }

    // ── Drilldown ──────────────────────────────────────────────────────────────────────────

    private async Task<List<CostTrendRowDto>> WithDrilldownAsync(
        List<CostTrendRowDto> rows, int categoryId, Window fenster,
        HashSet<int> excluded, CancellationToken ct)
    {
        var index = rows.FindIndex(r => r.CategoryId == categoryId);
        if (index < 0)
        {
            return rows;
        }

        // Dieselbe Menge wie in der Zeile darüber, sonst erklärt die Liste die Zahl nicht,
        // die sie aufklappt. Eine Erstattung steht darum mit darin — mit ihrem Pluszeichen.
        var roh = await db.Transactions.AsNoTracking()
            .Where(BookingKinds.Counting)
            .Where(t => t.CategoryId == categoryId
                        && t.BookingDate >= fenster.From
                        && t.BookingDate <= fenster.To)
            .OrderByDescending(t => t.BookingDate).ThenBy(t => t.Id)
            .Select(t => new
            {
                t.Id,
                t.BookingDate,
                t.Payee,
                t.Kind,
                Richtung = t.Category!.Direction,
                t.Amount,
                Konto = t.Account!.Name,
            })
            .ToListAsync(ct);

        var saetze = roh
            .Where(t => Categorization.CountsTowardCost(t.Kind, t.Richtung))
            .Select(t => new CostTrendEntryDto(
                t.Id, t.BookingDate, t.Payee, t.Amount, t.Konto, false))
            .ToList();

        var mitFlagge = saetze
            .Select(e => e with { Excluded = excluded.Contains(e.Id) })
            .ToList();

        var empfaenger = mitFlagge
            .Where(e => !e.Excluded)
            .GroupBy(e => e.Payee, StringComparer.CurrentCulture)
            // Die Sätze sind schon gefiltert; für die übrigen ist CostShare genau das
            // umgedrehte Vorzeichen. Eine Erstattung zieht den Empfänger darum nach unten.
            .Select(g => new CostTrendPayeeDto(g.Key, g.Count(), -g.Sum(e => e.Amount)))
            .OrderByDescending(p => p.Amount)
            .ToList();

        rows[index] = rows[index] with { Payees = empfaenger, Entries = mitFlagge };

        return rows;
    }

    private async Task<(int Count, decimal Amount)> UncategorisedAsync(
        Window fenster, HashSet<int> excluded, CancellationToken ct)
    {
        var offen = await db.Transactions.AsNoTracking()
            .Where(t => t.Kind == TransactionKind.Expense
                        && t.CategoryId == null
                        && t.BookingDate >= fenster.From
                        && t.BookingDate <= fenster.To)
            .Select(t => new { t.Id, t.Amount })
            .ToListAsync(ct);

        var zaehlt = offen.Where(t => !excluded.Contains(t.Id)).ToList();

        return (zaehlt.Count, Math.Abs(zaehlt.Sum(t => t.Amount)));
    }
}
