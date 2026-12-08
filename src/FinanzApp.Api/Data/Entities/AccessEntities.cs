using FinanzApp.Shared.Contracts;

namespace FinanzApp.Api.Data.Entities;

/// <summary>
/// Für wen eine Sache grundsätzlich offensteht — die Zugriffsdimension.
/// </summary>
/// <remarks>
/// <para><b>Warum das nicht <c>AccountSharing</c> ist.</b> Jene Aufzählung trägt einen vierten
/// Wert <c>Shared</c>, und der bedeutet <em>Gemeinschaftskonto</em>: eine fachliche Aussage über
/// das Einzahlungssoll, keine über den Zugriff. Im Filter verhält er sich wie
/// <see cref="Named"/>. Die beiden Begriffe auseinanderzuziehen ist vorgeschlagen, aber noch
/// nicht entschieden — siehe Abschnitt 7.3 des Entwurfs. Bis dahin ist dies hier die
/// Zugriffsdimension, und <c>AccountSharing</c> bleibt unangetastet in Gebrauch; den Übergang
/// macht <c>Zugriff.Modus</c>.</para>
/// <para><b>Seit 08.12.2026 liegt sie in sieben Tabellen</b> — Versicherung, Fahrzeug, Darlehen,
/// Depot, Anschaffung, Arbeitsverhältnis, Arztrechnung. Darum stehen die Zahlenwerte jetzt
/// ausgeschrieben da: Wer die Reihenfolge ändert, deutet den Bestand um, und niemand bekäme
/// davon etwas mit. <see cref="Household"/> bleibt die 0, damit eine Spalte, die mit 0 angelegt
/// wird, „der ganze Haushalt“ heißt und nicht versehentlich eine Sperre.</para>
/// </remarks>
public enum SharingMode
{
    /// <summary>Alle im Haushalt. Die Stufe ergibt sich aus Modulrecht oder Rolle.</summary>
    Household = 0,

    /// <summary>Nur der Eigentümer — und wer ausdrücklich freigegeben wurde.</summary>
    Private = 1,

    /// <summary>Nur, wer in der Freigabetabelle steht.</summary>
    Named = 2,
}

/// <summary>
/// Was ein Benutzer in einem Fachmodul darf — die Stufe zwischen Rolle und Einzelfreigabe.
/// </summary>
/// <remarks>
/// <para><b>Ohne Eintrag gilt die Rolle.</b> Ein Eintrag überschreibt sie, nach oben wie nach
/// unten: Ein <c>ReadOnly</c> kann in einem Modul schreiben dürfen, ein <c>Member</c> von einem
/// ausgesperrt sein. Das ist der Zweck — sonst bliebe nur die grobe Rolle.</para>
/// <para><b>Wer es liest.</b> Seit Stufe 4 holt der Wächter es beim Speichern und gibt es als
/// Regel 6 in die Kaskade — ein Eintrag entscheidet damit über das <em>Ändern</em>. Der
/// Abfragefilter kennt es nicht: Was jemand <em>sieht</em>, hängt weiter an Haushalt, Eigentum
/// und Einzelfreigabe. Der Unterschied steht in
/// <c>docs/datenmodell-berechtigungen.md</c>, Abschnitt 7.6.</para>
/// <para><b>Wer es setzen darf.</b> Nur der Inhaber des Haushalts, geprüft im Speichern und
/// nicht erst am Endpunkt. Ein Modulrecht steht unter keiner Ressource, also greift der
/// Wächter nicht — die Schranke steht deshalb ausdrücklich daneben.</para>
/// <para><b>Wer es eingetragen hat, steht dabei.</b> Der Entwurf führt in Abschnitt 3.5 nur
/// Benutzer, Modul und Stufe. Die beiden Felder zur Herkunft kommen hinzu, weil ab hier jemand
/// Rechte vergibt — und das muss nachlesbar sein, bevor es benutzt wird. Sie jetzt mitzunehmen
/// kostet nichts; sie später nachzutragen hieße, für die ersten Einträge nie zu erfahren,
/// woher sie kamen.</para>
/// </remarks>
public class ModulePermission : IHouseholdOwned
{
    public int Id { get; set; }

    /// <summary>Der Haushalt — als blosse Kennung, wie bei jeder Fachentitaet.</summary>
    public int HouseholdId { get; set; }

    /// <summary>Wessen Recht. Ein Modulrecht gilt fuer einen Zugang, nicht fuer eine Person.</summary>
    public int UserId { get; set; }

    public User? User { get; set; }

    public AppModule Module { get; set; }

    public AccessLevel Level { get; set; }

    /// <summary>Wann es eingetragen wurde.</summary>
    public DateTime GrantedAt { get; set; }

    /// <summary>
    /// Wer es eingetragen hat.
    /// </summary>
    /// <remarks>
    /// Freiwillig, damit ein Eintrag aus einer Wanderung oder der Einrichtung keinen erfundenen
    /// Urheber bekommt. Was niemand eingetragen hat, soll auch niemanden nennen.
    /// </remarks>
    public int? GrantedByUserId { get; set; }
}
