namespace FinanzApp.Shared.Contracts;

/// <summary>
/// Fachbereich, unter dem ein Dokument oder Objekt einsortiert ist. Speist die Chips der
/// Dokumentliste.
/// </summary>
public enum DocumentArea
{
    Other = 0,
    Insurance = 1,
    Health = 2,
    Housing = 3,
    Work = 4,
    Finance = 5,

    /// <summary>Fahrzeuge — Versicherung, Werkstatt, Steuer, Finanzierung.</summary>
    /// <remarks>
    /// Die Anwendung kennt Fahrzeuge als Objekt, die Ablage kannte sie nicht: Jede Werkstattrechnung
    /// fiel nach „Sonstiges“, obwohl daneben ein Fahrzeug mit Kennzeichen steht.
    /// </remarks>
    Vehicle = 6,

    /// <summary>Persönliche Papiere — Ausweis, Zeugnis, Urkunde.</summary>
    Personal = 7,
}

/// <summary>
/// Auf welchem Weg ein Beleg hereinkam.
/// </summary>
/// <remarks>
/// <para>Die drei Wege, die der Posteingang zusammenfasst. Sie unterscheiden sich darin, wer
/// den Beleg angefasst hat: Bei der Kamera stand jemand davor und hat ausgelöst, beim Ordner
/// und beim Postfach hat ein Dienst ihn hereingereicht, ohne zu fragen.</para>
/// <para>Der vierte, <c>Archive</c>, endet als einziger nicht im Posteingang: Er zieht eine
/// gewachsene Ablage nach, und das ist kein Zugang, auf den jemand wartet.</para>
/// <para><c>None</c> heißt nicht „unbekannter Weg“, sondern „kein Weg eingetragen“: So steht
/// alles da, was vor der Einführung des Feldes hereinkam und sich nicht nachtragen ließ.</para>
/// </remarks>
public enum IntakeSource
{
    None = 0,

    /// <summary>Aus dem überwachten Ordner — in der Regel der Scanner.</summary>
    Folder = 1,

    /// <summary>Als Anhang einer Mail aus dem abgerufenen Postfach.</summary>
    Mailbox = 2,

    /// <summary>Von Hand erfasst: mit der Kamera aufgenommen oder als Datei gewählt.</summary>
    Camera = 3,

    /// <summary>Aus einer gewachsenen Ablage nachgezogen — Bestand, nicht Zugang.</summary>
    /// <remarks>
    /// Der einzige Weg, der nicht im Posteingang endet. Der Posteingang ist eine Arbeitsliste
    /// für das, was gerade hereinkam. Hunderte jahrealte Zettel darin wären keine Liste mehr:
    /// Sie begraben die wenigen, die wirklich auf eine Entscheidung warten. Gefunden wird der
    /// Bestand trotzdem — über Text, Dateiname und Bereich.
    /// </remarks>
    Archive = 4,
}

/// <summary>
/// Woher der gelesene Text stammt.
/// </summary>
/// <remarks>
/// Es ist ein Unterschied, ob eine Zahl im Papier steht oder ob eine Erkennung sie aus einem
/// Bild gelesen hat — und der Unterschied gehört an den Beleg. Was erkannt wurde, prüfen die
/// Rechenproben wie jeden anderen Wert nach; verschwiegen wäre es eine Zahl wie jede andere.
/// </remarks>
public enum TextSource
{
    /// <summary>Aus der Textebene eines PDF.</summary>
    PdfTextLayer = 0,

    /// <summary>Ein Bild, das niemand gelesen hat — es ist keine Erkennung eingerichtet.</summary>
    Image = 1,

    /// <summary>Aus einer Texterkennung über ein Bild.</summary>
    Recognition = 2,

    /// <summary>Aus einer Datei, in der der Text einfach dasteht — CSV, TXT, XML.</summary>
    Text = 3,

    /// <summary>
    /// Abgeschrieben von einem Sprachmodell, das das Blatt selbst angesehen hat.
    /// </summary>
    /// <remarks>
    /// Steht eigens neben <see cref="Recognition"/>, obwohl beides „gelesenes Bild“ heißt:
    /// Eine Texterkennung verliest sich an einzelnen Zeichen, ein Modell kann eine ganze
    /// Zeile erfinden, die plausibel aussieht. Wer später wissen will, welchem Text er wie
    /// weit traut, braucht die Unterscheidung — hinterher ist sie nicht mehr herstellbar.
    /// </remarks>
    LanguageModel = 4,
}

/// <summary>
/// Wer ein Dokument sehen darf.
/// </summary>
/// <remarks>
/// <para>Zwei Stufen, nicht vier. Konten tragen zusätzlich „namentlich“ und „Gemeinschaft“;
/// beides beantwortet Fragen, die ein Dokument nicht stellt — das eine den Zugriff einzelner,
/// das andere ein Einzahlungssoll. Für den Fall, der sie verlangt hat — eine Arztrechnung, die
/// nur den angeht, der sie bekommen hat — genügt die Unterscheidung „alle“ oder „ich“.</para>
/// <para><see cref="Household"/> ist die Vorgabe und bleibt es. Ein Bestand, der nach einer
/// Erweiterung plötzlich halb unsichtbar wäre, nähme dem Haushalt Dokumente weg, ohne dass
/// jemand etwas getan hat.</para>
/// </remarks>
public enum DocumentSharing
{
    /// <summary>Alle Mitglieder des Haushalts.</summary>
    Household = 0,

    /// <summary>Nur der Eigentümer — eigentümerrelativ, nie global auswertbar.</summary>
    Private = 1,
}

public enum DocumentStatus
{
    Active = 0,

    /// <summary>Gültigkeit abgelaufen, Eintrag bleibt auffindbar.</summary>
    Expired = 1,

    Archived = 2,
}

/// <summary>
/// Woran ein Dokument hängt. Bewusst als Aufzählung im Vertrag statt als Fremdschlüssel je
/// Zieltyp — ein neuer Zieltyp soll das Dokumentmodell nicht anfassen müssen.
/// </summary>
public enum LinkTargetType
{
    Account = 0,
    Transaction = 1,
    Portfolio = 2,
    /// <summary>Vorsorge- oder Absicherungsvertrag — beide liegen im selben Modell.</summary>
    Policy = 3,

    /// <summary>Frei. Trug früher die Kapitallebensversicherung, die jetzt eine
    /// <see cref="Policy"/> mit gesetztem Flag ist.</summary>
    [Obsolete("Ging in Policy auf.")]
    LifeInsurance = 4,
    Loan = 5,
    Property = 6,
    Contract = 7,
    Invoice = 8,
    Employer = 9,
    EmploymentContract = 10,
    Payslip = 11,
    MedicalBill = 12,
    Vehicle = 13,

    /// <summary>Ein abgelegter Beleg.</summary>
    Document = 14,

    /// <summary>Ein gekaufter Gegenstand — Gerät, Möbel, Einrichtung.</summary>
    Purchase = 15,

    /// <summary>Eine Anlage im Haus — Heizung, Photovoltaik, Zisterne.</summary>
    BuildingComponent = 16,
}

/// <summary>
/// Was eine Verknüpfung <em>bedeutet</em>.
/// </summary>
/// <remarks>
/// <para>Bis zum 18.12.2026 trug eine Verknüpfung keine Art: Sie sagte „hängt zusammen“ und
/// nichts weiter. Für Beleg an Vertrag reicht das — der Beleg gehört dorthin, fertig. Für Beleg
/// an Beleg reicht es nicht: Zwei Abrechnungen zu demselben Monat hängen zusammen, aber die
/// Frage ist, <em>wie</em>.</para>
/// <para><b>Gerichtet.</b> <see cref="Correction"/> heißt: Der Beleg, an dem die Verknüpfung
/// hängt, korrigiert den, auf den sie zeigt. Die Gegenrichtung steht nicht als eigene Zeile da
/// — eine Angabe, zwei Lesarten, und keine zweite, die ihr widersprechen kann.</para>
/// </remarks>
public enum DocumentLinkRole
{
    /// <summary>Ohne nähere Angabe — der Beleg gehört dorthin.</summary>
    Plain = 0,

    /// <summary>Dieser Beleg korrigiert den, auf den die Verknüpfung zeigt.</summary>
    Correction = 1,
}

/// <summary>
/// Was für eine Anlage es ist.
/// </summary>
/// <remarks>
/// Grob gehalten: Die Einteilung soll in einer Liste sortieren und nicht beschreiben. Was eine
/// Anlage genau ist, steht in ihrem Namen und bei Hersteller und Typ.
/// </remarks>
public enum BuildingComponentKind
{
    /// <summary>Heizung, Pelletanlage, Wärmepumpe, Kamin.</summary>
    Heating = 0,

    /// <summary>Photovoltaik, Speicher, Zählerschrank, Wallbox.</summary>
    Electricity = 1,

    /// <summary>Zisterne, Pumpe, Enthärtung, Abwasser.</summary>
    Water = 2,

    /// <summary>Dach, Fenster, Fassade, Dämmung — was das Haus nach außen abschließt.</summary>
    Envelope = 3,

    /// <summary>Lüftung, Aufzug, Tor, Alarm.</summary>
    Other = 4,
}

/// <summary>
/// Was an einer Sache getan wurde.
/// </summary>
/// <remarks>
/// <para>Die Unterscheidung ist nicht kosmetisch: Eine Wartung kehrt wieder, eine Reparatur
/// nicht. Eine Modernisierung erhöht den Wert und gehört in die Steuerakte; eine Prüfung ist
/// vorgeschrieben und hat eine Frist, die jemand anderes setzt.</para>
/// </remarks>
public enum MaintenanceKind
{
    /// <summary>Turnusmäßig: Jahreswartung, Inspektion, Ölwechsel.</summary>
    Service = 0,

    /// <summary>Etwas war kaputt.</summary>
    Repair = 1,

    /// <summary>Erneuert oder verbessert — zählt zum Wert.</summary>
    Modernisation = 2,

    /// <summary>Vorgeschrieben und von außen befristet: TÜV, Schornsteinfeger, Gasprüfung.</summary>
    Inspection = 3,
}

/// <summary>
/// Wohin eine Überweisung gekommen ist.
/// </summary>
/// <remarks>
/// <para><b>Der Zustand wird geschrieben, <em>bevor</em> die Bank gefragt wird.</b> Bricht der
/// Vorgang mittendrin ab — Netz weg, Programm beendet —, steht hinterher wenigstens da, dass
/// etwas unterwegs war. Ohne diese Zeile wäre nicht zu unterscheiden, ob nie etwas losging
/// oder ob die Antwort verloren ging; und beim zweiten Versuch ginge das Geld womöglich
/// zweimal.</para>
/// <para><b>Es gibt kein „erledigt“.</b> Angenommen heißt angenommen, nicht gebucht. Ob das
/// Geld wirklich abgegangen ist, sagt der Kontoauszug — nicht diese Tabelle.</para>
/// </remarks>
public enum TransferState
{
    /// <summary>Eingetragen, die Bank ist noch nicht gefragt.</summary>
    Prepared = 0,

    /// <summary>Die Bank hat den Auftrag angenommen.</summary>
    Accepted = 1,

    /// <summary>Die Bank hat abgelehnt — der Grund steht dabei.</summary>
    Rejected = 2,

    /// <summary>
    /// Die Antwort blieb aus.
    /// </summary>
    /// <remarks>
    /// Der unangenehme Fall, und deshalb hat er einen eigenen Namen: Ob der Auftrag angekommen
    /// ist, weiß hier niemand. Nachsehen muss ein Mensch, im Kontoauszug.
    /// </remarks>
    Unknown = 3,
}

/// <summary>
/// Wie der Wert einer Vertragskennzahl zu lesen ist.
/// </summary>
/// <remarks>
/// <para>Die Art sagt, <em>welche</em> der drei Spalten gilt. Drei Spalten statt einer
/// Zeichenkette, weil verglichen werden soll: Ein Grundpreis, der als Text abliegt, muss vor
/// jeder Summe geparst werden — und irgendwann parst ihn jemand falsch.</para>
/// <para><b>Geld und Preis je Einheit sind nicht dasselbe.</b> 12,00 € im Monat sind Geld,
/// 0,2400 € je Kilowattstunde sind ein Preis: zwei Nachkommastellen gegen vier. Auf Cent
/// gerundet läge eine Jahresrechnung um Euro daneben.</para>
/// </remarks>
public enum ContractFactKind
{
    /// <summary>Ein Betrag — Grundpreis, Bonus, Abschlag.</summary>
    Money = 0,

    /// <summary>Ein Preis je Einheit — Arbeitspreis je Kilowattstunde.</summary>
    UnitPrice = 1,

    /// <summary>Eine Menge ohne Währung — Jahresverbrauch in Kilowattstunden.</summary>
    Quantity = 2,

    /// <summary>Eine Angabe, die sich nicht rechnen lässt — Tarifname, Zählernummer.</summary>
    Text = 3,

    /// <summary>Ein Stichtag, für den der Vertrag kein eigenes Feld hat — Preisgarantie bis.</summary>
    Date = 4,
}

/// <summary>
/// Stationen einer Ladestromabrechnung.
/// </summary>
/// <remarks>
/// <para>Drei statt der sieben des PKV-Vorgangs, und das ist kein Sparen: Beim Arbeitgeber
/// gibt es keine Abrechnung des Versicherers, die vor der Zahlung käme, und keine
/// Teilerstattung — er zahlt den vereinbarten Satz mal die gelesenen Kilowattstunden oder er
/// fragt nach.</para>
/// <para><b>Offen ist, was eingereicht und nicht erstattet ist.</b> Erfasst heißt: Sie liegt
/// da, aber niemand wartet auf Geld.</para>
/// </remarks>
public enum ChargingStatementStatus
{
    /// <summary>Gerechnet und festgeschrieben, aber noch nicht hinausgegangen.</summary>
    Recorded = 0,

    /// <summary>Beim Arbeitgeber eingereicht. Ab hier ist der Betrag offen.</summary>
    Submitted = 1,

    /// <summary>Erstattet — mit oder ohne zugeordnete Buchung.</summary>
    Paid = 2,
}

/// <summary>
/// Stationen eines PKV-Vorgangs. Die Reihenfolge ist die Kette der Oberfläche; die beiden
/// Ausgänge <see cref="PartiallyReimbursed"/> und <see cref="Rejected"/> stehen daneben.
/// </summary>
public enum MedicalBillStatus
{
    Recorded = 0,
    Submitted = 1,
    SettlementReceived = 2,
    PaymentReceived = 3,
    Completed = 4,
    PartiallyReimbursed = 5,
    Rejected = 6,
}

/// <summary>
/// Was an einem Vorgang zu tun ist.
/// </summary>
/// <remarks>
/// <para>Nicht zu verwechseln mit <see cref="TaskSource"/>: Die sagt, <i>woher</i> ein Vorgang
/// kommt, diese sagt, <i>was</i> zu tun ist. Ein Schreiben, das eine Zahlung verlangt, und
/// eine erfasste Rechnung haben verschiedene Quellen und dieselbe Art.</para>
/// <para><b><see cref="None"/> ist kein Notbehelf.</b> Viele Schreiben verlangen etwas, ohne
/// ein Verb dafuer zu nennen: Da liegt etwas an, und womit es endet, weiss man noch nicht.
/// Wer diesen Fall nur als Luecke fuehrt, zwingt zu einer Wahl, die keine ist.</para>
/// <para>Die Reihenfolge der uebrigen folgt dem, was Schreiben ueblicherweise verlangen, und
/// nicht dem Alphabet — das stellte das Seltenste nach vorn. <see cref="Cancel"/> steht dabei,
/// weil Vertraege Kuendigungsfristen tragen: Nicht jede Art muss haeufig sein, um vorgesehen
/// zu gehoeren.</para>
/// </remarks>
public enum TaskKind
{
    /// <summary>Nur merken. Etwas liegt an, ohne dass ein Verb dafuer dasteht.</summary>
    None = 0,

    Pay = 1,
    Cancel = 2,
    Reply = 3,
    Submit = 4,
    Check = 5,
}

public enum TaskState
{
    Open = 0,

    /// <summary>Angestoßen, aber es fehlt eine Antwort von außen.</summary>
    Waiting = 1,

    Done = 2,
}

/// <summary>
/// In welchem Takt ein Vorgang wiederkehrt.
/// </summary>
/// <remarks>
/// Der Abstand selbst steht daneben, in <see cref="FinanzApp.Shared.Contracts.TaskItemDto"/> und
/// an der Zeile: „alle zwei Jahre“ ist Einheit <em>und</em> Anzahl. Es gibt bewusst nichts
/// Feineres als den Tag — was stündlich wiederkehrt, ist kein Vorgang für ein Büro.
/// </remarks>
/// <summary>
/// Wie wichtig ein Vorgang ist.
/// </summary>
/// <remarks>
/// <b>Die Zahlen sind die Sortierung.</b> <see cref="Normal"/> ist null, damit jede bestehende
/// Zeile ohne Zutun normal ist; <see cref="High"/> liegt darüber, <see cref="Low"/> darunter.
/// Ein absteigendes <c>OrderByDescending</c> ergibt damit genau die Reihenfolge, die jemand
/// erwartet, ohne eine Übersetzungstabelle dazwischen.
/// </remarks>
public enum TaskPriority
{
    /// <summary>Kann warten.</summary>
    Low = -1,

    /// <summary>Der Normalfall — und der Wert jeder Zeile, die nie eingestuft wurde.</summary>
    Normal = 0,

    /// <summary>Vor den anderen.</summary>
    High = 1,
}

public enum RecurrenceUnit
{
    Day = 0,
    Week = 1,
    Month = 2,
    Year = 3,
}

/// <summary>Warum eine Aufgabe entstanden ist. Wird in der Zeile erklärt.</summary>
public enum TaskSource
{
    Manual = 0,
    ContractNotice = 1,
    InvoiceDue = 2,
    ReimbursementOverdue = 3,
    DocumentExpiry = 4,
    MedicalBillOpen = 5,

    /// <summary>
    /// Ein Beleg, dessen gelesene Werte noch niemand übernommen hat.
    /// </summary>
    /// <remarks>
    /// Die einzige Quelle ohne Termin: hier läuft nichts ab, es bleibt nur etwas liegen. Sie
    /// gibt es, weil ein weggeräumter Beleg aus dem Scaneingang verschwindet und danach nichts
    /// mehr auf seine offenen Werte zeigte.
    /// </remarks>
    DocumentValuesOpen = 6,

    /// <summary>
    /// Ein Schreiben, das etwas verlangt.
    /// </summary>
    /// <remarks>
    /// <para>Die Forderung steht auf dem Papier und sonst nirgends: Es gibt keine Rechnung im
    /// Bestand, keinen Vertrag, keinen Status, der sie kennt — nur den Satz im Text. Deshalb
    /// eine eigene Quelle und nicht <see cref="InvoiceDue"/>, die eine erfasste Rechnung
    /// voraussetzt.</para>
    /// <para>Mit Termin, wenn der Satz einen nennt, und ohne, wenn nicht. „Bitte stellen Sie
    /// Ihren Einzug um“ verlangt etwas, ohne ein Datum zu setzen.</para>
    /// </remarks>
    DocumentAction = 7,

    /// <summary>
    /// Die nächste Wartung, die ein Eintrag im Lebenslauf angekündigt hat.
    /// </summary>
    /// <remarks>
    /// <para>Die Brücke zwischen Abschnitt 2.4 und 2.5: Wer eine Wartung einträgt und dabei
    /// sagt, wann sie wieder fällig ist, bekommt daraus einen Vorgang. Die Frist stand bis
    /// dahin in einer Zeile, die niemand mehr aufschlägt.</para>
    /// <para><b>Keine Wiederholungsregel.</b> Der Vorgang schließt sich, sobald die nächste
    /// Wartung eingetragen ist, und der übernächste entsteht aus deren Zeile. Eine Reihe, die
    /// sich selbst fortschreibt, ginge weiter, auch wenn an der Anlage nie wieder jemand
    /// arbeitet — und behauptete damit eine Wartung, die es nicht gab.</para>
    /// </remarks>
    MaintenanceDue = 8,
}

/// <summary>
/// Wie weit ein Steuerjahr ist.
/// </summary>
/// <remarks>
/// <para>Drei Stationen und keine mehr. „In Arbeit“ zwischen offen und eingereicht wäre ein
/// Zustand, den niemand von außen bestätigt — wer anfängt zu sammeln, hat das Jahr schon
/// geöffnet, und wer fertig ist, reicht ein.</para>
/// <para>Es gibt bewusst keinen Ausgang „Einspruch“. Ein Einspruch ist ein Vorgang mit Frist
/// und kein Zustand der Akte; er gehört zu den Vorgängen aus Abschnitt 2.4, wo auch die Frist
/// zählt.</para>
/// </remarks>
public enum TaxYearStatus
{
    /// <summary>Noch nicht abgegeben — der Stand jedes Jahres, bis jemand etwas anderes sagt.</summary>
    Open = 0,

    /// <summary>Beim Finanzamt, noch ohne Bescheid.</summary>
    Filed = 1,

    /// <summary>Beschieden. Erst hier steht fest, was heraussprang.</summary>
    Assessed = 2,
}

public enum InvoiceStatus
{
    Open = 0,
    Paid = 1,
    Cancelled = 2,
}

/// <summary>
/// Vertragsart einer <c>Policy</c>. Die ersten fünf sind kapitalbildend, der Rest nicht —
/// maßgeblich für die Vermögensrechnung bleibt aber das Flag am Vertrag, nicht diese Liste.
/// </summary>
public enum PolicyKind
{
    // Vorsorge & Kapital
    CapitalLife = 0,
    Pension = 1,
    Riester = 2,
    BuildingSociety = 3,
    OccupationalPension = 4,

    // Absicherung
    TermLife = 20,
    DisabilityInsurance = 21,
    Liability = 22,
    HouseholdContents = 23,
    Building = 24,
    Vehicle = 25,
    Accident = 26,
    LegalExpenses = 27,
    Health = 28,
    Other = 99,
}

public enum PremiumInterval
{
    Monthly = 0,
    Quarterly = 1,
    HalfYearly = 2,
    Yearly = 3,
}


/// <summary>Art eines Arbeitsverhältnisses.</summary>
public enum EmploymentKind
{
    Permanent = 0,
    FixedTerm = 1,
    PartTime = 2,
    Freelance = 3,
}

/// <summary>Art einer Vereinbarung zum Arbeitsverhältnis.</summary>
public enum WorkAgreementKind
{
    SalaryChange = 0,
    Bonus = 1,
    OccupationalPension = 2,
    Other = 9,
}

/// <summary>Richtung einer Depotausführung.</summary>
public enum DepotTradeKind
{
    Buy = 0,
    Sell = 1,
}

/// <summary>Wie die Order aufgegeben war.</summary>
public enum DepotOrderType
{
    Market = 0,
    Limit = 1,
}
