namespace FinanzApp.Shared.Contracts;

/// <summary>
/// Die Arten von Sachen, deren Freigabe sich an einer Stelle einstellen lässt.
/// </summary>
/// <remarks>
/// <para><b>Das Konto fehlt hier mit Absicht.</b> Es hat seine eigene Bedienung, und die kennt
/// zwei Dinge, die keine andere Sache kennt: das Gemeinschaftskonto und einen Freigabe-Tag, der
/// für Eigentümer und Freigegebenen verschieden lautet. Beides hier nachzubauen hieße, es an
/// zwei Stellen zu pflegen — und eine davon würde irgendwann anders antworten.</para>
/// <para>Die Zahlenwerte stehen in keiner Datenbank; sie stehen in Adressen
/// (<c>/api/freigaben/vertrag/5</c>) und werden darum als Name übertragen.</para>
/// </remarks>
public enum Ressourcenart
{
    Beleg = 0,
    Vertrag = 1,
    Fahrzeug = 2,
    Darlehen = 3,
    Depot = 4,
    Anschaffung = 5,
    Arbeitsverhaeltnis = 6,
    Arztrechnung = 7,
}

/// <summary>Wer an einer Sache namentlich berechtigt ist, und wie weit.</summary>
public sealed record FreigabeDto(int UserId, string Name, AccessLevel Level);

/// <summary>
/// Eine Sache, deren Freigabe sich einstellen lässt.
/// </summary>
public sealed record SacheDto
{
    public required Ressourcenart Art { get; init; }
    public required int Id { get; init; }

    /// <summary>Woran der Haushalt sie erkennt — der Name, nicht die Kennung.</summary>
    public required string Bezeichnung { get; init; }

    public int? OwnerUserId { get; init; }
    public string? OwnerName { get; init; }

    /// <summary>
    /// Für wen sie grundsätzlich offensteht.
    /// </summary>
    /// <remarks>
    /// Nur <c>Household</c> und <c>Private</c> kommen hier vor. <c>Named</c> wäre ein dritter
    /// Zustand ohne dritte Wirkung: Der Abfragefilter fragt „“,
    /// und für die letzten beiden Fälle antwortet er gleich. Wer benannt ist, steht in
    /// <see cref="Shares"/> — das ist der Unterschied, und er steht dort, wo er sichtbar ist.
    /// </remarks>
    public required SharingMode Sharing { get; init; }

    public required IReadOnlyList<FreigabeDto> Shares { get; init; }

    /// <summary>
    /// Ob der Angemeldete die Freigabe dieser Sache ändern darf.
    /// </summary>
    /// <remarks>
    /// Kommt aus derselben Kaskade, die der Wächter beim Speichern fragt, und wird nicht in der
    /// Oberfläche nachgerechnet. Ein Schalter, den der Server danach abweist, ist schlimmer als
    /// keiner.
    /// </remarks>
    public required bool DarfVerwalten { get; init; }

    /// <summary>
    /// Ob der Angemeldete diese Sache noch sieht.
    /// </summary>
    /// <remarks>
    /// <para>Aus dem Schirm kommt sie immer sichtbar — er zeigt ja nur, was durch den
    /// Abfragefilter kam. <c>false</c> kann nur die Antwort auf einen Handgriff sein, und zwar
    /// auf einen, der dem Angemeldeten die Sache gerade genommen hat: Wer einen fremden Vertrag
    /// auf „nur der Eigentümer“ stellt, sieht ihn danach selbst nicht mehr.</para>
    /// <para><b>Warum das nicht verboten ist.</b> Es ist genau das, was der Handgriff
    /// bedeutet, und der Haushaltsinhaber darf ihn tun. Nur erfahren muss er es: Die erste
    /// Fassung antwortete „Diese Sache gibt es nicht“ — nachdem sie die Änderung geschrieben
    /// hatte. Am 08.12.2026 im Probelauf aufgefallen, und zwar genau so.</para>
    /// </remarks>
    public bool Sichtbar { get; init; } = true;
}

/// <summary>Alle Sachen einer Art.</summary>
public sealed record ArtDto
{
    public required Ressourcenart Art { get; init; }

    /// <summary>Die Mehrzahl, für die Überschrift — „Verträge“.</summary>
    public required string Name { get; init; }

    /// <summary>Wie viele es insgesamt gibt, auch wenn nicht alle mitkommen.</summary>
    public required int Gesamt { get; init; }

    public required IReadOnlyList<SacheDto> Sachen { get; init; }
}

/// <summary>Der ganze Freigabeschirm.</summary>
public sealed record FreigabenDto
{
    public required IReadOnlyList<ArtDto> Arten { get; init; }

    /// <summary>
    /// Wie viele Sachen je Art höchstens mitkommen.
    /// </summary>
    /// <remarks>
    /// Belege gibt es tausende. Eine Liste, die stillschweigend abschneidet, wäre bei Rechten
    /// das Letzte — darum steht die Grenze im Vertrag und auf dem Schirm.
    /// </remarks>
    public required int Hoechstmenge { get; init; }
}

/// <summary>Den Eigentümer setzen — oder mit <c>null</c> abgeben.</summary>
public sealed record EigentuemerRequest(int? UserId);

/// <summary>Für wen die Sache grundsätzlich offensteht.</summary>
public sealed record FreigabestufeRequest(SharingMode Sharing);

/// <summary>
/// Eine namentliche Freigabe setzen oder mit <c>Level = null</c> herausnehmen.
/// </summary>
public sealed record BenannteFreigabeRequest(int UserId, AccessLevel? Level);

/// <summary>Die deutschen Namen der Ressourcenarten — eine Stelle, mehrere Leser.</summary>
public static class Ressourcennamen
{
    /// <summary>Die Arten in der Reihenfolge, in der sie dastehen sollen.</summary>
    public static IReadOnlyList<Ressourcenart> Arten { get; } =
    [
        Ressourcenart.Vertrag, Ressourcenart.Darlehen, Ressourcenart.Depot,
        Ressourcenart.Fahrzeug, Ressourcenart.Anschaffung, Ressourcenart.Arbeitsverhaeltnis,
        Ressourcenart.Arztrechnung, Ressourcenart.Beleg,
    ];

    /// <summary>Die Mehrzahl — „Verträge“.</summary>
    public static string Mehrzahl(Ressourcenart art) => art switch
    {
        Ressourcenart.Beleg => "Belege",
        Ressourcenart.Vertrag => "Verträge",
        Ressourcenart.Fahrzeug => "Fahrzeuge",
        Ressourcenart.Darlehen => "Darlehen",
        Ressourcenart.Depot => "Depots",
        Ressourcenart.Anschaffung => "Anschaffungen",
        Ressourcenart.Arbeitsverhaeltnis => "Arbeitsverhältnisse",
        Ressourcenart.Arztrechnung => "Arztrechnungen",
        _ => art.ToString(),
    };

    /// <summary>Die Einzahl — „Vertrag“. Für Sätze über eine einzelne Sache.</summary>
    public static string Einzahl(Ressourcenart art) => art switch
    {
        Ressourcenart.Beleg => "Beleg",
        Ressourcenart.Vertrag => "Vertrag",
        Ressourcenart.Fahrzeug => "Fahrzeug",
        Ressourcenart.Darlehen => "Darlehen",
        Ressourcenart.Depot => "Depot",
        Ressourcenart.Anschaffung => "Anschaffung",
        Ressourcenart.Arbeitsverhaeltnis => "Arbeitsverhältnis",
        Ressourcenart.Arztrechnung => "Arztrechnung",
        _ => art.ToString(),
    };
}
