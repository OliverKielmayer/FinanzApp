using FinanzApp.Shared.Contracts;

namespace FinanzApp.Api.Data.Entities;

/// <summary>
/// Gehört einem Haushalt. Der <c>DbContext</c> hängt an diese Schnittstelle den globalen
/// Abfragefilter — dadurch kann kein Dienst die Mandantentrennung versehentlich umgehen.
/// </summary>
public interface IHouseholdOwned
{
    int HouseholdId { get; set; }
}

public enum AccountKind
{
    Checking = 0,
    Savings = 1,
}

public class Account : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }
    public required string Name { get; set; }

    /// <summary>Kurzform für die Buchungsliste, z. B. „Sparkasse“.</summary>
    public required string ShortName { get; set; }

    /// <summary>Kreditinstitut. Speist die Untertitel der Vermögenskacheln.</summary>
    public required string BankName { get; set; }

    public AccountKind Kind { get; set; }
    public string? Iban { get; set; }

    /// <summary>
    /// Wem das Konto gehört. <c>null</c> bei Konten aus der Zeit vor den Freigaben.
    /// </summary>
    /// <remarks>
    /// Neu angelegte Konten gehören dem Anmeldenden. Ein Konto ohne Eigentümer steht auf
    /// „Haushalt“ und bleibt damit für alle sichtbar — ein Bestandskonto soll durch die Umstellung
    /// niemandem verschwinden.
    /// </remarks>
    public int? OwnerUserId { get; set; }
    public User? Owner { get; set; }

    public SharingMode Sharing { get; set; } = SharingMode.Household;

    /// <summary>
    /// Gemeinschaftskonto — mehrere zahlen monatlich ein, und der Schirm stellt Soll und
    /// Eingang gegenüber.
    /// </summary>
    /// <remarks>
    /// <para><b>Eine fachliche Aussage, keine über den Zugriff</b>, und seit dem 08.12.2026
    /// steht sie darum hier und nicht mehr als vierter Wert in <see cref="Sharing"/>
    /// (Entwurf 7.3). Beides ließ sich vorher nicht getrennt sagen: Wer die Freigabe eines
    /// Gemeinschaftskontos auf „Haushalt“ stellte, nahm ihm damit die Eigenschaft — und die
    /// Einzahlungssollbeträge gingen mit. Genau das ist am 14.11.2026 im Bestand passiert.</para>
    /// <para>Er <b>mahnt nicht</b> — er sagt, was steht.</para>
    /// </remarks>
    public bool IsJointAccount { get; set; }

    /// <summary>
    /// Wer an diesem Konto hängt: namentlich Berechtigte und Einzahlende.
    /// </summary>
    /// <remarks>
    /// Eine Zeile je Person, und sie kann zweierlei tragen: eine Zugriffsstufe (wirksam,
    /// wenn <see cref="Sharing"/> auf <c>Named</c> steht) und ein Einzahlungssoll (wirksam
    /// am Gemeinschaftskonto). <b>Wer einzahlt, sieht das Konto</b> — sonst zahlte jemand
    /// auf etwas ein, das er nicht sehen darf.
    /// </remarks>
    public List<AccountShare> Shares { get; set; } = [];
    public decimal? InterestRatePercent { get; set; }
    public decimal? InterestYearToDate { get; set; }

    /// <summary>Anfangsbestand. Der Saldo ergibt sich aus Anfangsbestand plus allen Buchungen —
    /// er wird nirgends redundant gespeichert.</summary>
    public decimal OpeningBalance { get; set; }

    /// <summary>Wann der Kontostand zuletzt mit der Bank abgeglichen wurde. Nicht identisch
    /// mit dem Datum der letzten Buchung — die Oberfläche zeigt daraus „heute“ oder ein Datum.</summary>
    public DateOnly BalanceAsOf { get; set; }

    // ── Bankzugang über FinTS ─────────────────────────────────────────────────────────────
    //
    // Am Konto und nicht in der Konfigurationsdatei: Bank und IBAN stehen schon hier, und ein
    // Zugang beschreibt genau dieses Konto bei genau dieser Bank. Eine zweite Liste daneben
    // pflegte dieselbe Beziehung ein zweites Mal — und zwei Orte, die dasselbe sagen sollen,
    // laufen auseinander.
    //
    // Die PIN steht bewusst nicht dabei. Sie wird beim Abruf eingegeben und lebt nur für den
    // Dialog; die Datenbank ist eine unverschlüsselte Datei, und eine Banking-PIN darin wäre
    // eine andere Größenordnung als ein Mail-Passwort.

    /// <summary>
    /// Die Bankleitzahl. Über sie spricht FinTS die <em>Bank</em> an.
    /// </summary>
    /// <remarks>
    /// Hier stand einmal „nicht über die BIC“. Das gilt für die Bank und führte am
    /// <em>Konto</em> in die Irre: Eine Saldenabfrage nach FinTS 3.0 benennt das Konto als
    /// Kontoverbindung international, und die besteht aus IBAN und BIC. Siehe
    /// <see cref="Bic"/>.
    /// </remarks>
    public string? Blz { get; set; }

    /// <summary>
    /// Die BIC der Bank — für die Saldenabfrage ein Pflichtfeld.
    /// </summary>
    /// <remarks>
    /// <para><b>Am echten Konto gelernt.</b> Der Abruf scheiterte mit „Nachrichtenaufbau
    /// fehlerhaft (Mussfeld). Nachricht nicht verarbeitbar.“ — einem Satz, der auf alles und
    /// nichts zeigt. Im mitgeschnittenen Dialog stand die Antwort: Das gesendete Segment
    /// lautete <c>HKSAL:3:7+DE…:+N</c>, und hinter dem Doppelpunkt, wo die BIC steht, war
    /// nichts. Die Anwendung kannte das Feld gar nicht.</para>
    /// <para>Sie bezeichnet die Bank und nicht das Konto: Alle Kunden desselben Hauses haben
    /// dieselbe. Sie steht auf jedem Kontoauszug.</para>
    /// </remarks>
    public string? Bic { get; set; }

    /// <summary>Der PIN/TAN-Endpunkt der Bank, etwa <c>https://banking.example.de/fints30</c>.</summary>
    public string? FinTsUrl { get; set; }

    /// <summary>Die Benutzerkennung — der Anmeldename des Online-Bankings.</summary>
    public string? FinTsUserId { get; set; }

    /// <summary>
    /// Die Kunden-ID. Leer heißt: dieselbe wie die Benutzerkennung.
    /// </summary>
    /// <remarks>
    /// Bei den meisten Banken sind beide gleich. Leer zu lassen ist deshalb die richtige
    /// Vorgabe und nicht, die Kennung zu verdoppeln: Wer sie später ändert, änderte sonst nur
    /// eine von beiden.
    /// </remarks>
    public string? FinTsCustomerId { get; set; }

    /// <summary>
    /// Das TAN-Verfahren, als Nummer der Bank — etwa 921 für pushTAN.
    /// </summary>
    /// <remarks>
    /// Auch eine reine Saldenabfrage wählt beim Dialogaufbau eines aus; sie löst nur keine TAN
    /// aus. Die Nummer steht im Zugangsdatenblatt der Bank.
    /// </remarks>
    public int? FinTsTanMethod { get; set; }

    /// <summary>Die Kunden-ID oder, wenn keine eingetragen ist, die Benutzerkennung.</summary>
    public string? EffectiveFinTsCustomerId
        => string.IsNullOrWhiteSpace(FinTsCustomerId) ? FinTsUserId : FinTsCustomerId;

    /// <summary>Ob an diesem Konto überhaupt ein Bankzugang eingetragen wurde.</summary>
    public bool HasBankAccess
        => !string.IsNullOrWhiteSpace(Blz) || !string.IsNullOrWhiteSpace(FinTsUrl)
           || !string.IsNullOrWhiteSpace(FinTsUserId) || FinTsTanMethod is not null;

    public List<Transaction> Transactions { get; set; } = [];
}

/// <summary>Ein namentlich Berechtigter an einem Konto.</summary>
/// <remarks>
/// Eigene Tabelle statt einer Liste am Konto: die Freigabe ist eine Beziehung zwischen zwei
/// Datensätzen, und nur so lässt sie sich im Abfragefilter auswerten, ohne Text zu zerlegen.
/// </remarks>
public class AccountShare : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    public int AccountId { get; set; }
    public Account? Account { get; set; }

    public int UserId { get; set; }
    public User? User { get; set; }

    /// <summary>
    /// Was diese Person monatlich einzahlen soll — nur beim Gemeinschaftskonto.
    /// </summary>
    /// <remarks>
    /// Null heißt: kein Soll vereinbart. Dann steht am Schirm der Eingang ohne Vergleich; eine
    /// Null als Soll wäre die Aussage, es sei nichts vereinbart <em>und</em> nichts erwartet.
    /// </remarks>
    public decimal? MonthlyTarget { get; set; }

    /// <summary>Tag im Monat, zu dem es erwartet wird — 1 bis 31, oder null.</summary>
    public int? DueDay { get; set; }

    /// <summary>
    /// Wie weit der Benannte an das Konto heran darf.
    /// </summary>
    /// <remarks>
    /// <para>Vorbelegt mit <see cref="AccessLevel.Write"/> — das ist, was ein Benannter bis zum
    /// 07.12.2026 konnte: Er sah das Konto und durfte daran arbeiten, soweit seine Rolle es
    /// zuließ. Die Wanderung trägt denselben Wert an allen vorhandenen Zeilen nach, damit sich
    /// nichts ändert.</para>
    /// <para>Ab jetzt lässt sich das abstufen: <see cref="AccessLevel.Read"/> für jemanden, der
    /// nur mitlesen soll, <see cref="AccessLevel.None"/>, um jemandem ausdrücklich etwas zu
    /// entziehen, das er über seine Rolle sähe.</para>
    /// </remarks>
    public AccessLevel Level { get; set; } = AccessLevel.Write;
}

/// <summary>
/// Ein festgestellter Kontostand zu einem Stichtag.
/// </summary>
/// <remarks>
/// <para><b>Warum es das gibt.</b> Der Saldo ergibt sich aus Anfangsbestand plus allen
/// Buchungen. Fehlt irgendwo in der Mitte ein Monat, schleppt sich die Lücke bis heute durch,
/// und der angezeigte Stand stimmt nie wieder. Ein Kontrollpunkt setzt die Rechnung auf einem
/// bekannten Wert neu auf: Ab hier gilt diese Zahl, und was danach gebucht wurde, kommt
/// darauf.</para>
/// <para><b>Was er ausdrücklich nicht tut: den Anfangsbestand ändern.</b> Der bleibt, was er
/// war. Die Differenz verschwindet dadurch nicht, sie bekommt nur ein Datum — und steht in
/// <see cref="LedgerBalance"/> für immer daneben. Hätte man sie auf den Anfangsbestand addiert,
/// wäre sie spurlos weg, und käme der fehlende Monat später doch noch, stünde der Fehler
/// zweimal drin.</para>
/// <para>Mehrere je Konto sind der Normalfall, nicht die Ausnahme: Jeder Abgleich legt einen
/// neuen an. Gerechnet wird mit dem jüngsten.</para>
/// </remarks>
public class BalanceCheckpoint : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    public int AccountId { get; set; }
    public Account? Account { get; set; }

    /// <summary>
    /// Der Stichtag, zu dem der Stand gilt.
    /// </summary>
    /// <remarks>
    /// Buchungen <em>nach</em> diesem Tag kommen oben darauf; Buchungen an diesem Tag und davor
    /// stecken bereits darin. Deshalb ist der Stichtag die eigentliche Angabe und der Betrag
    /// nur die halbe Auskunft: Ein Kontostand ohne Datum sagt nichts.
    /// </remarks>
    public DateOnly AsOf { get; set; }

    /// <summary>Was zum Stichtag tatsächlich auf dem Konto war.</summary>
    public decimal Balance { get; set; }

    /// <summary>
    /// Was die Anwendung beim Anlegen dieses Punktes gerechnet hatte.
    /// </summary>
    /// <remarks>
    /// Festgehalten und nicht neu berechnet: Es ist eine Aussage über den damaligen Zustand.
    /// Kommen später Buchungen nach, ändert sich die heutige Rechnung — dieser Wert nicht, und
    /// genau das macht ihn als Beleg brauchbar.
    /// </remarks>
    public decimal LedgerBalance { get; set; }

    public BalanceCheckpointSource Source { get; set; }

    /// <summary>Freier Vermerk, etwa woher die Zahl stammt. Darf leer bleiben.</summary>
    public string? Note { get; set; }

    public DateTime CreatedAt { get; set; }
}

public class Category : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }
    public required string Name { get; set; }
    public CategoryDirection Direction { get; set; }

    /// <summary>
    /// Wie Buchungen dieser Kategorie steuerlich einzuordnen sind.
    /// </summary>
    /// <remarks>
    /// Am Kategorienamen zu erkennen, was eine Handwerkerleistung ist, ginge nur, solange
    /// niemand seine Kategorien umbenennt. Die Einordnung gehört deshalb an die Kategorie und
    /// wird gepflegt, nicht geraten.
    /// </remarks>
    public TaxCategory TaxCategory { get; set; }

    /// <summary>
    /// Ob Ausgaben dieser Kategorie zum Objekt gehören — Handoff „Gemeinsame Immobilie“, 3.4.
    /// </summary>
    /// <remarks>
    /// Trennt Hauskosten von Lebenshaltung. Ohne die Trennung wäre jede €/m²-Zahl falsch, weil
    /// Lebensmittel vom selben Konto abgehen wie der Strom für das Haus. Wie die steuerliche
    /// Einordnung hängt sie an der Kategorie und nicht an ihrem Namen: sie wird gepflegt, nicht
    /// geraten.
    /// </remarks>
    public bool PropertyRelated { get; set; }

    /// <summary>
    /// Wessen Beitrag ein Zufluss dieser Kategorie ist — nur bei einer Einnahmekategorie.
    /// </summary>
    /// <remarks>
    /// <para>Die Gemeinschaftsrechnung braucht zu jedem Eingang eine Person. Sie an der
    /// einzelnen Buchung zu pflegen hieße, sie jeden Monat neu zu pflegen; am Zahlernamen zu
    /// raten hieße, drei Schreibweisen desselben Menschen für drei Menschen zu halten. Hier
    /// steht sie einmal, und die Kategorieregeln tragen sie weiter.</para>
    /// <para>Sie ersetzt <see cref="Transaction.DepositUserId"/> nicht, sondern trägt, wo
    /// dort nichts steht: eine am Beleg gepflegte Einlage ist die genauere Angabe und behält
    /// den Vorrang.</para>
    /// </remarks>
    public int? ContributorUserId { get; set; }

    public User? Contributor { get; set; }

    public List<Transaction> Transactions { get; set; } = [];
    public List<Budget> Budgets { get; set; } = [];
    public List<CategorizationRule> Rules { get; set; } = [];
}

public class Transaction : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }
    public DateOnly BookingDate { get; set; }
    public required string Payee { get; set; }
    public TransactionKind Kind { get; set; }

    /// <summary>Vorzeichenbehaftet: Ausgaben und abgehende Umbuchungen negativ.</summary>
    public decimal Amount { get; set; }

    public int AccountId { get; set; }
    public Account? Account { get; set; }

    public int? CategoryId { get; set; }
    public Category? Category { get; set; }

    /// <summary>Gegenkonto einer Umbuchung. Die Gegenbuchung selbst legt der Prototyp noch
    /// nicht an — siehe „Offene Punkte“ in der README.</summary>
    public int? CounterAccountId { get; set; }

    /// <summary>
    /// Wer eingezahlt hat — nur bei einer Einlage.
    /// </summary>
    /// <remarks>
    /// Eine Einlage ohne Person ließe sich niemandem zurechnen, und der Ausgleichsstand lebt
    /// davon, wer wie viel eingebracht hat. Der Betrag allein sagt darüber nichts.
    /// </remarks>
    public int? DepositUserId { get; set; }

    public User? DepositUser { get; set; }

    /// <summary>
    /// Für welches Objekt eingezahlt wurde — nur bei einer Einlage.
    /// </summary>
    /// <remarks>
    /// Die Beteiligungsrechnung gehört zum Objekt: zwei Häuser mit verschiedenen Anteilen führen
    /// zwei Ausgleichsstände. Am Konto hängt sie deshalb nicht — ein Konto kann für mehrere
    /// Objekte laufen und ein Objekt über mehrere Konten.
    /// </remarks>
    public int? PropertyId { get; set; }

    public Property? Property { get; set; }

    public string? Note { get; set; }

    // ── Auszugsfelder ──────────────────────────────────────────────────────────────────────
    // Gespeichert wird nur, was der Nutzer beim Import behalten wollte; alles übrige bleibt
    // null. Die Anzeige unterscheidet daran „nicht im Auszug“ von „nicht gespeichert“ — ein
    // Leerstring würde beides ununterscheidbar machen.

    /// <summary>Wertstellung aus dem Auszug — <c>ValDt</c>.</summary>
    public DateOnly? ValueDate { get; set; }

    /// <summary>Währung aus dem Auszug — <c>Amt</c>.</summary>
    public string? Currency { get; set; }

    /// <summary>IBAN der Gegenseite — Grundlage künftiger Zuordnung nach Gegenkonto.</summary>
    public string? CounterpartyIban { get; set; }

    /// <summary>BIC der Gegenseite — <c>Agt</c>.</summary>
    public string? CounterpartyBic { get; set; }

    /// <summary>Verwendungszweck — <c>RmtInf</c>. Wird in der Buchungsliste mitdurchsucht.</summary>
    public string? Purpose { get; set; }

    /// <summary>Buchungsart der Bank — <c>AddtlNtryInf</c>.</summary>
    public string? BookingText { get; set; }

    /// <summary>Geschäftsvorfallcode — <c>Domn/Fmly</c>.</summary>
    public string? BankTransactionCode { get; set; }

    /// <summary>Hauseigener Code der Bank — <c>Prtry</c>.</summary>
    public string? ProprietaryCode { get; set; }

    /// <summary>Der Auszug, aus dem die Buchung stammt — <c>Stmt</c>.</summary>
    public string? StatementId { get; set; }

    /// <summary>Referenz aus der Importdatei. Erkennt bereits importierte Sätze wieder.</summary>
    public string? ImportReference { get; set; }

    /// <summary>Idempotenzschlüssel des anlegenden Clients.</summary>
    public Guid? RequestKey { get; set; }

    public DateTime CreatedAt { get; set; }
}

public class CategorizationRule : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    /// <summary>Präfix des Empfängers, normalisiert verglichen.</summary>
    public required string PayeePattern { get; set; }

    public int CategoryId { get; set; }
    public Category? Category { get; set; }

    /// <summary>
    /// Wann die Regel gelernt wurde. <c>null</c> für die, die von Anfang an dabei waren.
    /// </summary>
    /// <remarks>
    /// Der Regelscreen unterscheidet daran „beim Import gelernt“ von „seit dem ersten Import“.
    /// Ohne den Zeitpunkt sähen beide gleich aus, und niemand wüsste, was die App sich selbst
    /// beigebracht hat.
    /// </remarks>
    public DateTime? LearnedAt { get; set; }
}

/// <summary>
/// Wohin Post von einem Absender gehört — gelernt aus dem, was der Benutzer zugeordnet hat.
/// </summary>
/// <remarks>
/// <para>Dieselbe Idee wie bei <see cref="CategorizationRule"/>, eine Ebene weiter: Dort merkt
/// sich die App, in welche Kategorie eine Buchung von „REWE“ gehört; hier, an welches Objekt ein
/// Schreiben vom Landratsamt gehört. Das Material lag längst da — jedes abgelegte Dokument ist
/// ein Beispiel.</para>
/// <para><b>Nur das Objekt, nicht die Art.</b> Welche Art ein Schreiben hat, schlägt
/// <see cref="Infrastructure.FilingSuggestions"/> aus Schlagwörtern bereits vor, und zwar gut.
/// Wozu es gehört, schlägt bisher nichts vor — das ist die Lücke. Eine Regel, die beides
/// behauptete, wäre an der einen Hälfte oft richtig und an der anderen oft falsch, und man
/// wüsste nie, welcher Hälfte man gerade glaubt.</para>
/// <para><b>Ein Vorschlag, keine Ablage.</b> Die Regel wählt im Prüfplatz ein Objekt vor; zugeordnet
/// wird erst mit dem Tipp des Benutzers.</para>
/// <para><b>Und nur, wo der Absender eindeutig ist.</b> Wählt der Benutzer ein anderes Objekt,
/// entsteht keine berichtigte Regel, sondern gar keine: Er hat damit gezeigt, dass dieser
/// Briefkopf nichts über das Objekt verrät. „Ich habe mich vertan“ und „dieser Absender bedient
/// mehrere Objekte“ sehen in den Daten gleich aus, und bei einem Versicherer mit sieben
/// Verträgen unter einem Briefkopf ist durchgehend das Zweite gemeint.</para>
/// </remarks>
public class FilingRule : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    /// <summary>
    /// Der Absender, normalisiert verglichen.
    /// </summary>
    /// <remarks>
    /// Anders als beim Empfänger einer Buchung ist das <b>nicht</b> das erste Wort. „Landkreis“
    /// träfe jeden Landkreis, „Sparkasse“ jede Sparkasse. Ein Briefkopf ist genauer als eine
    /// Bankzeile, und eine falsche Ablage kostet mehr als eine falsche Kategorie: Sie legt einen
    /// Beleg still an ein fremdes Objekt. Deshalb der ganze Absender als Muster — breiter machen
    /// kann man ihn später, eine falsche Zuordnung findet niemand wieder.
    /// </remarks>
    public required string SenderPattern { get; set; }

    public LinkTargetType TargetType { get; set; }

    /// <summary>Das Objekt. Verweist bewusst ohne Fremdschlüssel — die Ziele sind polymorph.</summary>
    /// <remarks>
    /// Zeigt die Regel auf ein gelöschtes Objekt, löst <see cref="Application.ObjectLabelService"/>
    /// sie zu <c>null</c> auf, und der Vorschlag entfällt still. Eine Regel ohne Ziel ist kein
    /// Fehler, sondern eine, die nichts mehr vorschlägt.
    /// </remarks>
    public int TargetId { get; set; }

    public DateTime LearnedAt { get; set; }
}

public class Budget : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }
    public required string Name { get; set; }

    /// <summary>Geplanter Betrag je Monat. Quartals- und Jahressicht rechnen hoch.</summary>
    public decimal PlannedPerMonth { get; set; }

    /// <summary>Reihenfolge in der Liste. Das Dashboard zeigt die ersten drei.</summary>
    public int SortOrder { get; set; }

    /// <summary>Bezugszeitraum. Der Plan wird intern immer je Monat geführt und hochgerechnet.</summary>
    public PeriodScope Period { get; set; } = PeriodScope.Month;

    /// <summary>Ab wann das Budget gilt. Vorher zählt es nicht mit.</summary>
    public DateOnly? ValidFrom { get; set; }

    /// <summary>Ab welchem Anteil gewarnt wird — 80, 90 oder 100 Prozent.</summary>
    public int WarnThresholdPercent { get; set; } = 90;

    public int CategoryId { get; set; }
    public Category? Category { get; set; }
}

public class Depot : IHouseholdOwned, IGeteilteSache
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    /// <summary>
    /// Wem das Depot gehört — leer heißt: dem Haushalt, niemandem im Besonderen.
    /// </summary>
    /// <remarks>
    /// Seit 08.12.2026. Alle vorhandenen Zeilen stehen auf leer und auf
    /// <see cref="SharingMode.Household"/>; damit sieht sie weiter jeder im Haushalt, und nichts
    /// hat sich geändert. Erst wer hier etwas einträgt, schränkt ein.
    /// </remarks>
    public int? OwnerUserId { get; set; }
    public User? Owner { get; set; }

    /// <summary>Wer das Depot sehen darf.</summary>
    public SharingMode Sharing { get; set; } = SharingMode.Household;

    /// <summary>Wer namentlich freigegeben ist.</summary>
    public ICollection<DepotShare> Shares { get; set; } = [];
    public required string Name { get; set; }

    /// <summary>Broker oder Bank, bei der das Depot liegt.</summary>
    public string? Broker { get; set; }

    public string? Number { get; set; }

    /// <summary>Depotart — Einzeldepot, Gemeinschaftsdepot, Kinderdepot.</summary>
    public string? DepotKind { get; set; }

    /// <summary>
    /// Angegebener Depotwert mit Stichtag. Greift nur, solange keine Positionen erfasst sind —
    /// sobald welche da sind, rechnet der Bestand und nicht mehr die Angabe.
    /// </summary>
    public decimal? StatedValue { get; set; }

    public DateOnly? ValuationDate { get; set; }

    /// <summary>Verrechnungskonto.</summary>
    public int? AccountId { get; set; }
    public Account? Account { get; set; }

    /// <summary>Woher die Kurse kommen sollen.</summary>
    public string? QuoteSource { get; set; }

    /// <summary>Zeitgewichtete Rendite p. a. Wird vom Depotanbieter geliefert.</summary>
    public decimal TwrorPercent { get; set; }

    public List<PortfolioPosition> Positions { get; set; } = [];

    /// <summary>
    /// Der Wert, der zählt: die Positionen, wenn es welche gibt, sonst die Angabe aus der Anlage.
    /// </summary>
    public decimal Value => Positions.Count > 0
        ? Positions.Sum(p => p.Quantity * p.Price)
        : StatedValue ?? 0m;
}

public class PortfolioPosition : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }
    public int DepotId { get; set; }
    public Depot? Depot { get; set; }
    public required string Name { get; set; }
    public required string Isin { get; set; }
    public decimal Quantity { get; set; }

    /// <summary>Letzter bekannter Kurs.</summary>
    public decimal Price { get; set; }

    /// <summary>Einstandswert. Gewinn und Rendite werden daraus gerechnet, nie gespeichert.</summary>
    public decimal CostBasis { get; set; }

    public DateTime PriceAsOf { get; set; }
}

/// <summary>
/// Ein Kurs eines Wertpapiers an einem Tag — v5-Handoff, Abschnitt 16.5.
/// </summary>
/// <remarks>
/// <para><b>Die Reihe gehört der Anwendung, nicht der Quelle.</b> Beide in Frage kommenden
/// Anbieter sind inoffiziell: keine dokumentierte Schnittstelle, keine Zusage über Bestand oder
/// Format. Wer seine Vermögenszahlen daran hängt, verliert sie beim ersten Umbau der Gegenseite.
/// Hier steht deshalb jeder je gesehene Kurs, mit seiner Herkunft, und er bleibt stehen, wenn
/// die Quelle ausfällt oder gewechselt wird.</para>
/// <para>Eindeutig über ISIN und Tag: ein zweiter Abruf desselben Tages aktualisiert, statt zu
/// verdoppeln. Bewertet wird immer mit dem jüngsten <em>gespeicherten</em> Kurs, nie mit einem
/// Live-Wert, der beim nächsten Aufruf fehlen kann.</para>
/// </remarks>
public class Quote : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    public required string Isin { get; set; }

    /// <summary>Der Handelstag, nicht der Abrufzeitpunkt.</summary>
    public DateOnly Date { get; set; }

    /// <summary>Schlusskurs bzw. letzter festgestellter Kurs des Tages.</summary>
    public decimal Close { get; set; }

    public required string Currency { get; set; }

    /// <summary>Wer den Kurs geliefert hat. Steht sichtbar an der Position.</summary>
    public required string Source { get; set; }

    /// <summary>Wann er geholt wurde — getrennt von <see cref="Date"/> und nie mit ihm verwechselt.</summary>
    public DateTime FetchedAt { get; set; }
}

/// <summary>
/// Ein Abrufdurchgang und was er ergab.
/// </summary>
/// <remarks>
/// Der Zustand des Kursbands liest hier und wird nicht aus den Kursen erraten. „Zuletzt
/// versucht und gescheitert“ ist ein anderer Zustand als „zuletzt erfolgreich, aber schon zwei
/// Tage her“, und aus einer Kurstabelle allein ließen sich beide nicht unterscheiden.
/// </remarks>
public class QuoteRun : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    public DateTime StartedAt { get; set; }
    public DateTime FinishedAt { get; set; }

    public required string Source { get; set; }

    /// <summary>Wie viele Papiere gefragt wurden.</summary>
    public int Requested { get; set; }

    /// <summary>Wie viele Kurse danach in der Reihe standen.</summary>
    public int Stored { get; set; }

    /// <summary>Bei wie vielen es nicht klappte.</summary>
    public int Failed { get; set; }

    /// <summary>Der erste aufgetretene Grund. <c>null</c>, wenn alles ging.</summary>
    public string? Problem { get; set; }

    /// <summary>Ob der Durchgang von Hand angestoßen wurde.</summary>
    public bool Manual { get; set; }
}

/// <summary>
/// Eine ausgeführte Order im Depot — v5-Handoff, Abschnitt 11.1.
/// </summary>
/// <remarks>
/// <para>Sie ist die Quelle des Depots: Positionen werden daraus <b>abgeleitet</b> und nicht
/// gepflegt. Der Prototyp führte beides nebeneinander und wies dieselbe ISIN mit drei
/// verschiedenen Stückzahlen aus — der falsche Depotwert lief über das Finanzvermögen bis ins
/// Gesamtvermögen netto.</para>
/// <para>Gespeichert wird, was tatsächlich ausgeführt wurde, nicht was bestellt war.</para>
/// </remarks>
public class DepotTrade : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    public int DepotId { get; set; }
    public Depot? Depot { get; set; }

    public required string SecurityName { get; set; }
    public required string Isin { get; set; }
    public string? Wkn { get; set; }

    public DepotTradeKind Kind { get; set; }
    public DepotOrderType OrderType { get; set; }

    /// <summary>Das gesetzte Limit, wenn es eine Limit-Order war.</summary>
    public decimal? LimitPrice { get; set; }

    /// <summary>Ausführungszeitpunkt — Datum <em>und</em> Uhrzeit, beides trägt die Wiedererkennung.</summary>
    public DateTime ExecutedAt { get; set; }

    public decimal Quantity { get; set; }

    /// <summary>
    /// Ausführungskurs.
    /// </summary>
    /// <remarks>
    /// Kein Cent-Konverter: die Broker rechnen mit mehr als zwei Nachkommastellen (89,238), und
    /// auf Cent gerundet ergäbe Stück × Kurs nicht mehr den Wert, der wirklich belastet wurde.
    /// </remarks>
    public decimal Price { get; set; }

    /// <summary>Stück × Kurs, wie die Datei ihn ausweist. Positiv geführt.</summary>
    public decimal Value { get; set; }

    /// <summary>
    /// Mindermengenzuschlag — eine Gebühr, keine Kursdifferenz.
    /// </summary>
    /// <remarks>
    /// Sie liegt <em>auf</em> dem Wert, nicht darin: geprüft an der echten Datei, dort ist
    /// Wert exakt Stück × Kurs. Sie gehört in die Anschaffungskosten, bleibt aber ein eigener
    /// Bestandteil, damit niemand sie für einen schlechteren Kurs hält.
    /// </remarks>
    public decimal Fee { get; set; }

    /// <summary>
    /// Woran ein schon eingelesener Satz wiedererkannt wird.
    /// </summary>
    /// <remarks>
    /// Die Datei führt keine Ordernummer. Der Handoff nennt Ausführungsdatum, Uhrzeit, Stück
    /// und Kurs; die ISIN steht zusätzlich darin — sie kann keinen echten Wiedergänger
    /// verstecken, wohl aber zwei zufällig gleiche Ausführungen verschiedener Papiere trennen.
    /// </remarks>
    public required string ImportReference { get; set; }
}

/// <summary>
/// Eine Quartalsaufstellung der Bank — Bestandsnachweis nach MiFID II, v5-Handoff 11.2.
/// </summary>
/// <remarks>
/// Sie ist die zweite Quelle neben den Ausführungen und dient dem Abgleich: stimmen die
/// Stückzahlen, ist der Depotwert belegt. Das ist der einzige Weg, eine Depotbewertung zu
/// prüfen, ohne dem Broker blind zu glauben.
/// </remarks>
public class DepotStatement : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    public int DepotId { get; set; }
    public Depot? Depot { get; set; }

    /// <summary>
    /// Der Stichtag, zu dem der Bestand ausgewiesen ist — fachlich maßgeblich.
    /// </summary>
    /// <remarks>
    /// Nicht zu verwechseln mit <see cref="IssuedOn"/>. Dieselbe Unterscheidung wie beim
    /// Statusreport der Lebensversicherung: ein Schreiben vom Mai über den Bestand vom März
    /// sagt etwas über den März.
    /// </remarks>
    public DateOnly AsOf { get; set; }

    /// <summary>Wann das Schreiben erstellt wurde. Sagt nichts über den Bestand.</summary>
    public DateOnly? IssuedOn { get; set; }

    public string? DepotNumber { get; set; }
    public string? Reference { get; set; }

    /// <summary>Verwahrstelle mit Lagerstelle, wie das Schreiben sie nennt.</summary>
    public string? Custodian { get; set; }

    /// <summary>Das abgelegte Schreiben. <c>null</c>, solange keines hinterlegt ist.</summary>
    public int? DocumentId { get; set; }
    public Document? Document { get; set; }

    public List<DepotStatementPosition> Positions { get; set; } = [];
}

/// <summary>Eine Zeile des Bestandsnachweises.</summary>
public class DepotStatementPosition : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    public int StatementId { get; set; }
    public DepotStatement? Statement { get; set; }

    public required string SecurityName { get; set; }
    public required string Isin { get; set; }
    public string? Wkn { get; set; }

    /// <summary>Nominale — die Stückzahl, die die Bank ausweist.</summary>
    public decimal Quantity { get; set; }

    public decimal Price { get; set; }

    /// <summary>
    /// Kurswert, wie das Schreiben ihn nennt.
    /// </summary>
    /// <remarks>
    /// Gespeichert statt gerechnet: die Bank rundet auf ihre Weise, und der Abgleich soll gegen
    /// das prüfen, was wirklich dasteht — nicht gegen unsere Nachrechnung davon.
    /// </remarks>
    public decimal Value { get; set; }

    /// <summary>Verwahrart, Lagerland, Lagerstelle — wie das Schreiben sie ausweist.</summary>
    public string? SafeCustody { get; set; }
    public string? Country { get; set; }
    public string? Depository { get; set; }
}

public class Loan : IHouseholdOwned, IGeteilteSache
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    /// <summary>
    /// Wem das Darlehen gehört — leer heißt: dem Haushalt, niemandem im Besonderen.
    /// </summary>
    /// <remarks>
    /// Seit 08.12.2026. Alle vorhandenen Zeilen stehen auf leer und auf
    /// <see cref="SharingMode.Household"/>; damit sieht sie weiter jeder im Haushalt, und nichts
    /// hat sich geändert. Erst wer hier etwas einträgt, schränkt ein.
    /// </remarks>
    public int? OwnerUserId { get; set; }
    public User? Owner { get; set; }

    /// <summary>Wer das Darlehen sehen darf.</summary>
    public SharingMode Sharing { get; set; } = SharingMode.Household;

    /// <summary>Wer namentlich freigegeben ist.</summary>
    public ICollection<LoanShare> Shares { get; set; } = [];
    public required string Name { get; set; }
    public required string Lender { get; set; }
    public decimal RemainingDebt { get; set; }
    public decimal InterestRatePercent { get; set; }
    public decimal Installment { get; set; }
    public DateOnly NextPaymentDate { get; set; }

    /// <summary>
    /// Das Konto, von dem die Rate abgeht — <c>null</c>, solange keines eingetragen ist.
    /// </summary>
    /// <remarks>
    /// Wie am Vertrag: Die Fixkostenliste kann erst dann nach Konto gliedern, wenn jeder
    /// gebundene Posten sagt, wo er abgeht. Ohne Eintrag steht die Rate unter „Konto nicht
    /// eingetragen“ und nicht unter irgendeinem — ein geratenes Konto wäre in einer
    /// Auswertung, die Konten gegenüberstellt, schlimmer als eine Lücke.
    /// </remarks>
    public int? AccountId { get; set; }

    public Account? Account { get; set; }
}

public class ImportProfile : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }
    public required string Name { get; set; }
    public required string BankName { get; set; }

    /// <summary>Erkanntes Format, z. B. „CAMT.053“ oder „CSV“.</summary>
    public required string Format { get; set; }
}

/// <summary>Monatswert der Vermögensentwicklung. In einem Vollausbau würde diese Reihe
/// aus historischen Salden berechnet; hier ist sie eine eigene Tabelle.</summary>
public class NetWorthSnapshot : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }
    public DateOnly Month { get; set; }
    public decimal Value { get; set; }
}

/// <summary>Monatswert der Depotentwicklung.</summary>
public class PortfolioSnapshot : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }
    public DateOnly Month { get; set; }
    public decimal Value { get; set; }
}

/// <summary>Sicherheitszustand — die Zeile „Sicherheit &amp; Sicherung“ der Einstellungen.</summary>
public class SecurityState : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }
    public bool TwoFactorEnabled { get; set; }
    public DateTime LastBackup { get; set; }
}


/// <summary>
/// Eine gespeicherte Ansicht des Auswertungsbereichs.
/// </summary>
/// <remarks>
/// <para>Sie hält fest, <em>wie</em> gerechnet wird, nie ein Ergebnis: Bericht, Zeitraum,
/// Vergleich, Sortierung, Depotwahl und die ausgeschlossenen Buchungen. Ein gespeichertes
/// Ergebnis wäre am nächsten Tag falsch, ohne dass jemand es merkt.</para>
/// <para>Sie gehört einem <b>Benutzer</b>, nicht dem Haushalt. Ein Ausschluss ist eine
/// persönliche Entscheidung über eine Auswertung — und die ausgeschlossenen Buchungen können
/// auf Konten liegen, die ein anderes Mitglied gar nicht sieht.</para>
/// </remarks>
public class ReportView : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    /// <summary>Wem sie gehört.</summary>
    public int OwnerUserId { get; set; }

    public required string Name { get; set; }

    public ReportKind Report { get; set; }
    public PeriodScope Period { get; set; }
    public ComparisonBasis Comparison { get; set; }
    public CostTrendSort Sort { get; set; }

    /// <summary>Das gewählte Depot — nur für den Depotbericht.</summary>
    public int? DepotId { get; set; }

    /// <summary>
    /// Die ausgeschlossenen Buchungen.
    /// </summary>
    /// <remarks>
    /// Liegt als kommagetrennte Liste in einer Spalte. Eine eigene Tabelle für eine Handvoll
    /// Zahlen, die nur zusammen mit ihrer Ansicht Sinn ergeben, wäre mehr Verwaltung als Nutzen
    /// — gefragt wird nie nach einer einzelnen, immer nach allen einer Ansicht.
    /// </remarks>
    public List<int> ExcludedTransactionIds { get; set; } = [];

    public DateTime CreatedAt { get; set; }
}
