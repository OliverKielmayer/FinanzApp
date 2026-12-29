using System.Linq.Expressions;
using FinanzApp.Api.Application;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace FinanzApp.Api.Data;

public class FinanzAppDbContext(DbContextOptions<FinanzAppDbContext> options) : DbContext(options)
{
    /// <summary>
    /// Haushalt, dessen Daten in diesem Kontext sichtbar sind. Wird je Anfrage aus dem
    /// angemeldeten Benutzer gesetzt.
    /// </summary>
    /// <remarks>
    /// Bleibt der Wert 0, findet der Abfragefilter nichts — der Standardfall ist also „nichts
    /// sichtbar“, nicht „alles sichtbar“. Ein vergessenes Setzen führt damit zu einer leeren
    /// Antwort, nicht zu fremden Daten.
    /// </remarks>
    public int CurrentHouseholdId { get; set; }

    /// <summary>
    /// Der angemeldete Benutzer. Entscheidet, welche Konten sichtbar sind.
    /// </summary>
    /// <remarks>
    /// Wie beim Haushalt gilt: bleibt der Wert 0, sieht der Filter nur, was auf „Haushalt“ steht.
    /// Ein vergessenes Setzen zeigt damit weniger, nie mehr.
    /// </remarks>
    public int CurrentUserId { get; set; }

    /// <summary>
    /// Die Rolle des angemeldeten Benutzers. Entscheidet, wer das Protokoll lesen darf.
    /// </summary>
    /// <remarks>
    /// <b>Bewusst nullable.</b> <c>HouseholdRole.Owner</c> hat den Zahlenwert 0 — ein nicht
    /// gesetztes Feld waere damit ausgerechnet der Inhaber. Ohne Anmeldung bleibt der Wert
    /// <c>null</c>, und das Protokoll ist leer: weniger, nie mehr.
    /// </remarks>
    public HouseholdRole? CurrentUserRole { get; set; }

    /// <summary>
    /// Woher die Uhrzeit fuer das Protokoll kommt.
    /// </summary>
    /// <remarks>
    /// Im Betrieb die Systemuhr. Pruefungen setzen sie, um Zeitstempel vergleichen zu koennen,
    /// ohne auf eine Sekunde zu hoffen.
    /// </remarks>
    public Func<DateTime> Jetzt { get; set; } = () => DateTime.Now;

    public DbSet<Household> Households => Set<Household>();
    public DbSet<User> Users => Set<User>();
    public DbSet<UserSession> UserSessions => Set<UserSession>();
    public DbSet<TwoFactorRecoveryCode> TwoFactorRecoveryCodes => Set<TwoFactorRecoveryCode>();
    public DbSet<Invitation> Invitations => Set<Invitation>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<Person> People => Set<Person>();
    public DbSet<ModulePermission> ModulePermissions => Set<ModulePermission>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    // Freigaben je Ressourcenart, seit 08.12.2026. Alle leer, bis jemand etwas freigibt.
    public DbSet<PolicyShare> PolicyShares => Set<PolicyShare>();
    public DbSet<VehicleShare> VehicleShares => Set<VehicleShare>();
    public DbSet<DocumentShare> DocumentShares => Set<DocumentShare>();
    public DbSet<LoanShare> LoanShares => Set<LoanShare>();
    public DbSet<DepotShare> DepotShares => Set<DepotShare>();
    public DbSet<PurchaseShare> PurchaseShares => Set<PurchaseShare>();
    public DbSet<EmploymentShare> EmploymentShares => Set<EmploymentShare>();
    public DbSet<MedicalBillShare> MedicalBillShares => Set<MedicalBillShare>();

    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<AccountShare> AccountShares => Set<AccountShare>();
    public DbSet<BalanceCheckpoint> BalanceCheckpoints => Set<BalanceCheckpoint>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<CategorizationRule> CategorizationRules => Set<CategorizationRule>();
    public DbSet<FilingRule> FilingRules => Set<FilingRule>();
    public DbSet<Budget> Budgets => Set<Budget>();
    public DbSet<Depot> Depots => Set<Depot>();
    public DbSet<PortfolioPosition> PortfolioPositions => Set<PortfolioPosition>();
    public DbSet<Loan> Loans => Set<Loan>();
    public DbSet<ImportProfile> ImportProfiles => Set<ImportProfile>();
    public DbSet<NetWorthSnapshot> NetWorthSnapshots => Set<NetWorthSnapshot>();
    public DbSet<PortfolioSnapshot> PortfolioSnapshots => Set<PortfolioSnapshot>();
    public DbSet<SecurityState> SecurityStates => Set<SecurityState>();

    public DbSet<DocumentType> DocumentTypes => Set<DocumentType>();
    public DbSet<Purchase> Purchases => Set<Purchase>();
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<DocumentLink> DocumentLinks => Set<DocumentLink>();
    public DbSet<DocumentFolder> DocumentFolders => Set<DocumentFolder>();
    public DbSet<MedicalBill> MedicalBills => Set<MedicalBill>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();

    /// <summary>Der Posteingang: Belege, die noch niemand eingeordnet hat.</summary>
    public DbSet<ScanInboxItem> ScanInbox => Set<ScanInboxItem>();

    /// <summary>Gespeicherte Einstellungen des Auswertungsbereichs, je Benutzer.</summary>
    public DbSet<ReportView> ReportViews => Set<ReportView>();

    /// <summary>Ausgeführte Orders — die Quelle, aus der die Depotpositionen entstehen.</summary>
    public DbSet<DepotTrade> DepotTrades => Set<DepotTrade>();

    /// <summary>
    /// Die gemeldeten Vertragsstände — aus ihnen und nur aus ihnen entsteht der Verlauf.
    /// </summary>
    public DbSet<PolicyReport> PolicyReports => Set<PolicyReport>();

    /// <summary>Die Eigentumsanteile an Immobilien — leer heißt: der Haushalt allein.</summary>
    public DbSet<PropertyShare> PropertyShares => Set<PropertyShare>();

    /// <summary>Die Anlagen in den Gebäuden — Heizung, Photovoltaik, Zisterne, Dach.</summary>
    public DbSet<BuildingComponent> BuildingComponents => Set<BuildingComponent>();

    public DbSet<TaxYear> TaxYears => Set<TaxYear>();

    /// <summary>
    /// Was an Anlagen, Fahrzeugen und Gebäuden getan wurde.
    /// </summary>
    /// <remarks>
    /// Eine Tabelle für alle drei Trägerarten: Eine Inspektion am Auto und eine Jahreswartung
    /// an der Heizung tragen dieselben Angaben.
    /// </remarks>
    public DbSet<MaintenanceRecord> MaintenanceRecords => Set<MaintenanceRecord>();

    /// <summary>
    /// Die eigene Kurszeitreihe — die Datenhaltung, nicht die Quelle.
    /// </summary>
    /// <remarks>
    /// Sie überlebt Ausfall und Wechsel des Anbieters. Bewertet wird immer aus ihr.
    /// </remarks>
    public DbSet<Quote> Quotes => Set<Quote>();

    /// <summary>Die Abrufdurchgänge — daraus liest das Kursband seinen Zustand.</summary>
    public DbSet<QuoteRun> QuoteRuns => Set<QuoteRun>();

    /// <summary>Bestandsnachweise der Bank — die zweite Quelle, gegen die abgeglichen wird.</summary>
    public DbSet<DepotStatement> DepotStatements => Set<DepotStatement>();
    public DbSet<DepotStatementPosition> DepotStatementPositions => Set<DepotStatementPosition>();

    /// <summary>Arbeitsverhältnisse und was daran hängt — die Einnahmenseite.</summary>
    public DbSet<Employment> Employments => Set<Employment>();
    public DbSet<Payslip> Payslips => Set<Payslip>();
    public DbSet<WorkAgreement> WorkAgreements => Set<WorkAgreement>();

    /// <summary>Der Ladestrom des Dienstwagens: abgelesene Stände und vereinbarte Sätze.</summary>
    public DbSet<ChargingReading> ChargingReadings => Set<ChargingReading>();
    public DbSet<ChargingRate> ChargingRates => Set<ChargingRate>();
    public DbSet<ChargingStatement> ChargingStatements => Set<ChargingStatement>();

    /// <summary>Gelesene Werte samt Herkunft — leer, solange keine Analyse angebunden ist.</summary>
    public DbSet<DocumentExtraction> DocumentExtractions => Set<DocumentExtraction>();

    /// <summary>Der gelesene Text eines Belegs, damit ihn niemand zweimal lesen muss.</summary>
    public DbSet<DocumentTextCache> DocumentTextCaches => Set<DocumentTextCache>();

    /// <summary>Vorsorge und Absicherung in einer Tabelle, getrennt durch das Flag.</summary>
    public DbSet<Policy> Policies => Set<Policy>();
    public DbSet<Property> Properties => Set<Property>();
    public DbSet<Contract> Contracts => Set<Contract>();
    public DbSet<ContractFact> ContractFacts => Set<ContractFact>();
    public DbSet<BankTransfer> BankTransfers => Set<BankTransfer>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<TaskItem> TaskItems => Set<TaskItem>();
    public DbSet<TaskMail> TaskMails => Set<TaskMail>();

    public DbSet<DocumentMail> DocumentMails => Set<DocumentMail>();

    public DbSet<MailAccount> MailAccounts => Set<MailAccount>();

    /// <summary>Die Verteiler, von denen Post kommt — einer je Absender.</summary>
    public DbSet<Newsletter> Newsletters => Set<Newsletter>();

    /// <summary>
    /// Die Anbindung an ein Sprachmodell — genau eine Zeile, oder keine.
    /// </summary>
    /// <remarks>
    /// Ohne Haushaltsfilter, siehe <see cref="AiSettings"/>. Keine Zeile heißt nicht
    /// „abgeschaltet“, sondern „in der Anwendung nie gespeichert“ — dann gilt, was in der
    /// Betriebsdatei steht. Die beiden auseinanderzuhalten ist der ganze Zweck der leeren
    /// Tabelle: Ein vorausgefüllter Satz Werte sähe aus wie eine Entscheidung.
    /// </remarks>
    public DbSet<AiSettings> AiSettings => Set<AiSettings>();
    public DbSet<Appointment> Appointments => Set<Appointment>();

    /// <summary>
    /// Geldbeträge liegen in der Datenbank als ganzzahlige Cent.
    /// </summary>
    /// <remarks>
    /// SQLite kennt keinen dezimalen Typ und legt <c>decimal</c> sonst als TEXT ab — dann sind
    /// Summen und Sortierungen in SQL falsch. Als <c>long</c> bleibt beides korrekt, und in der
    /// Anwendung wird durchgehend mit <c>decimal</c> gerechnet.
    /// </remarks>
    private static readonly ValueConverter<decimal, long> MoneyConverter =
        new(value => (long)Math.Round(value * 100m, MidpointRounding.AwayFromZero), cents => cents / 100m);

    /// <summary>
    /// Kilowattstunden als ganze Wattstunden.
    /// </summary>
    /// <remarks>
    /// Dieselbe Überlegung wie beim Geld in Cent: Das Display der Wallbox zeigt drei
    /// Nachkommastellen, und ein <c>double</c> trifft 1234,567 nicht. Der Fehler bliebe
    /// unsichtbar, bis zwei Stände voneinander abgezogen werden — dann steht er als Verbrauch
    /// da.
    /// </remarks>
    private static readonly ValueConverter<decimal, long> EnergyConverter =
        new(value => (long)Math.Round(value * 1000m, MidpointRounding.AwayFromZero), wh => wh / 1000m);

    /// <summary>
    /// Ein Preis je Einheit als ganze Zehntelcent.
    /// </summary>
    /// <remarks>
    /// Vier Nachkommastellen statt zwei: Ein Erstattungssatz von 0,2635 €/kWh ist üblich, und
    /// auf Cent gerundet läge die Jahressumme um Euro daneben.
    /// </remarks>
    private static readonly ValueConverter<decimal, long> UnitPriceConverter =
        new(value => (long)Math.Round(value * 10000m, MidpointRounding.AwayFromZero),
            zehntelcent => zehntelcent / 10000m);

    /// <summary>
    /// Die Zahl einer Vertragskennzahl — ebenfalls in Zehntelcent, was immer sie bedeutet.
    /// </summary>
    /// <remarks>
    /// <b>Eine Nachkommastellen-Tiefe für alle Arten</b>, obwohl Geld nur zwei braucht. Der
    /// Grund steht in der Spalte daneben: In dieselbe Zahl fällt ein Grundpreis von 12,00 wie
    /// ein Arbeitspreis von 0,2400. Zwei Spalten mit zwei Genauigkeiten hieße, beim Lesen zu
    /// wissen, welche gilt — und beim Vergleich zweier Verträge liegt genau dort der Fehler.
    /// </remarks>
    private static readonly ValueConverter<decimal?, long?> FactNumberConverter =
        new(value => value == null
                ? null
                : (long)Math.Round(value.Value * 10000m, MidpointRounding.AwayFromZero),
            zehntelcent => zehntelcent == null ? null : zehntelcent.Value / 10000m);

    /// <summary>Wie <see cref="UnitPriceConverter"/>, nur für einen Preis, den es geben kann
    /// oder nicht — etwa den einen Satz eines Zeitraums, in dem mehrere galten.</summary>
    private static readonly ValueConverter<decimal?, long?> NullableUnitPriceConverter =
        new(value => value == null
                ? null
                : (long)Math.Round(value.Value * 10000m, MidpointRounding.AwayFromZero),
            zehntelcent => zehntelcent == null ? null : zehntelcent.Value / 10000m);

    private static readonly ValueConverter<decimal?, long?> NullableMoneyConverter =
        new(value => value == null ? null : (long)Math.Round(value.Value * 100m, MidpointRounding.AwayFromZero),
            cents => cents == null ? null : cents.Value / 100m);

    protected override void OnModelCreating(ModelBuilder b)
    {
        ConfigureAuth(b);
        ConfigurePeople(b);
        ConfigureModulePermissions(b);
        ConfigureAudit(b);
        ConfigureFinance(b);
        ConfigureDocuments(b);
        ConfigureDomain(b);
        ConfigureSharing(b);
        ApplySichtbarkeit(b);
    }

    /// <summary>
    /// Wer welche Zeile sehen darf — die eine Stelle, an der das steht.
    /// </summary>
    /// <remarks>
    /// <para>Jede Entität mit <see cref="IHouseholdOwned"/> muss hier vorkommen. Fehlt eine, baut
    /// das Modell nicht — siehe <see cref="Sichtbarkeit.Anwenden"/>. Vorher bekam eine neue
    /// Tabelle stillschweigend „der ganze Haushalt sieht sie“; das war keine Entscheidung,
    /// sondern eine Lücke im Verfahren.
    /// </para>
    /// <para><b>Was beim Aufschreiben auffiel.</b> Vier Entitäten hängen fest an einer
    /// eingeschränkten Sache, sind aber haushaltsweit sichtbar — unten einzeln vermerkt. Das zu
    /// ändern wäre ein anderer Schritt: Diese Stufe soll nachweislich nichts am Verhalten ändern,
    /// und wer Zeilen verschwinden lässt, muss vorher wissen, welche Seite dann leer bleibt.
    /// </para>
    /// </remarks>
    /// <summary>
    /// Ob der Angemeldete an einer haushaltsweiten Sache überhaupt schreiben darf.
    /// </summary>
    /// <remarks>
    /// Für einen Dienst, dessen <em>Lesen</em> schreibt. Er soll das nicht versuchen und an der
    /// Absage zerbrechen, sondern es lassen — die Absage gehört an den Knopf, den jemand
    /// gedrückt hat, und nicht an eine Seite, die sich bloß aufbaut.
    /// </remarks>
    internal bool DarfSchreiben(Type ressource)
        => new Zugriffswaechter(this).Hausstufe(ressource) >= AccessLevel.Write;

    internal Sichtbarkeit Einordnung()
    {
        var s = new Sichtbarkeit();

        // ── Eigene Regel ───────────────────────────────────────────────────────────────────
        //
        // Neun Regeln, alle nach derselben Ordnung, und die Reihenfolge ist die der Kaskade aus
        // Abschnitt 4 des Entwurfs:
        //
        //   1. Eigentum         — wer die Sache besitzt, sieht sie immer
        //   2. Einzelfreigabe   — wer namentlich benannt ist, auch
        //   3. dem Haushalt offen — und das Fachmodul diesem Zugang nicht ganz verschlossen
        //
        // Die dritte Zeile kam am 08.12.2026 dazu. Bis dahin nahm ein Modulrecht „Nichts“ das
        // Ändern und nicht das Sehen: Die Kaskade ruft nur der Wächter, und der sitzt im
        // Speichern. Abschnitt 4 verspricht etwas anderes, und der Haushalt hat entschieden,
        // dass das Versprechen gelten soll.
        //
        // Gefragt wird die Tabelle und kein mitgeführter Wert. Ein vierter Wert neben Haushalt,
        // Benutzer und Rolle müsste überall gesetzt werden, und wer ihn vergisst, bekäme „sieht
        // alles“ — genau die Richtung, in die hier nie geirrt werden darf.
        //
        // Nur „Nichts“ verbirgt. „Lesen“ und darüber sehen ohnehin; dort entscheidet weiter der
        // Wächter über das Schreiben.

        // Sichtbar ist ein Konto, wenn der angemeldete Benutzer Eigentümer ist, wenn er in der
        // Liste steht, oder wenn es dem Haushalt offensteht und das Modul nicht verschlossen ist.
        //
        // Bis zum 08.12.2026 war das Konto die einzige der neun Sachen, die ihre Freigabeliste
        // an eine Bedingung knüpfte: Sie zählte nur bei „benannt“ und „Gemeinschaft“. Mit 7.3
        // ist der vierte Wert fort, und die Bedingung mit ihm — eine Zeile in der Liste heißt
        // jetzt dasselbe wie überall sonst. Das ist Regel 2 der Kaskade, und sie steht dort vor
        // „privat“: Wer namentlich benannt ist, ist benannt.
        //
        // **Wer einzahlt, sieht das Konto.** Eine Zeile kann zweierlei tragen — eine
        // Zugriffsstufe und ein Einzahlungssoll. Beide machen das Konto sichtbar, und das muss
        // so sein: Sonst zahlte jemand monatlich auf ein Konto ein, das er nicht sehen darf.
        s.Ressource<Account>(a =>
            a.OwnerUserId == CurrentUserId
            || a.Shares.Any(x => x.UserId == CurrentUserId)
            || (a.Sharing == SharingMode.Household
                && !ModulePermissions.Any(m => m.UserId == CurrentUserId
                                               && m.Module == AppModule.Finanzen
                                               && m.Level == AccessLevel.None)));

        // Ein Dokument gehört dem Haushalt, solange niemand es auf „nur ich“ gestellt hat.
        // Danach ist es eigentümerrelativ wie ein privates Konto — und darf aus demselben Grund
        // nie global ausgewertet werden.
        //
        // Die dritte Zeile kam am 08.12.2026 dazu, einen Tag nach dem Freigabeschirm. Bis dahin
        // fragte der Beleg als einziger seine Freigabeliste nicht: Wer benannt war, kam beim
        // Schreiben heran und sah den Beleg trotzdem nicht. Aufgefallen ist es nie, weil es
        // keinen Weg gab, eine solche Zeile anzulegen — der Schirm machte die Liste füllbar und
        // damit aus einer stillen Lücke eine Einstellung, die nichts tat.
        s.Ressource<Document>(d =>
            d.OwnerUserId == CurrentUserId
            || d.Shares.Any(x => x.UserId == CurrentUserId)
            || (d.Sharing == DocumentSharing.Household
                && !ModulePermissions.Any(m => m.UserId == CurrentUserId
                                               && m.Module == AppModule.Dokumente
                                               && m.Level == AccessLevel.None)));

        // Seit 08.12.2026, Stufe 5: dieselbe Regel für sieben weitere Ressourcenarten. Alle
        // vorhandenen Zeilen stehen auf „Haushalt“ und ohne Eigentümer — der Filter lässt damit
        // genau dieselben durch wie vorher. Erst wer etwas einträgt, schränkt ein.
        // Eine Versicherung sieht jeder im Haushalt, solange niemand etwas anderes eingetragen hat.
        s.Ressource<Policy>(r =>
            r.OwnerUserId == CurrentUserId
            || r.Shares.Any(x => x.UserId == CurrentUserId)
            || (r.Sharing == SharingMode.Household
                && !ModulePermissions.Any(m => m.UserId == CurrentUserId
                                               && m.Module == AppModule.Versicherungen
                                               && m.Level == AccessLevel.None)));

        // Ein Fahrzeug sieht jeder im Haushalt, solange niemand etwas anderes eingetragen hat.
        s.Ressource<Vehicle>(r =>
            r.OwnerUserId == CurrentUserId
            || r.Shares.Any(x => x.UserId == CurrentUserId)
            || (r.Sharing == SharingMode.Household
                && !ModulePermissions.Any(m => m.UserId == CurrentUserId
                                               && m.Module == AppModule.Fahrzeuge
                                               && m.Level == AccessLevel.None)));

        // Ein Darlehen sieht jeder im Haushalt, solange niemand etwas anderes eingetragen hat.
        s.Ressource<Loan>(r =>
            r.OwnerUserId == CurrentUserId
            || r.Shares.Any(x => x.UserId == CurrentUserId)
            || (r.Sharing == SharingMode.Household
                && !ModulePermissions.Any(m => m.UserId == CurrentUserId
                                               && m.Module == AppModule.Finanzen
                                               && m.Level == AccessLevel.None)));

        // Ein Depot sieht jeder im Haushalt, solange niemand etwas anderes eingetragen hat.
        s.Ressource<Depot>(r =>
            r.OwnerUserId == CurrentUserId
            || r.Shares.Any(x => x.UserId == CurrentUserId)
            || (r.Sharing == SharingMode.Household
                && !ModulePermissions.Any(m => m.UserId == CurrentUserId
                                               && m.Module == AppModule.Finanzen
                                               && m.Level == AccessLevel.None)));

        // Eine Anschaffung sieht jeder im Haushalt, solange niemand etwas anderes eingetragen hat.
        s.Ressource<Purchase>(r =>
            r.OwnerUserId == CurrentUserId
            || r.Shares.Any(x => x.UserId == CurrentUserId)
            || (r.Sharing == SharingMode.Household
                && !ModulePermissions.Any(m => m.UserId == CurrentUserId
                                               && m.Module == AppModule.Finanzen
                                               && m.Level == AccessLevel.None)));

        // Ein Arbeitsverhältnis sieht jeder im Haushalt, solange niemand etwas anderes eingetragen hat.
        s.Ressource<Employment>(r =>
            r.OwnerUserId == CurrentUserId
            || r.Shares.Any(x => x.UserId == CurrentUserId)
            || (r.Sharing == SharingMode.Household
                && !ModulePermissions.Any(m => m.UserId == CurrentUserId
                                               && m.Module == AppModule.Beruf
                                               && m.Level == AccessLevel.None)));

        // Eine Arztrechnung sieht jeder im Haushalt, solange niemand etwas anderes eingetragen hat.
        s.Ressource<MedicalBill>(r =>
            r.OwnerUserId == CurrentUserId
            || r.Shares.Any(x => x.UserId == CurrentUserId)
            || (r.Sharing == SharingMode.Household
                && !ModulePermissions.Any(m => m.UserId == CurrentUserId
                                               && m.Module == AppModule.Gesundheit
                                               && m.Level == AccessLevel.None)));

        // ── Allen offen, aber hinter einem Modul ───────────────────────────────────────────
        //
        // Zwei Sachen gehören dem Haushalt als Ganzem: Niemand ist ihr Eigentümer, und eine
        // Freigabeliste gibt es nicht. Die Bedingung besteht deshalb nur aus dem Modul, und
        // der Haushalt steht ohnehin davor.
        //
        // **Bis zum 08.12.2026 standen beide als haushaltsweit da**, und damit waren Wohnen
        // und Aufgaben zwei Schalter ohne Draht: Die Rechtetafel bot sie an, der Inhaber
        // drehte sie zu, und es änderte sich nichts.

        // Eine Immobilie gehört dem Haushalt. Ein Anteil daran ist Eigentum und kein Recht
        // (siehe PropertyShare), er macht also niemanden zum Berechtigten — zu entscheiden
        // bleibt allein das Modul.
        s.Ressource<Property>(_ =>
            !ModulePermissions.Any(m => m.UserId == CurrentUserId
                                        && m.Module == AppModule.Wohnen
                                        && m.Level == AccessLevel.None));

        // Die Steuerakte gehört dem Haushalt. Entschieden wird allein am Modul — und das ist
        // hier mehr als eine Formalie: In der Akte steht, was das Finanzamt erstattet oder
        // nachgefordert hat, und wer die Zahlen des Haushalts nicht sehen soll, soll auch das
        // nicht sehen. Bis zum 09.12.2026 stand hinter Steuern nichts; mit ihr hat das Modul
        // zum ersten Mal einen Inhalt.
        s.Ressource<TaxYear>(_ =>
            !ModulePermissions.Any(m => m.UserId == CurrentUserId
                                        && m.Module == AppModule.Steuern
                                        && m.Level == AccessLevel.None));

        // Ein Vorgang gehört dem Haushalt. Was er von der Sache dahinter verrät, hängt daran
        // und nicht hier: Der abgeleitete Vorgang erbt die Sichtbarkeit seiner Quelle, und das
        // steht im TaskService. Hier steht die zweite, gröbere Tür.
        s.Ressource<TaskItem>(_ =>
            !ModulePermissions.Any(m => m.UserId == CurrentUserId
                                        && m.Module == AppModule.Aufgaben
                                        && m.Level == AccessLevel.None));

        // Die Mail teilt die Tür ihres Vorgangs. Eine eigene Regel wäre eine zweite Stelle,
        // an der dasselbe steht — und zwei Stellen laufen auseinander, still und je für sich
        // richtig aussehend.
        s.Ressource<TaskMail>(_ =>
            !ModulePermissions.Any(m => m.UserId == CurrentUserId
                                        && m.Module == AppModule.Aufgaben
                                        && m.Level == AccessLevel.None));

        // Ein Termin steht dem Haushalt offen, bis jemand ihn auf „privat“ stellt. Danach sieht
        // ihn nur noch, wer ihn angelegt hat.
        //
        // **Ohne Sitzung ist CurrentUserId null** — dann fällt die zweite Zeile aus und nur die
        // haushaltsweiten bleiben. Das ist die richtige Richtung: weniger, nie mehr. Ein
        // Hintergrundlauf ohne angemeldeten Benutzer sieht private Termine also nicht, und das
        // soll er auch nicht.
        s.Ressource<Appointment>(a =>
            (!a.PrivateToOwner || a.OwnerUserId == CurrentUserId)
            && !ModulePermissions.Any(m => m.UserId == CurrentUserId
                                           && m.Module == AppModule.Aufgaben
                                           && m.Level == AccessLevel.None));

        // Ein laufender Vertrag und die Rechnung dazu gehören dem Haushalt. Ein eigenes Modul,
        // seit 09.12.2026: Wohnen wäre falsch, weil nur ein Teil der Verträge an einer
        // Immobilie hängt, und Finanzen legte sie mit Konto, Darlehen, Depot und Anschaffung
        // unter einen Schalter.
        s.Ressource<Contract>(_ =>
            !ModulePermissions.Any(m => m.UserId == CurrentUserId
                                        && m.Module == AppModule.Vertraege
                                        && m.Level == AccessLevel.None));

        s.Ressource<Invoice>(_ =>
            !ModulePermissions.Any(m => m.UserId == CurrentUserId
                                        && m.Module == AppModule.Vertraege
                                        && m.Level == AccessLevel.None));

        // ── Geerbte Regel ──────────────────────────────────────────────────────────────────

        // Eine Buchung ist eine Aussage über ein Konto, ein Kontrollpunkt ebenso. Beide trugen
        // die Kontobedingung bisher abgeschrieben; jetzt setzt der Übersetzer sie durch den
        // Verweis hindurch ein. Ausgeschrieben wird sie weiterhin — dass EF einen Filter über die
        // Navigation von allein mitzieht, ist keine Zusicherung, auf die man bauen darf.
        s.Abhaengig<Transaction, Account>(t => t.Account!);
        s.Abhaengig<BalanceCheckpoint, Account>(k => k.Account!);

        // Seit Stufe 5. Wer eine Sache einschränkbar macht, muss im selben Zug sagen, was an ihr
        // hängt — sonst stellt jemand ein Depot auf „nur ich“ und seine Posten stehen weiter da.
        s.Abhaengig<PolicyReport, Policy>(r => r.Policy!);
        s.Abhaengig<WorkAgreement, Employment>(v => v.Employment!);
        s.Abhaengig<DepotStatement, Depot>(a => a.Depot!);
        s.Abhaengig<DepotStatementPosition, DepotStatement>(p => p.Statement!);
        s.Abhaengig<DepotTrade, Depot>(g => g.Depot!);
        s.Abhaengig<PortfolioPosition, Depot>(p => p.Depot!);

        // Der Eigentumsanteil hängt pflichtig am Objekt und trägt Prozentsatz und
        // eingebrachtes Eigenkapital. Bliebe er haushaltsweit, stünde bei zugedrehtem
        // Wohnen der verborgene Besitz in der Nebentabelle offen da — dieselbe Form wie
        // die Lücken aus Abschnitt 7.5.
        s.Abhaengig<PropertyShare, Property>(a => a.Property!);

        // Grundpreis und Arbeitspreis hängen pflichtig am Vertrag. Blieben sie haushaltsweit,
        // stünden die Konditionen eines verborgenen Vertrags in der Nebentabelle offen da.
        s.Abhaengig<ContractFact, Contract>(k => k.Contract!);

        // ── Die Anlage im Haus ──
        //
        // Als eigene Ressource und nicht als Abhängige, obwohl Abhängig dasselbe läse. Der
        // Grund steht auf der Schreibseite: Die Wartung zeigt auf die Anlage, und wer über eine
        // Wartung bestimmt, muss über ihren Träger bestimmen können. Eine Abhängige regiert
        // nichts, dann zeigte die Wartung auf eine Kennung aus einer anderen Tabelle.
        //
        // **Beide Bedingungen, obwohl die zweite die erste schon enthält.** Die Unterabfrage auf
        // die Immobilie zieht deren Lesefilter mit, und darin steht das Modul bereits. Trotzdem
        // steht es hier noch einmal ausgeschrieben:
        //
        //   Erstens verlangt es die Prüfung Jede_Ressource_mit_Modul_fragt_das_Modulrecht, und
        //   das zu Recht — sie liest den Wortlaut und soll grob sein. Ein Modulschutz, der nur
        //   mittelbar wirkt, sähe für sie aus wie ein vergessener, und eine Ausnahme dafür
        //   machte sie für jede künftige Ressource stumpf.
        //
        //   Zweitens trägt die Unterabfrage ihren eigenen Wert: Bekommt die Immobilie eines
        //   Tages eine Freigabestufe, erbt die Anlage sie ohne eine Zeile hier.
        s.Ressource<BuildingComponent>(a =>
            !ModulePermissions.Any(m => m.UserId == CurrentUserId
                                        && m.Module == AppModule.Wohnen
                                        && m.Level == AccessLevel.None)
            && Properties.Any(o => o.Id == a.PropertyId));

        // ── Was an einer Sache getan wurde ──
        //
        // Die Wartung zeigt über Artgrenzen, sie hat also keine eine Seite, an der sie hängen
        // könnte. Der Filter zählt die erlaubten Trägerarten deshalb einzeln auf und fragt je
        // Art in deren Tabelle nach — und weil jede dieser Tabellen ihren eigenen Lesefilter
        // trägt, erbt die Wartung ihn ohne eine Zeile Dienstlogik.
        //
        // **Die Richtung ist die sichere.** Die Zweige sind mit ODER verknüpft: Eine Art, die
        // hier fehlt, fällt durch alle und ist damit unsichtbar — nicht offen. Dass keine
        // fehlt, hält eine Prüfung fest (WartungsrechteTests).
        //
        // Dieselbe Form wie bei Vorgang und Beleg, nur eine Ebene tiefer: Dort trägt ein Dienst
        // die Sichtbarkeit nach, hier steht sie im Filter. Der Unterschied zählt, sobald ein
        // zweiter Weg auf dieselbe Tabelle zeigt — der Dienst kennt ihn dann nicht.
        s.Ressource<MaintenanceRecord>(_ =>
            (_.TargetType == LinkTargetType.BuildingComponent
             && BuildingComponents.Any(a => a.Id == _.TargetId))
            || (_.TargetType == LinkTargetType.Vehicle
                && Vehicles.Any(f => f.Id == _.TargetId))
            || (_.TargetType == LinkTargetType.Property
                && Properties.Any(o => o.Id == _.TargetId)));

        // ── Geerbte Regel, wenn der Verweis gesetzt ist ────────────────────────────────────
        //
        // Diese drei hängen freiwillig an einer Sache. Steht dort nichts, hängen sie an nichts —
        // und gelten dann wie bisher für den ganzen Haushalt. Sie fest einzuordnen hieße, jede
        // Zeile ohne Verweis verschwinden zu lassen; das wäre kein Schutz.
        //
        // Ladestrom hing bis zum 08.12.2026 am Fahrzeug, obwohl beide Verweise dastehen. Der
        // Kommentar an der Ablesung sagte die ganze Zeit das Gegenteil, und er hat recht: Der
        // Zähler hängt an der Wand, nicht im Auto. Ein Wechsel des Dienstwagens bricht die Reihe
        // der Stände nicht, und abgerechnet wird gegenüber dem Arbeitgeber. Welches Fahrzeug
        // geladen wurde, ist eine Angabe auf dem Blatt — sie gehört dorthin, trägt die Zeile
        // aber nicht. Entwurf 7.2, am 08.12.2026 entschieden.
        //
        // Der Satz zieht mit. Er stand bei den Stammdaten des Haushalts, und der Verweis auf
        // das Arbeitsverhältnis galt dort als bloße Herkunftsangabe. Das hält nicht mehr: Ein
        // Satz je Kilowattstunde, ein Geltungstag und der Arbeitgeber daneben sagen, was
        // jemand mit seinem Arbeitgeber vereinbart hat. Steht die Stelle auf „nur ich“, soll
        // das nicht über den Tarif danebenstehen.
        s.AbhaengigWennGesetzt<Payslip, Employment>(z => z.Employment!, z => z.EmploymentId);
        s.AbhaengigWennGesetzt<ChargingReading, Employment>(l => l.Employment!, l => l.EmploymentId);
        s.AbhaengigWennGesetzt<ChargingStatement, Employment>(a => a.Employment!, a => a.EmploymentId);
        s.AbhaengigWennGesetzt<ChargingRate, Employment>(t => t.Employment!, t => t.EmploymentId);

        // ── Haushaltsweit, aber auffällig ──────────────────────────────────────────────────
        //
        // Diese vier hängen über einen Pflichtverweis an einer Sache, die nicht jeder sieht.
        // Heute sind sie trotzdem für den ganzen Haushalt sichtbar — das war nie entschieden,
        // es ist einfach so gewachsen. Aufgefallen am 07.12.2026 beim Aufschreiben dieser Liste:
        //
        //   AccountShare       verrät, dass es ein privates Konto gibt und wer es sehen darf
        //   BankTransfer       Überweisungen eines Kontos, das der Lesende nicht sehen darf
        //   DocumentExtraction der ausgelesene Text eines Belegs, der auf „nur ich“ steht
        //   DocumentLink       die Verknüpfung eines solchen Belegs an Vertrag oder Rechnung
        //
        // Sie als Abhaengig einzuordnen wäre eine Zeile Arbeit und eine Verhaltensänderung:
        // Zeilen, die heute auf Seiten stehen, verschwänden. Darum hier nur vermerkt.
        s.Haushaltsweit<AccountShare>();
        s.Abhaengig<BankTransfer, Account>(u => u.Account!);
        s.Abhaengig<DocumentExtraction, Document>(a => a.Document!);

        // Der Umschlag teilt die Tuer seines Belegs: Wer den Beleg sehen darf, darf auch
        // wissen, womit er kam. Eine eigene Regel waere eine zweite Stelle fuer dieselbe
        // Aussage.
        s.Abhaengig<DocumentMail, Document>(m => m.Document!);
        s.Abhaengig<DocumentTextCache, Document>(t => t.Document!);
        s.Abhaengig<DocumentLink, Document>(v => v.Document!);

        // Der Ordner ist ein leeres Fach und haengt an keinem Beleg -- er bleibt stehen, wenn
        // alles daraus verschwindet. Darum haushaltsweit und nicht abhaengig: Wer die Ablage
        // sieht, sieht ihre Faecher. Was darin liegt, entscheidet weiter jeder Beleg fuer sich;
        // ein Fach gibt nichts preis als seinen Namen. Wer ihn so waehlt, dass er etwas verraet,
        // trifft dieselbe Entscheidung wie bei einem Belegtitel.
        s.Haushaltsweit<DocumentFolder>();

        // Eine fünfte fiel am 08.12.2026 beim Einordnen der neuen Ressourcen auf —
        // ReportView — und ist noch am selben Tag entschieden worden; sie steht jetzt weiter
        // unten bei den Rechten, mit eigener Regel.
        //
        // Von den beiden, die an einer einschränkbaren Sache hingen und trotzdem offen blieben,
        // ist eine am 08.12.2026 umgezogen — der Ladestromsatz, oben bei den freiwilligen
        // Verweisen. Eine bleibt:
        //
        //   Property      verweist freiwillig auf ein Darlehen; das Haus ist die größere Sache,
        //                 nicht das Darlehen. Eine eigene Freigabetabelle für Objekte gehört zu
        //                 7.5 und ist nicht entschieden
        //
        // Die acht neuen Freigabelisten stehen hier aus demselben Grund wie AccountShare: Wer
        // Rechte einstellen soll, muss sie sehen. Neun Tabellen mit derselben Einordnung sind
        // eine Entscheidung an einer Stelle; Entwurf 7.4 fragt sie.
        //
        // Am 08.12.2026 gemessen, und der Befund ist schärfer als „noch nicht entschieden“:
        // Eine Freigabeliste kann gar nicht an ihrer Sache hängen. Die Sichtbarkeitsregel der
        // Sache fragt die Liste selbst (Shares.Any), die Liste fragte dann die Regel der Sache
        // — ein Kreis, den EF beim Auflösen der Filter in einen Stapelüberlauf läuft. Probe:
        // AccountShare allein umgehängt, Lauf nach 209 Prüfungen abgebrochen.
        //
        // Zu schließen wären sie nur, wenn die Freigabezeile Eigentümer und Freigabestufe ihrer
        // Sache als eigene Spalten mitführte. Das ist eine zweite Wahrheit über dieselbe Sache,
        // und die läuft irgendwann auseinander.
        s.Haushaltsweit<PolicyShare>();
        s.Haushaltsweit<VehicleShare>();
        s.Haushaltsweit<DocumentShare>();
        s.Haushaltsweit<LoanShare>();
        s.Haushaltsweit<DepotShare>();
        s.Haushaltsweit<PurchaseShare>();
        s.Haushaltsweit<EmploymentShare>();
        s.Haushaltsweit<MedicalBillShare>();

        // ── Rechte ─────────────────────────────────────────────────────────────────
        //
        // Ein Modulrecht sagt, was ein Benutzer in einem Fachgebiet darf. Dass jeder im Haushalt
        // es lesen kann, ist die Vorsicht und nicht das Ziel: Niemand liest die Tabelle bisher,
        // die Frage ist also noch frei. Enger zu beginnen hiesse, dem Eigner die Rechte der
        // anderen zu verbergen — und genau die muss er einstellen koennen. Abschnitt 7.4 des
        // Entwurfs fragt dasselbe fuer Freigaben und ist offen.
        s.Haushaltsweit<ModulePermission>();

        // Das Protokoll sieht nur der Inhaber. Eines, das jeder lesen kann, verraet selbst, was
        // es schuetzen soll — etwa dass eine private Sache an jemanden freigegeben wurde. Der
        // Endpunkt verlangt dieselbe Rolle noch einmal; hier steht sie, damit kein anderer Weg
        // daran vorbeifuehrt.
        s.Ressource<AuditEntry>(a => CurrentUserRole == HouseholdRole.Owner);

        // Eine gespeicherte Auswertung gehört dem, der sie angelegt hat. Ihr eigener Kommentar
        // sagt das seit jeher, die Einordnung sagte bis zum 08.12.2026 etwas anderes: Sie stand
        // bei den Stammdaten des Haushalts. Dabei trägt sie die Buchungen, die jemand aus seiner
        // Rechnung genommen hat — und die können auf Konten liegen, die ein anderes Mitglied gar
        // nicht sieht.
        //
        // Auf dem Bildschirm ändert die Regel nichts: Der Dienst fragte den Eigner schon an
        // allen drei Stellen ab, beim Auflisten, beim Doppelnamen und beim Löschen. Sie ändert,
        // woran der Schutz hängt — an drei handgeschriebenen Bedingungen oder am Modell. Eine
        // vierte Abfrage, die die Bedingung vergisst, kann jetzt nichts mehr verraten.
        s.Ressource<ReportView>(v => v.OwnerUserId == CurrentUserId);

        // Dasselbe für das Postfach, und aus demselben Grund: Es gehört einem Menschen. Ein
        // Mitbewohner sieht weder das Konto noch eine einzige Mail darin. Was daraus ein
        // Vorgang wird, ist danach gemeinsam — das ist die Grenze, und sie verläuft hier.
        s.Ressource<MailAccount>(k => k.OwnerUserId == CurrentUserId);

        // Und der Verteiler mit ihm: Im Eintrag steht der Betreff einer Mail aus genau
        // diesem Postfach. Haushaltsweit waere er eine Hintertuer in fremde Post.
        s.Ressource<Newsletter>(n => n.OwnerUserId == CurrentUserId);

        // ── Stammdaten: Regeln und Einstellungen des Haushalts ─────────────────────────────
        s.Haushaltsweit<Budget>();
        s.Haushaltsweit<CategorizationRule>();
        s.Haushaltsweit<Category>();
        s.Haushaltsweit<DocumentType>();
        s.Haushaltsweit<FilingRule>();
        s.Haushaltsweit<ImportProfile>();

        // ── Was dem Haushalt gehört und ihn als Ganzes betrifft ────────────────────────────
        s.Haushaltsweit<Quote>();
        s.Haushaltsweit<QuoteRun>();
        s.Haushaltsweit<ScanInboxItem>();

        // ── Geldanlage ─────────────────────────────────────────────────────────────────────
        s.Haushaltsweit<NetWorthSnapshot>();
        s.Haushaltsweit<PortfolioSnapshot>();
        s.Haushaltsweit<SecurityState>();

        // ── Ladestrom ──────────────────────────────────────────────────────────────────────

        // ── Personenbezogen, und darum später enger ────────────────────────────────────────
        //
        // Gehalt, Krankengeschichte und Versicherungen betreffen einen einzelnen Menschen. Der
        // Projektauftrag will sie geschützt; Entscheidung 7.1 aus dem Entwurf sagt, wie. Dafür
        // braucht es erst die Person an den Datensätzen und das Protokoll — bis dahin bleibt es
        // beim heutigen Verhalten, und zwar hier festgehalten statt stillschweigend.
        s.Haushaltsweit<Person>();

        return s;
    }

    /// <summary>
    /// Hängt den Abfragefilter an jede Entität, die <see cref="IHouseholdOwned"/> trägt.
    /// </summary>
    /// <remarks>
    /// <para>Der Haushalt kommt als Eigenschaft dieses Kontexts in den Ausdruck, nicht als Wert.
    /// Sonst brennte die Kennung beim Modellbau fest, und der erste Kontext entschiede für alle
    /// folgenden mit.</para>
    /// <para>Bleibt <see cref="CurrentHouseholdId"/> auf 0, findet der Filter nichts — der
    /// Standardfall ist „nichts sichtbar“, nicht „alles sichtbar“. Ein vergessenes Setzen führt
    /// damit zu einer leeren Antwort, nicht zu fremden Daten.</para>
    /// <para>Die Anmeldedaten (Benutzer, Sitzungen, Einladungen, Reset-Token) bleiben ungefiltert:
    /// Sie werden gebraucht, <em>bevor</em> ein Haushalt feststeht. Ihre Abfragen tragen die
    /// Haushaltsbedingung ausdrücklich.</para>
    /// </remarks>
    private void ApplySichtbarkeit(ModelBuilder b)
        => Einordnung().Anwenden(
            b, Expression.Property(Expression.Constant(this), nameof(CurrentHouseholdId)));

    private static void ConfigureSharing(ModelBuilder b)
    {
        b.Entity<AccountShare>(e =>
        {
            e.Property(x => x.MonthlyTarget).HasConversion(NullableMoneyConverter);

            e.HasOne(x => x.Account).WithMany(a => a.Shares)
                .HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);

            e.HasOne(x => x.User).WithMany()
                .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);

            // Zweimal dieselbe Freigabe waere keine zweite Berechtigung, nur eine zweite Zeile.
            e.HasIndex(x => new { x.AccountId, x.UserId }).IsUnique();
        });

        b.Entity<Account>()
            .HasOne(a => a.Owner).WithMany()
            .HasForeignKey(a => a.OwnerUserId).OnDelete(DeleteBehavior.SetNull);

        Freigabe<PolicyShare, Policy>(
            b, f => f.Policy, r => r.Shares, f => new { f.PolicyId, f.UserId });

        Freigabe<VehicleShare, Vehicle>(
            b, f => f.Vehicle, r => r.Shares, f => new { f.VehicleId, f.UserId });

        Freigabe<DocumentShare, Document>(
            b, f => f.Document, r => r.Shares, f => new { f.DocumentId, f.UserId });

        Freigabe<LoanShare, Loan>(
            b, f => f.Loan, r => r.Shares, f => new { f.LoanId, f.UserId });

        Freigabe<DepotShare, Depot>(
            b, f => f.Depot, r => r.Shares, f => new { f.DepotId, f.UserId });

        Freigabe<PurchaseShare, Purchase>(
            b, f => f.Purchase, r => r.Shares, f => new { f.PurchaseId, f.UserId });

        Freigabe<EmploymentShare, Employment>(
            b, f => f.Employment, r => r.Shares, f => new { f.EmploymentId, f.UserId });

        Freigabe<MedicalBillShare, MedicalBill>(
            b, f => f.MedicalBill, r => r.Shares, f => new { f.MedicalBillId, f.UserId });

        // Der Eigentuemer ist freiwillig und bleibt es: Geht ein Zugang, faellt die Sache an den
        // Haushalt zurueck, statt mit zu verschwinden.
        Eigentuemer<Policy>(b, r => r.Owner, r => r.OwnerUserId);
        Eigentuemer<Vehicle>(b, r => r.Owner, r => r.OwnerUserId);
        Eigentuemer<Loan>(b, r => r.Owner, r => r.OwnerUserId);
        Eigentuemer<Depot>(b, r => r.Owner, r => r.OwnerUserId);
        Eigentuemer<Purchase>(b, r => r.Owner, r => r.OwnerUserId);
        Eigentuemer<Employment>(b, r => r.Owner, r => r.OwnerUserId);
        Eigentuemer<MedicalBill>(b, r => r.Owner, r => r.OwnerUserId);
    }

    /// <summary>
    /// Der einheitliche Zuschnitt einer Freigabetabelle — einmal geschrieben, achtmal benutzt.
    /// </summary>
    /// <remarks>
    /// Acht fast gleiche Bloecke waeren acht Gelegenheiten, einen davon anders zu schreiben.
    /// Der Fremdschluessel auf die Sache steht nicht dabei: Er heisst wie die Navigation plus
    /// <c>Id</c>, und das findet EF von allein.
    /// </remarks>
    private static void Freigabe<TFreigabe, TSache>(
        ModelBuilder b,
        Expression<Func<TFreigabe, TSache?>> sache,
        Expression<Func<TSache, IEnumerable<TFreigabe>?>> liste,
        Expression<Func<TFreigabe, object?>> eindeutig)
        where TFreigabe : Freigabe
        where TSache : class
        => b.Entity<TFreigabe>(e =>
        {
            // Geht die Sache, geht ihre Freigabe mit. Eine Freigabe auf nichts waere keine.
            e.HasOne(sache).WithMany(liste).OnDelete(DeleteBehavior.Cascade);

            // Dasselbe fuer den Zugang — anders als die Person, die bleibt.
            e.HasOne(x => x.User).WithMany()
                .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);

            // Zweimal dieselbe Freigabe waere keine zweite Berechtigung, nur eine zweite Zeile.
            e.HasIndex(eindeutig).IsUnique();

            // In dieser Richtung fragt der Filter: Was darf dieser eine Benutzer sehen?
            e.HasIndex(x => x.UserId);
        });

    /// <summary>Der freiwillige Eigentuemer einer Sache.</summary>
    private static void Eigentuemer<T>(
        ModelBuilder b, Expression<Func<T, User?>> wer, Expression<Func<T, object?>> schluessel)
        where T : class
        => b.Entity<T>().HasOne(wer).WithMany()
            .HasForeignKey(schluessel).OnDelete(DeleteBehavior.SetNull);

    private static void ConfigureAuth(ModelBuilder b)
    {
        b.Entity<Household>(e => e.Property(x => x.Name).HasMaxLength(120).IsRequired());

        b.Entity<User>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.Email).HasMaxLength(200).IsRequired();
            e.Property(x => x.PasswordHash).HasMaxLength(400).IsRequired();

            // Base32 eines 20-Byte-Geheimnisses sind 32 Zeichen; die Grenze laesst Luft fuer
            // ein laengeres, falls der Standard eines Tages mehr verlangt.
            e.Property(x => x.TwoFactorSecret).HasMaxLength(64);

            // Eine Adresse meldet sich genau einmal an, über alle Haushalte hinweg.
            e.HasIndex(x => x.Email).IsUnique();

            e.HasOne(x => x.Household).WithMany(h => h.Users)
                .HasForeignKey(x => x.HouseholdId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<UserSession>(e =>
        {
            e.Property(x => x.Device).HasMaxLength(200);
            e.HasIndex(x => x.UserId);
            e.HasOne(x => x.User).WithMany(u => u.Sessions)
                .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Invitation>(e =>
        {
            e.Property(x => x.Code).HasMaxLength(20).IsRequired();
            e.HasIndex(x => x.Code).IsUnique();
            e.HasOne(x => x.Household).WithMany(h => h.Invitations)
                .HasForeignKey(x => x.HouseholdId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<PasswordResetToken>(e =>
        {
            e.Property(x => x.TokenHash).HasMaxLength(120).IsRequired();
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasOne(x => x.User).WithMany()
                .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    /// <summary>
    /// Modulrechte: je Benutzer und Modul hoechstens eines.
    /// </summary>
    /// <remarks>
    /// <para>Der eindeutige Index ist die Regel selbst. Zwei Eintraege fuer dasselbe Modul
    /// waeren zwei Antworten auf dieselbe Frage, und welche gewoenne, haetten die Zeilen
    /// entschieden statt eines Menschen.</para>
    /// <para>Wird der Zugang geloescht, geht das Recht mit — es ist eine Aussage ueber ihn und
    /// ohne ihn sinnlos. Anders als bei der Person, die bleibt.</para>
    /// </remarks>
    private static void ConfigureModulePermissions(ModelBuilder b)
    {
        b.Entity<ModulePermission>(e =>
        {
            e.HasIndex(x => x.HouseholdId);
            e.HasIndex(x => new { x.UserId, x.Module }).IsUnique();

            e.HasOne(x => x.User).WithMany()
                .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    /// <summary>
    /// Das Protokoll: viele Zeilen, wenige Abfragen.
    /// </summary>
    /// <remarks>
    /// Gelesen wird fast immer dasselbe: die juengsten Eintraege eines Haushalts. Der zweite
    /// Index beantwortet die andere Frage, die wirklich vorkommt — was ist mit dieser einen
    /// Sache geschehen.
    /// </remarks>
    private static void ConfigureAudit(ModelBuilder b)
    {
        b.Entity<AuditEntry>(e =>
        {
            e.Property(x => x.Subject).HasMaxLength(100).IsRequired();
            e.Property(x => x.Detail).HasMaxLength(2000);

            e.HasIndex(x => new { x.HouseholdId, x.At });
            e.HasIndex(x => new { x.Subject, x.SubjectId });
        });
    }

    /// <summary>
    /// Die Menschen des Haushalts — mit oder ohne Zugang.
    /// </summary>
    /// <remarks>
    /// <para>Steht bewusst <em>hinter</em> <see cref="ConfigureAuth"/>: Eine Person darf auf
    /// einen Benutzer zeigen, nie umgekehrt. Wer den Pfeil andersherum zöge, könnte einen Zugang
    /// nicht mehr löschen, ohne die Krankengeschichte mitzunehmen.</para>
    /// <para><c>DeleteBehavior.SetNull</c> aus demselben Grund: Verliert jemand seinen Zugang,
    /// bleibt er als Person bestehen. Seine Arztrechnungen gehören weiter ihm.</para>
    /// <para>Zum Haushalt führt dagegen <em>keine</em> Beziehung, nur die blosse Kennung — so
    /// hält es jede Fachentität hier. Die Trennung besorgen der Mandantenfilter und
    /// <c>StampHousehold</c>, nicht ein Fremdschlüssel.</para>
    /// </remarks>
    private static void ConfigurePeople(ModelBuilder b)
    {
        b.Entity<Person>(e =>
        {
            e.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();
            e.Property(x => x.GivenName).HasMaxLength(100);
            e.Property(x => x.FamilyName).HasMaxLength(100);

            e.HasIndex(x => x.HouseholdId);

            // Ein Zugang gehoert zu hoechstens einer Person.
            //
            // Der Filter ist auf SQLite wirkungslos: Dort gelten zwei leere Werte in einem
            // eindeutigen Index ohnehin als verschieden, die vielen Personen ohne Zugang
            // stoeren einander also auch ohne ihn — nachgemessen am 07.12.2026, die Pruefung
            // blieb gruen. Er steht hier allein fuer den Fall, dass die Ablage einmal wechselt:
            // SQL Server haelt zwei leere Werte fuer denselben und liesse dann genau eine
            // einzige Person ohne Zugang zu. Dass er wirkt, kann keine Pruefung dieses
            // Bestandes zeigen; sie laufen alle auf SQLite.
            e.HasIndex(x => x.UserId).IsUnique()
                .HasFilter("\"UserId\" IS NOT NULL");

            e.HasOne(x => x.User).WithMany()
                .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.SetNull);
        });
    }

    private static void ConfigureFinance(ModelBuilder b)
    {
        b.Entity<Account>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.ShortName).HasMaxLength(60).IsRequired();
            e.Property(x => x.BankName).HasMaxLength(120).IsRequired();
            e.Property(x => x.Iban).HasMaxLength(34);
            e.Property(x => x.OpeningBalance).HasConversion(MoneyConverter);
            e.Property(x => x.InterestYearToDate).HasConversion(NullableMoneyConverter);
            e.HasIndex(x => x.HouseholdId);
        });

        b.Entity<BalanceCheckpoint>(e =>
        {
            e.Property(x => x.Balance).HasConversion(MoneyConverter);
            e.Property(x => x.LedgerBalance).HasConversion(MoneyConverter);
            e.Property(x => x.Note).HasMaxLength(300);

            // Verschwindet das Konto, verschwinden seine Kontrollpunkte: Ein festgestellter
            // Stand ohne das Konto, zu dem er gehört, ist keine Aussage mehr.
            e.HasOne(x => x.Account).WithMany()
                .HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Cascade);

            // Gesucht wird immer dasselbe: der jüngste Punkt je Konto.
            e.HasIndex(x => new { x.AccountId, x.AsOf });
        });

        b.Entity<Category>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(80).IsRequired();
            e.HasIndex(x => new { x.HouseholdId, x.Name, x.Direction }).IsUnique();

            // Verschwindet die Person, bleibt die Kategorie: ihre Buchungen haben
            // stattgefunden. Nur die Zurechnung entfällt, und die Gemeinschaftsrechnung
            // sagt das dann — dieselbe Regel wie an der Einlage.
            e.HasOne(x => x.Contributor).WithMany()
                .HasForeignKey(x => x.ContributorUserId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<Transaction>(e =>
        {
            e.Property(x => x.Payee).HasMaxLength(200).IsRequired();
            e.Property(x => x.Note).HasMaxLength(500);
            e.Property(x => x.ImportReference).HasMaxLength(120);
            e.Property(x => x.Amount).HasConversion(MoneyConverter);

            // Verschwindet die Person oder das Objekt, bleibt die Buchung: sie hat stattgefunden.
            // Nur ihre Zurechnung entfällt, und die Beteiligungsrechnung sagt das dann.
            e.HasOne(x => x.DepositUser).WithMany()
                .HasForeignKey(x => x.DepositUserId).OnDelete(DeleteBehavior.SetNull);

            e.HasOne(x => x.Property).WithMany()
                .HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.SetNull);

            e.HasIndex(x => new { x.HouseholdId, x.BookingDate });
            e.HasIndex(x => new { x.HouseholdId, x.ImportReference });

            // Trägt die Idempotenz von POST /api/transactions: derselbe Schlüssel kann nur
            // einmal eine Buchung anlegen, auch wenn der Client die Anfrage wiederholt.
            e.HasIndex(x => x.RequestKey).IsUnique().HasFilter("\"RequestKey\" IS NOT NULL");

            e.HasOne(x => x.Account).WithMany(a => a.Transactions)
                .HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Category).WithMany(c => c.Transactions)
                .HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<CategorizationRule>(e =>
        {
            e.Property(x => x.PayeePattern).HasMaxLength(120).IsRequired();
            e.HasIndex(x => new { x.HouseholdId, x.PayeePattern }).IsUnique();
            e.HasOne(x => x.Category).WithMany(c => c.Rules)
                .HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<FilingRule>(e =>
        {
            // Dieselbe Länge wie der Absender am Scaneingang: Was dort hineinpasst, muss hier
            // als Muster Platz haben, sonst lernte die App Regeln, die ihre eigene Quelle
            // abschneiden.
            e.Property(x => x.SenderPattern).HasMaxLength(160).IsRequired();

            // Ein Absender, eine Regel. Die zweite Zuordnung desselben Absenders überschreibt
            // die erste — so heilt sich eine falsche Regel beim nächsten Beleg selbst.
            e.HasIndex(x => new { x.HouseholdId, x.SenderPattern }).IsUnique();
        });

        b.Entity<Budget>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(80).IsRequired();
            e.Property(x => x.PlannedPerMonth).HasConversion(MoneyConverter);
            e.HasOne(x => x.Category).WithMany(c => c.Budgets)
                .HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Depot>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.Broker).HasMaxLength(120);
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.DepotKind).HasMaxLength(60);
            e.Property(x => x.QuoteSource).HasMaxLength(120);

            // Geld liegt in dieser Datenbank überall als Cent-Ganzzahl, auch hier.
            e.Property(x => x.StatedValue).HasConversion(NullableMoneyConverter);

            e.HasOne(x => x.Account).WithMany()
                .HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<PortfolioPosition>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(160).IsRequired();
            e.Property(x => x.Isin).HasMaxLength(12).IsRequired();
            e.Property(x => x.Price).HasConversion(MoneyConverter);
            e.Property(x => x.CostBasis).HasConversion(MoneyConverter);
            e.HasOne(x => x.Depot).WithMany(d => d.Positions)
                .HasForeignKey(x => x.DepotId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Loan>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.Lender).HasMaxLength(120).IsRequired();
            e.Property(x => x.RemainingDebt).HasConversion(MoneyConverter);
            e.Property(x => x.Installment).HasConversion(MoneyConverter);

            // Wie am Vertrag: Verschwindet das Konto, bleibt das Darlehen — es ist nicht
            // getilgt, nur sein Abgangsweg ist unbekannt.
            e.HasOne(x => x.Account).WithMany()
                .HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<ImportProfile>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.BankName).HasMaxLength(120).IsRequired();
            e.Property(x => x.Format).HasMaxLength(40).IsRequired();
        });

        b.Entity<NetWorthSnapshot>(e =>
        {
            e.Property(x => x.Value).HasConversion(MoneyConverter);
            e.HasIndex(x => new { x.HouseholdId, x.Month }).IsUnique();
        });

        b.Entity<PortfolioSnapshot>(e =>
        {
            e.Property(x => x.Value).HasConversion(MoneyConverter);
            e.HasIndex(x => new { x.HouseholdId, x.Month }).IsUnique();
        });

        b.Entity<SecurityState>(e => e.HasIndex(x => x.HouseholdId).IsUnique());
    }

    private static void ConfigureDocuments(ModelBuilder b)
    {
        b.Entity<DocumentType>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();

            // Nur gepflegte Typen belegen ihren Namen. Ein stillgelegter steht in keiner Liste
            // — bliebe er im Index, käme die Meldung „Einen Dokumenttyp ‚Police‘ gibt es schon“
            // über einer Liste, in der keiner steht.
            e.HasIndex(x => new { x.HouseholdId, x.Name })
                .IsUnique()
                .HasFilter("\"IsRetired\" = 0");
        });

        b.Entity<Document>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.Description).HasMaxLength(1000);
            e.Property(x => x.RelativePath).HasMaxLength(500).IsRequired();
            e.Property(x => x.FileName).HasMaxLength(255).IsRequired();
            e.Property(x => x.Extension).HasMaxLength(16);
            e.Property(x => x.Tags).HasMaxLength(400);
            e.Property(x => x.ContentHash).HasMaxLength(64);

            e.HasIndex(x => new { x.HouseholdId, x.DocumentDate });

            // Nach dem Abdruck wird bei jeder Einlieferung gesucht. Nicht eindeutig: dieselbe
            // Datei zweimal abzulegen bleibt möglich, wenn ein Mensch es will — abgewiesen wird
            // sie an der Einlieferung und nicht von der Datenbank.
            e.HasIndex(x => new { x.HouseholdId, x.ContentHash });

            // Dieselbe Datei zweimal einzuhängen wäre ein Fehler, kein Merkmal.
            e.HasIndex(x => new { x.HouseholdId, x.RelativePath }).IsUnique();

            e.HasOne(x => x.DocumentType).WithMany(t => t.Documents)
                .HasForeignKey(x => x.DocumentTypeId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<DocumentFolder>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(60).IsRequired();

            // Zwei gleichnamige Geschwister waeren zwei Wege mit demselben Schild. Der Index
            // steht auf ParentId mit, weil derselbe Name unter verschiedenen Eltern richtig
            // ist: „Vertraege" unter Wohnen und unter Arbeit sind zwei Sachen.
            e.HasIndex(x => new { x.HouseholdId, x.Area, x.ParentId, x.Name }).IsUnique();

            // Restrict und nicht Cascade: Ein geloeschter Ordner darf seine Unterordner nicht
            // stillschweigend mitnehmen. Der Dienst weist das Loeschen vorher ab und sagt,
            // was noch darin liegt.
            e.HasOne(x => x.Parent).WithMany(x => x.Children)
                .HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Document>(e =>
        {
            // SetNull: Faellt ein Ordner weg, liegt der Beleg wieder unmittelbar im Bereich.
            // Cascade wuerde den Beleg mitloeschen -- das Blatt wegen des Ordners.
            e.HasOne(x => x.Folder).WithMany()
                .HasForeignKey(x => x.FolderId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<DocumentLink>(e =>
        {
            e.HasIndex(x => new { x.HouseholdId, x.TargetType, x.TargetId });
            e.HasIndex(x => new { x.DocumentId, x.TargetType, x.TargetId }).IsUnique();
            e.HasOne(x => x.Document).WithMany(d => d.Links)
                .HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    private static void ConfigureDomain(ModelBuilder b)
    {
        b.Entity<MedicalBill>(e =>
        {
            e.Property(x => x.Provider).HasMaxLength(160).IsRequired();
            e.Property(x => x.BillNumber).HasMaxLength(60);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.GrossAmount).HasConversion(MoneyConverter);
            e.Property(x => x.OwnShare).HasConversion(MoneyConverter);
            e.Property(x => x.ExpectedReimbursement).HasConversion(MoneyConverter);
            e.Property(x => x.ActualReimbursement).HasConversion(NullableMoneyConverter);
            e.HasIndex(x => new { x.HouseholdId, x.Status });
        });

        b.Entity<Vehicle>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.Plate).HasMaxLength(20).IsRequired();
            e.Property(x => x.Usage).HasMaxLength(80);

            // Dieselbe Regel wie überall: Beträge liegen als Cent in einem long.
            e.Property(x => x.GrossListPrice).HasConversion(NullableMoneyConverter);
            e.Property(x => x.TaxableSharePercent).HasPrecision(5, 2);

            // Die Versicherung wird verknüpft, nicht besessen — sie überlebt das Fahrzeug.
            e.HasOne(x => x.Policy).WithMany()
                .HasForeignKey(x => x.PolicyId).OnDelete(DeleteBehavior.SetNull);

            // Das Arbeitsverhältnis ebenso. Endet es, bleibt das Fahrzeug stehen: der
            // geldwerte Vorteil entfällt dann, das Objekt nicht.
            e.HasOne(x => x.Employment).WithMany()
                .HasForeignKey(x => x.EmploymentId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<Purchase>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.Vendor).HasMaxLength(120);
            e.Property(x => x.Note).HasMaxLength(500);

            // Dieselbe Regel wie überall: Beträge liegen als Cent in einem long. SQLite kennt
            // keinen dezimalen Typ, und als TEXT wären Summen und Sortierungen in SQL falsch.
            e.Property(x => x.Price).HasConversion(NullableMoneyConverter);

            // Verschwindet die Buchung, bleibt die Anschaffung: Gekauft wurde sie trotzdem.
            e.HasOne(x => x.Transaction).WithMany()
                .HasForeignKey(x => x.TransactionId).OnDelete(DeleteBehavior.SetNull);

            // Die Anschaffung überlebt die Immobilie: Ein gekaufter Gegenstand ist eine
            // Tatsache, das Objekt war nur seine Schublade. Dasselbe Verhalten wie bei der
            // Kfz-Police am Fahrzeug.
            e.HasOne(x => x.Property).WithMany()
                .HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.SetNull);

            e.HasIndex(x => new { x.HouseholdId, x.Name });
        });

        b.Entity<ScanInboxItem>(e =>
        {
            e.Property(x => x.Sender).HasMaxLength(160);
            e.HasOne(x => x.Document).WithMany()
                .HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Cascade);

            // Wird das ältere Dokument gelöscht, verliert der Eintrag seinen Verweis und bleibt
            // stehen. Ihn mitzureißen hieße, einen wartenden Beleg verschwinden zu lassen, weil
            // jemand einen ganz anderen aufgeräumt hat.
            e.HasOne<Document>().WithMany()
                .HasForeignKey(x => x.DuplicateOfDocumentId).OnDelete(DeleteBehavior.SetNull);

            e.HasIndex(x => x.FiledAt);
        });

        b.Entity<DepotTrade>(e =>
        {
            e.Property(x => x.SecurityName).HasMaxLength(200).IsRequired();
            e.Property(x => x.Isin).HasMaxLength(12).IsRequired();
            e.Property(x => x.Wkn).HasMaxLength(12);
            e.Property(x => x.ImportReference).HasMaxLength(120).IsRequired();

            e.Property(x => x.Value).HasConversion(MoneyConverter);
            e.Property(x => x.Fee).HasConversion(MoneyConverter);

            // Kurs und Stückzahl bleiben Dezimalzahlen: Broker rechnen mit mehr als zwei
            // Nachkommastellen, und auf Cent gerundet ergäbe Stück × Kurs nicht mehr den Wert.
            e.Property(x => x.Price).HasPrecision(18, 6);
            e.Property(x => x.Quantity).HasPrecision(18, 6);

            e.HasOne(x => x.Depot).WithMany()
                .HasForeignKey(x => x.DepotId).OnDelete(DeleteBehavior.Cascade);

            // Ein Satz je Ausführung. Der Index trägt die Duplikatprüfung und verhindert sie
            // auch dann, wenn zwei Importe gleichzeitig laufen.
            e.HasIndex(x => new { x.HouseholdId, x.ImportReference }).IsUnique();
        });

        b.Entity<PropertyShare>(e =>
        {
            e.Property(x => x.Equity).HasConversion(MoneyConverter);
            e.Property(x => x.Percent).HasPrecision(9, 4);

            e.HasOne(x => x.Property).WithMany(p => p.Shares)
                .HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.Cascade);

            e.HasOne(x => x.User).WithMany()
                .HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);

            // Eine Person, ein Anteil je Objekt. Zwei Zeilen für dieselbe Person ergäben zwei
            // Anteile, die zusammen nichts bedeuten.
            e.HasIndex(x => new { x.HouseholdId, x.PropertyId, x.UserId }).IsUnique();
        });

        b.Entity<PolicyReport>(e =>
        {
            e.Property(x => x.Value).HasConversion(MoneyConverter);
            e.Property(x => x.BaseValue).HasConversion(NullableMoneyConverter);
            e.Property(x => x.AccruedBonus).HasConversion(NullableMoneyConverter);
            e.Property(x => x.Source).HasMaxLength(80).IsRequired();

            e.HasOne(x => x.Policy).WithMany(p => p.Reports)
                .HasForeignKey(x => x.PolicyId).OnDelete(DeleteBehavior.Cascade);

            // Verschwindet das Dokument, bleibt der Stand: gemeldet wurde er trotzdem. Nur die
            // ausgelesenen Werte sind dann nicht mehr einblendbar.
            e.HasOne(x => x.Document).WithMany()
                .HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.SetNull);

            // Ein Bericht je Vertrag und Stichtag. Ein zweiter Statusreport zum selben Tag
            // aktualisiert, statt die Reihe zu verdoppeln.
            e.HasIndex(x => new { x.HouseholdId, x.PolicyId, x.AsOf }).IsUnique();
        });

        b.Entity<Quote>(e =>
        {
            e.Property(x => x.Isin).HasMaxLength(12).IsRequired();
            e.Property(x => x.Currency).HasMaxLength(3).IsRequired();
            e.Property(x => x.Source).HasMaxLength(80).IsRequired();

            // Kurse mit sechs Nachkommastellen wie überall im Depot: auf Cent gerundet ergäbe
            // Stück × Kurs nicht mehr den Wert, der in derselben Zeile steht.
            e.Property(x => x.Close).HasPrecision(18, 6);

            // Ein Kurs je Papier und Tag. Der Index trägt die Aktualisierung beim erneuten
            // Abruf und verhindert Doppelte auch bei zwei gleichzeitigen Durchgängen.
            e.HasIndex(x => new { x.HouseholdId, x.Isin, x.Date }).IsUnique();
        });

        b.Entity<QuoteRun>(e =>
        {
            e.Property(x => x.Source).HasMaxLength(80).IsRequired();
            e.Property(x => x.Problem).HasMaxLength(400);

            e.HasIndex(x => new { x.HouseholdId, x.FinishedAt });
        });

        b.Entity<DepotStatement>(e =>
        {
            e.Property(x => x.DepotNumber).HasMaxLength(60);
            e.Property(x => x.Reference).HasMaxLength(60);
            e.Property(x => x.Custodian).HasMaxLength(200);

            e.HasOne(x => x.Depot).WithMany()
                .HasForeignKey(x => x.DepotId).OnDelete(DeleteBehavior.Cascade);

            // Der Beleg bleibt stehen, wenn die Aufstellung geht — und umgekehrt.
            e.HasOne(x => x.Document).WithMany()
                .HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.SetNull);

            // Ein Stichtag, eine Aufstellung je Depot. Zwei Bestandsnachweise zum selben Tag
            // waeren zwei Wahrheiten ueber denselben Bestand.
            e.HasIndex(x => new { x.DepotId, x.AsOf }).IsUnique();
        });

        b.Entity<DepotStatementPosition>(e =>
        {
            e.Property(x => x.SecurityName).HasMaxLength(200).IsRequired();
            e.Property(x => x.Isin).HasMaxLength(12).IsRequired();
            e.Property(x => x.Wkn).HasMaxLength(12);
            e.Property(x => x.SafeCustody).HasMaxLength(80);
            e.Property(x => x.Country).HasMaxLength(80);
            e.Property(x => x.Depository).HasMaxLength(200);

            e.Property(x => x.Value).HasConversion(MoneyConverter);
            e.Property(x => x.Price).HasPrecision(18, 6);
            e.Property(x => x.Quantity).HasPrecision(18, 6);

            e.HasOne(x => x.Statement).WithMany(x => x.Positions)
                .HasForeignKey(x => x.StatementId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Employment>(e =>
        {
            e.Property(x => x.Employer).HasMaxLength(160).IsRequired();
            e.Property(x => x.Position).HasMaxLength(160);
            e.Property(x => x.GrossMonthly).HasConversion(MoneyConverter);
            e.Property(x => x.NetMonthly).HasConversion(NullableMoneyConverter);
            e.HasIndex(x => new { x.HouseholdId, x.IsActive });
        });

        b.Entity<Payslip>(e =>
        {
            e.Property(x => x.Gross).HasConversion(MoneyConverter);
            e.Property(x => x.Net).HasConversion(MoneyConverter);
            e.Property(x => x.Payout).HasConversion(MoneyConverter);

            e.HasOne(x => x.Employment).WithMany(x => x.Payslips)
                .HasForeignKey(x => x.EmploymentId).OnDelete(DeleteBehavior.SetNull);

            // Beleg und Buchung bleiben stehen, wenn die Abrechnung geht — und umgekehrt:
            // eine gelöschte Buchung nimmt keine Abrechnung mit, sie verliert nur ihren Verweis.
            e.HasOne(x => x.Document).WithMany()
                .HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Transaction).WithMany()
                .HasForeignKey(x => x.TransactionId).OnDelete(DeleteBehavior.SetNull);

            // Ein Monat, eine Abrechnung je Verhältnis.
            e.HasIndex(x => new { x.EmploymentId, x.Month }).IsUnique();
        });

        b.Entity<WorkAgreement>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(160).IsRequired();

            e.HasOne(x => x.Employment).WithMany(x => x.Agreements)
                .HasForeignKey(x => x.EmploymentId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Document).WithMany()
                .HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<ChargingReading>(e =>
        {
            e.Property(x => x.MeterKwh).HasConversion(EnergyConverter);
            e.Property(x => x.Note).HasMaxLength(400);

            // Verhältnis, Fahrzeug und Beleg bleiben stehen, wenn die Ablesung geht — und
            // umgekehrt: Keines von ihnen nimmt einen Zählerstand mit, der einmal dastand.
            e.HasOne(x => x.Employment).WithMany()
                .HasForeignKey(x => x.EmploymentId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Vehicle).WithMany()
                .HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Document).WithMany()
                .HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.SetNull);

            // Die Reihe wird immer in der Zeit gelesen: der vorige Stand, der nächste, der zum
            // Stichtag. Ohne diesen Index läuft jede dieser Fragen über die ganze Tabelle.
            e.HasIndex(x => new { x.HouseholdId, x.ReadOn });

            // Zwei Ablesungen an einem Tag wären zwei Stände für denselben Zeitpunkt, und der
            // Verbrauch dazwischen wäre nicht mehr zu ordnen.
            e.HasIndex(x => new { x.HouseholdId, x.EmploymentId, x.ReadOn }).IsUnique();
        });

        b.Entity<ChargingRate>(e =>
        {
            e.Property(x => x.EuroPerKwh).HasConversion(UnitPriceConverter);
            e.Property(x => x.Note).HasMaxLength(400);

            e.HasOne(x => x.Employment).WithMany()
                .HasForeignKey(x => x.EmploymentId).OnDelete(DeleteBehavior.SetNull);

            // Ein Satz je Verhältnis und Stichtag. Zwei Sätze ab demselben Tag hieße: Es
            // entscheidet die Reihenfolge der Zeilen, welcher gilt — und die ist keine Aussage.
            e.HasIndex(x => new { x.HouseholdId, x.EmploymentId, x.ValidFrom }).IsUnique();
        });

        b.Entity<ChargingStatement>(e =>
        {
            e.Property(x => x.FromMeterKwh).HasConversion(EnergyConverter);
            e.Property(x => x.ToMeterKwh).HasConversion(EnergyConverter);
            e.Property(x => x.Kwh).HasConversion(EnergyConverter);
            e.Property(x => x.EuroPerKwh).HasConversion(NullableUnitPriceConverter);
            e.Property(x => x.Amount).HasConversion(MoneyConverter);
            e.Property(x => x.Note).HasMaxLength(400);

            e.HasOne(x => x.Employment).WithMany()
                .HasForeignKey(x => x.EmploymentId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Vehicle).WithMany()
                .HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.SetNull);

            // Eine gelöschte Buchung nimmt keine Abrechnung mit, sie verliert nur ihren
            // Verweis — dieselbe Regel wie bei der Lohnabrechnung. Eingereicht war sie
            // trotzdem.
            e.HasOne(x => x.ReimbursementTransaction).WithMany()
                .HasForeignKey(x => x.ReimbursementTransactionId)
                .OnDelete(DeleteBehavior.SetNull);

            // Ein Index, zwei Aufgaben: Die Kette wird immer von hinten gelesen — worauf setzt
            // die nächste auf? — und zwei Abrechnungen bis zum selben Tag wären derselbe
            // Zeitraum zweimal eingereicht.
            e.HasIndex(x => new { x.HouseholdId, x.EmploymentId, x.ToOn }).IsUnique();

            e.Ignore(x => x.OpenAmount);
        });

        b.Entity<ReportView>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(80).IsRequired();
            e.HasIndex(x => new { x.HouseholdId, x.OwnerUserId, x.Name }).IsUnique();

            // Kommagetrennt in einer Spalte. Der Vergleicher gehört dazu: ohne ihn hält EF eine
            // Liste für unverändert, solange sie dieselbe Instanz ist, und eine Ausschlusswahl
            // ginge beim Speichern still verloren.
            e.Property(x => x.ExcludedTransactionIds)
                .HasConversion(
                    v => string.Join(',', v),
                    s => s.Length == 0
                        ? new List<int>()
                        : s.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToList(),
                    new ValueComparer<List<int>>(
                        (a, b) => a != null && b != null && a.SequenceEqual(b),
                        v => v.Aggregate(0, (h, i) => HashCode.Combine(h, i)),
                        v => v.ToList()))
                .HasMaxLength(4000);
        });

        b.Entity<DocumentExtraction>(e =>
        {
            e.Property(x => x.FieldKey).HasMaxLength(60).IsRequired();
            e.Property(x => x.Label).HasMaxLength(120).IsRequired();
            e.Property(x => x.Value).HasMaxLength(400).IsRequired();
            e.HasOne(x => x.Document).WithMany()
                .HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => x.DocumentId);

            // Zweimal derselbe Schlüssel am selben Beleg ergibt zwei Wahrheiten über dasselbe
            // Feld, und welche gilt, entschiede die Reihenfolge beim Lesen.
            e.HasIndex(x => new { x.DocumentId, x.FieldKey }).IsUnique();
        });

        b.Entity<DocumentTextCache>(e =>
        {
            e.Property(x => x.Content).IsRequired();
            e.HasOne(x => x.Document).WithMany()
                .HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Cascade);

            // Ein Eintrag je Beleg. Zwei waere nicht nur Platzverschwendung: beim Lesen
            // entschiede die Reihenfolge, welcher Text gilt — und die steht nirgends fest.
            e.HasIndex(x => x.DocumentId).IsUnique();
        });

        b.Entity<Policy>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.Provider).HasMaxLength(120).IsRequired();
            e.Property(x => x.PolicyNumber).HasMaxLength(60);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.Premium).HasConversion(MoneyConverter);
            e.Property(x => x.BaseValue).HasConversion(NullableMoneyConverter);
            e.Property(x => x.AccruedBonus).HasConversion(NullableMoneyConverter);
            e.Property(x => x.CurrentValue).HasConversion(NullableMoneyConverter);
            e.Property(x => x.MaturityValue).HasConversion(NullableMoneyConverter);
            e.Property(x => x.SumInsured).HasConversion(NullableMoneyConverter);
            e.Property(x => x.Deductible).HasConversion(NullableMoneyConverter);
            e.HasOne(x => x.Account).WithMany()
                .HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.SetNull);

            // Die beiden Bereiche fragen immer nur ihre Hälfte ab.
            e.HasIndex(x => x.IsCapitalForming);
        });

        b.Entity<Property>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.Address).HasMaxLength(240);
            e.Property(x => x.PurchasePrice).HasConversion(NullableMoneyConverter);
            e.Property(x => x.MarketValue).HasConversion(MoneyConverter);
            e.Property(x => x.MonthlyReserve).HasConversion(NullableMoneyConverter);

            // Der Verweis auf das bestehende Darlehen — ohne Kopie und ohne Löschwirkung.
            e.HasOne(x => x.Loan).WithMany()
                .HasForeignKey(x => x.LoanId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<Contract>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.Provider).HasMaxLength(120).IsRequired();
            e.Property(x => x.ContractNumber).HasMaxLength(60);
            e.Property(x => x.Amount).HasConversion(MoneyConverter);
            e.HasOne(x => x.Property).WithMany(p => p.Contracts)
                .HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(x => x.Account).WithMany()
                .HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<BankTransfer>(e =>
        {
            e.Property(x => x.ReceiverName).HasMaxLength(70).IsRequired();
            e.Property(x => x.ReceiverIban).HasMaxLength(34).IsRequired();
            e.Property(x => x.ReceiverBic).HasMaxLength(11);
            e.Property(x => x.Purpose).HasMaxLength(140).IsRequired();
            e.Property(x => x.BankMessage).HasMaxLength(1000);
            e.Property(x => x.Amount).HasConversion(MoneyConverter);

            e.HasOne(x => x.Account).WithMany()
                .HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);

            // Der offene Posten darf verschwinden, der Auftrag bleibt: Er ist erteilt worden,
            // und das lässt sich nicht dadurch ungeschehen machen, dass die Rechnung weg ist.
            e.HasOne(x => x.Invoice).WithMany()
                .HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.SetNull);

            // Gesucht wird nach frischen Aufträgen desselben Kontos — die Dublettenschranke.
            e.HasIndex(x => new { x.HouseholdId, x.AccountId, x.CreatedAt });
        });

        b.Entity<ContractFact>(e =>
        {
            e.Property(x => x.Key).HasMaxLength(60).IsRequired();
            e.Property(x => x.Label).HasMaxLength(120).IsRequired();
            e.Property(x => x.Unit).HasMaxLength(20);
            e.Property(x => x.Text).HasMaxLength(200);
            e.Property(x => x.Note).HasMaxLength(400);
            e.Property(x => x.Number).HasConversion(FactNumberConverter);

            e.HasOne(x => x.Contract).WithMany(c => c.Facts)
                .HasForeignKey(x => x.ContractId).OnDelete(DeleteBehavior.Cascade);

            // Der Beleg darf verschwinden, die Kennzahl bleibt. Sie stand in einem Vertrag,
            // bevor jemand das Papier dazu abgelegt hat, und sie gilt weiter, wenn es wieder
            // weg ist — nur ihre Herkunft ist dann nicht mehr nachzuschlagen.
            e.HasOne(x => x.Document).WithMany()
                .HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.SetNull);

            // Ein Wert je Kennzahl und Stichtag. Zwei ab demselben Tag hieße: Es entscheidet
            // die Reihenfolge der Zeilen, welcher gilt — und die ist keine Aussage.
            e.HasIndex(x => new { x.HouseholdId, x.ContractId, x.Key, x.ValidFrom }).IsUnique();
        });

        b.Entity<Invoice>(e =>
        {
            e.Property(x => x.Subject).HasMaxLength(160).IsRequired();
            e.Property(x => x.Number).HasMaxLength(60);
            e.Property(x => x.Amount).HasConversion(MoneyConverter);
            e.HasIndex(x => new { x.HouseholdId, x.Status, x.DueOn });
            e.HasOne(x => x.Contract).WithMany(c => c.Invoices)
                .HasForeignKey(x => x.ContractId).OnDelete(DeleteBehavior.SetNull);
        });

        b.Entity<BuildingComponent>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.Property(x => x.Manufacturer).HasMaxLength(120);
            e.Property(x => x.Model).HasMaxLength(120);
            e.Property(x => x.SerialNumber).HasMaxLength(120);
            e.Property(x => x.Location).HasMaxLength(120);
            e.Property(x => x.Note).HasMaxLength(1000);

            // Die Anlage steht in genau einem Haus, und sie geht mit ihm. Anders als bei der
            // Anschaffung, die den Umzug übersteht: Eine Heizung ohne Gebäude gibt es nicht.
            e.HasOne(x => x.Property).WithMany()
                .HasForeignKey(x => x.PropertyId)
                .OnDelete(DeleteBehavior.Cascade);

            e.HasIndex(x => new { x.HouseholdId, x.PropertyId, x.Kind });
        });

        b.Entity<MaintenanceRecord>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.Detail).HasMaxLength(1000);
            e.Property(x => x.Contractor).HasMaxLength(160);
            e.Property(x => x.Cost).HasPrecision(18, 2);

            // Kein Fremdschlüssel: Die Zeile zeigt über Artgrenzen, und keine Datenbank kennt
            // einen Verweis, der je nach Spalte in eine andere Tabelle führt. Wer das Ziel
            // löscht, räumt seine Wartungen mit auf — das tut der Dienst, nicht die Datenbank.
            e.HasIndex(x => new { x.HouseholdId, x.TargetType, x.TargetId, x.PerformedOn });

            // Was wieder fällig ist, wird in jeder Liste gesucht und in keiner angezeigt.
            e.HasIndex(x => new { x.HouseholdId, x.NextDueOn });
        });

        b.Entity<Document>(e =>
        {
            // Ein Modellname wie „qwen2.5:7b" — die Grenze schuetzt vor einer Einstellung, die
            // versehentlich einen ganzen Pfad oder eine URL traegt.
            e.Property(x => x.ActionModel).HasMaxLength(120);
        });

        b.Entity<TwoFactorRecoveryCode>(e =>
        {
            e.Property(x => x.CodeHash).HasMaxLength(64);

            // Gesucht wird immer nach allen Codes eines Benutzers, bei jeder Anmeldung ueber
            // einen Code.
            e.HasIndex(x => x.UserId);

            e.HasOne(x => x.User)
                .WithMany(x => x.RecoveryCodes)
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<TaxYear>(e =>
        {
            e.Property(x => x.Note).HasMaxLength(2000);
            e.Property(x => x.Result).HasPrecision(18, 2);

            // Ein Jahr, eine Akte. Zwei Akten zu 2026 wären zwei Antworten auf „was kam
            // heraus?“, und welche gilt, entschiede die Reihenfolge der Zeilen.
            e.HasIndex(x => new { x.HouseholdId, x.Year }).IsUnique();
        });

        b.Entity<TaskItem>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.Detail).HasMaxLength(500);
            e.HasIndex(x => new { x.HouseholdId, x.State, x.DueOn });

            // Eine automatisch erzeugte Aufgabe darf nicht bei jedem Lauf erneut entstehen.
            //
            // Der Filter lässt die erledigten frei. Sonst belegte ein abgehakter Vorgänger die
            // Stelle für immer, und ein wiederkehrender Vorgang mit Ziel — „Heizung warten“ am
            // Haus — bekäme seinen Nachfolger nicht: Das Anlegen scheiterte an der Datenbank.
            //
            // Dass nichts wiederbelebt wird, hält weiter TaskService fest: Der Abgleich sieht
            // den erledigten und rührt ihn nicht an. Dieser Index ist der zweite Riegel, und er
            // hängt nur noch vor den offenen.
            e.HasIndex(x => new { x.HouseholdId, x.Source, x.SourceType, x.SourceId }).IsUnique()
                .HasFilter("\"SourceId\" IS NOT NULL AND \"State\" <> 2");
        });

        b.Entity<AiSettings>(e =>
        {
            e.Property(x => x.LocalUrl).HasMaxLength(300);
            e.Property(x => x.LocalModel).HasMaxLength(100);
            e.Property(x => x.LocalReaderModel).HasMaxLength(100);
            e.Property(x => x.ClaudeModel).HasMaxLength(100);
        });

        b.Entity<MailAccount>(e =>
        {
            e.Property(x => x.Label).HasMaxLength(60).IsRequired();
            e.Property(x => x.Host).HasMaxLength(200).IsRequired();
            e.Property(x => x.Username).HasMaxLength(200).IsRequired();
            e.Property(x => x.SecretCipher).IsRequired();
            e.Property(x => x.Folder).HasMaxLength(200).IsRequired();
            e.Property(x => x.LastError).HasMaxLength(500);

            // Zweimal dasselbe Konto unter zwei Namen wäre zweimal derselbe Eingang. Der
            // Benutzer steht mit im Schlüssel: Zwei Menschen desselben Haushalts dürfen
            // sehr wohl dasselbe Postfach eintragen.
            e.HasIndex(x => new { x.OwnerUserId, x.Host, x.Username, x.Folder }).IsUnique();
        });

        b.Entity<Newsletter>(e =>
        {
            e.Property(x => x.Sender).HasMaxLength(300).IsRequired();
            e.Property(x => x.SenderName).HasMaxLength(300).IsRequired();
            e.Property(x => x.LastSubject).HasMaxLength(300).IsRequired();
            e.Property(x => x.UnsubscribeUrl).HasMaxLength(1000);
            e.Property(x => x.UnsubscribeMail).HasMaxLength(500);

            // Ein Eintrag je Absender und Mensch. Ohne diesen Schluessel legte jede
            // eintreffende Mail eine weitere Zeile an, und die Liste waere wieder das,
            // wovor sie schuetzen soll. Der Benutzer steht mit darin: Zwei Menschen
            // desselben Haushalts duerfen denselben Verteiler je eigen fuehren — der eine
            // behaelt ihn, der andere meldet sich ab.
            e.HasIndex(x => new { x.OwnerUserId, x.Sender }).IsUnique();
        });

        b.Entity<TaskMail>(e =>
        {
            e.Property(x => x.Subject).HasMaxLength(300).IsRequired();
            e.Property(x => x.From).HasMaxLength(300).IsRequired();
            e.Property(x => x.MessageId).HasMaxLength(400);
            e.Property(x => x.Body).IsRequired();

            // Eine Mail je Vorgang. Mehr wäre nicht falsch, sondern bedeutungslos: Der Vorgang
            // ist aus genau einer entstanden.
            e.HasIndex(x => x.TaskItemId).IsUnique();

            // Die Wiedererkennung. Nicht eindeutig, denn dieselbe Mail darf in zwei Haushalten
            // liegen — und ohne Message-Id-Kopf liegen beliebig viele mit NULL nebeneinander.
            e.HasIndex(x => new { x.HouseholdId, x.MessageId });

            // Fällt der Vorgang, fällt die Mail mit. Sie erklärt ihn und sonst nichts; stehen
            // zu bleiben hiesse, als Zeile ohne Zugang weiterzuleben.
            e.HasOne(x => x.TaskItem)
                .WithOne()
                .HasForeignKey<TaskMail>(x => x.TaskItemId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<DocumentMail>(e =>
        {
            // Dieselben Laengen wie am Vorgang: Es ist derselbe Umschlag, und zwei Grenzen
            // fuer dasselbe Feld hiessen, dass ein Betreff je nach Weg anders abschneidet.
            e.Property(x => x.Subject).HasMaxLength(300).IsRequired();
            e.Property(x => x.From).HasMaxLength(300).IsRequired();
            e.Property(x => x.MessageId).HasMaxLength(400);
            e.Property(x => x.Body).IsRequired();

            // Ein Umschlag je Beleg. Der Beleg kam mit genau einer Mail.
            e.HasIndex(x => x.DocumentId).IsUnique();

            // Dieselbe Wiedererkennung wie am Vorgang, und aus demselben Grund nicht eindeutig:
            // Eine Mail mit drei Anhaengen traegt dreimal dieselbe Kennung.
            e.HasIndex(x => new { x.HouseholdId, x.MessageId });

            // Faellt der Beleg, faellt sein Umschlag mit.
            e.HasOne(x => x.Document)
                .WithOne()
                .HasForeignKey<DocumentMail>(x => x.DocumentId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<Appointment>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.Detail).HasMaxLength(500);
            e.Property(x => x.Location).HasMaxLength(200);

            // Gelesen wird fast immer als Zeitraum: „was steht im Dezember an“.
            e.HasIndex(x => new { x.HouseholdId, x.StartsAt });

            // Der Eigentümer darf gehen, der Termin bleibt — dann steht er dem Haushalt offen.
            // Ein Kaskadenlöschen nähme dem Haushalt Termine weg, die ihn angehen.
            e.HasOne(x => x.Owner)
                .WithMany()
                .HasForeignKey(x => x.OwnerUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });
    }

    /// <summary>
    /// Stempelt neue Datensätze auf den aktuellen Haushalt, sofern sie noch keinen tragen. Ein
    /// vergessenes <c>HouseholdId = …</c> in einem Dienst landet damit nicht als Waise in der
    /// Datenbank, sondern beim richtigen Haushalt.
    /// </summary>
    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        StampHousehold();
        ZugriffPruefen();

        var offen = ProtokollSammeln();
        if (offen.Count == 0)
        {
            return await base.SaveChangesAsync(cancellationToken);
        }

        var eigene = Database.CurrentTransaction is null
            ? await Database.BeginTransactionAsync(cancellationToken)
            : null;

        try
        {
            var ergebnis = await base.SaveChangesAsync(cancellationToken);
            ProtokollNachtragen(offen);
            await base.SaveChangesAsync(cancellationToken);

            if (eigene is not null)
            {
                await eigene.CommitAsync(cancellationToken);
            }

            return ergebnis;
        }
        finally
        {
            // Ohne Commit nimmt das Verwerfen beides zurueck — die Aenderung und ihren Eintrag.
            if (eigene is not null)
            {
                await eigene.DisposeAsync();
            }
        }
    }

    /// <inheritdoc cref="SaveChangesAsync(CancellationToken)"/>
    public override int SaveChanges()
    {
        // Auch der synchrone Weg muss stempeln — sonst hinge es vom Aufruf ab, ob ein Datensatz
        // beim richtigen Haushalt landet oder als Waise. Dasselbe gilt fuer das Protokoll.
        StampHousehold();
        ZugriffPruefen();

        var offen = ProtokollSammeln();
        if (offen.Count == 0)
        {
            return base.SaveChanges();
        }

        var eigene = Database.CurrentTransaction is null ? Database.BeginTransaction() : null;

        try
        {
            var ergebnis = base.SaveChanges();
            ProtokollNachtragen(offen);
            base.SaveChanges();

            eigene?.Commit();
            return ergebnis;
        }
        finally
        {
            eigene?.Dispose();
        }
    }

    /// <summary>
    /// Wirft, wenn jemand etwas aendern will, wozu seine Stufe nicht reicht.
    /// </summary>
    /// <remarks>
    /// <para><b>Hier und nicht in den Diensten.</b> Der Entwurf schlaegt einen Waechter vor, den
    /// jeder aendernde Dienst aufruft. Das waere dieselbe Wette wie beim Protokoll: 35 Dienste,
    /// und der eine, der ihn vergisst, faellt niemandem auf, solange alle alles duerfen.</para>
    /// <para><b>Ohne angemeldeten Benutzer wird nicht geprueft.</b> Einrichtung, Wanderungen und
    /// Hintergrunddienste haben keine Rolle; sie kommen nicht aus dem Netz. Fuer jede Anfrage
    /// von aussen setzt die Middleware die Rolle, und ohne Anmeldung kommt gar keine durch.</para>
    /// <para><b>Eine Abfrage je Ressourcenart</b>, nicht eine je Zeile. Ein Einlesen von tausend
    /// Buchungen betrifft ein Konto.</para>
    /// </remarks>
    private void ZugriffPruefen()
    {
        if (CurrentUserRole is null)
        {
            return;
        }

        List<(Type Ressource, int Id, AccessLevel Mindestens)> fragen = [];

        foreach (var eintrag in ChangeTracker.Entries())
        {
            if (eintrag.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            // Ein Modulrecht steht unter keiner Ressource — es gilt fuer ein ganzes Fachgebiet.
            // Darum hier ausdruecklich und nicht ueber die Regierung.
            if (eintrag.Metadata.ClrType == typeof(ModulePermission)
                && CurrentUserRole != HouseholdRole.Owner)
            {
                throw new RuleViolationException(
                    "Modulrechte darf nur der Inhaber des Haushalts ändern.");
            }

            // Eine Zeile, deren Traeger erst in ihr steht — die Wartung. Sie regiert sich nie
            // selbst, also verlangt schon das Anlegen die Stufe an dem, woran gearbeitet wurde:
            // Wer die Heizung nicht aendern darf, traegt auch keine Wartung an ihr ein.
            if (Zugriffswaechter.RegierungNachArt(eintrag) is { } nachArt)
            {
                fragen.Add((nachArt.Ressource, nachArt.Id, AccessLevel.Write));
                continue;
            }

            if (Zugriffswaechter.Regierung(eintrag.Metadata.ClrType) is not { } regierung
                || Mindeststufe(eintrag, regierung.Fremdschluessel is null) is not { } mindestens
                || Ressourcenkennung(eintrag, regierung.Fremdschluessel) is not { } id)
            {
                continue;
            }

            fragen.Add((regierung.Ressource, id, mindestens));
        }

        if (fragen.Count == 0)
        {
            return;
        }

        var waechter = new Zugriffswaechter(this);

        foreach (var gruppe in fragen.GroupBy(f => f.Ressource))
        {
            var stufen = waechter.Stufen(gruppe.Key, [.. gruppe.Select(f => f.Id).Distinct()]);

            foreach (var frage in gruppe)
            {
                // Was nicht gefunden wurde, gibt es fuer diesen Benutzer nicht — und was es
                // nicht gibt, aendert er nicht.
                var hat = stufen.TryGetValue(frage.Id, out var stufe) ? stufe : AccessLevel.None;

                if (hat < frage.Mindestens)
                {
                    // Der Name steht vorn und ohne Artikel: „diesen Beleg“ ginge noch, aber
                    // „diesen Anschaffung“ nicht, und das Geschlecht steht nirgends. Dieselbe
                    // Form benutzen die Meldungen auf den Screens.
                    throw new RuleViolationException(frage.Mindestens == AccessLevel.Manage
                        ? $"{Protokoll.Benennen(gruppe.Key.Name)}: Freigaben zu ändern ist dem "
                          + "Verwalten vorbehalten."
                        : $"{Protokoll.Benennen(gruppe.Key.Name)}: keine Schreibberechtigung.");
                }
            }
        }
    }

    /// <summary>
    /// Welche Stufe diese eine Aenderung verlangt — oder <c>null</c>, wenn sie nichts verlangt.
    /// </summary>
    private static AccessLevel? Mindeststufe(EntityEntry eintrag, bool regiertSichSelbst)
    {
        // Eine neue Ressource regiert sich nicht selbst — es gibt sie ja noch nicht. Ein Konto
        // anzulegen ist Alltag; wer ueberhaupt schreiben darf, darf eines anlegen.
        if (eintrag.State == EntityState.Added && regiertSichSelbst)
        {
            return null;
        }

        // Was protokolliert wird, weil es ein Recht aendert, verlangt auch die Stufe, die Rechte
        // aendern darf. Dieselbe Liste beantwortet beide Fragen.
        return Protokoll.IstRechteaenderung(eintrag) ? AccessLevel.Manage : AccessLevel.Write;
    }

    /// <summary>Die Kennung der Ressource, unter der diese Zeile steht.</summary>
    private static int? Ressourcenkennung(EntityEntry eintrag, string? fremdschluessel)
    {
        var eigenschaft = eintrag.Properties
            .FirstOrDefault(p => p.Metadata.Name == (fremdschluessel ?? "Id"));

        // Beim Loeschen zaehlt der Urzustand. Wer eine Freigabezeile erst an sein eigenes
        // Konto umhaengt und sie dann loescht, nimmt sie trotzdem dem alten weg.
        var wert = eintrag.State == EntityState.Deleted
            ? eigenschaft?.OriginalValue
            : eigenschaft?.CurrentValue;

        return wert is int id && id > 0 ? id : null;
    }

    /// <summary>
    /// Die anstehenden Rechteaenderungen, bevor gespeichert wird.
    /// </summary>
    /// <remarks>
    /// <para><b>Hier und nicht in den Diensten.</b> 35 Dienste aendern Daten; einer von ihnen
    /// wuerde den Aufruf vergessen, und niemand merkte es. An dieser Stelle kommt jeder Weg
    /// vorbei, auch ein kuenftiger.</para>
    /// <para><b>Vor dem Speichern</b>, weil danach geloeschte Zeilen abgehaengt und die
    /// urspruenglichen Werte fort sind. Bei neu angelegten Zeilen steht die Kennung noch auf 0;
    /// die traegt <see cref="ProtokollNachtragen"/> nach.</para>
    /// <para><b>Ist nichts zu protokollieren, aendert sich am Speichern gar nichts</b> — kein
    /// zweiter Durchgang, keine Transaktion. Das ist der Normalfall und soll es bleiben.</para>
    /// </remarks>
    private List<(AuditEntry Zeile, EntityEntry? Nachtragen)> ProtokollSammeln()
    {
        var jetzt = Jetzt();
        List<(AuditEntry, EntityEntry?)> offen = [];

        foreach (var eintrag in ChangeTracker.Entries().ToList())
        {
            if (Protokoll.Eintrag(eintrag, jetzt, CurrentUserId) is { } zeile)
            {
                offen.Add((zeile, eintrag.State == EntityState.Added ? eintrag : null));
            }
        }

        return offen;
    }

    /// <summary>Traegt die beim Speichern vergebenen Kennungen nach und haengt die Eintraege an.</summary>
    private void ProtokollNachtragen(List<(AuditEntry Zeile, EntityEntry? Nachtragen)> offen)
    {
        foreach (var (zeile, nachtragen) in offen)
        {
            if (nachtragen?.Properties.FirstOrDefault(p => p.Metadata.Name == "Id")
                    ?.CurrentValue is int id)
            {
                zeile.SubjectId = id;
            }

            AuditEntries.Add(zeile);
        }
    }

    private void StampHousehold()
    {
        if (CurrentHouseholdId == 0)
        {
            return;
        }

        foreach (var entry in ChangeTracker.Entries<IHouseholdOwned>())
        {
            if (entry.State == EntityState.Added && entry.Entity.HouseholdId == 0)
            {
                entry.Entity.HouseholdId = CurrentHouseholdId;
            }
        }
    }
}
