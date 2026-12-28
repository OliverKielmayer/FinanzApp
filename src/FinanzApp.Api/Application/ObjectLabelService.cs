using System.Linq.Expressions;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Application;

/// <summary>
/// Übersetzt die polymorphe Verknüpfung (Zieltyp plus Id) in etwas Lesbares.
/// </summary>
/// <remarks>
/// <c>DocumentLink</c> verzichtet bewusst auf einen Fremdschlüssel je Zieltyp — dafür gibt es
/// keine Prüfung durch die Datenbank. Diese Klasse trägt beides nach: sie beschafft den Namen
/// für die Anzeige und beantwortet, ob ein Ziel im eigenen Haushalt überhaupt existiert. Alle
/// Abfragen laufen über den Mandantenfilter, ein fremdes Ziel findet sie deshalb nicht.
/// </remarks>
public sealed class ObjectLabelService(FinanzAppDbContext db)
{
    /// <summary>Art des Objekts im Klartext.</summary>
    public static string TargetLabel(LinkTargetType type) => type switch
    {
        LinkTargetType.Account => "Konto",
        LinkTargetType.Transaction => "Buchung",
        LinkTargetType.Portfolio => "Depot",
        LinkTargetType.Policy => "Vertrag",
        LinkTargetType.Loan => "Darlehen",
        LinkTargetType.Property => "Immobilie",
        LinkTargetType.Contract => "Vertrag",
        LinkTargetType.Invoice => "Rechnung",
        LinkTargetType.Employer => "Arbeitgeber",
        LinkTargetType.EmploymentContract => "Arbeitsvertrag",
        LinkTargetType.Payslip => "Lohnabrechnung",
        LinkTargetType.MedicalBill => "Arztrechnung",
        LinkTargetType.Vehicle => "Fahrzeug",
        LinkTargetType.Purchase => "Anschaffung",
        LinkTargetType.BuildingComponent => "Anlage",
        _ => "Objekt",
    };

    /// <summary>Pfad zum Objekt in der Oberfläche, oder <c>null</c>, wenn es keinen Screen gibt.</summary>
    public static string? RouteFor(LinkTargetType type, int id) => type switch
    {
        LinkTargetType.Account or LinkTargetType.Transaction => "/konten",
        LinkTargetType.Portfolio => "/depot",
        // Eine Detailseite für beide Bereiche - welcher es ist, steht am Vertrag.
        LinkTargetType.Policy => $"/police/{id}",
        LinkTargetType.Loan => $"/darlehen?id={id}",
        LinkTargetType.Property => $"/wohnen/{id}",
        LinkTargetType.Contract => $"/vertraege/{id}",
        LinkTargetType.Invoice => $"/rechnungen/{id}",
        LinkTargetType.MedicalBill => $"/gesundheit/{id}",
        LinkTargetType.Vehicle => $"/fahrzeuge/{id}",
        LinkTargetType.Purchase => $"/anschaffungen/{id}",

        // Die Anlage hat keinen eigenen Schirm: Sie steht am Haus, und dorthin
        // führt der Verweis. Ein Bildschirm je Heizung wäre eine Seite mit vier Zeilen.
        LinkTargetType.BuildingComponent => null,
        _ => null,
    };

    /// <summary>Name des Objekts, oder <c>null</c>, wenn es nicht (mehr) im Haushalt existiert.</summary>
    public async Task<string?> ResolveAsync(LinkTargetType type, int id, CancellationToken ct = default)
        => type switch
        {
            LinkTargetType.Account => await db.Accounts.AsNoTracking()
                .Where(x => x.Id == id).Select(x => x.Name).FirstOrDefaultAsync(ct),

            LinkTargetType.Transaction => await db.Transactions.AsNoTracking()
                .Where(x => x.Id == id).Select(x => x.Payee).FirstOrDefaultAsync(ct),

            LinkTargetType.Portfolio => await db.Depots.AsNoTracking()
                .Where(x => x.Id == id).Select(x => x.Name).FirstOrDefaultAsync(ct),

            LinkTargetType.Policy => await db.Policies.AsNoTracking()
                .Where(x => x.Id == id).Select(x => x.Name).FirstOrDefaultAsync(ct),

            LinkTargetType.Loan => await db.Loans.AsNoTracking()
                .Where(x => x.Id == id).Select(x => x.Name).FirstOrDefaultAsync(ct),

            LinkTargetType.Property => await db.Properties.AsNoTracking()
                .Where(x => x.Id == id).Select(x => x.Name).FirstOrDefaultAsync(ct),

            LinkTargetType.Contract => await db.Contracts.AsNoTracking()
                .Where(x => x.Id == id).Select(x => x.Name).FirstOrDefaultAsync(ct),

            LinkTargetType.Invoice => await db.Invoices.AsNoTracking()
                .Where(x => x.Id == id).Select(x => x.Subject).FirstOrDefaultAsync(ct),

            LinkTargetType.MedicalBill => await db.MedicalBills.AsNoTracking()
                .Where(x => x.Id == id).Select(x => x.Provider).FirstOrDefaultAsync(ct),

            LinkTargetType.Vehicle => await db.Vehicles.AsNoTracking()
                .Where(x => x.Id == id).Select(x => x.Name).FirstOrDefaultAsync(ct),

            LinkTargetType.Purchase => await db.Purchases.AsNoTracking()
                .Where(x => x.Id == id).Select(x => x.Name).FirstOrDefaultAsync(ct),

            LinkTargetType.BuildingComponent => await db.BuildingComponents.AsNoTracking()
                .Where(x => x.Id == id).Select(x => x.Name).FirstOrDefaultAsync(ct),

            // Zum dritten Mal dasselbe, am 28.12.2026, und diesmal vor dem Schaden bemerkt:
            // Die Suche bot die Vereinbarung an, bevor diese Zeile stand. Der Treffer wäre
            // dagewesen und das Anhängen danach abgewiesen worden — ein Weg, der sicher ins
            // Leere führt. Aufgefallen ist es der Prüfung, die beide Listen nebeneinanderlegt.
            LinkTargetType.EmploymentContract => await db.WorkAgreements.AsNoTracking()
                .Where(x => x.Id == id).Select(x => x.Name).FirstOrDefaultAsync(ct),

            // Der Typ stand im Enum und trug ein Etikett, ließ sich aber nicht auflösen —
            // und eine Verknüpfung auf ein nicht auflösbares Ziel weist DocumentService.LinkAsync
            // ab. Die erste Gehaltsabrechnung, die jemand übernehmen wollte, lief genau
            // dagegen: „Das Ziel der Verknüpfung gibt es nicht.“
            LinkTargetType.Employer => await db.Employments.AsNoTracking()
                .Where(x => x.Id == id).Select(x => x.Employer).FirstOrDefaultAsync(ct),

            // Dasselbe noch einmal, am 18.12.2026: Ein Beleg kann auf einen Beleg zeigen —
            // „dieser korrigiert jenen“ —, und ohne diese Zeile wies LinkAsync das mit
            // derselben Meldung ab wie damals.
            //
            // Der Titel und nicht der Dateiname: Eingescannte Belege heißen auf der Platte
            // „Scannen0002“, und das sagt niemandem, welcher Beleg gemeint ist.
            LinkTargetType.Document => await db.Documents.AsNoTracking()
                .Where(x => x.Id == id).Select(x => x.Title).FirstOrDefaultAsync(ct),

            _ => null,
        };

    /// <summary>
    /// Wie dieses Ziel für den Angemeldeten dasteht.
    /// </summary>
    /// <remarks>
    /// <para><b>Nicht <see cref="ExistsAsync"/> dafür nehmen.</b> Das fragt über die
    /// Beschriftung, und die kennt nur die Arten, auf die ein <em>Beleg</em> zeigen kann — der
    /// Beleg selbst ist keine davon. Wer die Sichtbarkeit darüber beantwortet, erklärt jeden
    /// Vorgang aus einem Beleg für unsichtbar. Am 08.12.2026 wurden dabei einundvierzig
    /// Prüfungen rot, und das war die freundliche Richtung: Ein Auffangfall, der still
    /// <c>true</c> liefert, wäre grün geblieben und hätte gezeigt, was niemand sehen darf.</para>
    /// <para>Die Zuordnung ist darum <b>vollständig</b>, und ihr Ende wirft, statt zu raten.
    /// Kommt eine Art dazu, muss sie hier beantwortet werden.</para>
    /// </remarks>
    public async Task<Zielstand> StandAsync(
        LinkTargetType art, int kennung, CancellationToken ct = default)
        => art switch
        {
            LinkTargetType.Account =>
                await StandAsync(db.Accounts, x => x.Id == kennung, ct),
            LinkTargetType.Transaction =>
                await StandAsync(db.Transactions, x => x.Id == kennung, ct),
            LinkTargetType.Portfolio =>
                await StandAsync(db.Depots, x => x.Id == kennung, ct),
            LinkTargetType.Policy =>
                await StandAsync(db.Policies, x => x.Id == kennung, ct),
            LinkTargetType.Loan =>
                await StandAsync(db.Loans, x => x.Id == kennung, ct),
            LinkTargetType.Property =>
                await StandAsync(db.Properties, x => x.Id == kennung, ct),
            LinkTargetType.Contract =>
                await StandAsync(db.Contracts, x => x.Id == kennung, ct),
            LinkTargetType.Invoice =>
                await StandAsync(db.Invoices, x => x.Id == kennung, ct),
            LinkTargetType.Employer =>
                await StandAsync(db.Employments, x => x.Id == kennung, ct),
            LinkTargetType.EmploymentContract =>
                await StandAsync(db.WorkAgreements, x => x.Id == kennung, ct),
            LinkTargetType.Payslip =>
                await StandAsync(db.Payslips, x => x.Id == kennung, ct),
            LinkTargetType.MedicalBill =>
                await StandAsync(db.MedicalBills, x => x.Id == kennung, ct),
            LinkTargetType.Vehicle =>
                await StandAsync(db.Vehicles, x => x.Id == kennung, ct),
            LinkTargetType.Document =>
                await StandAsync(db.Documents, x => x.Id == kennung, ct),
            LinkTargetType.Purchase =>
                await StandAsync(db.Purchases, x => x.Id == kennung, ct),
            LinkTargetType.BuildingComponent =>
                await StandAsync(db.BuildingComponents, x => x.Id == kennung, ct),

#pragma warning disable CS0618 // Die Art ist abgekündigt — gerade deshalb muss sie hier stehen.
            // Frei, seit die Kapitallebensversicherung eine Police mit Flag ist. Keine Zeile
            // trägt diese Art noch, und wer sie doch trüge, zeigte auf nichts.
            LinkTargetType.LifeInsurance => Zielstand.Fort,
#pragma warning restore CS0618

            _ => throw new ArgumentOutOfRangeException(
                nameof(art), art, "Für diese Art ist nicht beantwortet, wie sie dasteht."),
        };

    /// <summary>Dieselbe Frage für eine Tabelle: erst durch den Filter, dann daran vorbei.</summary>
    /// <remarks>
    /// Am Filter vorbei heißt nicht am Haushalt vorbei. <c>IgnoreQueryFilters</c> nimmt
    /// <em>alle</em> Filter weg, den Mandantenfilter eingeschlossen — darum steht der Haushalt
    /// hier noch einmal von Hand da. Ohne ihn verriete ein Treffer aus einem fremden Haushalt,
    /// dass es die Zeile gibt.
    /// </remarks>
    private async Task<Zielstand> StandAsync<T>(
        IQueryable<T> tabelle, Expression<Func<T, bool>> ist, CancellationToken ct)
        where T : class, IHouseholdOwned
    {
        if (await tabelle.AnyAsync(ist, ct))
        {
            return Zielstand.Sichtbar;
        }

        var imHaushalt = await tabelle.IgnoreQueryFilters()
            .Where(x => x.HouseholdId == db.CurrentHouseholdId)
            .AnyAsync(ist, ct);

        return imHaushalt ? Zielstand.Verborgen : Zielstand.Fort;
    }

    /// <summary>Ob das Ziel im Haushalt des Aufrufers existiert. Trägt die Prüfung, die dem
    /// polymorphen Verweis in der Datenbank fehlt.</summary>
    public async Task<bool> ExistsAsync(LinkTargetType type, int id, CancellationToken ct = default)
        => await ResolveAsync(type, id, ct) is not null;
}

/// <summary>Wie ein Ziel für den Angemeldeten dasteht.</summary>
/// <remarks>
/// <b>Drei Zustände und nicht zwei.</b> „Es gibt das nicht mehr“ ist etwas anderes als „das
/// geht dich nichts an“, und die Anwendung darf beides nicht verwechseln: Der Vorgang zu einem
/// gelöschten Beleg steht als erledigt in der Liste und soll dort bleiben — er ist die Spur
/// einer Arbeit, die einmal auf dem Tisch lag. Der Vorgang zu einer fremden, privaten Sache
/// darf dagegen nicht einmal als erledigt dastehen: Sein Titel trägt deren Namen.
/// </remarks>
public enum Zielstand
{
    /// <summary>Vorhanden, und der Angemeldete darf es sehen.</summary>
    Sichtbar = 0,

    /// <summary>Vorhanden, aber nicht für ihn.</summary>
    Verborgen = 1,

    /// <summary>Im eigenen Haushalt nicht (mehr) vorhanden.</summary>
    Fort = 2,
}
