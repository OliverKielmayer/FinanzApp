using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using FinanzApp.Shared.Formatting;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Application;

/// <summary>
/// Der Bestand: alle Objekte in einer Liste — v5-Handoff, Abschnitt 3.
/// </summary>
/// <remarks>
/// <para>Ein Aggregat, nicht sieben Abrufe, die der Client zusammenlegt. Die Kontofreigaben
/// wirken davor, weil sie als Abfragefilter im <c>DbContext</c> sitzen: ein privates Konto eines
/// anderen Mitglieds erscheint nirgends und zählt in keine Summe.</para>
/// <para>Die Metazeilen entstehen je Klasse in einer Funktion. Der erste Bauversuch des
/// Prototyps las ein Anzeigefeld, das die Objekte gar nicht haben — 22 von 25 Zeilen blieben
/// ohne Untertitel, und die Liste war ärmer als jeder Einzelbereich vorher.</para>
/// </remarks>
public sealed class HoldingsService(
    FinanzAppDbContext db, DashboardService dashboard, VehicleService vehicles,
    PortfolioService portfolio, AccountService accounts, IClock clock)
{
    public async Task<HoldingsDto> GetAsync(
        HoldingClass? filter = null, CancellationToken ct = default)
    {
        var alle = await BuildAsync(ct);
        var gezeigt = filter is { } klasse
            ? alle.Where(z => z.Class == klasse).ToList()
            : alle;

        var vermoegen = (await dashboard.GetAsync(ct)).NetWorth;
        var darlehen = await db.Loans.AsNoTracking().OrderBy(l => l.Id).FirstOrDefaultAsync(ct);

        return new HoldingsDto
        {
            Classes =
            [
                new(null, "Alle", alle.Count),
                .. Enum.GetValues<HoldingClass>()
                    .Select(k => new HoldingClassCountDto(k, Label(k), alle.Count(z => z.Class == k))),
            ],
            Head = Head(filter, gezeigt, vermoegen, darlehen, await db.Payslips.CountAsync(ct)),
            Rows = gezeigt,
            AddIn = filter,
        };
    }

    // ── Der Kopf ───────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Die Kopfkennzahl je Filter.
    /// </summary>
    /// <remarks>
    /// Sie rechnet über <em>dieselben</em> Zeilen, die darunter stehen. Wer nachrechnet, kommt
    /// auf dieselbe Zahl — das ist der ganze Zweck, und ohne ihn wäre die Zusammenlegung der
    /// sieben Bereiche ein Verlust.
    /// </remarks>
    private static HoldingsHeadDto Head(
        HoldingClass? filter, List<HoldingRowDto> zeilen, NetWorthDto vermoegen, Loan? darlehen,
        int abrechnungen)
    {
        var werte = zeilen.Sum(z => z.Value ?? 0m);
        var kosten = zeilen.Sum(z => z.YearlyCost ?? 0m);

        // Beendetes trägt kein YearlyIncome — die Summe filtert sich damit von selbst.
        var einkommen = zeilen.Sum(z => z.YearlyIncome ?? 0m);

        return new HoldingsHeadDto
        {
            Class = filter,
            Value = filter switch
            {
                // Die eine Zahl, wortgleich zum Dashboard-Hero und zur Navigationskennzahl.
                // Vorher stand hier das Finanzvermögen — und damit eine zweite Antwort auf
                // dieselbe Frage, 312.000 € neben der ersten.
                null => vermoegen.Net,
                HoldingClass.Protection or HoldingClass.Vehicles => kosten,
                HoldingClass.Work => einkommen,
                _ => werte,
            },
            FinancialAssets = vermoegen.FinancialAssets,
            TangibleAssets = vermoegen.TangibleAssets,
            Liabilities = vermoegen.Liabilities,
            Receivables = vermoegen.Receivables,
            Net = vermoegen.Net,
            Count = filter switch
            {
                HoldingClass.Housing => zeilen.Count(z => z.Value is not null),

                // Laufende, nicht alle: die Unterzeile heißt „1 laufend“, und ein Zähler
                // muss zählen, was sein Wort sagt.
                HoldingClass.Work => zeilen.Count(z => z.YearlyIncome is not null),
                _ => zeilen.Count,
            },
            SecondaryCount = filter switch
            {
                HoldingClass.Housing => zeilen.Count(z => z.Value is null),
                HoldingClass.Work => zeilen.Count(z => z.YearlyIncome is null),
                _ => 0,
            },
            UrgentCount = zeilen.Count(z => z.Urgent),
            PayslipCount = abrechnungen,
            Installment = filter == HoldingClass.Loans ? darlehen?.Installment : null,
            NextPayment = filter == HoldingClass.Loans ? darlehen?.NextPaymentDate : null,
        };
    }

    // ── Die Zeilen ─────────────────────────────────────────────────────────────────────────

    private async Task<List<HoldingRowDto>> BuildAsync(CancellationToken ct)
    {
        var zeilen = new List<HoldingRowDto>();

        // Vom Kontodienst, nicht noch einmal selbst gerechnet — dieselbe Lehre wie beim Depot
        // eine Zeile tiefer. Hier stand „Anfangsbestand plus alle Buchungen“, und seit es
        // Kontrollpunkte gibt, ist das nicht mehr der Saldo: Diese Seite hätte weiter die alte
        // Summe genannt, während die Kontenseite daneben die abgeglichene zeigt.
        var salden = await accounts.GetBalancesAsync(ct);

        foreach (var konto in await db.Accounts.AsNoTracking().OrderBy(a => a.Id).ToListAsync(ct))
        {
            zeilen.Add(Row(
                HoldingClass.Accounts, konto.Name, HoldingMeta.ForAccount(konto),
                value: salden.TryGetValue(konto.Id, out var saldo) ? saldo : 0m,
                note: $"Stand {GermanFormat.Date(konto.BalanceAsOf)}",
                route: $"/konten?konto={konto.Id}"));
        }

        foreach (var depot in await db.Depots.AsNoTracking().OrderBy(d => d.Id).ToListAsync(ct))
        {
            // Vom Depotdienst, nicht aus der Positionstabelle: liegen Ausführungen vor, sind
            // die gepflegten Zeilen überholt. Diese Zeile nannte sonst weiter 132.480 €,
            // während der Depot-Screen daneben 100.104 € zeigte.
            var bestand = await portfolio.GetHoldingsAsync(depot.Id, ct);

            zeilen.Add(Row(
                HoldingClass.Depot, depot.Name,
                HoldingMeta.ForDepot(depot, bestand.Positions.Count),
                value: bestand.Value,
                note: bestand.Positions.Count == 0
                    ? null
                    : $"Kurs {GermanFormat.Date(DateOnly.FromDateTime(bestand.PricedAt))}",

                // Wie beim Arbeitsverhaeltnis: keine Seite je Depot, der Bereich ist das Ziel.
                route: "/depot"));
        }

        foreach (var police in await db.Policies.AsNoTracking().OrderBy(p => p.Id).ToListAsync(ct))
        {
            if (police.IsCapitalForming)
            {
                zeilen.Add(Row(
                    HoldingClass.Pension, police.Name, HoldingMeta.ForPension(police),
                    value: police.CurrentValue,
                    note: police.ValuationDate is { } tag ? $"Stand {GermanFormat.Date(tag)}" : null,
                    route: $"/police/{police.Id}"));

                continue;
            }

            zeilen.Add(Row(
                HoldingClass.Protection, police.Name, HoldingMeta.ForProtection(police),
                yearlyCost: Yearly(police.Premium, police.PremiumInterval),
                note: null,
                urgent: police.NoticeReminderOn is not null,
                route: $"/police/{police.Id}"));
        }

        foreach (var objekt in await db.Properties.AsNoTracking().OrderBy(p => p.Id).ToListAsync(ct))
        {
            zeilen.Add(Row(
                HoldingClass.Housing, objekt.Name, HoldingMeta.ForProperty(objekt),
                value: objekt.MarketValue,
                isTangible: true,
                note: null,
                route: $"/wohnen/{objekt.Id}"));
        }

        foreach (var vertrag in await db.Contracts.AsNoTracking().OrderBy(c => c.Id).ToListAsync(ct))
        {
            var laeuft = vertrag.IsRunning(clock.Today);

            zeilen.Add(Row(
                HoldingClass.Housing, vertrag.Name, HoldingMeta.ForContract(vertrag),

                // Wie beim Arbeitsverhältnis darüber: Nur Laufendes trägt eine Jahreszahl.
                // Beendetes bleibt in der Liste — unsichtbar wäre es nicht wiederzufinden —,
                // zählt aber in keiner Summe mehr mit.
                yearlyCost: laeuft ? vertrag.YearAmount : null,
                note: laeuft ? null : "beendet",
                route: $"/vertraege/{vertrag.Id}"));
        }

        // Der Fahrzeugdienst rechnet die Zwoelfmonatskosten aus echten Buchungen samt
        // Versicherungsbeitrag. Sie hier noch einmal zu rechnen waere dieselbe Groesse zweimal.
        foreach (var fahrzeug in await vehicles.GetListAsync(ct))
        {
            zeilen.Add(Row(
                HoldingClass.Vehicles, HoldingMeta.Join(fahrzeug.Name, fahrzeug.Plate),
                fahrzeug.Meta,
                yearlyCost: fahrzeug.CostsLastTwelveMonths,
                note: null,
                urgent: fahrzeug.HasDeadline,
                route: $"/fahrzeuge/{fahrzeug.Id}"));
        }

        foreach (var stelle in await db.Employments.AsNoTracking()
                     .OrderBy(e => e.Id).ToListAsync(ct))
        {
            var laeuft = stelle.IsRunning(clock.Today);

            zeilen.Add(Row(
                HoldingClass.Work, stelle.Employer, HoldingMeta.ForEmployment(stelle),

                // Nur Laufendes trägt eine Jahreszahl. Der Prototyp summierte beide
                // Verhältnisse zu 127.200 €, während der Bereich selbst 77.760 € nannte.
                yearlyIncome: laeuft ? stelle.GrossMonthly * 12m : null,
                // Ohne Kennung, anders als die uebrigen Zeilen: Es gibt keine Seite fuer
                // ein einzelnes Arbeitsverhaeltnis. Der Bereich selbst ist das Ziel.
                note: laeuft ? "Brutto pro Jahr" : "beendet",
                route: "/arbeit"));
        }

        foreach (var darlehen in await db.Loans.AsNoTracking().OrderBy(l => l.Id).ToListAsync(ct))
        {
            zeilen.Add(Row(
                HoldingClass.Loans, darlehen.Name, HoldingMeta.ForLoan(darlehen),
                value: -darlehen.RemainingDebt,
                note: $"nächste Zahlung {GermanFormat.Date(darlehen.NextPaymentDate)}",

                // Mit der Kennung, nicht ohne: ohne sie zeigte jede Zeile das erste Darlehen,
                // und das zweite wäre angelegt, aber unerreichbar.
                route: $"/darlehen?id={darlehen.Id}"));
        }

        // Ohne Wert, ohne Jahreskosten: In der Spalte steht der Gedankenstrich, und der Kopf
        // zählt statt zu rechnen. Der Kaufpreis steht an der Anschaffung selbst — hier wäre er
        // eine Summe, die wie ein Vermögen aussähe und mit jedem Jahr falscher würde.
        foreach (var anschaffung in await db.Purchases.AsNoTracking()
                     .OrderBy(p => p.Id).ToListAsync(ct))
        {
            zeilen.Add(Row(
                HoldingClass.Purchases, anschaffung.Name, HoldingMeta.ForPurchase(anschaffung),
                route: $"/anschaffungen/{anschaffung.Id}"));
        }

        return zeilen;
    }

    private static HoldingRowDto Row(
        HoldingClass klasse, string name, string meta,
        decimal? value = null, decimal? yearlyCost = null, decimal? yearlyIncome = null,
        bool isTangible = false,
        string? note = null, bool urgent = false, string route = "/") => new()
    {
        Class = klasse,
        ClassLabel = Label(klasse),
        Name = name,
        Meta = meta,
        Value = value,
        YearlyCost = yearlyCost,
        YearlyIncome = yearlyIncome,
        IsTangible = isTangible,
        Note = note,
        Urgent = urgent,
        Route = route,
    };

    /// <summary>Ein Jahresbeitrag, egal in welchem Takt gezahlt wird.</summary>
    private static decimal Yearly(decimal amount, PremiumInterval interval) => interval switch
    {
        PremiumInterval.Monthly => amount * 12m,
        PremiumInterval.Quarterly => amount * 4m,
        PremiumInterval.HalfYearly => amount * 2m,
        _ => amount,
    };

    // ── Beschriftungen ─────────────────────────────────────────────────────────────────────

    private static string Label(HoldingClass klasse) => klasse switch
    {
        HoldingClass.Accounts => "Konten",
        HoldingClass.Depot => "Depot",
        HoldingClass.Pension => "Vorsorge",
        HoldingClass.Protection => "Absicherung",
        HoldingClass.Housing => "Wohnen",
        HoldingClass.Vehicles => "Fahrzeuge",
        HoldingClass.Work => "Arbeit",
        HoldingClass.Loans => "Darlehen",
        HoldingClass.Purchases => "Anschaffungen",

        // Nicht „Darlehen“: Hier stand der Auffangfall für das Darlehen, und die neunte Klasse
        // wäre stumm darin gelandet — falsch beschriftet, ohne dass der Compiler etwas sagt.
        // Ein englischer Name fällt auf; ein falscher deutscher nicht.
        _ => klasse.ToString(),
    };
}
