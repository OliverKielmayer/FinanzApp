using System.ComponentModel.DataAnnotations.Schema;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Api.Data.Entities;

/// <summary>
/// Ein PKV-Vorgang: die Arztrechnung mit ihrem Weg von „erfasst“ bis „erstattet“.
/// </summary>
/// <remarks>
/// <para>Die Dreiteilung ist der Kern: <see cref="GrossAmount"/> ist die Rechnung,
/// <see cref="OwnShare"/> der Eigenanteil, <see cref="ExpectedReimbursement"/> das, was die
/// Versicherung zahlen soll.</para>
/// <para><strong>Der Eigenanteil ist keine offene Forderung.</strong> Er ist eine gebuchte Ausgabe
/// und darf nirgends als „noch zu erstatten“ auftauchen. Offen ist ausschließlich die erwartete
/// Erstattung, solange keine Zahlung zugeordnet ist.</para>
/// <para>Geldbewegungen bleiben Buchungen: die Erstattung und der Eigenanteil verweisen auf
/// vorhandene <see cref="Transaction"/>-Sätze und werden nicht doppelt geführt.</para>
/// </remarks>
public class MedicalBill : IHouseholdOwned, IGeteilteSache
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    /// <summary>
    /// Wem die Arztrechnung gehört — leer heißt: dem Haushalt, niemandem im Besonderen.
    /// </summary>
    /// <remarks>
    /// Seit 08.12.2026. Alle vorhandenen Zeilen stehen auf leer und auf
    /// <see cref="SharingMode.Household"/>; damit sieht sie weiter jeder im Haushalt, und nichts
    /// hat sich geändert. Erst wer hier etwas einträgt, schränkt ein.
    /// </remarks>
    public int? OwnerUserId { get; set; }
    public User? Owner { get; set; }

    /// <summary>Wer die Arztrechnung sehen darf.</summary>
    public SharingMode Sharing { get; set; } = SharingMode.Household;

    /// <summary>Wer namentlich freigegeben ist.</summary>
    public ICollection<MedicalBillShare> Shares { get; set; } = [];

    /// <summary>Rechnungssteller, etwa „Dr. Meyer, Zahnarzt“.</summary>
    public required string Provider { get; set; }

    public DateOnly BillDate { get; set; }
    public string? BillNumber { get; set; }

    /// <summary>Rechnungsbetrag, positiv.</summary>
    public decimal GrossAmount { get; set; }

    /// <summary>Eigenanteil, positiv. Gebuchte Ausgabe, keine Forderung.</summary>
    public decimal OwnShare { get; set; }

    /// <summary>Erwartete Erstattung, positiv. Das ist der offene Betrag.</summary>
    public decimal ExpectedReimbursement { get; set; }

    /// <summary>Tatsächlich erstattet. Erst gesetzt, wenn eine Zahlung zugeordnet wurde.</summary>
    public decimal? ActualReimbursement { get; set; }

    public MedicalBillStatus Status { get; set; }

    public DateTime? SubmittedAt { get; set; }
    public DateTime? SettlementReceivedAt { get; set; }
    public DateTime? PaidAt { get; set; }

    /// <summary>Die Buchung, mit der die Erstattung einging.</summary>
    public int? ReimbursementTransactionId { get; set; }

    /// <summary>Die Buchung, mit der der Eigenanteil bezahlt wurde.</summary>
    public int? OwnShareTransactionId { get; set; }

    /// <summary>
    /// Ob es eine Zahnbehandlung war.
    /// </summary>
    /// <remarks>
    /// Nicht nur eine Kennzeichnung, sondern eine Rechengröße: Fällt Zahnbehandlung aus dem
    /// Jahresdeckel der Selbstbeteiligung heraus, muss die Anwendung für jeden früheren
    /// Vorgang wissen, ob er gegen den Deckel zählte. Ohne diese Angabe ließe sich der
    /// verbleibende Rest nicht ausrechnen, sondern nur schätzen.
    /// </remarks>
    public bool IsDental { get; set; }

    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>Offen ist nur die Erstattung — nie der Eigenanteil.</summary>
    public decimal OpenAmount
        => Status is MedicalBillStatus.Completed or MedicalBillStatus.Rejected
            ? 0m
            : ExpectedReimbursement - (ActualReimbursement ?? 0m);
}

/// <summary>
/// Ein Vorsorge- oder Absicherungsvertrag. <b>Ein</b> Modell für beide Bereiche, unterschieden
/// allein durch <see cref="IsCapitalForming"/>.
/// </summary>
/// <remarks>
/// <para>Das Entscheidungsmerkmal ist, <em>ob der Vertrag einen Wert hat, der ins Vermögen
/// zählt</em> (Handoff v4, Abschnitt 4):</para>
/// <list type="bullet">
///   <item><b>Vorsorge &amp; Kapital</b> (<c>IsCapitalForming = true</c>) — Kapital-LV,
///     Rentenversicherung, Riester, Bausparen, bAV. Sie tragen einen Rückkaufswert oder ein
///     Ansammlungsguthaben und erscheinen im Bruttovermögen, <b>immer mit Stichtag</b>.</item>
///   <item><b>Absicherung</b> (<c>false</c>) — Risikoleben, BU, Haftpflicht, Hausrat,
///     Wohngebäude, Kfz, Unfall, Rechtsschutz, Kranken. Sie haben Beitrag, Versicherungssumme
///     und Frist, aber <b>keinen</b> Vermögenswert.</item>
/// </list>
/// <para>Ein Risikoleben-Vertrag darf deshalb nie im Nettovermögen auftauchen — er zahlt im
/// Todesfall, er ist kein Guthaben. Genau daran ist die alte Sammelkategorie
/// „Versicherungen“ gescheitert.</para>
/// </remarks>
public class Policy : IHouseholdOwned, IGeteilteSache
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    /// <summary>
    /// Wem die Versicherung gehört — leer heißt: dem Haushalt, niemandem im Besonderen.
    /// </summary>
    /// <remarks>
    /// Seit 08.12.2026. Alle vorhandenen Zeilen stehen auf leer und auf
    /// <see cref="SharingMode.Household"/>; damit sieht sie weiter jeder im Haushalt, und nichts
    /// hat sich geändert. Erst wer hier etwas einträgt, schränkt ein.
    /// </remarks>
    public int? OwnerUserId { get; set; }
    public User? Owner { get; set; }

    /// <summary>Wer die Versicherung sehen darf.</summary>
    public SharingMode Sharing { get; set; } = SharingMode.Household;

    /// <summary>Wer namentlich freigegeben ist.</summary>
    public ICollection<PolicyShare> Shares { get; set; } = [];

    /// <summary>Vertragsart. Bestimmt zusammen mit ihr, unter welchem Bereich der Vertrag steht.</summary>
    public PolicyKind Kind { get; set; }

    /// <summary>
    /// Kapitalbildend — der Vertrag hat einen Wert, der ins Vermögen zählt. Redundant zu
    /// <see cref="Kind"/>, aber bewusst eigenständig: die Zuordnung einer Art kann sich ändern,
    /// die Vermögensrechnung soll davon nicht abhängen.
    /// </summary>
    public bool IsCapitalForming { get; set; }

    public required string Name { get; set; }

    /// <summary>Versicherer, Bank oder Kasse.</summary>
    public required string Provider { get; set; }

    public string? PolicyNumber { get; set; }

    public decimal Premium { get; set; }
    public PremiumInterval PremiumInterval { get; set; }

    /// <summary>
    /// Die Kostenart, unter der dieser Beitrag im Fixkostenbericht zusammengefasst wird.
    /// </summary>
    /// <remarks>
    /// Leer heißt nicht „ohne Gruppe“ — dann leitet der Bericht sie aus der Policenart ab:
    /// kapitalbildend wird „Vorsorge“, eine Krankenversicherung „Gesundheit“, eine Gebäude- oder
    /// Hausratpolice „Wohnen“. Gepflegt wird nur, wo die Ableitung nicht passt.
    /// </remarks>
    public string? CostGroup { get; set; }

    public DateOnly? StartsOn { get; set; }

    /// <summary>Vertragsende. Aus ihm und der Frist entsteht die Kündigungsfrist.</summary>
    public DateOnly? EndsOn { get; set; }

    /// <summary>Kündigungsfrist in Monaten vor Vertragsende.</summary>
    public int NoticePeriodMonths { get; set; }

    /// <summary>
    /// Tag, ab dem an die Kündigung erinnert werden soll — unabhängig vom Termin selbst.
    /// </summary>
    /// <remarks>
    /// Termin und Erinnerung sind zweierlei: eine Frist kann ein Jahr entfernt liegen und trotzdem
    /// jetzt auf den Tisch gehören, weil ein Vergleich Zeit braucht. Ohne dieses Feld müsste man
    /// den Vertrag künstlich früher enden lassen, um ihn sichtbar zu machen.
    /// </remarks>
    public DateOnly? NoticeReminderOn { get; set; }

    /// <summary>Konto, von dem der Beitrag abgeht.</summary>
    public int? AccountId { get; set; }
    public Account? Account { get; set; }

    // ── nur kapitalbildend ────────────────────────────────────────────────────────────────

    /// <summary>
    /// Der Hauptbestandteil des erreichten Werts, <b>aus dem neuesten Bericht</b>.
    /// </summary>
    /// <remarks>
    /// <para>Er heißt je Vertragsart anders — Rückkaufswert bei der Kapitallebensversicherung,
    /// Deckungskapital bei Renten- und Riesterverträgen, Sparguthaben beim Bausparen. Die
    /// Bezeichnung ist eine Funktion der Art und keine Konstante; ein Bausparvertrag hat keinen
    /// Rückkaufswert.</para>
    /// <para>Gepflegt wird er nicht hier, sondern am Bericht: <see cref="PolicyReport"/> trägt
    /// ihn, und diese Zeile führt den des jüngsten Stichtags mit. Wer ihn hier setzt, ohne einen
    /// Bericht zu schreiben, verliert ihn beim nächsten Bericht.</para>
    /// </remarks>
    public decimal? BaseValue { get; set; }

    /// <summary>
    /// Der erreichte Wert der Überschussbeteiligung, aus demselben Bericht.
    /// </summary>
    /// <remarks>
    /// Nur bei Verträgen, die eine führen. Ein Bausparvertrag hat kein Ansammlungsguthaben, und
    /// eine Summe aus einem Summanden ist keine.
    /// </remarks>
    public decimal? AccruedBonus { get; set; }

    /// <summary>
    /// Erreichter Wert — die Zahl, die ins Vermögen zählt. <b>Der des neuesten Berichts.</b>
    /// </summary>
    /// <remarks>
    /// <para>Keine eigene Größe, sondern der jüngste gemeldete Stand aus
    /// <see cref="Reports"/> — mitgeführt, damit jede Vermögenssumme weiter aus einer Spalte
    /// rechnen kann. Wer einen Bericht entfernt, ändert damit auch diese Zahl; bleibt keiner
    /// übrig, bleibt sie leer, und der Vertrag zählt in keiner Summe mehr mit. Eine Zahl ohne
    /// Beleg wäre dort schlimmer als eine Lücke.</para>
    /// <para>Nicht enthalten sind Bewertungsreserven und Schlussüberschüsse — der Statusreport
    /// weist sie als nicht garantiert aus (Abschnitt 14.3).</para>
    /// </remarks>
    public decimal? CurrentValue { get; set; }

    /// <summary>
    /// Die gemeldeten Werte je Stichtag.
    /// </summary>
    /// <remarks>
    /// Aus ihnen entsteht der Verlauf — und nur aus ihnen. Eine Kurve aus einem Punkt gibt es
    /// nicht: wo keine Reihe steht, sagt der Schirm das, statt eine Bewegung zu zeichnen, die
    /// niemand gemessen hat.
    /// </remarks>
    public List<PolicyReport> Reports { get; set; } = [];

    /// <summary>
    /// Stichtag des erreichten Werts — der des neuesten Berichts.
    /// </summary>
    /// <remarks>
    /// <b>Pflicht, sobald ein Wert steht</b>: ein Jahresstand ist kein Tageskurs und darf nicht
    /// wie einer aussehen. Wert und Stichtag wandern zusammen, weil sie zusammen eine Aussage
    /// sind.
    /// </remarks>
    public DateOnly? ValuationDate { get; set; }

    /// <summary>Ablaufleistung, falls der Vertrag eine ausweist.</summary>
    public decimal? MaturityValue { get; set; }

    public DateOnly? MaturesOn { get; set; }

    // ── nur Absicherung ───────────────────────────────────────────────────────────────────

    /// <summary>Versicherungssumme.</summary>
    public decimal? SumInsured { get; set; }

    /// <summary>Selbstbeteiligung.</summary>
    public decimal? Deductible { get; set; }

    /// <summary>
    /// Selbstbeteiligung in Prozent des Rechnungsbetrags.
    /// </summary>
    /// <remarks>
    /// <para>Am Vertrag und nicht im Code: Zehn Prozent bis vierhundert Euro ist die Regel
    /// eines bestimmten Tarifs, nicht die Regel der Welt. Ein zweiter Haushalt mit einem
    /// anderen Tarif bekäme sonst eine falsche Zahl vorgelegt — und gerade die wäre glaubhaft,
    /// weil sie von selbst dasteht.</para>
    /// <para>Leer heißt: keine Regel bekannt, also kein Vorschlag. Die Maske bleibt bei null
    /// und fragt.</para>
    /// </remarks>
    public decimal? OwnSharePercent { get; set; }

    /// <summary>Höchstbetrag der Selbstbeteiligung im Kalenderjahr.</summary>
    /// <remarks>
    /// Leer heißt: ohne Deckel. Der Deckel gilt für das Kalenderjahr und zählt zusammen, was
    /// in diesem Jahr schon angefallen ist — Zahnbehandlungen ausgenommen, die haben ihren
    /// eigenen Satz.
    /// </remarks>
    public decimal? OwnShareAnnualCap { get; set; }

    /// <summary>
    /// Selbstbeteiligung bei Zahnbehandlung, in Prozent — ohne Deckel.
    /// </summary>
    /// <remarks>
    /// Eigene Angabe, weil Zahnbehandlung in vielen Tarifen aus dem Jahresdeckel herausfällt:
    /// Dort bleibt es bei dem Prozentsatz, egal wie viel schon angefallen ist. Leer heißt: Es
    /// gilt die allgemeine Regel samt Deckel.
    /// </remarks>
    public decimal? DentalOwnSharePercent { get; set; }

    public string? Notes { get; set; }

    /// <summary>Beitrag auf einen Monat gerechnet — für die Kostenübersicht.</summary>
    public decimal MonthlyPremium => PremiumInterval switch
    {
        PremiumInterval.Monthly => Premium,
        PremiumInterval.Quarterly => Premium / 3m,
        PremiumInterval.HalfYearly => Premium / 6m,
        PremiumInterval.Yearly => Premium / 12m,
        _ => Premium,
    };

    /// <summary>Beitrag auf ein Jahr gerechnet — die Kopfzahl der Absicherung.</summary>
    public decimal AnnualPremium => PremiumInterval switch
    {
        PremiumInterval.Monthly => Premium * 12m,
        PremiumInterval.Quarterly => Premium * 4m,
        PremiumInterval.HalfYearly => Premium * 2m,
        PremiumInterval.Yearly => Premium,
        _ => Premium,
    };

    /// <summary>
    /// Was dieser Vertrag zum Vermögen beiträgt. Für Absicherung <b>immer null</b>, auch wenn
    /// versehentlich ein Wert eingetragen wäre — die Regel steht hier und nicht in jeder Auswertung.
    /// </summary>
    public decimal? AssetValue => IsCapitalForming ? CurrentValue : null;

    /// <summary>Letzter Tag, an dem noch gekündigt werden kann.</summary>
    public DateOnly? NoticeDeadline
        => EndsOn is { } ends ? ends.AddMonths(-NoticePeriodMonths) : null;
}

/// <summary>Eine Immobilie als Sammelpunkt für Darlehen, Verträge, Kosten und Dokumente.</summary>
public class Property : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    public required string Name { get; set; }
    public string? Address { get; set; }

    /// <summary>Haus, Wohnung, Grundstück — steht in der Zeile unter dem Namen.</summary>
    public PropertyKind Kind { get; set; } = PropertyKind.House;

    public DateOnly? PurchaseDate { get; set; }
    public decimal? PurchasePrice { get; set; }
    public decimal MarketValue { get; set; }

    /// <summary>Verweis auf das bestehende Darlehen. Es wird nicht kopiert.</summary>
    public int? LoanId { get; set; }
    public Loan? Loan { get; set; }

    /// <summary>
    /// Wohnfläche in Quadratmetern — Handoff „Gemeinsame Immobilie“, 3.5.
    /// </summary>
    /// <remarks>
    /// Sie ist der Nenner der €/m²-Zahl im Objektbericht. Fehlt sie, nennt der Bericht keine —
    /// eine geschätzte Fläche wäre ein erfundener Nenner.
    /// </remarks>
    public decimal? LivingArea { get; set; }

    /// <summary>
    /// Monatliche Instandhaltungsrücklage.
    /// </summary>
    /// <remarks>
    /// Sie zählt zu den Objektkosten und verlässt das Konto <b>nicht</b> — genau der Fall, an dem
    /// Objektkosten und Kontoabfluss auseinanderfallen. Ohne Angabe zählt der Bericht sie nicht
    /// mit, statt einen Betrag anzunehmen.
    /// </remarks>
    public decimal? MonthlyReserve { get; set; }

    public List<Contract> Contracts { get; set; } = [];

    /// <summary>
    /// Wer das Objekt zu welchem Anteil besitzt.
    /// </summary>
    /// <remarks>
    /// Leer heißt: das Objekt gehört dem Haushalt als Ganzem, und der volle Wert zählt. Sobald
    /// Anteile stehen, zählt nur der eigene — sonst führte die Anwendung bei einer Person das
    /// ganze Haus, das ihr zur Hälfte gehört.
    /// </remarks>
    public List<PropertyShare> Shares { get; set; } = [];
}

/// <summary>
/// Ein Beteiligter an einer Immobilie — Handoff „Gemeinsame Immobilie“, Abschnitt 3.1.
/// </summary>
/// <remarks>
/// <para>Drei Größen, die auseinanderfallen und nicht verwechselt werden dürfen: der
/// <b>Eigentumsanteil</b> steht im Grundbuch und ändert sich nicht, das <b>eingebrachte
/// Eigenkapital</b> fiel einmalig beim Kauf an und ist ungleich, und die <b>laufenden
/// Einlagen</b> verschieben den Stand weiter. Wer den Anteil mit dem Eingebrachten
/// verwechselt, beantwortet „wer hat mehr getragen“ mit dem Grundbuch.</para>
/// <para>Eigene Tabelle wie beim Kontozugriff: die Beteiligung ist eine Beziehung zwischen
/// Person und Objekt und lässt sich nur so im Abfragefilter auswerten.</para>
/// </remarks>
public class PropertyShare : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    public int PropertyId { get; set; }
    public Property? Property { get; set; }

    public int UserId { get; set; }
    public User? User { get; set; }

    /// <summary>Eigentumsanteil in Prozent. Die Anteile eines Objekts ergeben 100.</summary>
    public decimal Percent { get; set; }

    /// <summary>
    /// Eingebrachtes Eigenkapital beim Kauf.
    /// </summary>
    /// <remarks>
    /// Einmalig und ungleich. Aus ihm und den laufenden Einlagen entsteht der Ausgleichsstand —
    /// er wird nirgends von Hand gesetzt.
    /// </remarks>
    public decimal Equity { get; set; }
}

/// <summary>Ein laufender Vertrag — Strom, Internet, Wartung.</summary>
public class Contract : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    public int? PropertyId { get; set; }
    public Property? Property { get; set; }

    public required string Name { get; set; }
    public required string Provider { get; set; }
    public string? ContractNumber { get; set; }

    /// <summary>
    /// Der Betrag <b>je Zahlung</b>, im Takt von <see cref="PaymentInterval"/>.
    /// </summary>
    /// <remarks>
    /// Er hieß einmal <c>MonthlyAmount</c> und war immer monatlich. Eine Grundsteuer kommt
    /// vierteljährlich und eine Gebäudeversicherung jährlich; wer sie eintrug, musste sie selbst
    /// durch drei oder durch zwölf teilen, und im Feld stand danach ein Betrag, den kein
    /// Kontoauszug je zeigte.
    /// </remarks>
    public decimal Amount { get; set; }

    /// <summary>In welchem Takt <see cref="Amount"/> fällig wird.</summary>
    public PremiumInterval PaymentInterval { get; set; } = PremiumInterval.Monthly;

    /// <summary>
    /// Die Kostenart, unter der dieser Posten im Fixkostenbericht zusammengefasst wird.
    /// </summary>
    /// <remarks>
    /// <para>Frei gewählt und nicht aus einer Liste: „Streaming“ gibt es in keinem Bereich und
    /// in keiner Policenart, und genau solche Gruppen will man bilden. Der Bereich beantwortet
    /// die Frage, wo ein Beleg abgelegt wird; die Kostenart, womit sich ein Posten vergleichen
    /// lässt.</para>
    /// <para>Leer heißt nicht „ohne Gruppe“: Dann leitet der Bericht sie aus dem Bereich ab.
    /// Ein Bestand, der nach dieser Erweiterung erst einmal lauter Einzelzeilen zeigte, wäre
    /// schlechter als vorher.</para>
    /// </remarks>
    public string? CostGroup { get; set; }

    /// <summary>
    /// Derselbe Betrag auf den Monat gerechnet — die Größe, in der Berichte vergleichen.
    /// </summary>
    /// <remarks>
    /// Gerechnet und nicht gespeichert: Eine zweite gespeicherte Zahl liefe der ersten davon,
    /// sobald jemand den Takt ändert. Sie ist für die Datenbank unsichtbar, damit keine Abfrage
    /// versucht, sie in SQL zu übersetzen.
    /// </remarks>
    [NotMapped]
    public decimal MonthlyAmount => PaymentIntervals.PerMonth(Amount, PaymentInterval);

    /// <summary>Und auf das Jahr — aus dem Betrag je Zahlung, nicht aus der Monatszahl.</summary>
    [NotMapped]
    public decimal YearAmount => PaymentIntervals.PerYear(Amount, PaymentInterval);

    public int? AccountId { get; set; }
    public Account? Account { get; set; }

    /// <summary>Ab wann der Vertrag gilt. Leer heißt unbekannt, nicht „seit jeher“.</summary>
    public DateOnly? StartsOn { get; set; }

    /// <summary>Der letzte Tag, an dem der Vertrag gilt. Leer heißt: läuft weiter.</summary>
    /// <remarks>
    /// Nicht dasselbe wie <see cref="NoticeToDate"/>. Der Stichtag sagt, <em>wann</em> gekündigt
    /// werden könnte; das Ende sagt, dass es vorbei ist. Ein Vertrag kann enden, ohne je
    /// gekündigt worden zu sein — beim Umzug etwa endet er mit der Wohnung.
    /// </remarks>
    public DateOnly? EndsOn { get; set; }

    /// <summary>Kündigungsfrist in Monaten, wie Verträge sie angeben.</summary>
    /// <remarks>
    /// Stand bis zum 21.12.2026 in Wochen. Kein Vertrag im Bestand nannte je eine Frist in
    /// Wochen: Strom und Mobilfunk sagen „1 Monat“, Miete „3 Monate“. In Wochen gerechnet
    /// ging das nicht auf — ein Monat hat mal 28, mal 31 Tage, und vier Wochen vor einem
    /// Kündigungstermin liegen bis zu drei Tage hinter dem Tag, an dem die Frist wirklich
    /// abläuft. Wer sich darauf verließ, kündigte zu spät. <see cref="Policy"/> und der
    /// Arbeitsvertrag rechneten von Anfang an in Monaten; der Vertrag war der Ausreißer.
    /// </remarks>
    public int NoticePeriodMonths { get; set; }

    /// <summary>Stichtag, zu dem gekündigt werden kann — etwa der 31.03. jedes Jahres.</summary>
    public DateOnly? NoticeToDate { get; set; }

    public DocumentArea Area { get; set; } = DocumentArea.Housing;

    /// <summary>
    /// Ob der Abschlag zu den Objektkosten zählt — Handoff „Gemeinsame Immobilie“, 3.4.
    /// </summary>
    /// <remarks>
    /// Nicht dasselbe wie <see cref="PropertyId"/>: die Zuordnung sagt, zu welchem Objekt ein
    /// Vertrag gehört, das Kennzeichen sagt, ob seine Kosten dem Objekt zuzurechnen sind. Der
    /// Internetanschluss hängt am Haus und zieht doch mit den Leuten um — er ist Lebenshaltung.
    /// </remarks>
    public bool PropertyRelated { get; set; }

    public List<Invoice> Invoices { get; set; } = [];

    /// <summary>
    /// Die Kennzahlen dieses Vertrags — was ihn mit einem anderen vergleichbar macht.
    /// </summary>
    /// <remarks>
    /// Sie stehen nicht als Spalten hier, weil jede Vertragsart andere trägt: Strom hat
    /// Grundpreis und Arbeitspreis, Mobilfunk Datenvolumen und Freiminuten, eine Mitgliedschaft
    /// gar keine. Als Spalten stünden sie bei allen anderen leer — und die nächste Art brächte
    /// die nächsten zwei.
    /// </remarks>
    public List<ContractFact> Facts { get; set; } = [];

    /// <summary>Letzter Tag für eine Kündigung zum Stichtag.</summary>
    /// <remarks>
    /// <c>AddMonths</c> klemmt auf den letzten Tag des Zielmonats: Ein Monat vor dem 31.03.
    /// ist der 28.02., nicht der 03.03. So rechnet auch § 188 Abs. 3 BGB, und das ist der
    /// Grund, warum die Frist weder in Tagen noch in Wochen geführt wird.
    /// </remarks>
    public DateOnly? NoticeDeadline
        => NoticeToDate is { } to ? to.AddMonths(-NoticePeriodMonths) : null;

    /// <summary>Ob der Vertrag an diesem Tag läuft.</summary>
    /// <remarks>
    /// <para><b>Das Ende muss beim Lesen wirken, nicht beim Schreiben.</b> Niemand fasst einen
    /// beendeten Vertrag am Tag danach noch einmal an. Wer die Vertragsliste einfach summiert,
    /// führt seine Jahreskosten für immer weiter — eine Last, die es nicht mehr gibt.</para>
    /// <para>Dieselbe Überlegung wie bei <see cref="Employment.IsRunning"/>, und absichtlich
    /// eine Methode: In einer Datenbankabfrage scheitert sie laut, statt stillschweigend
    /// jeden Vertrag durchzulassen.</para>
    /// </remarks>
    public bool IsRunning(DateOnly today)
        => EndsOn is not { } ende || ende >= today;
}

/// <summary>
/// Eine Überweisung, die diese Anwendung bei der Bank beauftragt hat.
/// </summary>
/// <remarks>
/// <para><b>Sie ist das Gedächtnis, nicht die Buchung.</b> Was wirklich vom Konto geht, steht
/// im Kontoauszug und kommt über den Umsatzabruf herein. Diese Zeile hält fest, dass jemand
/// einen Auftrag erteilt hat — mit Empfänger, Betrag und dem, was die Bank dazu gesagt
/// hat.</para>
/// <para><b>Sie entsteht vor dem Bankaufruf</b>, siehe <see cref="TransferState"/>. Ohne das
/// gäbe es nach einem Abbruch keinen Hinweis darauf, dass etwas unterwegs war.</para>
/// <para><b>Die PIN steht nicht hier</b>, so wenig wie irgendwo sonst. Sie wird je Auftrag
/// eingegeben und lebt nur für den Dialog.</para>
/// </remarks>
public class BankTransfer : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    /// <summary>Das Konto, von dem überwiesen wird.</summary>
    public int AccountId { get; set; }
    public Account? Account { get; set; }

    public required string ReceiverName { get; set; }
    public required string ReceiverIban { get; set; }
    public string? ReceiverBic { get; set; }

    public decimal Amount { get; set; }
    public required string Purpose { get; set; }

    public TransferState State { get; set; }

    /// <summary>Was die Bank geantwortet hat — im Klartext, wie sie es gesagt hat.</summary>
    public string? BankMessage { get; set; }

    /// <summary>Der offene Posten, den dieser Auftrag bezahlt.</summary>
    public int? InvoiceId { get; set; }
    public Invoice? Invoice { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>Wann die Bank geantwortet hat. Leer, solange keine Antwort da ist.</summary>
    public DateTime? AnsweredAt { get; set; }
}

/// <summary>
/// Eine Kennzahl eines Vertrags, gültig ab einem Tag.
/// </summary>
/// <remarks>
/// <para><b>Mit Historie, und das ist der ganze Zweck.</b> Wer den Anbieter wechselt, will den
/// alten Preis neben den neuen legen; wer eine Preiserhöhung bekommt, will wissen, was vorher
/// galt. Ein überschriebenes Feld kann beides nicht. Eine neue Vereinbarung ist deshalb eine
/// <em>zweite Zeile</em> und keine Änderung der ersten.</para>
/// <para><b>Ein Tag in der Zukunft ist erlaubt</b> — anders als bei einer Ablesung. Ein
/// Zählerstand von morgen ist ein Tippfehler, ein Preis ab dem 01.01. des nächsten Jahres
/// steht so im Schreiben.</para>
/// </remarks>
public class ContractFact : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    public int ContractId { get; set; }
    public Contract? Contract { get; set; }

    /// <summary>Woran die Kennzahl wiedererkannt wird — „grundpreis“, „arbeitspreis“.</summary>
    /// <remarks>
    /// Der Schlüssel und nicht die Beschriftung: Zwei Verträge heißen dieselbe Zahl gern
    /// verschieden („Arbeitspreis“ beim einen, „Verbrauchspreis“ beim anderen). Verglichen wird
    /// über den Schlüssel, gezeigt wird die Beschriftung.
    /// </remarks>
    public required string Key { get; set; }

    /// <summary>Wie sie auf dem Papier heißt.</summary>
    public required string Label { get; set; }

    public ContractFactKind Kind { get; set; }

    /// <summary>Bei Geld, Preis und Menge der Wert; sonst leer.</summary>
    public decimal? Number { get; set; }

    /// <summary>Bei einer Textangabe der Wert; sonst leer.</summary>
    public string? Text { get; set; }

    /// <summary>Bei einem Stichtag der Wert; sonst leer.</summary>
    public DateOnly? Date { get; set; }

    /// <summary>
    /// Die Einheit — „€/Monat“, „€/kWh“, „kWh“.
    /// </summary>
    /// <remarks>
    /// <b>Pflicht bei jeder Zahl.</b> Ein Stromvertrag weist 24,00 Cent je Kilowattstunde aus,
    /// der Erstattungssatz 0,2400 Euro je Kilowattstunde — dieselbe Größe, Faktor hundert. Ein
    /// Vergleich über zwei Verträge, von denen einer in Cent und einer in Euro abliegt, ist
    /// still falsch. Die Einheit zwingt den Eintragenden, sich zu entscheiden.
    /// </remarks>
    public string? Unit { get; set; }

    public DateOnly ValidFrom { get; set; }

    /// <summary>Der Beleg, aus dem sie stammt — leer bei einer von Hand eingetragenen.</summary>
    public int? DocumentId { get; set; }
    public Document? Document { get; set; }

    public string? Note { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// Eine Rechnung — ein offener Posten, bis die Zahlung belegt ist.
/// </summary>
/// <remarks>
/// Sie hing ursprünglich am Vertrag und entstand nur im Beispielbestand. Seit ein Beleg am
/// Prüfplatz einen offenen Posten anlegen kann, gibt es auch Rechnungen ohne Vertrag — eine
/// Händlerrechnung gehört zu keinem Dauerschuldverhältnis.
/// </remarks>
public class Invoice : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    public int? ContractId { get; set; }
    public Contract? Contract { get; set; }

    public required string Subject { get; set; }
    public string? Number { get; set; }

    /// <summary>
    /// Wer die Zahlung erwartet.
    /// </summary>
    /// <remarks>
    /// Bei einer Vertragsrechnung steht der Anbieter am Vertrag. Ohne Vertrag stünde er
    /// nirgends — und die Suche nach der passenden Buchung vergleicht gerade ihn. Ein offener
    /// Posten ohne Empfänger fände seine Zahlung nur noch über den Betrag.
    /// </remarks>
    public string? Payee { get; set; }

    public DateOnly IssuedOn { get; set; }
    public DateOnly DueOn { get; set; }
    public decimal Amount { get; set; }

    public InvoiceStatus Status { get; set; }

    /// <summary>Die Buchung, mit der bezahlt wurde. Keine eigene Geldbewegung.</summary>
    public int? TransactionId { get; set; }

    /// <summary>
    /// Wann die Zahlung als erfolgt gilt.
    /// </summary>
    /// <remarks>
    /// Ohne dieses Datum bliebe von einer Barzahlung nur ein Status übrig: Dass bezahlt wurde,
    /// aber nicht wann. Bei einer zugeordneten Buchung ist es deren Buchungstag, bei einer von
    /// Hand bestätigten Zahlung der Tag, den der Benutzer nennt.
    /// </remarks>
    public DateOnly? PaidOn { get; set; }

    /// <summary>Was zur Zahlung zu sagen war — „bar bezahlt“, „per Gutschrift verrechnet“.</summary>
    public string? PaymentNote { get; set; }

    public bool IsOpen => Status == InvoiceStatus.Open;

    /// <summary>
    /// Ob die Zahlung durch eine Buchung belegt ist — oder nur behauptet.
    /// </summary>
    /// <remarks>
    /// Der Unterschied gehört an die Oberfläche. Eine Buchung ist ein Beleg; eine bestätigte
    /// Barzahlung ist eine Aussage. Beides heißt „bezahlt“, aber nur eines lässt sich
    /// nachprüfen.
    /// </remarks>
    public bool IsProven => Status == InvoiceStatus.Paid && TransactionId is not null;
}

/// <summary>
/// Eine Aufgabe oder Frist. Läuft im Vorgänge-Tab mit Erstattungen und Rechnungen zusammen.
/// </summary>
/// <remarks>
/// Die meisten Einträge entstehen von selbst — aus Vertragsende minus Frist, aus einer
/// Rechnungsfälligkeit, aus einer Erstattung ohne Zahlungseingang. Woher ein Eintrag stammt, steht
/// in <see cref="Source"/> und wird in der Zeile erklärt; ohne das wäre eine automatisch erzeugte
/// Aufgabe für den Nutzer nicht nachvollziehbar.
/// </remarks>
public class TaskItem : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    public required string Title { get; set; }

    /// <summary>
    /// Ob den Titel ein Mensch gegeben hat.
    /// </summary>
    /// <remarks>
    /// <para><b>Ohne dieses Kennzeichen wäre Umbenennen wirkungslos.</b> Der Abgleich läuft vor
    /// jedem Lesen der Liste und schreibt den abgeleiteten Titel zurück — ein von Hand
    /// gegebener wäre beim nächsten Seitenaufruf wieder weg, ohne dass jemand etwas davon
    /// merkt.</para>
    /// <para><b>Nur der Titel.</b> Frist und Beschreibung wandern weiter mit dem Bestand: Sie
    /// sind Tatsachen und keine Formulierung. Wer einen Vorgang umbenennt, benennt ihn — er
    /// friert ihn nicht ein.</para>
    /// </remarks>
    public bool TitleEdited { get; set; }

    public string? Detail { get; set; }

    public DateOnly? DueOn { get; set; }
    public TaskState State { get; set; }
    public TaskSource Source { get; set; }

    /// <summary>
    /// Was zu tun ist — bezahlen, kuendigen, antworten und so fort.
    /// </summary>
    /// <remarks>
    /// Steht neben <see cref="Source"/> und nicht darin: Die Quelle sagt, woher der Vorgang
    /// kam, und die aendert sich nie mehr. Was zu tun ist, entscheidet ein Mensch beim
    /// Ansehen — und er darf es spaeter anders sehen.
    /// </remarks>
    public TaskKind Kind { get; set; }

    /// <summary>Objekt, aus dem die Aufgabe entstanden ist.</summary>
    public LinkTargetType? SourceType { get; set; }
    public int? SourceId { get; set; }

    /// <summary>
    /// In welchem Takt der Vorgang wiederkehrt. <c>null</c> heißt: einmal und nie wieder.
    /// </summary>
    /// <remarks>
    /// <para><b>Nur an von Hand angelegten Vorgängen.</b> Was aus einer Rechnung oder einer
    /// Frist am Beleg entsteht, entsteht beim nächsten Abgleich ohnehin neu, solange die Sache
    /// offen ist — ein Nachfolger wäre eine Zeile, hinter der nichts steht.</para>
    /// <para><b>Beim Abhaken entsteht eine neue Zeile</b>, die Frist wird nicht verschoben.
    /// Die Alternative wäre schlanker, nähme aber die Antwort auf die Frage mit, wegen der man
    /// so etwas führt: <em>Wann war die letzte Wartung?</em></para>
    /// </remarks>
    public RecurrenceUnit? RepeatUnit { get; set; }

    /// <summary>Wie viele Einheiten zwischen zwei Fälligkeiten liegen — „alle zwei Jahre“.</summary>
    public int RepeatEvery { get; set; } = 1;

    /// <summary>
    /// Die erste Frist der Reihe. Von ihr aus wird jede weitere gerechnet.
    /// </summary>
    /// <remarks>
    /// <para><b>Ohne sie wandert ein Termin am Monatsletzten nach vorn.</b> Der 31. Januar plus
    /// ein Monat ist der 28. Februar — kürzer geht der Monat nicht. Wer von dort weiterrechnet,
    /// landet am 28. März und bleibt für immer dort.</para>
    /// <para>Der Nachfolger erbt den Anker unverändert; nur seine eigene
    /// <see cref="DueOn"/> rückt vor.</para>
    /// </remarks>
    public DateOnly? RepeatAnchor { get; set; }

    /// <summary>
    /// Wie wichtig dieser Vorgang ist.
    /// </summary>
    /// <remarks>
    /// <para><b>Warum überhaupt.</b> Sortiert wurde bis zum 09.12.2026 allein nach Frist — und
    /// wer keine hat, steht hinter allen, die eine haben. Eine wichtige Sache ohne Termin war
    /// damit die unsichtbarste von allen. Genau umgekehrt, als sie es verdient.</para>
    /// <para><see cref="TaskPriority.Normal"/> ist null und damit der Wert jeder bestehenden
    /// Zeile: Ein Bestand, in dem nie jemand etwas eingestuft hat, ist ein Bestand mit lauter
    /// normalen Vorgängen, und das ist die ehrliche Aussage.</para>
    /// </remarks>
    public TaskPriority Priority { get; set; }

    /// <summary>
    /// Wie viele Tage vor der Frist dieser Vorgang nach vorn rücken soll.
    /// </summary>
    /// <remarks>
    /// <para><b>Vorlauf, kein fester Tag.</b> Am 09.12.2026 so entschieden: Ein wiederkehrender
    /// Vorgang rechnet seine nächste Frist selbst aus, und ein Vorlauf wandert mit. Ein fester
    /// Tag müsste nach jedem Abhaken von Hand nachgezogen werden — und würde es nicht, womit
    /// die Erinnerung nach dem ersten Durchlauf still verfiele.</para>
    /// <para>Ohne <see cref="DueOn"/> ergibt der Vorlauf nichts: Es gibt keinen Tag, von dem
    /// aus zu rechnen wäre. Die Prüfung im Dienst weist das ab, statt eine Erinnerung
    /// anzunehmen, die nie greift.</para>
    /// <para><c>null</c> heißt: keine Erinnerung. Das ist etwas anderes als <c>0</c>, was
    /// „am Tag der Frist“ bedeutet — und beides kommt vor.</para>
    /// </remarks>
    public int? RemindDaysBefore { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
}


/// <summary>
/// Die Mail, aus der ein Vorgang entstanden ist — mit ihrem Text.
/// </summary>
/// <remarks>
/// <para><b>Warum der Text aufgehoben wird.</b> Bis zum 15.12.2026 stand am Vorgang nur, von
/// wem und wann die Mail kam und wie viele Anhänge sie trug. Worum es geht, wusste nur, wer
/// daneben sein Mailprogramm aufmachte. Genau deshalb gibt es den Umbenennen-Knopf: Der
/// abgeleitete Titel ist eine Betreffzeile, und beurteilen kann sie nur, wer den Text gelesen
/// hat.</para>
/// <para><b>Eine eigene Tabelle und kein Feld am Vorgang.</b> Die allermeisten Vorgänge
/// stammen aus Fristen und Belegen und hätten nie eine Mail. Ein Textfeld am Vorgang stünde
/// dort leer und läge trotzdem bei jedem Lesen der Liste mit auf der Leitung — und die Liste
/// wird bei jedem Seitenaufruf ganz geladen.</para>
/// <para><b><see cref="MessageId"/> ist der Kopf der Nachricht, nicht die IMAP-UID.</b> Eine
/// UID gilt nur innerhalb eines Ordners und wird beim Verschieben neu vergeben. Darauf eine
/// Wiedererkennung zu bauen hieße, dieselbe Mail nach jedem Umlegen für neu zu halten — was
/// am 14.12.2026 genau so eintrat: Eine erneut eingeworfene Mail erzeugte einen zweiten
/// Vorgang neben dem ersten.</para>
/// </remarks>
/// <summary>
/// Ein Mailkonto, das ein Benutzer hinterlegt hat.
/// </summary>
/// <remarks>
/// <para><b>Es gehört dem Benutzer und nicht dem Haushalt.</b> Ein Postfach ist persönlich:
/// Darin steht die Rechnung des Elektrikers neben dem Brief des Arztes. Wer es im Haushalt
/// teilte, teilte beides. Übernommen wird daraus einzeln — und <em>was</em> übernommen wird,
/// landet im Haushalt und ist dann für alle da. Das ist die Grenze: Der Eingang ist privat,
/// der Vorgang ist gemeinsam.</para>
/// <para><b>Das Kennwort steht hier verschlüsselt.</b> Es geht durch denselben Schutz, mit dem
/// die Anmeldung ihre Einmal-Scheine sichert. Es verlässt den Server nie wieder: Die Maske
/// bekommt nur zu wissen, <em>ob</em> eins hinterlegt ist. Der Schlüssel dazu liegt neben der
/// Datenbank; wer das eine sichert, sichert das andere mit. Geht er verloren, sind die
/// Kennwörter neu einzutragen — die Konten selbst bleiben stehen.</para>
/// <para>Rat an den Eintragenden gehört in die Maske, nicht hierher: ein eigenes Kennwort für
/// Anwendungen, kein Hauptkennwort.</para>
/// </remarks>
public class MailAccount : IHouseholdOwned
{
    public int Id { get; set; }

    public int HouseholdId { get; set; }

    /// <summary>Wem das Konto gehört. Nur er sieht es.</summary>
    public int OwnerUserId { get; set; }

    /// <summary>Der Name, unter dem es in der Umschaltung steht — „Privat“, „Verein“.</summary>
    /// <remarks>
    /// Eigenes Feld und nicht die Adresse: Zwei Konten beim selben Anbieter sind sonst nur am
    /// Benutzernamen zu unterscheiden, und der ist bei manchen eine Nummer.
    /// </remarks>
    public required string Label { get; set; }

    public required string Host { get; set; }

    public int Port { get; set; }

    /// <summary>Ob die Verbindung von der ersten Zeile an verschlüsselt ist.</summary>
    /// <remarks>
    /// Getrennt vom Port, obwohl beides meist zusammengeht: Es gibt Häuser mit eigenem Server
    /// auf einem anderen Port, und eine abgeleitete Annahme wäre dort still falsch.
    /// </remarks>
    public bool UseSsl { get; set; } = true;

    public required string Username { get; set; }

    /// <summary>Das verschlüsselte Kennwort. Niemals herausgeben.</summary>
    public required string SecretCipher { get; set; }

    /// <summary>Welcher Ordner gelesen wird.</summary>
    /// <remarks>
    /// Vorgabe ist der Posteingang — anders als beim Ordnerdienst, der mit Absicht einen
    /// eigenen Ordner liest. Der Unterschied ist kein Versehen: Der Dienst legt selbsttätig
    /// Vorgänge an, und was er liest, muss vorher jemand dorthin geschoben haben. Hier sieht
    /// ein Mensch zu und entscheidet jede Mail einzeln.
    /// </remarks>
    public required string Folder { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>Wann zuletzt eine Verbindung zustande kam.</summary>
    public DateTime? LastSeenAt { get; set; }

    /// <summary>Was beim letzten Versuch schiefging — oder <c>null</c>, wenn er glückte.</summary>
    /// <remarks>
    /// Steht in der Liste der Konten. Ohne das wäre ein Konto, dessen Kennwort der Anbieter
    /// abgelehnt hat, von einem stillen nicht zu unterscheiden.
    /// </remarks>
    public string? LastError { get; set; }

    /// <summary>Wann der Server zuletzt die Anmeldung abgelehnt hat. Null heißt: nie.</summary>
    /// <remarks>
    /// <para>Solange hier etwas steht, fragt von selbst nichts mehr nach. Ein abgelehntes
    /// Kennwort wird durch Wiederholen nicht richtig — es wird nur erneut vorgetragen, und
    /// davon sperren Anbieter die Herkunft. Am 15.12.2026 ist genau das passiert und hat
    /// den Zugang für Tage gekostet, auch den, der mit richtigen Daten lief.</para>
    /// <para>Gelöscht wird die Marke beim Berichtigen der Zugangsdaten und bei einem
    /// geglückten „Prüfen“. „Prüfen“ selbst läuft immer: Der Mensch, der drückt, ist kein
    /// Dienst, der alle fünf Minuten anklopft.</para>
    /// </remarks>
    public DateTime? AuthRejectedAt { get; set; }

    /// <summary>Bis zu welcher Nummer der Zeitplan den Ordner durchgesehen hat.</summary>
    /// <remarks>
    /// <para>Ohne diese Marke holte jeder Durchgang denselben Posteingang wieder. Mit ihr
    /// sieht der Zeitplan nur, was seither dazukam.</para>
    /// <para><b>Beim ersten Mal wird nichts übernommen.</b> Dann steht hier nichts, die
    /// Marke wird auf das Ende des Ordners gesetzt, und erst der nächste Durchgang arbeitet.
    /// Sonst zöge das Einschalten einen ganzen Posteingang in die Ablage — bei einem
    /// gewachsenen Postfach wären das Vorgänge zu Mails aus dem vorletzten Jahr.</para>
    /// </remarks>
    public long? FetchedUid { get; set; }

    /// <summary>Zu welcher Ordnerkennung die Marke gehört.</summary>
    /// <remarks>
    /// IMAP-Nummern gelten nur innerhalb einer <c>UIDVALIDITY</c>. Legt der Anbieter den
    /// Ordner neu an, fangen sie wieder bei eins an — und eine stehengebliebene Marke läge
    /// dann über allem, was je kommt. Der Zeitplan hörte auf zu arbeiten, ohne dass irgendwo
    /// ein Fehler stünde. Stimmt die Kennung nicht mehr, wird die Marke neu gesetzt.
    /// </remarks>
    public long? FetchedUidValidity { get; set; }
}

public class TaskMail : IHouseholdOwned, IMailOrigin
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    /// <summary>Der Vorgang, an dem die Mail hängt.</summary>
    public int TaskItemId { get; set; }
    public TaskItem? TaskItem { get; set; }

    /// <summary>
    /// Der <c>Message-Id</c>-Kopf der Nachricht, so wie der absendende Server ihn vergeben hat.
    /// </summary>
    /// <remarks>
    /// Leer, wenn die Nachricht keinen trägt — das kommt vor, und dann gibt es eben keine
    /// Wiedererkennung. Eine erfundene Kennung wäre schlimmer als keine: Sie sähe aus wie eine
    /// Zusage und hielte sie nicht.
    /// </remarks>
    public string? MessageId { get; set; }

    public string Subject { get; set; } = "";
    public string From { get; set; } = "";

    /// <summary>Wann die Mail abgeschickt wurde — nicht, wann sie hier ankam.</summary>
    public DateTime SentAt { get; set; }

    /// <summary>Der Text der Nachricht, als Klartext.</summary>
    /// <remarks>
    /// <b>Kein HTML in der Datenbank.</b> Was hier liegt, wird später auf einem Bildschirm
    /// angezeigt; HTML aus einer fremden Quelle gehört dort nur gesäubert hin, und die
    /// Säuberung gehört an eine Stelle und nicht an jede Anzeige. Enthielt die Mail nur HTML,
    /// steht hier der daraus gewonnene Text und <see cref="FromHtml"/> sagt es.
    /// </remarks>
    public string Body { get; set; } = "";

    /// <summary>Ob der Text aus einer HTML-Fassung gewonnen wurde.</summary>
    /// <remarks>
    /// Gehört an die Anzeige: Aus HTML gewonnener Text verliert Tabellen und Aufzählungen, und
    /// wer eine zerrupfte Rechnung sieht, soll wissen, dass nicht die Mail kaputt ist.
    /// </remarks>
    public bool FromHtml { get; set; }

    /// <summary>Wann die Mail hier abgelegt wurde.</summary>
    public DateTime StoredAt { get; set; }
}


/// <summary>
/// Was eine Mail mitbringt, gleich woran sie hängt.
/// </summary>
/// <remarks>
/// <para>Dieselbe Mail kann an zwei Dingen hängen: an einem <see cref="TaskMail">Vorgang</see>,
/// wenn sie ohne Anhang kam und selbst die Sache ist, oder an einem
/// <see cref="DocumentMail">Beleg</see>, wenn sie einen mitbrachte. Der Umschlag ist beidemal
/// derselbe.</para>
/// <para><b>Darum diese Schnittstelle.</b> Zwei Tabellen mit denselben Spalten laufen
/// auseinander: Jemand ergänzt ein Feld an der einen und übersieht die andere, und auffallen
/// würde es nur dort, wo jemand hinsieht. Hier steht die Liste einmal, beide tragen sie, und
/// eine Prüfung hält sie nebeneinander.</para>
/// </remarks>
public interface IMailOrigin
{
    /// <summary>Der <c>Message-Id</c>-Kopf, oder nichts.</summary>
    string? MessageId { get; set; }

    string Subject { get; set; }

    string From { get; set; }

    /// <summary>Wann die Mail abgeschickt wurde — nicht, wann sie hier ankam.</summary>
    DateTime SentAt { get; set; }

    /// <summary>Der Text der Nachricht, als Klartext.</summary>
    string Body { get; set; }

    /// <summary>Ob der Text aus einer HTML-Fassung gewonnen wurde.</summary>
    bool FromHtml { get; set; }

    /// <summary>Wann die Mail hier abgelegt wurde.</summary>
    DateTime StoredAt { get; set; }
}

/// <summary>
/// Die Mail, mit der ein Beleg ins Haus kam.
/// </summary>
/// <remarks>
/// <para><b>Der Umschlag gehört zum Beleg.</b> Am 19.12.2026 entschieden: Ein Anhang aus dem
/// Postfach geht zuerst in den Eingang und wird dort angesehen; ein Vorgang entsteht erst, wenn
/// jemand Handlungsbedarf sieht. Bis dahin hätte die Mail nirgends gelegen — und bei einer
/// Rechnung oder einer Kündigungsfrist steht die Frist oft nur in ihr und nicht im Anhang.</para>
/// <para><b>Eine Zeile je Beleg, nicht je Mail.</b> Brachte eine Mail drei Anhänge, trägt jeder
/// seinen Umschlag. Das kostet den Text dreimal und spart die Frage, welcher der drei der
/// eigentliche ist — eine Frage, die vorher mit „der erste“ beantwortet war, und zwar
/// stillschweigend.</para>
/// </remarks>
/// <summary>
/// Wie ein Umschlag befuellt wird — einmal, fuer beide Traeger.
/// </summary>
/// <remarks>
/// Ohne diese Stelle stuende das Abschreiben zweimal da: einmal beim Vorgang, einmal beim
/// Beleg. Zwei Abschriften laufen auseinander — die eine kuerzt den Betreff, die andere nicht,
/// und welche von beiden ein Beleg erwischt, haengt daran, auf welchem Weg er kam.
/// </remarks>
public static class MailOrigins
{
    /// <summary>So lang duerfen Betreff und Absender in der Ablage sein.</summary>
    public const int Feldlaenge = 300;

    /// <summary>Der Umschlag am Vorgang.</summary>
    public static TaskMail FuerVorgang(TaskItem vorgang, MailOriginRequest post, DateTime jetzt)
    {
        var umschlag = new TaskMail { TaskItem = vorgang };
        Fuellen(umschlag, post, jetzt);

        return umschlag;
    }

    /// <summary>Der Umschlag am Beleg.</summary>
    public static DocumentMail FuerBeleg(int belegId, MailOriginRequest post, DateTime jetzt)
    {
        var umschlag = new DocumentMail { DocumentId = belegId };
        Fuellen(umschlag, post, jetzt);

        return umschlag;
    }

    /// <summary>Schreibt die Angaben der Mail in den Traeger.</summary>
    /// <param name="ziel">Der Umschlag am Vorgang oder am Beleg.</param>
    /// <param name="post">Was die Mail mitbrachte.</param>
    /// <param name="jetzt">Wann sie hier abgelegt wird.</param>
    private static void Fuellen(IMailOrigin ziel, MailOriginRequest post, DateTime jetzt)
    {
        ziel.MessageId = post.MessageId;
        ziel.Subject = Gekuerzt(post.Subject);
        ziel.From = Gekuerzt(post.From);

        // Oertliche Zeit, wie ueberall sonst im Bestand. Die Zeitzone der Mail gehoert dem
        // Absender; aufgehoben wird, wann es hier war.
        ziel.SentAt = post.SentAt.LocalDateTime;
        ziel.Body = post.Body;
        ziel.FromHtml = post.FromHtml;
        ziel.StoredAt = jetzt;
    }

    /// <summary>
    /// Auf die Laenge bringen, die die Spalte hergibt.
    /// </summary>
    /// <remarks>
    /// Ein Betreff, den die Datenbank zurueckwirft, liesse die ganze Uebernahme scheitern —
    /// waehrend Mail und Anhang voellig in Ordnung sind.
    /// </remarks>
    private static string Gekuerzt(string wert)
    {
        var sauber = wert.Trim();

        return sauber.Length <= Feldlaenge ? sauber : sauber[..Feldlaenge];
    }
}

public class DocumentMail : IHouseholdOwned, IMailOrigin
{
    public int Id { get; set; }

    public int HouseholdId { get; set; }

    /// <summary>Der Beleg, mit dem die Mail kam.</summary>
    public int DocumentId { get; set; }

    public Document? Document { get; set; }

    /// <inheritdoc />
    public string? MessageId { get; set; }

    /// <inheritdoc />
    public string Subject { get; set; } = "";

    /// <inheritdoc />
    public string From { get; set; } = "";

    /// <inheritdoc />
    public DateTime SentAt { get; set; }

    /// <inheritdoc />
    public string Body { get; set; } = "";

    /// <inheritdoc />
    public bool FromHtml { get; set; }

    /// <inheritdoc />
    public DateTime StoredAt { get; set; }
}


/// <summary>
/// Ein aus einem Dokument gelesener Wert — mit seiner Herkunft und seinem Bestätigungsstand.
/// </summary>
/// <remarks>
/// <para>Der Handoff verlangt beides: „extrahierte Werte immer mit Herkunft (Seite, Konfidenz)
/// und Bestätigungsstatus speichern“ und „nichts Unbestätigtes verändert Vermögenszahlen“.
/// Ohne diese Tabelle wäre später nicht mehr feststellbar, ob eine Zahl gelesen oder getippt
/// wurde — und genau das ist die Frage, wenn eine Bilanz nicht stimmt.</para>
/// <para>Sie füllt sich erst, wenn eine Analyse angebunden ist. Bis dahin bleibt sie leer, und
/// das ist die ehrliche Aussage: nichts wurde gelesen.</para>
/// </remarks>
public class DocumentExtraction : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    public int DocumentId { get; set; }
    public Document? Document { get; set; }

    /// <summary>Schlüssel des Formularfelds, in das der Wert gehört.</summary>
    public required string FieldKey { get; set; }

    public required string Label { get; set; }

    /// <summary>Der gelesene Wert, im Eingabeformat des Felds.</summary>
    public required string Value { get; set; }

    /// <summary>Seite, auf der er stand.</summary>
    public int? SourcePage { get; set; }

    /// <summary>0 bis 1.</summary>
    public double Confidence { get; set; }

    /// <summary>Hat ein Mensch ihn übernommen? Vorher verändert er nichts.</summary>
    public bool Confirmed { get; set; }

    /// <summary>
    /// Ob ein Mensch ihn eingetragen hat, statt dass eine Regel ihn las.
    /// </summary>
    /// <remarks>
    /// <para>Dieselbe Frage, die diese Tabelle überhaupt begründet: gelesen oder getippt.
    /// Bisher war sie nur am Leseabdruck zu beantworten und nicht an der Zeile selbst.</para>
    /// <para><b>Daran hängt mehr als eine Anzeige.</b> Die Nachschau räumt den Abdruck bei
    /// jedem Blick leer und schreibt ihn neu — was keine Regel liest, verschwände dabei. Ein
    /// eingetragener Wert hat aber keine Regel; das ist ja der Grund, warum ihn jemand
    /// eintippen musste. Ohne dieses Feld wäre er beim nächsten Öffnen weg, und zwar
    /// lautlos.</para>
    /// </remarks>
    public bool ByHand { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// Der gelesene Text eines Belegs, aufgehoben für den nächsten Blick.
/// </summary>
/// <remarks>
/// <para>Die Texterkennung startet je Seite ein eigenes Programm. Ein Scan mit achtzehn Seiten
/// kostet damit Minuten — und zwar bei <em>jedem</em> Öffnen des Prüfschritts, obwohl auf dem
/// Papier seither nichts anders steht. Gemessen an einer Vertragszusammenfassung aus der
/// echten Ablage: vier Minuten, in denen die Seite aussieht, als hinge sie. Wer in dieser Zeit
/// neu lädt, wirft den fertigen Lauf weg und fängt von vorn an.</para>
/// <para><b>Aufgehoben wird der Text und nicht das Gelesene.</b> Wer die Werte aufhöbe, hätte
/// zwei Wahrheiten über denselben Beleg: eine aus der Leseregel von heute und eine von damals.
/// Der Text ist dagegen nur, was auf dem Papier steht; die Leseregeln laufen auch beim zweiten
/// Mal vollständig darüber. Wird eine Regel besser, wirkt sie sofort — ohne dass jemand einen
/// Zwischenspeicher leeren muss.</para>
/// <para><b>Woran er veraltet.</b> An der Datei: Größe und Änderungszeit stehen daneben.
/// Stimmen sie nicht mehr, wird neu gelesen. Beides ist ohne Öffnen der Datei zu haben — eine
/// Prüfung, die selbst die Datei läse, wäre so teuer wie das, was sie ersparen soll.</para>
/// </remarks>
public class DocumentTextCache : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    public int DocumentId { get; set; }
    public Document? Document { get; set; }

    /// <summary>Der gelesene Text samt Spalten und Seitenzahlen, als JSON.</summary>
    /// <remarks>
    /// Spalten, nicht nur Zeilen. Eine Leseregel, die an einer Beschriftung oder einem
    /// Abschnitt hängt, braucht sie; der Fließtext allein — wie ihn <c>ContentText</c> am
    /// Beleg führt — trägt nur die Regeln, die nach einem Muster suchen.
    /// </remarks>
    public required string Content { get; set; }

    /// <summary>Größe der Datei, als sie gelesen wurde.</summary>
    public long FileSize { get; set; }

    /// <summary>Änderungszeit der Datei, als sie gelesen wurde.</summary>
    public DateTime FileWrittenAt { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// Ein gemeldeter Vertragsstand — v5-Handoff, Abschnitt 19.6.
/// </summary>
/// <remarks>
/// <para>Der Anlass ist eine erfundene Historie: der erste Bau zeichnete eine Kurve aus
/// <c>Wert × [0,72 · 0,81 · 0,91 · 1,0]</c> und beschriftete sie als „Verlauf aus
/// Statusreports“. Alle Verträge hatten dieselbe Linie, weil nur der aktuelle Wert gespeichert
/// war — am schärfsten beim Bausparvertrag, dessen steigende Kurve zwei Zeilen unter dem Satz
/// stand, der Wert werde weder verzinst noch geschätzt.</para>
/// <para>Ein Bericht je Stichtag und Vertrag. Ein neuer Statusreport setzt den Wert
/// <em>seines</em> Stichtags, nicht den heutigen.</para>
/// </remarks>
public class PolicyReport : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    public int PolicyId { get; set; }
    public Policy? Policy { get; set; }

    /// <summary>Der Stichtag, den der Bericht ausweist.</summary>
    public DateOnly AsOf { get; set; }

    /// <summary>Der erreichte Wert zu diesem Stichtag.</summary>
    public decimal Value { get; set; }

    /// <summary>
    /// Die Bestandteile, aus denen der Wert dieses Berichts besteht.
    /// </summary>
    /// <remarks>
    /// Sie hängen am Bericht und nicht am Vertrag: der Vertrag zeigt die des neuesten. Stünden
    /// sie nur am Vertrag, zeigte er nach dem Entfernen des neuesten Berichts weiter dessen
    /// Aufteilung — zu einem Wert, den es nicht mehr gibt.
    /// </remarks>
    public decimal? BaseValue { get; set; }

    /// <inheritdoc cref="BaseValue"/>
    public decimal? AccruedBonus { get; set; }

    /// <summary>Woher er kommt — Statusreport, Auszug, von Hand.</summary>
    public required string Source { get; set; }

    /// <summary>
    /// Das eingelesene Dokument, aus dem der Stand stammt.
    /// </summary>
    /// <remarks>
    /// Über es kommen die ausgelesenen Werte zurück an den Vertrag: was im Papier stand, mit
    /// Seitenzahl und Sicherheit. Ein von Hand erfasster Stand hat keines — dann gibt es nichts
    /// einzublenden, und der Schirm sagt das.
    /// </remarks>
    public int? DocumentId { get; set; }

    public Document? Document { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// Ein Fahrzeug — Sammelpunkt für Versicherung, Steuer, Werkstatt und Finanzierung.
/// </summary>
/// <remarks>
/// Strukturgleich zur Immobilie, und das ist keine Bequemlichkeit: beides sind Objekte, an denen
/// Verträge, Rechnungen, Fristen und Dokumente hängen. Die Kfz-Versicherung wird deshalb
/// <em>verknüpft</em>, nicht kopiert — sie steht weiter unter Absicherung, genau wie der
/// Stromvertrag weiter unter Wohnen steht.
/// </remarks>
public class Vehicle : IHouseholdOwned, IGeteilteSache
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    /// <summary>
    /// Wem das Fahrzeug gehört — leer heißt: dem Haushalt, niemandem im Besonderen.
    /// </summary>
    /// <remarks>
    /// Seit 08.12.2026. Alle vorhandenen Zeilen stehen auf leer und auf
    /// <see cref="SharingMode.Household"/>; damit sieht sie weiter jeder im Haushalt, und nichts
    /// hat sich geändert. Erst wer hier etwas einträgt, schränkt ein.
    /// </remarks>
    public int? OwnerUserId { get; set; }
    public User? Owner { get; set; }

    /// <summary>Wer das Fahrzeug sehen darf.</summary>
    public SharingMode Sharing { get; set; } = SharingMode.Household;

    /// <summary>Wer namentlich freigegeben ist.</summary>
    public ICollection<VehicleShare> Shares { get; set; } = [];

    public required string Name { get; set; }

    /// <summary>Kennzeichen.</summary>
    public required string Plate { get; set; }

    /// <summary>Freitext: Erstwagen, Zweitwagen, Dienstwagen.</summary>
    public string? Usage { get; set; }

    public DateOnly? FirstRegistration { get; set; }

    public int? Mileage { get; set; }

    /// <summary>Verknüpfte Kfz-Versicherung. Sie bleibt eine <see cref="Policy"/>.</summary>
    public int? PolicyId { get; set; }
    public Policy? Policy { get; set; }

    /// <summary>
    /// Bruttolistenpreis. <c>null</c> bei jedem Fahrzeug, das kein Dienstwagen ist.
    /// </summary>
    /// <remarks>
    /// Die einzige Pflichtangabe der 1-%-Regelung und zugleich die, die niemand im Kopf hat:
    /// nicht der Kaufpreis und nicht der Zeitwert, sondern der Listenpreis des Herstellers zum
    /// Zeitpunkt der Erstzulassung, einschließlich Sonderausstattung und Umsatzsteuer. Rabatte
    /// mindern ihn nicht. Fehlt er, entsteht die Rechnung gar nicht — geschätzt wird er nicht.
    /// </remarks>
    public decimal? GrossListPrice { get; set; }

    /// <summary>
    /// Anteil des Listenpreises, der in die Bemessung geht: 100, 50 oder 25.
    /// </summary>
    /// <remarks>
    /// Für Hybrid und Elektro wird nicht der Monatssatz gesenkt, sondern die
    /// Bemessungsgrundlage (§ 6 Abs. 1 Nr. 4 EStG). Der Unterschied ist sichtbar: so sinkt mit
    /// ihr auch der Zuschlag für den Arbeitsweg. Bei einem gesenkten Monatssatz bliebe er
    /// stehen, und das Elektroauto käme auf einen zu hohen Vorteil.
    /// </remarks>
    public decimal? TaxableSharePercent { get; set; }

    /// <summary>
    /// Das Arbeitsverhältnis, zu dem der Dienstwagen gehört. <c>null</c> beim Privatwagen.
    /// </summary>
    /// <remarks>
    /// Verknüpft und nicht abgeschrieben: der Zuschlag für Fahrten zwischen Wohnung und
    /// Arbeitsstätte rechnet mit <see cref="Employment.CommuteKilometres"/> — derselben
    /// Entfernung, aus der die Entfernungspauschale entsteht. Zwei Felder für dieselbe Strecke
    /// wären zwei Wahrheiten, von denen eine veraltet.
    /// </remarks>
    public int? EmploymentId { get; set; }
    public Employment? Employment { get; set; }
}

/// <summary>
/// Eine Anschaffung: ein gekaufter Gegenstand, an dem seine Papiere hängen.
/// </summary>
/// <remarks>
/// <para>Es gab eine Lücke zwischen den Objekten. Ein Lieferschein für eine Einbauküche oder
/// ein Haushaltsgroßgerät gehört an keinen Vertrag, an kein Konto und an keine Immobilie — er
/// gehört an das Gerät. Ohne diesen Platz landete er entweder im Nirgendwo oder, schlimmer, an
/// irgendetwas Naheliegendem.</para>
/// <para>Bewusst schmal gehalten: Name, Kaufdatum, Preis, Händler, Garantie. Was darüber
/// hinausgeht — Abschreibung, Seriennummern, Wartungsintervalle — wäre eine
/// Inventarverwaltung, und die hat niemand verlangt. Die Garantiefrist steht dabei, weil sie
/// der Grund ist, warum man einen Lieferschein überhaupt aufhebt.</para>
/// </remarks>
public class Purchase : IHouseholdOwned, IGeteilteSache
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    /// <summary>
    /// Wem die Anschaffung gehört — leer heißt: dem Haushalt, niemandem im Besonderen.
    /// </summary>
    /// <remarks>
    /// Seit 08.12.2026. Alle vorhandenen Zeilen stehen auf leer und auf
    /// <see cref="SharingMode.Household"/>; damit sieht sie weiter jeder im Haushalt, und nichts
    /// hat sich geändert. Erst wer hier etwas einträgt, schränkt ein.
    /// </remarks>
    public int? OwnerUserId { get; set; }
    public User? Owner { get; set; }

    /// <summary>Wer die Anschaffung sehen darf.</summary>
    public SharingMode Sharing { get; set; } = SharingMode.Household;

    /// <summary>Wer namentlich freigegeben ist.</summary>
    public ICollection<PurchaseShare> Shares { get; set; } = [];

    public required string Name { get; set; }

    public DateOnly PurchaseDate { get; set; }

    /// <summary>Kaufpreis. <c>null</c>, wenn er nicht bekannt ist — geraten wird er nicht.</summary>
    public decimal? Price { get; set; }

    /// <summary>Händler oder Lieferant.</summary>
    public string? Vendor { get; set; }

    /// <summary>
    /// Ende der Garantie oder Gewährleistung.
    /// </summary>
    /// <remarks>
    /// Nicht aus dem Kaufdatum gerechnet: Zwei Jahre sind die Regel, aber Verlängerungen,
    /// Herstellergarantien und Gebrauchtkäufe sind es auch. Eine gerechnete Frist sähe aus wie
    /// eine abgelesene, und danach richtet sich jemand.
    /// </remarks>
    public DateOnly? WarrantyUntil { get; set; }

    public string? Note { get; set; }

    /// <summary>
    /// Die Immobilie, in die der Gegenstand gegangen ist. <c>null</c> bei allem, was mitzieht.
    /// </summary>
    /// <remarks>
    /// <para>Ein Bodenbelag, eine Einbauküche, eine Wandverkleidung gehören an das Haus und an
    /// nichts sonst; ein Fernseher und eine Waschmaschine ziehen mit um. Erst diese
    /// Unterscheidung lässt die Frage beantworten, was ein Einzug gekostet hat — vorher
    /// standen beide Sorten nebeneinander in einer flachen Liste ohne Summe.</para>
    /// <para>Freiwillig, und ohne ein zweites Feld daneben, das dasselbe noch einmal behauptet:
    /// Beim Vertrag gibt es ein Häkchen „objektbezogen“ neben der Immobilie, und wer das eine
    /// setzte und das andere vergaß, legte einen Vertrag an, der nirgends auftauchte. Hier ist
    /// die Zuordnung das Objekt selbst, da kann nichts auseinanderlaufen.</para>
    /// <para>Beim Löschen der Immobilie wird der Verweis auf <c>null</c> gesetzt, nicht die
    /// Anschaffung gelöscht: Der gekaufte Gegenstand ist eine Tatsache, das Objekt war nur
    /// seine Schublade — dasselbe Verhältnis wie zwischen Buchung und Konto.</para>
    /// </remarks>
    public int? PropertyId { get; set; }

    public Property? Property { get; set; }

    /// <summary>
    /// Die Buchung, aus der die Anschaffung entstanden ist — <c>null</c>, wenn sie von Hand
    /// erfasst wurde.
    /// </summary>
    /// <remarks>
    /// <para><b>Die stärkste Verknüpfung, die es hier gibt.</b> Eine Anschaffung findet ihre
    /// Zahlung sonst über einen Abgleich: Betrag auf den Cent, Zeitfenster, Belegnummer im
    /// Verwendungszweck — und der schweigt, wo kein Beleg hängt. Wer dagegen eine Buchung vor
    /// sich hat und daraus die Anschaffung erfasst, <em>weiß</em>, welche Zahlung es war. Das
    /// zu vergessen und hinterher zu raten wäre eine selbstgemachte Unsicherheit.</para>
    /// <para>Der Weg entstand aus dem Alltag: Eine Bestellung fällt meist erst auf, wenn die
    /// Abbuchung im Konto steht.</para>
    /// <para>Beim Löschen der Buchung wird der Verweis auf <c>null</c> gesetzt, nicht die
    /// Anschaffung gelöscht — dasselbe Verhältnis wie zur Immobilie: Der gekaufte Gegenstand
    /// ist eine Tatsache, die Buchung war nur sein Beleg.</para>
    /// </remarks>
    public int? TransactionId { get; set; }

    public Transaction? Transaction { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// Ein Beleg im Posteingang — eingescannt, aber noch nicht eingeordnet.
/// </summary>
/// <remarks>
/// <para>Der Handoff will einen <em>Posteingang</em> statt einzelner Belege: die Liste zeigt, was
/// wartet, mit Absender, Seitenzahl und dem Zustand „erkannt“ oder „prüfen“. Ein Beleg bleibt
/// darin, bis Typ <b>und</b> Objekt bestätigt sind — sonst verschwände er in der Ablage, ohne
/// dass jemand ihn zugeordnet hätte.</para>
/// <para>Er verweist auf ein bereits abgelegtes <see cref="Document"/>; die Datei liegt also
/// schon, nur ihre Bedeutung fehlt noch.</para>
/// </remarks>
public class ScanInboxItem : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    public int DocumentId { get; set; }
    public Document? Document { get; set; }

    /// <summary>
    /// Absender, soweit erkannt — wer das Schreiben geschickt hat.
    /// </summary>
    /// <remarks>
    /// <para><b>Bis zum 01.01.2027 stand hier etwas anderes drin:</b> der Name des Objekts,
    /// das die Leseregeln schon gefunden hatten. Die Spalte diente zwei Zwecken zugleich —
    /// der Anzeige im Posteingang, wo der Objektname das Nützlichere ist, und den
    /// Ablageregeln, die einen Absender brauchen.</para>
    /// <para>Die Folge war still und vollständig: <see cref="FilingRule"/> lernt aus diesem
    /// Feld, wohin Post eines Absenders gehört. Stand darin der Objektname, lernte die App
    /// nur dort, wo sie das Objekt ohnehin schon kannte — also nirgends, wo es geholfen
    /// hätte. Keine einzige Regel ist auf diesem Weg je entstanden.</para>
    /// <para>Der Objektname steht jetzt in <see cref="TargetName"/>. Die Anzeige nimmt den,
    /// die Regeln diesen hier.</para>
    /// </remarks>
    public string? Sender { get; set; }

    /// <summary>
    /// Das Objekt, das die Leseregeln vermutet haben — für die Zeile im Posteingang.
    /// </summary>
    /// <remarks>
    /// Eine Auskunft und keine Zuordnung: Abgelegt ist der Beleg erst, wenn ein Mensch
    /// bestätigt hat. Hieraus wird deshalb nichts gelernt — wer aus einer Vermutung eine
    /// Regel macht, befestigt den ersten Irrtum.
    /// </remarks>
    public string? TargetName { get; set; }

    /// <summary>
    /// Die Belegart, die das Sprachmodell gelesen hat — als Name einer geführten Art.
    /// </summary>
    /// <remarks>
    /// <para><b>Nur ein genauer Namenstreffer steht hier.</b> Was das Modell sonst antwortet,
    /// wird verworfen: Ein Wort, das auf kein Kästchen zeigt, ist kein Vorschlag, sondern eine
    /// Auskunft zum Abtippen.</para>
    /// <para><b>Geschrieben wird ohne Menschen</b> — deshalb das engere Maß. Abgelegt ist
    /// der Beleg dadurch nicht: Hieraus wird der Vorschlag gefüllt, den ohnehin ein Mensch
    /// bestätigt, und gelernt wird daraus nichts.</para>
    /// </remarks>
    public string? ReadType { get; set; }

    /// <summary>
    /// Das Objekt, das der gelesene Absender trifft — Art und Kennung.
    /// </summary>
    /// <remarks>
    /// <para><b>Warum das hier steht und nicht jedes Mal gesucht wird.</b> Die Objektsuche
    /// lädt Policen, Verträge, Immobilien, Fahrzeuge und mehr; sie einmal je Zeile und
    /// Aufruf zu fragen hieße, den Posteingang mit jedem wartenden Beleg langsamer zu
    /// machen. Gelesen wird einmal, gesucht wird einmal, und das Ergebnis steht.</para>
    /// <para><b>Nur ein einziger Treffer steht hier.</b> Trifft der Absender zwei Objekte,
    /// ist er kein Hinweis, sondern eine Frage — und die beantwortet ein Mensch. Das ist
    /// dasselbe enge Maß wie bei <see cref="ReadType"/>: Hier wird ohne Aufsicht
    /// geschrieben.</para>
    /// <para><b>Es ist eine Auskunft, keine Zuordnung.</b> Gelernt wird daraus nichts — wer
    /// aus einer Vermutung eine Regel macht, befestigt den ersten Irrtum.</para>
    /// </remarks>
    public LinkTargetType? ReadTargetType { get; set; }

    /// <summary>Die Kennung des Objekts aus <see cref="ReadTargetType"/>.</summary>
    public int? ReadTargetId { get; set; }

    /// <summary>
    /// Wann nach dem Objekt gesucht wurde — oder nie.
    /// </summary>
    /// <remarks>
    /// <para>Trennt „noch nicht gesucht“ von „gesucht und nichts Eindeutiges gefunden“ —
    /// dieselbe Trennung wie bei <see cref="ReadAt"/> und aus demselben Grund. Ohne sie
    /// liefe der Hintergrunddienst in jeder Runde erneut über dieselben Belege, bei denen
    /// die Suche nichts zu sagen hat, und jede dieser Suchen kostet spürbar Zeit.</para>
    /// <para><b>Warum das Datum und nicht der Treffer genügt.</b> Ein Absender, der zwei
    /// Objekte trifft, hinterlässt keine Kennung; ohne ein Datum wäre er von einem, der nie
    /// gesucht wurde, nicht zu unterscheiden.</para>
    /// </remarks>
    public DateTime? ReadTargetAt { get; set; }

    /// <summary>
    /// Wann das Sprachmodell den Beleg angesehen hat — oder nie.
    /// </summary>
    /// <remarks>
    /// Trennt „noch nicht gelesen“ von „gelesen und nichts gefunden“. Ohne diese Trennung
    /// liefe der Leser ewig über dieselben Belege, bei denen er nichts zu sagen hat.
    /// </remarks>
    public DateTime? ReadAt { get; set; }

    public int? PageCount { get; set; }

    /// <summary>Hat die Analyse etwas erkannt? Sonst muss ein Mensch hinsehen.</summary>
    public bool Recognised { get; set; }

    /// <summary>
    /// Das Dokument, das denselben Beleg schon trägt — <c>null</c> im Normalfall.
    /// </summary>
    /// <remarks>
    /// Gesetzt, wenn bei der Einlieferung schon ein Beleg unter demselben Ablagenamen lag — in
    /// ihm stehen Art, Zuordnung und Stichtag. Ein <em>Verdacht</em> und kein Urteil: es kann
    /// eine berichtigte Fassung desselben Schreibens sein. Deshalb hält er nichts auf — er steht
    /// im Eingang, wo ein Mensch ihn sieht, und der entscheidet.
    /// </remarks>
    public int? DuplicateOfDocumentId { get; set; }

    /// <summary>Erledigt, sobald Typ und Objekt bestätigt sind.</summary>
    public DateTime? FiledAt { get; set; }

    public DateTime CreatedAt { get; set; }
}


/// <summary>
/// Ein Arbeitsverhältnis — v5-Handoff, Abschnitt 8.
/// </summary>
/// <remarks>
/// Es liefert die Einnahmenseite, die den Auswertungen bisher fehlte: die Lohnabrechnungen
/// hängen daran, und ihre Auszahlung verweist auf eine vorhandene Buchung.
/// </remarks>
public class Employment : IHouseholdOwned, IGeteilteSache
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    /// <summary>
    /// Wem das Arbeitsverhältnis gehört — leer heißt: dem Haushalt, niemandem im Besonderen.
    /// </summary>
    /// <remarks>
    /// Seit 08.12.2026. Alle vorhandenen Zeilen stehen auf leer und auf
    /// <see cref="SharingMode.Household"/>; damit sieht sie weiter jeder im Haushalt, und nichts
    /// hat sich geändert. Erst wer hier etwas einträgt, schränkt ein.
    /// </remarks>
    public int? OwnerUserId { get; set; }
    public User? Owner { get; set; }

    /// <summary>Wer das Arbeitsverhältnis sehen darf.</summary>
    public SharingMode Sharing { get; set; } = SharingMode.Household;

    /// <summary>Wer namentlich freigegeben ist.</summary>
    public ICollection<EmploymentShare> Shares { get; set; } = [];

    public required string Employer { get; set; }
    public string? Position { get; set; }
    public EmploymentKind Kind { get; set; }

    public DateOnly StartsOn { get; set; }
    public DateOnly? EndsOn { get; set; }

    /// <summary>Arbeitszeit pro Woche in Stunden.</summary>
    public decimal? HoursPerWeek { get; set; }

    public decimal GrossMonthly { get; set; }

    /// <summary>
    /// Nettogehalt. <c>null</c>, solange es niemand eingetragen hat.
    /// </summary>
    /// <remarks>
    /// Fehlt es, schätzt die Anzeige und sagt, dass sie schätzt. Eine geschätzte Zahl still in
    /// die Spalte zu schreiben hieße, sie als erfasst auszugeben.
    /// </remarks>
    public decimal? NetMonthly { get; set; }

    /// <summary>Kündigungsfrist in Monaten.</summary>
    public int NoticePeriodMonths { get; set; }

    /// <summary>
    /// Einfache Entfernung zur Arbeitsstätte in Kilometern.
    /// </summary>
    /// <remarks>
    /// Zusammen mit <see cref="WorkDaysPerYear"/> die einzige Grundlage der
    /// Entfernungspauschale. Fehlt eines von beiden, entsteht die Position gar nicht — eine
    /// Pauschale aus geratener Entfernung wäre keine Schätzung mehr, sondern eine Erfindung.
    /// </remarks>
    public decimal? CommuteKilometres { get; set; }

    /// <summary>Arbeitstage im Jahr, an denen der Weg tatsächlich anfiel.</summary>
    public int? WorkDaysPerYear { get; set; }

    /// <summary>
    /// Ob das Verhältnis läuft.
    /// </summary>
    /// <remarks>
    /// Ein eigenes Feld und der Filter jeder Jahreslast. Der Prototyp summierte beide
    /// Verhältnisse zu „127.200 € Bruttogehalt pro Jahr“, während der Bereich selbst 77.760 €
    /// nannte — 49.440 € Unterschied für dieselbe Größe. Beendetes ist keine laufende Last.
    /// </remarks>
    public bool IsActive { get; set; } = true;

    public List<Payslip> Payslips { get; set; } = [];
    public List<WorkAgreement> Agreements { get; set; } = [];

    /// <summary>
    /// Ob das Verhältnis an diesem Tag läuft.
    /// </summary>
    /// <remarks>
    /// Das Feld allein genügt nicht: ein Enddatum, das inzwischen vorbei ist, macht das
    /// Verhältnis beendet, ohne dass jemand etwas schreibt. Wer nur <see cref="IsActive"/>
    /// abfrägt, rechnet ab dem Tag danach mit einer Last, die es nicht mehr gibt — und genau
    /// diesen Unterschied hat der Prototyp in zwei Zahlen für dieselbe Größe verwandelt.
    /// </remarks>
    public bool IsRunning(DateOnly today)
        => IsActive && (EndsOn is not { } ende || ende >= today);
}

/// <summary>
/// Eine Lohnabrechnung.
/// </summary>
/// <remarks>
/// Sie ist kein Geldvorgang: die Zahlung bleibt die Buchung, und die Abrechnung verweist nur
/// darauf. Eine zweite Geldbuchung anzulegen hieße, denselben Eingang doppelt zu zählen.
/// </remarks>
public class Payslip : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    /// <summary>
    /// Das Arbeitsverhältnis. <c>null</c>, wenn es gelöscht wurde.
    /// </summary>
    /// <remarks>
    /// Eine Abrechnung ist eine Tatsache, das Verhältnis war nur ihre Schublade — dasselbe
    /// Verhältnis wie zwischen Rechnung und Vertrag. Sie mitzulöschen widerspräche der Zusage
    /// des Löschdialogs, dass erfasste Abrechnungen und ihre Dokumente erhalten bleiben.
    /// </remarks>
    public int? EmploymentId { get; set; }
    public Employment? Employment { get; set; }

    /// <summary>Der Abrechnungsmonat — immer der Erste.</summary>
    public DateOnly Month { get; set; }

    public decimal Gross { get; set; }

    /// <summary>
    /// Nettogehalt laut Abrechnung. <c>null</c>, solange es niemand eingetragen hat.
    /// </summary>
    /// <remarks>
    /// Nullable und nicht null: „nicht eingetragen“ und „null Euro“ sind zweierlei, und nur die
    /// Unterscheidung erlaubt es, eine Schätzung als solche auszuweisen. Eine geschätzte Zahl
    /// still in die Spalte zu schreiben hieße, sie als erfasst auszugeben.
    /// </remarks>
    public decimal? Net { get; set; }

    /// <summary>
    /// Was tatsächlich ausgezahlt wurde.
    /// </summary>
    /// <remarks>
    /// Meist gleich dem Netto, aber nicht immer: Vorschüsse, Sachbezüge und Pfändungen gehen
    /// dazwischen. Die Zuordnung vergleicht gegen <em>diesen</em> Betrag, denn er ist der, der
    /// auf dem Konto ankommt.
    /// </remarks>
    public decimal Payout { get; set; }

    /// <summary>Der Beleg. <c>null</c>, solange keiner abgelegt ist.</summary>
    public int? DocumentId { get; set; }
    public Document? Document { get; set; }

    /// <summary>Die Bankbuchung. <c>null</c>, solange keine zugeordnet ist.</summary>
    public int? TransactionId { get; set; }
    public Transaction? Transaction { get; set; }
}

/// <summary>Eine Vereinbarung zum Arbeitsverhältnis: Gehaltsänderung, Bonus, bAV.</summary>
public class WorkAgreement : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    public int EmploymentId { get; set; }
    public Employment? Employment { get; set; }

    public required string Name { get; set; }
    public DateOnly SignedOn { get; set; }
    public WorkAgreementKind Kind { get; set; }

    public int? DocumentId { get; set; }
    public Document? Document { get; set; }
}

/// <summary>
/// Eine Ablesung am Stromzähler vor der Wallbox.
/// </summary>
/// <remarks>
/// <para><b>Der Stand, nicht der Verbrauch.</b> Abgelesen wird, was auf dem Display steht. Was
/// geladen wurde, ist die Differenz zur vorigen Ablesung — gerechnet, nie gespeichert. Beides
/// zu führen hieße, dieselbe Aussage zweimal zu halten: Wer eine verlesene Ablesung
/// berichtigt, lässt die gespeicherten Verbräuche danach falsch stehen, und niemand sieht es,
/// weil beide Zahlen für sich stimmig aussehen.</para>
/// <para><b>Am Arbeitsverhältnis und nicht am Fahrzeug.</b> Erstattet wird vom Arbeitgeber,
/// und der Zähler hängt an der Wand: Ein Wechsel des Dienstwagens bricht die Reihe der
/// Stände nicht. Welches Fahrzeug geladen wurde, steht als Angabe daneben — es gehört auf die
/// Abrechnung, trägt die Reihe aber nicht. <em>Die Sichtbarkeitsregel sagte bis zum
/// 08.12.2026 das Gegenteil</em> und hängte die Ablesung ans Fahrzeug; seit Entwurf 7.2
/// entschieden ist, sagen beide dasselbe.</para>
/// <para><b>Nichts rechnet sich aus dem Kalender.</b> Ein Monat läuft von Ablesung zu
/// Ablesung, nicht vom Ersten zum Letzten: Niemand steht um Mitternacht am Zähler. Ein
/// Zeitraum, der sich am Kalender festmachte, verschenkte oder erfand die Tage dazwischen.</para>
/// </remarks>
public class ChargingReading : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    /// <summary>
    /// Das Arbeitsverhältnis, das erstattet. <c>null</c>, wenn es gelöscht wurde.
    /// </summary>
    /// <remarks>
    /// Dasselbe Verhältnis wie bei der <see cref="Payslip"/>: Die Ablesung ist eine Tatsache,
    /// das Verhältnis war nur ihre Schublade. Ein abgelaufener Dienstvertrag löscht keinen
    /// Zählerstand, der einmal auf dem Display stand.
    /// </remarks>
    public int? EmploymentId { get; set; }
    public Employment? Employment { get; set; }

    /// <summary>Das geladene Fahrzeug. Steht auf der Abrechnung, trägt die Reihe nicht.</summary>
    public int? VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }

    /// <summary>Der Tag, an dem abgelesen wurde.</summary>
    public DateOnly ReadOn { get; set; }

    /// <summary>
    /// Der abgelesene Stand in Kilowattstunden.
    /// </summary>
    /// <remarks>
    /// In Wattstunden gespeichert, aus demselben Grund, aus dem Geld in Cent liegt: Das Display
    /// zeigt drei Nachkommastellen, und eine Gleitkommazahl trifft 1234,567 nicht genau. Beim
    /// Abziehen zweier Stände sähe man den Fehler zuerst — als Verbrauch, der um eine
    /// Tausendstel danebenliegt.
    /// </remarks>
    public decimal MeterKwh { get; set; }

    /// <summary>Das Foto vom Display. <c>null</c>, solange keines abgelegt ist.</summary>
    /// <remarks>
    /// Der Nachweis gegenüber dem Arbeitgeber. Freiwillig, weil ein nachgetragenes Foto besser
    /// ist als eine Ablesung, die niemand einträgt, solange das Bild noch im Telefon liegt.
    /// </remarks>
    public int? DocumentId { get; set; }
    public Document? Document { get; set; }

    public string? Note { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// Eine Abrechnung des Ladestroms für einen Zeitraum — das Blatt, das zum Arbeitgeber geht.
/// </summary>
/// <remarks>
/// <para><b>Hier wird festgeschrieben, und nur hier.</b> Verbrauch, Satz und Betrag stehen als
/// Zahlen in der Zeile, obwohl sie sich aus Ständen und Sätzen ergeben — im Gegensatz zu allem
/// anderen in diesem Bereich. Der Grund ist der Empfänger: Der Arbeitgeber hat ein Blatt mit
/// einer Summe bekommen, und ein später geänderter Satz darf diese Summe nicht rückwirkend zu
/// einer anderen machen. Was er gesehen hat, bleibt stehen.</para>
/// <para><b>Beide Zählerstände stehen mit darin</b>, Anfang und Ende. Damit trägt das Blatt
/// seinen eigenen Nachweis: Wer nachrechnen will, braucht die Ablesungen nicht dazu.</para>
/// <para><b>Eine Abrechnung setzt auf der vorigen auf.</b> Ihr Anfang ist das Ende der
/// letzten; zwischen zwei Abrechnungen bleibt keine Kilowattstunde liegen und keine wird
/// zweimal eingereicht. Deshalb lässt sich nur die jüngste zurücknehmen — eine aus der Mitte
/// hinterließe eine Lücke, die niemandem auffällt.</para>
/// </remarks>
public class ChargingStatement : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    /// <summary>Das Arbeitsverhältnis, das erstattet.</summary>
    public int? EmploymentId { get; set; }
    public Employment? Employment { get; set; }

    /// <summary>Das Fahrzeug, wie es auf dem Blatt steht.</summary>
    public int? VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }

    /// <summary>Tag und Zählerstand, auf denen die Abrechnung aufsetzt.</summary>
    public DateOnly FromOn { get; set; }
    public decimal FromMeterKwh { get; set; }

    /// <summary>Tag und Zählerstand, bis zu denen sie reicht.</summary>
    public DateOnly ToOn { get; set; }
    public decimal ToMeterKwh { get; set; }

    /// <summary>Geladen im Zeitraum. Die Differenz der beiden Stände, festgeschrieben.</summary>
    public decimal Kwh { get; set; }

    /// <summary>
    /// Der Satz, wenn im Zeitraum nur einer galt. <c>null</c>, wenn mehrere galten.
    /// </summary>
    /// <remarks>
    /// Einen Mischsatz auszurechnen wäre eine Zahl, die in keiner Vereinbarung steht. Der
    /// Betrag stimmt trotzdem — er ist die Summe der einzeln gerechneten Abschnitte.
    /// </remarks>
    public decimal? EuroPerKwh { get; set; }

    /// <summary>Was der Arbeitgeber erstatten soll. Festgeschrieben.</summary>
    public decimal Amount { get; set; }

    public ChargingStatementStatus Status { get; set; }

    public DateTime? SubmittedAt { get; set; }
    public DateTime? PaidAt { get; set; }

    /// <summary>Die Buchung, mit der die Erstattung einging.</summary>
    /// <remarks>
    /// Freiwillig. Eine Erstattung kann auch über die Gehaltsabrechnung laufen und gar nicht
    /// als eigene Buchung erscheinen — dann ist sie bezahlt, ohne dass es eine zuzuordnen
    /// gäbe.
    /// </remarks>
    public int? ReimbursementTransactionId { get; set; }
    public Transaction? ReimbursementTransaction { get; set; }

    public string? Note { get; set; }

    public DateTime CreatedAt { get; set; }

    /// <summary>Was noch aussteht: der Betrag, solange eingereicht und nicht erstattet.</summary>
    public decimal OpenAmount => Status == ChargingStatementStatus.Submitted ? Amount : 0m;
}

/// <summary>
/// Der Erstattungssatz je Kilowattstunde, gültig ab einem Tag.
/// </summary>
/// <remarks>
/// <para><b>Eine Zeile je Vereinbarung, kein einzelnes Feld.</b> Der Satz wird mit dem
/// Arbeitgeber vereinbart und wechselt, meist zum Kalenderjahr. Stünde er als eine Zahl am
/// Arbeitsverhältnis, rechnete jede frühere Abrechnung nach einer Änderung rückwirkend neu —
/// und zeigte einen Betrag, den der Arbeitgeber nie gesehen hat.</para>
/// <para><b>Kein Bis-Datum.</b> Ein Satz gilt bis zum Tag vor dem nächsten. Zwei Felder, die
/// dasselbe sagen, laufen auseinander, sobald jemand nur eines pflegt — dieselbe Überlegung
/// wie beim Verbrauch, der sich aus zwei Ständen ergibt und nicht daneben steht.</para>
/// <para><b>Geraten wird nichts.</b> Gibt es für einen Tag keinen Satz, bleibt der Betrag
/// offen und die Abrechnung sagt es. Ein unterstellter Satz sähe aus wie ein vereinbarter.</para>
/// </remarks>
public class ChargingRate : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    /// <summary>Das Arbeitsverhältnis, mit dem der Satz vereinbart ist.</summary>
    public int? EmploymentId { get; set; }
    public Employment? Employment { get; set; }

    /// <summary>Ab welchem Tag der Satz gilt.</summary>
    public DateOnly ValidFrom { get; set; }

    /// <summary>
    /// Der Satz in Euro je Kilowattstunde.
    /// </summary>
    /// <remarks>
    /// Vier Nachkommastellen, in Zehntelcent gespeichert: Sätze wie 0,2635 €/kWh kommen vor,
    /// und auf zwei Stellen gerundet wäre die Jahressumme um Euro daneben.
    /// </remarks>
    public decimal EuroPerKwh { get; set; }

    public string? Note { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// Ein Termin im Kalender — mit Uhrzeit, anders als die Frist eines Vorgangs.
/// </summary>
/// <remarks>
/// <para><b>Warum neben dem Vorgang und nicht in ihm.</b> Ein Vorgang trägt eine Frist: ein Tag,
/// bis zu dem etwas getan sein muss, und oft eine Spanne davor, in der man es tun kann. Ein
/// Termin ist das Gegenteil — eine Stunde, zu der man irgendwo sein muss, und vorher oder
/// nachher nützt sie nichts. Ein gemeinsames Feld für beides hieße, die Uhrzeit beim Vorgang
/// erfinden zu müssen; sie stünde dann auf Mitternacht und sähe aus wie eine Angabe.</para>
/// <para><b>Die Sichtbarkeit ist ein Schalter und keine Stufe.</b> Ein Termin gehört dem, der
/// ihn anlegt, und steht offen; wer ihn auf „nur für mich“ stellt, behält ihn für sich. Mehr
/// gibt es nicht.</para>
/// <para><b>Warum nicht <see cref="SharingMode"/>, das es schon gibt.</b> Der erste Entwurf
/// borgte es sich — und fiel über die Prüfung, die genau das verhindert: Wer eine Spalte
/// <c>Sharing</c> trägt, braucht auch eine Freigabeliste und einen Wächter, sonst stünde dort
/// eine Einstellung, die bloß aussieht, als täte sie etwas. Ein Termin auf
/// <see cref="SharingMode.Named"/> hieße ohne Liste heimlich „niemand“.</para>
/// <para>Benannte Freigaben für einzelne Termine sind bewusst nicht gebaut: Entschieden wurde
/// am 09.12.2026 für den einen Schalter und gegen benannte Kalender. Wer sie später will,
/// baut die drei Stücke zusammen — Spalte, Liste und Wächter — und nicht eines davon.</para>
/// </remarks>
public class Appointment : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }
    public Household? Household { get; set; }

    /// <summary>Wer ihn angelegt hat. Entscheidet, wer ihn bei „privat“ noch sieht.</summary>
    public int? OwnerUserId { get; set; }
    public User? Owner { get; set; }

/// <summary>
    /// Nur der Eigentümer sieht ihn. Sonst der ganze Haushalt.
    /// </summary>
    /// <remarks>
    /// <c>false</c> ist die Voreinstellung und der Normalfall. Ein Kalender, in dem alles
    /// zunächst privat wäre, zeigte dem Haushalt eine leere Woche, in der viel ansteht.
    /// </remarks>
    public bool PrivateToOwner { get; set; }

    public required string Title { get; set; }
    public string? Detail { get; set; }

    /// <summary>Wo er stattfindet. Freitext — eine Adresse, ein Raum, ein Name.</summary>
    public string? Location { get; set; }

    /// <summary>Beginn. Bei einem ganztägigen Termin zählt nur das Datum.</summary>
    public DateTime StartsAt { get; set; }

    /// <summary>
    /// Ende. Leer heißt: ohne gesetzte Dauer, nicht „bis Mitternacht“.
    /// </summary>
    /// <remarks>
    /// Ein Termin über mehrere Tage trägt hier den letzten. Er erscheint dann an jedem Tag
    /// dazwischen — sonst stünde ein Urlaub nur am Abreisetag im Kalender.
    /// </remarks>
    public DateTime? EndsAt { get; set; }

    /// <summary>Ganztägig. Dann wird keine Uhrzeit angezeigt.</summary>
    public bool AllDay { get; set; }

    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// Die Anbindung an ein Sprachmodell, eingestellt in der Anwendung statt in der
/// Betriebsdatei.
/// </summary>
/// <remarks>
/// <para><b>Eine Zeile, kein Haushalt.</b> Diese Entität trägt kein <c>IHouseholdOwned</c>,
/// und das ist kein Versehen: Ein Ollama läuft auf diesem Rechner, nicht in einem Haushalt.
/// Stünde die Einstellung je Haushalt da, hätte ein zweiter sie neu einzutragen, obwohl es
/// derselbe Dienst wäre — und zwei Haushalte könnten einander den Leser abschalten, ohne es
/// zu merken. Wer sie ändern darf, entscheidet deshalb die Rolle am Endpunkt
/// (<c>AuthPolicies.ManageUsers</c>) und nicht der Abfragefilter.</para>
/// <para><b>Was hier nicht steht:</b> Wartezeiten, Zeichen- und Byte-Grenzen. Die gehören zur
/// Abstimmung und nicht zur Einrichtung — wer sie ändert, misst vorher. Sie bleiben in der
/// Betriebsdatei.</para>
/// <para><b>Der Schlüssel liegt verschlüsselt</b> (<see cref="ClaudeSecretCipher"/>), mit
/// demselben Schlüsselbund wie das Postfach-Kennwort. Wer nur die Datenbank sichert oder
/// kopiert, bekommt eine Zeile ohne Schlüssel zurück — und genau das ist gewollt: Von dieser
/// Datenbank gibt es Kopien, im Labor und bei jeder Zahlenkontrolle.</para>
/// </remarks>
public class AiSettings
{
    /// <summary>Immer 1. Es gibt genau eine Zeile.</summary>
    public int Id { get; set; }

    /// <summary>Ob Schreiben durch das örtliche Modell gehen.</summary>
    public bool LocalEnabled { get; set; }

    public string LocalUrl { get; set; } = string.Empty;

    public string LocalModel { get; set; } = string.Empty;

    /// <summary>Ob der Leseknopf am Beleg das örtliche Modell fragt.</summary>
    public bool LocalReadsDocuments { get; set; }

    /// <summary>Leer heißt: dasselbe wie <see cref="LocalModel"/>.</summary>
    public string LocalReaderModel { get; set; } = string.Empty;

    public bool ClaudeEnabled { get; set; }

    /// <summary>Der verschlüsselte Schlüssel. Niemals herausgeben.</summary>
    public string ClaudeSecretCipher { get; set; } = string.Empty;

    public string ClaudeModel { get; set; } = string.Empty;

    public DateTime ChangedAt { get; set; }

    /// <summary>Wer zuletzt gespeichert hat.</summary>
    public int? ChangedByUserId { get; set; }
}

/// <summary>
/// Ein Verteiler, von dem Post kommt — mit dem Weg hinaus und der Entscheidung, ob er bleibt.
/// </summary>
/// <remarks>
/// <para><b>Ein Eintrag je Absender, nicht je Mail.</b> Ein Verteiler schickt im Jahr
/// zwanzigmal; zwanzig Zeilen zu derselben Sache sind keine Übersicht, sondern dieselbe
/// Flut eine Ebene tiefer. Darum wird beim Wiedersehen nachgetragen, nicht angelegt.</para>
/// <para><b>Warum die Abmeldeangaben hier stehen und nicht am Vorgang.</b> Seit ein
/// Newsletter gar keinen Vorgang mehr erzeugt, gäbe es sonst nichts mehr, woran der Knopf
/// hinge — und abmelden kann man sich erst recht, wenn die Zeile nicht mehr stört.</para>
/// </remarks>
public class Newsletter : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    /// <summary>Wem der Eintrag gehört — dem Besitzer des Postfachs, aus dem er stammt.</summary>
    /// <remarks>
    /// Dieselbe Grenze wie beim Postfach selbst, und aus demselben Grund: In
    /// <see cref="LastSubject"/> steht der Betreff einer fremden Mail. Stünde der Eintrag dem
    /// ganzen Haushalt offen, läse ein Mitbewohner mit, was im Postfach eines anderen liegt —
    /// durch eine Hintertür, die niemand als solche erkennt.
    /// </remarks>
    public int OwnerUserId { get; set; }

    /// <summary>Die Absenderadresse, klein geschrieben — der Schlüssel zum Wiedererkennen.</summary>
    /// <remarks>
    /// Klein geschrieben, weil der Teil hinter dem Klammeraffen nach RFC 5321 ohne Rücksicht
    /// auf Groß und Klein gilt. Stünde er, wie er kam, legte derselbe Verteiler beim nächsten
    /// Mal einen zweiten Eintrag an, sobald sein Server die Schreibweise ändert.
    /// </remarks>
    public string Sender { get; set; } = "";

    /// <summary>Wie der Absender sich nennt. Für die Anzeige, nicht zum Wiedererkennen.</summary>
    public string SenderName { get; set; } = "";

    /// <summary>Die Abmelde-Adresse im Netz, falls der Verteiler eine nennt.</summary>
    public string? UnsubscribeUrl { get; set; }

    /// <summary>Die Abmelde-Mailadresse, falls der Verteiler eine nennt.</summary>
    public string? UnsubscribeMail { get; set; }

    /// <summary>Ob ein einziger Druck genügt (RFC 8058).</summary>
    public bool OneClick { get; set; }

    /// <summary>
    /// Behalten: Von diesem Verteiler entsteht weiter ein Vorgang.
    /// </summary>
    /// <remarks>
    /// An einem Verteiler kann beides hängen — der Weihnachtsgruß und die Änderung der
    /// Geschäftsbedingungen. Der Kopf der Mail unterscheidet das nicht, und ein Programm,
    /// das es zu unterscheiden vorgibt, verschluckt irgendwann das Falsche. Diese Zeile ist
    /// die Stelle, an der ein Mensch es entscheidet.
    /// </remarks>
    public bool Keep { get; set; }

    /// <summary>Der Betreff der zuletzt gesehenen Nachricht.</summary>
    public string LastSubject { get; set; } = "";

    /// <summary>Wann zuletzt Post von hier kam.</summary>
    public DateTime LastSeenAt { get; set; }

    /// <summary>Wie oft Post von hier kam, seit die App mitzählt.</summary>
    public int Seen { get; set; }

    /// <summary>Wann die Abmeldung abgeschickt wurde. Leer, solange niemand sie drückte.</summary>
    /// <remarks>
    /// Gesetzt heißt abgeschickt, nicht bestätigt: Ob der Verteiler sie befolgt, sagt erst
    /// aus, dass keine Post mehr kommt. Die Zeile bleibt deshalb stehen.
    /// </remarks>
    public DateTime? UnsubscribedAt { get; set; }
}
