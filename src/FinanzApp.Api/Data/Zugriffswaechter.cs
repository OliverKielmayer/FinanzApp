using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace FinanzApp.Api.Data;

/// <summary>
/// Darf der angemeldete Benutzer das ändern, was er gerade ändern will?
/// </summary>
/// <remarks>
/// <para><b>Lesen und Schreiben sind zwei Wege.</b> Den Lesezugriff setzt der Abfragefilter
/// durch — wer nichts tut, bekommt ihn. Beim Schreiben ist es umgekehrt: Wer nichts tut, prüft
/// nicht. Der Entwurf schlägt dafür einen Wächter vor, den jeder ändernde Dienst aufruft; hier
/// steht er stattdessen im Speichern, aus demselben Grund wie das Protokoll. 35 Dienste ändern
/// Daten, und der eine, der den Aufruf vergisst, fällt niemandem auf, solange alle alles
/// dürfen.</para>
/// <para><b>Ohne angemeldeten Benutzer wird nicht geprüft.</b> Einrichtung, Wanderungen und
/// Hintergrunddienste haben keine Rolle und arbeiten ungeprüft — sie kommen nicht aus dem Netz.
/// Für eine Anfrage aus dem Netz setzt die Middleware die Rolle immer.</para>
/// </remarks>
internal sealed class Zugriffswaechter(FinanzAppDbContext db)
{
    /// <summary>
    /// Welche Ressource über eine Zeile bestimmt, und über welchen Fremdschlüssel sie zu finden ist.
    /// </summary>
    /// <remarks>
    /// <para>Eine zweite Liste neben der Einordnung in <see cref="Sichtbarkeit"/> — und zwei
    /// Listen können auseinanderlaufen. Dagegen steht eine Prüfung, die beide vergleicht: Was
    /// die Einordnung einer Ressource unterstellt, muss hier stehen, und umgekehrt.</para>
    /// <para>Warum überhaupt zwei: Die Einordnung trägt einen Ausdruck für die Abfrage, hier
    /// wird eine einzelne Zeile nachgeschlagen. Das sind zwei verschiedene Fragen an dieselbe
    /// Beziehung.</para>
    /// <para>Ein leerer Fremdschlüssel heißt: Die Zeile hängt an nichts und wird nicht geprüft.
    /// Das ist bei den freiwilligen Verweisen so gewollt — ein Lohnzettel ohne
    /// Arbeitsverhältnis gehört dem Haushalt.</para>
    /// </remarks>
    private static readonly Dictionary<Type, (Type Ressource, string? Fremdschluessel)> Regiert = new()
    {
        // ── Die Ressourcen selbst ──────────────────────────────────────────────────────────
        [typeof(Account)] = (typeof(Account), null),
        [typeof(Document)] = (typeof(Document), null),
        [typeof(Policy)] = (typeof(Policy), null),
        [typeof(Vehicle)] = (typeof(Vehicle), null),
        [typeof(Loan)] = (typeof(Loan), null),
        [typeof(Depot)] = (typeof(Depot), null),
        [typeof(Purchase)] = (typeof(Purchase), null),
        [typeof(Employment)] = (typeof(Employment), null),
        [typeof(MedicalBill)] = (typeof(MedicalBill), null),

        // Haushaltsweit und trotzdem Ressourcen: Sie gehören niemandem und stehen allen
        // offen, und damit entscheidet die Kaskade über sie allein nach Modulrecht und
        // Rolle. Genau das ist gemeint — ein eigener Begriff dafür wäre derselbe Begriff
        // mit zwei leeren Feldern.
        [typeof(Property)] = (typeof(Property), null),
        [typeof(TaskItem)] = (typeof(TaskItem), null),
        [typeof(Contract)] = (typeof(Contract), null),
        [typeof(Invoice)] = (typeof(Invoice), null),

        // Die Anlage im Haus. Sie regiert sich selbst, obwohl sie ihre Sichtbarkeit aus der
        // Immobilie zieht: Die Wartung zeigt auf sie, und wer über eine Wartung bestimmt, muss
        // über ihren Träger bestimmen können. Hinge sie als Abhängige am Haus, zeigte die
        // Wartung auf eine Kennung, die zu einer anderen Tabelle gehört.
        [typeof(BuildingComponent)] = (typeof(BuildingComponent), null),

        // Die Steuerakte. Sie gehört dem Haushalt wie die Immobilie und trägt nichts, woran
        // sie hängen könnte — nur ein Jahr.
        [typeof(TaxYear)] = (typeof(TaxYear), null),

        // ── Was fest an einer Ressource hängt ──────────────────────────────────────────────
        [typeof(Transaction)] = (typeof(Account), nameof(Transaction.AccountId)),
        [typeof(BalanceCheckpoint)] = (typeof(Account), nameof(BalanceCheckpoint.AccountId)),
        [typeof(BankTransfer)] = (typeof(Account), nameof(BankTransfer.AccountId)),
        [typeof(DocumentExtraction)] = (typeof(Document), nameof(DocumentExtraction.DocumentId)),
        [typeof(DocumentTextCache)] = (typeof(Document), nameof(DocumentTextCache.DocumentId)),
        [typeof(DocumentLink)] = (typeof(Document), nameof(DocumentLink.DocumentId)),
        [typeof(PolicyReport)] = (typeof(Policy), nameof(PolicyReport.PolicyId)),
        [typeof(WorkAgreement)] = (typeof(Employment), nameof(WorkAgreement.EmploymentId)),
        [typeof(DepotStatement)] = (typeof(Depot), nameof(DepotStatement.DepotId)),
        [typeof(DepotTrade)] = (typeof(Depot), nameof(DepotTrade.DepotId)),
        [typeof(PortfolioPosition)] = (typeof(Depot), nameof(PortfolioPosition.DepotId)),
        [typeof(ContractFact)] = (typeof(Contract), nameof(ContractFact.ContractId)),

        // ── Was freiwillig an einer hängt ──────────────────────────────────────────────────
        //
        // Der Ladestrom hing hier am Fahrzeug, genau wie im Lesefilter, und zieht am
        // 08.12.2026 mit ihm ans Arbeitsverhältnis um (Entwurf 7.2). Dass es zwei Stellen
        // sind, fiel erst auf, als der Satz dazukam: Er stand danach eingeschränkt sichtbar
        // und ungeprüft beim Schreiben da, und
        // <c>Die_beiden_Listen_laufen_nicht_auseinander</c> wurde rot. Hätte der Satz bloß
        // gefehlt, wären Lesen und Schreiben stillschweigend auseinandergelaufen — die eine
        // Tür am Arbeitsverhältnis, die andere am Fahrzeug.
        [typeof(Payslip)] = (typeof(Employment), nameof(Payslip.EmploymentId)),
        [typeof(ChargingReading)] = (typeof(Employment), nameof(ChargingReading.EmploymentId)),
        [typeof(ChargingStatement)] = (typeof(Employment), nameof(ChargingStatement.EmploymentId)),
        [typeof(ChargingRate)] = (typeof(Employment), nameof(ChargingRate.EmploymentId)),

        // ── Die Freigabelisten ─────────────────────────────────────────────────────────────
        //
        // Die Freigabeliste einer Sache ist selbst ein Recht. Sie zu ändern verlangt darum
        // Manage an der Sache und nicht bloß Write — sonst trüge sich jeder ein, der schreiben
        // darf, und die Freigabe wäre keine.
        [typeof(AccountShare)] = (typeof(Account), nameof(AccountShare.AccountId)),
        [typeof(DocumentShare)] = (typeof(Document), nameof(DocumentShare.DocumentId)),
        [typeof(PolicyShare)] = (typeof(Policy), nameof(PolicyShare.PolicyId)),
        [typeof(VehicleShare)] = (typeof(Vehicle), nameof(VehicleShare.VehicleId)),
        [typeof(LoanShare)] = (typeof(Loan), nameof(LoanShare.LoanId)),
        [typeof(DepotShare)] = (typeof(Depot), nameof(DepotShare.DepotId)),
        [typeof(PurchaseShare)] = (typeof(Purchase), nameof(PurchaseShare.PurchaseId)),
        [typeof(EmploymentShare)] = (typeof(Employment), nameof(EmploymentShare.EmploymentId)),
        [typeof(MedicalBillShare)] = (typeof(MedicalBill), nameof(MedicalBillShare.MedicalBillId)),

        // ── Der Eigentumsanteil ────────────────────────────────────────────────────────
        //
        // Keine Freigabe: Er trägt Prozentsatz und eingebrachtes Eigenkapital. Er steht
        // trotzdem in derselben Liste wie die Freigaben, und zwar im Protokoll — wer ihn
        // ändert, verschiebt, wem das Haus gehört, und dafür ist Verwalten verlangt.
        //
        // **Die Forderung lief bis zum 08.12.2026 ins Leere.** Der Wächter fragt zuerst,
        // wer über eine Zeile bestimmt; für den Eigentumsanteil bestimmte niemand, die
        // Antwort war leer, und die Prüfung wurde übersprungen, bevor die Stufe zur
        // Sprache kam. Wer schreiben durfte, konnte Besitz verschieben.
        [typeof(PropertyShare)] = (typeof(Property), nameof(PropertyShare.PropertyId)),
    };

    /// <summary>
    /// Zu welchem Fachmodul eine Ressource gehört.
    /// </summary>
    /// <remarks>
    /// <para>Vorher stand das Modul neunmal als Wort in der Verzweigung darunter. Hier steht es
    /// einmal — und wird damit beantwortbar: <see cref="BelegteModule"/> sagt, hinter welchen
    /// Modulen überhaupt etwas steht. Die Rechtetafel braucht genau das, denn ein Schalter für
    /// ein leeres Modul ist einer, der nichts bewirkt.</para>
    /// <para><b>Versicherungen haben seit dem 08.12.2026 ein eigenes Modul.</b> Sie zählten zu
    /// <c>Finanzen</c>, und das war eine Annahme beim Bau von Stufe 5. Entschieden wurde es, als
    /// ein Modulrecht <c>None</c> auch das Sehen zu nehmen begann: Ein zugedrehtes
    /// <c>Finanzen</c> hätte sonst Konto, Police, Darlehen, Depot und Anschaffung auf einmal
    /// verborgen, und in einer Police stehen womöglich Gesundheitsangaben.</para>
    /// <para><b>Darlehen, Depot und Anschaffung zählen weiter zu Finanzen</b> — dieselbe
    /// Annahme, nur hat danach niemand gefragt. Abschnitt 7.7 des Entwurfs hält das fest.</para>
    /// </remarks>
    private static readonly Dictionary<Type, AppModule> Module = new()
    {
        [typeof(Account)] = AppModule.Finanzen,
        [typeof(Document)] = AppModule.Dokumente,
        [typeof(Policy)] = AppModule.Versicherungen,
        [typeof(Vehicle)] = AppModule.Fahrzeuge,
        [typeof(Loan)] = AppModule.Finanzen,
        [typeof(Depot)] = AppModule.Finanzen,
        [typeof(Purchase)] = AppModule.Finanzen,
        [typeof(Employment)] = AppModule.Beruf,
        [typeof(MedicalBill)] = AppModule.Gesundheit,

        // Seit 08.12.2026: Wohnen und Aufgaben standen hinter nichts. Beide hatten einen
        // Inhalt, er war nur nirgends eingehängt — wer sie zudrehte, drehte nichts zu.
        [typeof(Property)] = AppModule.Wohnen,
        [typeof(TaskItem)] = AppModule.Aufgaben,

        // Seit 09.12.2026 ein eigenes Modul. Wohnen wäre falsch — ein Teil der Verträge hängt
        // an einer Immobilie, der Rest an nichts —, und Finanzen legte sie mit Konto, Darlehen,
        // Depot und Anschaffung unter einen Schalter. Die Rechnung steht mit hier: Sie ist das,
        // was ein Vertrag in Rechnung stellt.
        [typeof(Contract)] = AppModule.Vertraege,
        [typeof(Invoice)] = AppModule.Vertraege,

        // Die Anlage gehört zum Haus und damit zu Wohnen. Dass sie ihre Sichtbarkeit ohnehin
        // aus der Immobilie zieht, macht diesen Satz nicht überflüssig: Er gilt für die
        // Schreibseite, und die fragt nicht den Lesefilter.
        [typeof(BuildingComponent)] = AppModule.Wohnen,

        // Das erste und bislang einzige hinter Steuern. Beim Schnitt nach Fachmodulen am
        // 09.12.2026 stand das Modul leer da: Ein Recht darauf zu vergeben bewirkte nichts.
        [typeof(TaxYear)] = AppModule.Steuern,
    };

    /// <summary>
    /// Zeilenarten, die über Artgrenzen zeigen — und welche Ressource je Art bestimmt.
    /// </summary>
    /// <remarks>
    /// <para><b>Warum eine zweite Liste.</b> <see cref="Regiert"/> schlägt eine feste Spalte
    /// nach. Eine Wartung trägt zwei Spalten, die erst zusammen sagen, woran gearbeitet wurde:
    /// die Art und die Kennung. Welche Tabelle gemeint ist, steht in der Zeile selbst.</para>
    /// <para><b>Jede Art zeigt auf eine Ressource, die sich selbst regiert</b>, nie auf eine
    /// Abhängige. Sonst wäre die Kennung in der Zeile die einer anderen Tabelle als die, in der
    /// nachgeschlagen wird — und der Wächter prüfte eine fremde Zeile mit derselben Nummer.</para>
    /// <para>Was hier fehlt, wird beim Schreiben nicht geprüft; was im Lesefilter fehlt, ist
    /// unsichtbar. Dass beide dieselben Arten führen, hält eine Prüfung fest.</para>
    /// </remarks>
    private static readonly Dictionary<Type, (string Artfeld, string Kennungsfeld,
        IReadOnlyDictionary<LinkTargetType, Type> Arten)> RegiertNachArt = new()
    {
        [typeof(MaintenanceRecord)] = (
            nameof(MaintenanceRecord.TargetType),
            nameof(MaintenanceRecord.TargetId),
            new Dictionary<LinkTargetType, Type>
            {
                [LinkTargetType.BuildingComponent] = typeof(BuildingComponent),
                [LinkTargetType.Vehicle] = typeof(Vehicle),
                [LinkTargetType.Property] = typeof(Property),
            }),
    };

    /// <summary>Die Zeilenarten, die über Artgrenzen zeigen.</summary>
    public static IReadOnlyCollection<Type> NachArtRegierte => RegiertNachArt.Keys;

    /// <summary>
    /// Welche Arten eine solche Zeile tragen darf — für die Prüfung gegen den Lesefilter.
    /// </summary>
    public static IReadOnlyCollection<LinkTargetType> ErlaubteArten(Type art)
        => RegiertNachArt.TryGetValue(art, out var regierung)
            ? [.. regierung.Arten.Keys]
            : [];

    /// <summary>
    /// Wer über diese Zeile bestimmt, wenn ihre Art erst in der Zeile steht.
    /// </summary>
    /// <returns>
    /// <c>null</c>, wenn die Zeilenart nicht über Artgrenzen zeigt oder die eingetragene Art
    /// nicht erlaubt ist. Im zweiten Fall ist das kein Freibrief: Der Lesefilter zählt dieselben
    /// Arten auf, und eine fremde ist dort durch alle Zweige gefallen.
    /// </returns>
    public static (Type Ressource, int Id)? RegierungNachArt(EntityEntry eintrag)
    {
        if (!RegiertNachArt.TryGetValue(eintrag.Metadata.ClrType, out var regierung))
        {
            return null;
        }

        if (eintrag.Property(regierung.Artfeld).CurrentValue is not LinkTargetType art
            || !regierung.Arten.TryGetValue(art, out var ressource)
            || eintrag.Property(regierung.Kennungsfeld).CurrentValue is not int id)
        {
            return null;
        }

        return (ressource, id);
    }

    private Dictionary<AppModule, AccessLevel>? modulrechte;

    /// <summary>
    /// Die Module, hinter denen heute wirklich eine Ressource steht.
    /// </summary>
    /// <remarks>
    /// Drei der zwölf Module sind heute leer — Steuern, Auswertungen, System. Ein Recht darauf
    /// zu vergeben ändert nichts, und das muss dastehen, wo es vergeben wird.
    /// Hergeleitet statt aufgeschrieben: Wer eine Ressource einhängt, braucht nichts
    /// nachzutragen.
    /// </remarks>
    public static IReadOnlyList<AppModule> BelegteModule { get; } =
        [.. Module.Values.Distinct().Order()];

    /// <summary>
    /// In welches Fachmodul eine Ressource gehört — oder <c>null</c>, wenn das nirgends steht.
    /// </summary>
    /// <remarks>
    /// Für die Prüfung, die beide Stellen gegeneinander hält. Dass <see cref="Stufen"/> die
    /// Zuordnung benutzt, zeigt sich erst an einer Zeile, die es wirklich gibt — eine leere
    /// Abfrage ruft den Lambda nie auf und beweist darum nichts.
    /// </remarks>
    public static AppModule? Modul(Type ressource)
        => Module.TryGetValue(ressource, out var modul) ? modul : null;

    /// <summary>Die Zeilenarten, über die eine Ressource bestimmt.</summary>
    public static IReadOnlyCollection<Type> Regierte => Regiert.Keys;

    /// <summary>Wer über diese Zeilenart bestimmt — oder <c>null</c>, wenn niemand.</summary>
    public static (Type Ressource, string? Fremdschluessel)? Regierung(Type art)
        => Regiert.TryGetValue(art, out var regierung) ? regierung : null;

    /// <summary>
    /// Die Stufen, die der angemeldete Benutzer an den genannten Ressourcen hat.
    /// </summary>
    /// <remarks>
    /// Eine Abfrage je Ressourcenart und nicht eine je Zeile — ein Einlesen von tausend
    /// Buchungen betrifft ein Konto, nicht tausend. Was nicht gefunden wird, fehlt im Ergebnis;
    /// der Aufrufer liest das als <see cref="AccessLevel.None"/>, und das ist richtig: Eine
    /// Ressource, die es nicht gibt, darf niemand ändern.
    /// </remarks>
    public IReadOnlyDictionary<int, AccessLevel> Stufen(Type ressource, IReadOnlyCollection<int> ids)
    {
        var ich = db.CurrentUserId;

        // Der Beleg traegt seine eigene Aufzaehlung fuer die Freigabestufe; Zugriff.Modus
        // bildet sie auf SharingMode ab. Alle anderen fuehren SharingMode selbst — das Konto
        // seit dem 08.12.2026, als sein vierter Wert fiel (Entwurf 7.3).
        if (ressource == typeof(Account))
        {
            return Werten(db.Accounts.IgnoreQueryFilters().Where(a => ids.Contains(a.Id))
                .Select(a => new Zeile(a.Id, a.HouseholdId, a.OwnerUserId, a.Sharing,
                    a.Shares.Where(s => s.UserId == ich)
                        .Select(s => (AccessLevel?)s.Level).FirstOrDefault())),
                ressource);
        }

        if (ressource == typeof(Document))
        {
            return Werten(db.Documents.IgnoreQueryFilters().Where(d => ids.Contains(d.Id))
                .Select(d => new Zeile(d.Id, d.HouseholdId, d.OwnerUserId, Zugriff.Modus(d.Sharing),
                    d.Shares.Where(s => s.UserId == ich)
                        .Select(s => (AccessLevel?)s.Level).FirstOrDefault())),
                ressource);
        }

        if (ressource == typeof(Policy))
        {
            return Werten(db.Policies.IgnoreQueryFilters().Where(p => ids.Contains(p.Id))
                .Select(p => new Zeile(p.Id, p.HouseholdId, p.OwnerUserId, p.Sharing,
                    p.Shares.Where(s => s.UserId == ich)
                        .Select(s => (AccessLevel?)s.Level).FirstOrDefault())),
                ressource);
        }

        if (ressource == typeof(Vehicle))
        {
            return Werten(db.Vehicles.IgnoreQueryFilters().Where(v => ids.Contains(v.Id))
                .Select(v => new Zeile(v.Id, v.HouseholdId, v.OwnerUserId, v.Sharing,
                    v.Shares.Where(s => s.UserId == ich)
                        .Select(s => (AccessLevel?)s.Level).FirstOrDefault())),
                ressource);
        }

        if (ressource == typeof(Loan))
        {
            return Werten(db.Loans.IgnoreQueryFilters().Where(l => ids.Contains(l.Id))
                .Select(l => new Zeile(l.Id, l.HouseholdId, l.OwnerUserId, l.Sharing,
                    l.Shares.Where(s => s.UserId == ich)
                        .Select(s => (AccessLevel?)s.Level).FirstOrDefault())),
                ressource);
        }

        if (ressource == typeof(Depot))
        {
            return Werten(db.Depots.IgnoreQueryFilters().Where(d => ids.Contains(d.Id))
                .Select(d => new Zeile(d.Id, d.HouseholdId, d.OwnerUserId, d.Sharing,
                    d.Shares.Where(s => s.UserId == ich)
                        .Select(s => (AccessLevel?)s.Level).FirstOrDefault())),
                ressource);
        }

        if (ressource == typeof(Purchase))
        {
            return Werten(db.Purchases.IgnoreQueryFilters().Where(p => ids.Contains(p.Id))
                .Select(p => new Zeile(p.Id, p.HouseholdId, p.OwnerUserId, p.Sharing,
                    p.Shares.Where(s => s.UserId == ich)
                        .Select(s => (AccessLevel?)s.Level).FirstOrDefault())),
                ressource);
        }

        if (ressource == typeof(Employment))
        {
            return Werten(db.Employments.IgnoreQueryFilters().Where(e => ids.Contains(e.Id))
                .Select(e => new Zeile(e.Id, e.HouseholdId, e.OwnerUserId, e.Sharing,
                    e.Shares.Where(s => s.UserId == ich)
                        .Select(s => (AccessLevel?)s.Level).FirstOrDefault())),
                ressource);
        }

        if (ressource == typeof(MedicalBill))
        {
            return Werten(db.MedicalBills.IgnoreQueryFilters().Where(r => ids.Contains(r.Id))
                .Select(r => new Zeile(r.Id, r.HouseholdId, r.OwnerUserId, r.Sharing,
                    r.Shares.Where(s => s.UserId == ich)
                        .Select(s => (AccessLevel?)s.Level).FirstOrDefault())),
                ressource);
        }

        // Die beiden haushaltsweiten: kein Eigentümer, keine Freigabeliste, allen offen.
        // Damit fällt die Kaskade bis zum Modulrecht durch und, fehlt auch das, bis zur
        // Rolle. Die Zeile wird trotzdem gelesen — sie sagt, in welchem Haushalt die Sache
        // liegt, und ohne diese Antwort könnte ein Nachbar sie ändern.
        if (ressource == typeof(Property))
        {
            return Werten(db.Properties.IgnoreQueryFilters().Where(p => ids.Contains(p.Id))
                .Select(p => new Zeile(p.Id, p.HouseholdId, null, SharingMode.Household, null)),
                ressource);
        }

        // Die Anlage genauso: Sie gehört dem Haushalt und keinem Einzelnen. Dass sie beim
        // Lesen an der Immobilie hängt, steht im Filter — hier zählt allein, was Modul und
        // Rolle sagen, und beides ist für jede ihrer Zeilen dasselbe.
        if (ressource == typeof(BuildingComponent))
        {
            return Werten(db.BuildingComponents.IgnoreQueryFilters().Where(a => ids.Contains(a.Id))
                .Select(a => new Zeile(a.Id, a.HouseholdId, null, SharingMode.Household, null)),
                ressource);
        }

        if (ressource == typeof(TaskItem))
        {
            return Werten(db.TaskItems.IgnoreQueryFilters().Where(v => ids.Contains(v.Id))
                .Select(v => new Zeile(v.Id, v.HouseholdId, null, SharingMode.Household, null)),
                ressource);
        }

        // Die Steuerakte gehört dem Haushalt. Eine Freigabe an einzelne Personen gäbe es
        // nicht sinnvoll: Wer das Steuerjahr sieht, sieht ohnehin die Zahlen, aus denen es
        // entsteht — und wer sie nicht sehen soll, bekommt das Modul zugedreht.
        if (ressource == typeof(TaxYear))
        {
            return Werten(db.TaxYears.IgnoreQueryFilters().Where(j => ids.Contains(j.Id))
                .Select(j => new Zeile(j.Id, j.HouseholdId, null, SharingMode.Household, null)),
                ressource);
        }

        if (ressource == typeof(Contract))
        {
            return Werten(db.Contracts.IgnoreQueryFilters().Where(v => ids.Contains(v.Id))
                .Select(v => new Zeile(v.Id, v.HouseholdId, null, SharingMode.Household, null)),
                ressource);
        }

        if (ressource == typeof(Invoice))
        {
            return Werten(db.Invoices.IgnoreQueryFilters().Where(r => ids.Contains(r.Id))
                .Select(r => new Zeile(r.Id, r.HouseholdId, null, SharingMode.Household, null)),
                ressource);
        }

        throw new InvalidOperationException(
            $"Für {ressource.Name} ist nicht hinterlegt, wie sich die Zugriffsstufe ergibt.");
    }

    /// <summary>Eine Ressourcenzeile, auf das Wesentliche heruntergeholt.</summary>
    /// <remarks>
    /// Die Freigabe steht als <c>null</c>, wenn keine eingetragen ist — das heißt „nichts
    /// eingetragen, frag weiter“ und nicht „nichts erlaubt“.
    /// </remarks>
    private sealed record Zeile(
        int Id, int Haushalt, int? Eigentuemer, SharingMode Freigabestufe, AccessLevel? Freigabe);

    private Dictionary<int, AccessLevel> Werten(IQueryable<Zeile> zeilen, Type ressource)
        => zeilen.AsEnumerable().ToDictionary(z => z.Id, z => Zugriff.Aufloesen(new Zugriffslage
        {
            ImHaushalt = z.Haushalt == db.CurrentHouseholdId,
            Freigabe = z.Freigabe,

            // Die 0 steht für „niemand angemeldet“. Eine Sache ohne Eigentümer gehört dann nicht
            // etwa dem Niemand, sondern niemandem.
            IstEigentuemer = db.CurrentUserId != 0 && z.Eigentuemer == db.CurrentUserId,
            Freigabestufe = z.Freigabestufe,
            Modulrecht = Modulrecht(Module[ressource]),
            Rolle = db.CurrentUserRole ?? default,
        }));

    /// <summary>
    /// Die Stufe an einer Sache, die dem Haushalt als Ganzem gehört — ohne eine Zeile zu kennen.
    /// </summary>
    /// <remarks>
    /// <para>Für die Frage <em>vor</em> dem Schreiben: Darf ich hier überhaupt etwas ändern?
    /// <see cref="Stufen"/> beantwortet das je Zeile, und das geht nicht, solange die Zeile
    /// noch nicht existiert — oder solange man wissen will, ob man sie anlegen soll.</para>
    /// <para>Eine haushaltsweite Sache gehört niemandem und steht allen offen. Die Kaskade
    /// fällt damit bis zum Modulrecht durch und, fehlt auch das, bis zur Rolle; die drei
    /// Angaben darüber sind für jede ihrer Zeilen dieselben. Darum ist die Antwort ohne Zeile
    /// vollständig und keine Näherung.</para>
    /// </remarks>
    /// <exception cref="KeyNotFoundException">
    /// Für eine Ressource ohne Fachmodul. Die Frage hätte dort keine Antwort, und eine
    /// erfundene wäre „darf alles“.
    /// </exception>
    public AccessLevel Hausstufe(Type ressource)
        => Zugriff.Aufloesen(new Zugriffslage
        {
            ImHaushalt = true,
            Freigabe = null,
            IstEigentuemer = false,
            Freigabestufe = SharingMode.Household,
            Modulrecht = Modulrecht(Module[ressource]),
            Rolle = db.CurrentUserRole ?? default,
        });

    /// <summary>Das Modulrecht des angemeldeten Benutzers — einmal geholt, dann gemerkt.</summary>
    private AccessLevel? Modulrecht(AppModule modul)
    {
        modulrechte ??= db.ModulePermissions
            .Where(m => m.UserId == db.CurrentUserId)
            .ToDictionary(m => m.Module, m => m.Level);

        return modulrechte.TryGetValue(modul, out var stufe) ? stufe : null;
    }
}
