using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Application;

/// <summary>Eine Buchung, die zu einem Objekt gehört, samt dem Grund dafür.</summary>
public readonly record struct PropertyBookingMatch(int TransactionId, string Reason);

/// <summary>
/// Welche Buchungen zu einem Objekt gehören.
/// </summary>
/// <remarks>
/// <para><b>Warum das hier steht und nicht im PropertyService.</b> Die Objektseite zeigt eine
/// Auswahl — „ein Beleg, kein Kontoauszug" —, die Buchungsliste unter
/// <c>/konten?objekt=…</c> zeigt alle. Zwei Stellen, dieselbe Frage. Lägen zwei Fassungen der
/// Regel vor, liefen sie auseinander, und auffallen würde es an der selteneren: „Alle zwölf
/// ansehen" führte dann auf neun.</para>
/// <para><b>Eine Buchung trägt kein Objekt.</b> <c>Transaction.PropertyId</c> steht nur an
/// Einlagen, und zwar für die Beteiligungsrechnung — im echten Bestand trug sie am
/// 11.11.2026 keine einzige von 657 Buchungen. Eine Anzeige, die nur daran hinge, bliebe
/// leer. Deshalb vier Quellen, und jede nennt ihren Grund an der Zeile.</para>
/// </remarks>
public sealed class PropertyBookingMatcher(FinanzAppDbContext db)
{
    /// <summary>
    /// Die Buchungen zu einem Objekt, die neueste zuerst.
    /// </summary>
    /// <remarks>
    /// <para>Gelesen wird einmal über die Ausgaben, nicht einmal je Quelle: Eine Buchung, auf
    /// die zwei Gründe passen, stünde sonst zweimal da. Der erste zutreffende Grund gewinnt,
    /// und der feste steht vorn — eine Einlage, die zufällig auch den Betrag der Rate trägt,
    /// ist eine Einlage.</para>
    /// <para>Ohne Obergrenze. Wer nur eine Auswahl will, nimmt sich die ersten selbst; wer
    /// hier eine Grenze einbaute, müsste sie an beiden Aufrufstellen gleich setzen, und die
    /// zweite vergäße sie.</para>
    /// </remarks>
    public async Task<IReadOnlyList<PropertyBookingMatch>> MatchesAsync(
        int propertyId, CancellationToken ct = default)
    {
        var property = await db.Properties.AsNoTracking()
            .Include(p => p.Contracts)
            .Include(p => p.Loan)
            .FirstOrDefaultAsync(p => p.Id == propertyId, ct);

        return property is null ? [] : await MatchesAsync(property, ct);
    }

    /// <summary>Dieselbe Frage, wenn das Objekt schon geladen ist.</summary>
    public async Task<IReadOnlyList<PropertyBookingMatch>> MatchesAsync(
        Property property, CancellationToken ct = default)
    {
        // Vertragsnummern des Objekts, auf ihren Kern gebracht — dieselbe Normalisierung wie
        // am Vorsorgevertrag, damit „100-20“ und „100 20“ dieselbe Nummer bleiben.
        var nummern = property.Contracts
            .Select(c => (Nummer: PolicyService.Normalise(c.ContractNumber), c.Name))
            .Where(x => x.Nummer is { Length: >= 4 })
            .ToList();

        foreach (var police in await db.Policies.AsNoTracking()
                     .Where(p => p.Kind == PolicyKind.Building
                                 || p.Kind == PolicyKind.HouseholdContents)
                     .Select(p => new { p.PolicyNumber, p.Name })
                     .ToListAsync(ct))
        {
            if (PolicyService.Normalise(police.PolicyNumber) is { Length: >= 4 } nummer)
            {
                nummern.Add((nummer, police.Name));
            }
        }

        // Der Anbietername, aber nur wo er unter den Verträgen dieses Objekts eindeutig ist.
        // Zwei Verträge desselben Hauses — im echten Bestand zweimal derselbe Anbieter für
        // Internet und Fernsehen — hängten sonst jede Buchung an beide. Lieber sieben Zeilen
        // nicht zeigen als sie der falschen Hälfte zuschreiben.
        var anbieter = property.Contracts
            .Select(c => (Name: c.Name, Kern: PolicyService.Normalise(c.Provider)))
            .Where(x => x.Kern is { Length: >= 4 })
            .GroupBy(x => x.Kern!, StringComparer.Ordinal)
            .Where(g => g.Count() == 1)
            .Select(g => (Kern: g.Key, g.First().Name))
            .ToList();

        var darlehen = property.Loan;
        var geber = PolicyService.Normalise(darlehen?.Lender);

        var rows = await db.Transactions.AsNoTracking()
            .Where(t => t.PropertyId == property.Id || t.Kind == TransactionKind.Expense)
            .OrderByDescending(t => t.BookingDate)
            .ThenByDescending(t => t.Id)
            .ToListAsync(ct);

        return [.. rows
            .Select(b => (Buchung: b, Grund: Grund(b)))
            .Where(x => x.Grund is not null)
            .Select(x => new PropertyBookingMatch(x.Buchung.Id, x.Grund!))];

        string? Grund(Transaction buchung)
        {
            if (buchung.PropertyId == property.Id)
            {
                return "Einlage für dieses Objekt";
            }

            foreach (var (nummer, name) in nummern)
            {
                if (Steht(buchung, nummer!) is { } wo)
                {
                    return $"{name} — Nummer {wo}";
                }
            }

            var empfaenger = PolicyService.Normalise(buchung.Payee);

            foreach (var (kern, name) in anbieter)
            {
                if (empfaenger?.Contains(kern, StringComparison.Ordinal) == true)
                {
                    return $"{name} — Anbieter im Empfänger, keine Nummer am Vertrag";
                }
            }

            if (darlehen is null)
            {
                return null;
            }

            // Ein Darlehen führt keine Nummer; zu erkennen ist es am Geldgeber oder an der
            // Rate. Beides fasst nur in eine Richtung: Steht der Geldgeber in Kurzform am
            // Darlehen und in voller Länge in der Buchung, greift allein der Betrag — genau
            // so liegt es im echten Bestand. Welcher der beiden Gründe zog, steht an der
            // Zeile, weil der Betrag allein der schwächere ist.
            if (geber is { Length: > 0 }
                && empfaenger?.Contains(geber, StringComparison.Ordinal) == true)
            {
                return $"Darlehensrate an {darlehen.Lender} — Empfänger, keine Nummer";
            }

            return Math.Abs(buchung.Amount) == darlehen.Installment
                ? $"Darlehen {darlehen.Name} — Betrag entspricht der Rate, sonst nichts"
                : null;
        }
    }

    /// <summary>Wo die Nummer steht — oder <c>null</c>, wenn sie nirgends steht.</summary>
    private static string? Steht(Transaction buchung, string nummer)
    {
        if (PolicyService.Normalise(buchung.Purpose)?.Contains(nummer, StringComparison.Ordinal) == true)
        {
            return "im Verwendungszweck";
        }

        if (PolicyService.Normalise(buchung.BookingText)?.Contains(nummer, StringComparison.Ordinal) == true)
        {
            return "im Buchungstext";
        }

        return PolicyService.Normalise(buchung.Payee)?.Contains(nummer, StringComparison.Ordinal) == true
            ? "im Empfänger"
            : null;
    }
}
