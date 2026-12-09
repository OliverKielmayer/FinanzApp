using FinanzApp.Shared.Contracts;

namespace FinanzApp.Api.Data.Entities;

/// <summary>
/// Eine Anlage im Haus — Heizung, Photovoltaik, Zisterne, Dach.
/// </summary>
/// <remarks>
/// <para><b>Warum nicht einfach eine Anschaffung.</b> Eine Heizung, die beim Hauskauf dabei war,
/// hat kein Kaufdatum und keinen eigenen Preis; als Anschaffung wäre sie eine Zeile voller
/// Lücken. Umgekehrt hat ein Fernseher keinen Standort im Haus und keine Wartung. Die beiden
/// Begriffe decken sich nicht: Eine Anschaffung ist ein <em>Ereignis</em> mit einem Betrag, eine
/// Anlage ein <em>Ding</em> mit einem Lebenslauf.</para>
/// <para><b>Sie steht immer in einem Haus.</b> Anders als bei der Anschaffung ist die Immobilie
/// hier Pflicht — eine Anlage ohne Gebäude wäre keine. Daran hängen auch ihre Rechte: Wer das
/// Haus nicht sieht, sieht die Anlage nicht.</para>
/// </remarks>
public class BuildingComponent : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    /// <summary>Das Gebäude, in dem die Anlage steht. Pflicht.</summary>
    public int PropertyId { get; set; }

    public Property? Property { get; set; }

    /// <summary>Wie die Anlage im Haus genannt wird — „Pelletheizung“, „PV Südseite“.</summary>
    public required string Name { get; set; }

    public BuildingComponentKind Kind { get; set; } = BuildingComponentKind.Other;

    /// <summary>Hersteller — „Ökofen“, „Viessmann“.</summary>
    public string? Manufacturer { get; set; }

    /// <summary>Typ oder Modell, wie es auf dem Typenschild steht.</summary>
    public string? Model { get; set; }

    /// <summary>
    /// Seriennummer.
    /// </summary>
    /// <remarks>
    /// Die Nummer, nach der jede Hotline als Erstes fragt und die am Gerät steht, meist dort,
    /// wo man im Dunkeln nicht hinkommt.
    /// </remarks>
    public string? SerialNumber { get; set; }

    /// <summary>Wo im Haus sie steht — „Heizraum Keller“, „Dach Südseite“.</summary>
    public string? Location { get; set; }

    /// <summary>
    /// Baujahr.
    /// </summary>
    /// <remarks>
    /// Getrennt vom Einbaudatum: Eine gebraucht gekaufte Anlage ist älter als ihr Einbau, und
    /// für Förderung und Austauschpflicht zählt das Baujahr.
    /// </remarks>
    public int? YearBuilt { get; set; }

    /// <summary>Wann sie eingebaut wurde.</summary>
    public DateOnly? InstalledOn { get; set; }

    /// <summary>
    /// Ende der Garantie oder Gewährleistung.
    /// </summary>
    /// <remarks>
    /// Nicht aus dem Einbaudatum gerechnet — dieselbe Überlegung wie bei der Anschaffung: Eine
    /// gerechnete Frist sähe aus wie eine abgelesene, und danach richtet sich jemand.
    /// </remarks>
    public DateOnly? WarrantyUntil { get; set; }

    public string? Note { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// Was an einer Sache getan wurde — Wartung, Reparatur, Modernisierung, Prüfung.
/// </summary>
/// <remarks>
/// <para><b>Eine Zeile für mehrere Trägerarten.</b> Eine Inspektion am Auto und eine
/// Jahreswartung an der Heizung tragen dieselben Angaben: wann, was, von wem, was es kostete,
/// wann es wieder fällig ist. Zwei Entitäten daneben wären zweimal dieselben Felder und zwei
/// Stellen, an denen künftig dasselbe nachgetragen werden müsste.</para>
/// <para><b>Die Rechte erbt sie von ihrem Träger</b>, und zwar im Lesefilter und nicht in einem
/// Dienst — siehe den Filter in <c>FinanzAppDbContext</c>. Ein Filter, den nur ein Dienst
/// anlegt, lässt sich umgehen, sobald ein zweiter Weg auf dieselbe Tabelle zeigt.</para>
/// </remarks>
public class MaintenanceRecord : IHouseholdOwned
{
    public int Id { get; set; }
    public int HouseholdId { get; set; }

    /// <summary>
    /// Woran gearbeitet wurde.
    /// </summary>
    /// <remarks>
    /// Erlaubt sind <see cref="LinkTargetType.BuildingComponent"/>,
    /// <see cref="LinkTargetType.Vehicle"/> und <see cref="LinkTargetType.Property"/> — eine
    /// Modernisierung trifft manchmal das Haus und keine einzelne Anlage. Was nicht in dieser
    /// Liste steht, ist durch den Lesefilter nicht sichtbar: Er zählt die Arten einzeln auf,
    /// und eine fehlende fällt durch alle Zweige.
    /// </remarks>
    public LinkTargetType TargetType { get; set; }

    public int TargetId { get; set; }

    /// <summary>Wann es gemacht wurde.</summary>
    public DateOnly PerformedOn { get; set; }

    public MaintenanceKind Kind { get; set; } = MaintenanceKind.Service;

    /// <summary>Was gemacht wurde — „Jahreswartung Brenner“, „Hauptuntersuchung“.</summary>
    public required string Title { get; set; }

    public string? Detail { get; set; }

    /// <summary>Wer es gemacht hat — Betrieb, Werkstatt, Prüfstelle.</summary>
    public string? Contractor { get; set; }

    /// <summary>Was es gekostet hat. <c>null</c>, wenn unbekannt — geraten wird nicht.</summary>
    public decimal? Cost { get; set; }

    /// <summary>
    /// Kilometerstand.
    /// </summary>
    /// <remarks>
    /// Nur bei Fahrzeugen gefüllt. Daraus entsteht der Verlauf, den Abschnitt 2.6 verlangt,
    /// ohne eine zweite Tabelle: Wer regelmäßig zur Inspektion fährt, trägt den Stand dort
    /// ohnehin ein, und zwei Stellen für dieselbe Zahl liefen auseinander.
    /// </remarks>
    public int? Mileage { get; set; }

    /// <summary>
    /// Wann es wieder fällig ist.
    /// </summary>
    /// <remarks>
    /// Die Brücke zu den Vorgängen: Steht hier ein Datum, entsteht daraus ein offener Vorgang.
    /// Wird die nächste Wartung eingetragen, schließt er sich und der nächste entsteht aus der
    /// neuen Zeile — deshalb braucht diese Reihe keine Wiederholungsregel.
    /// </remarks>
    public DateOnly? NextDueOn { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
