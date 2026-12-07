namespace FinanzApp.Api.Data.Entities;

/// <summary>
/// Wie weit jemand an eine Sache heran darf.
/// </summary>
/// <remarks>
/// <para><b>Aufsteigend, damit sich Stufen vergleichen lassen.</b> Eine Prüfung fragt
/// <c>stufe >= AccessLevel.Write</c> und nicht nach einer Liste erlaubter Werte — wer eine neue
/// Stufe dazwischenschiebt, bricht damit nichts.</para>
/// <para><b><see cref="None"/> ist eine Stufe und nicht ihr Fehlen.</b> Das ist der Unterschied,
/// an dem das ganze Modell hängt: Nur weil „kein Zugriff“ ausdrücklich eingetragen werden kann,
/// lässt sich jemandem eine Sache entziehen, die er über seine Rolle sonst sähe. Ein fehlender
/// Eintrag bedeutet dagegen „hier steht nichts, frag weiter oben“ — siehe die Kaskade in
/// <c>docs/datenmodell-berechtigungen.md</c>, Abschnitt 4.</para>
/// <para>Die Zahlenwerte sind festgeschrieben, weil sie in der Datenbank liegen.</para>
/// </remarks>
public enum AccessLevel
{
    /// <summary>Nichts. Die Sache ist nicht einmal sichtbar.</summary>
    None = 0,

    /// <summary>Sehen, Auswertungen darüber, zugehörige Belege öffnen.</summary>
    Read = 1,

    /// <summary>Ändern, Buchungen anlegen, Belege anhängen.</summary>
    Write = 2,

    /// <summary>Zusätzlich: Freigaben vergeben und löschen.</summary>
    Manage = 3,
}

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
/// Die Fachmodule, für die sich ein Recht getrennt vergeben lässt.
/// </summary>
/// <remarks>
/// Die Stufe zwischen Rolle und Einzelfreigabe: „Das Steuerbüro sieht Steuern und Belege, sonst
/// nichts“ lässt sich damit sagen, ohne jede einzelne Sache anzufassen. Die Zahlenwerte sind
/// festgeschrieben, weil sie in der Datenbank liegen.
/// </remarks>
public enum AppModule
{
    Finanzen = 0,
    Dokumente = 1,
    Wohnen = 2,
    Fahrzeuge = 3,
    Gesundheit = 4,
    Beruf = 5,
    Steuern = 6,
    Aufgaben = 7,
    Auswertungen = 8,
    System = 9,
}

/// <summary>
/// Was ein Benutzer in einem Fachmodul darf — die Stufe zwischen Rolle und Einzelfreigabe.
/// </summary>
/// <remarks>
/// <para><b>Ohne Eintrag gilt die Rolle.</b> Ein Eintrag überschreibt sie, nach oben wie nach
/// unten: Ein <c>ReadOnly</c> kann in einem Modul schreiben dürfen, ein <c>Member</c> von einem
/// ausgesperrt sein. Das ist der Zweck — sonst bliebe nur die grobe Rolle.</para>
/// <para><b>Noch ohne Abnehmer.</b> Stufe 3 legt die Tabelle an und baut die Kaskade; es liest
/// sie bisher niemand, und nichts verhält sich anders. Das Einhängen in Abfragen und Dienste
/// gehört zu Stufe 4. Siehe <c>docs/datenmodell-berechtigungen.md</c>, Abschnitt 9.</para>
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
