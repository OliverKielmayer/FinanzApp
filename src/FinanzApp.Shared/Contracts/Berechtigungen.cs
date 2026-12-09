namespace FinanzApp.Shared.Contracts;

/// <summary>
/// Wie weit jemand an eine Sache heran darf.
/// </summary>
/// <remarks>
/// <para><b>Aufsteigend, damit sich Stufen vergleichen lassen.</b> Eine Prüfung fragt
/// <c>stufe &gt;= AccessLevel.Write</c> und nicht nach einer Liste erlaubter Werte — wer eine neue
/// Stufe dazwischenschiebt, bricht damit nichts.</para>
/// <para><b><see cref="None"/> ist eine Stufe und nicht ihr Fehlen.</b> Das ist der Unterschied,
/// an dem das ganze Modell hängt: Nur weil „kein Zugriff“ ausdrücklich eingetragen werden kann,
/// lässt sich jemandem eine Sache entziehen, die er über seine Rolle sonst sähe. Ein fehlender
/// Eintrag bedeutet dagegen „hier steht nichts, frag weiter oben“ — siehe die Kaskade in
/// <c>docs/datenmodell-berechtigungen.md</c>, Abschnitt 4.</para>
/// <para><b>Woran die Stufe hängt.</b> Oberhalb von <see cref="None"/> entscheidet sie über
/// das <em>Ändern</em>: Der Wächter in <c>SaveChanges</c> fragt die Kaskade, bevor er eine
/// Änderung durchlässt. <see cref="None"/> nimmt seit dem 08.12.2026 auch das <em>Sehen</em> —
/// der Abfragefilter fragt die Modulrechte mit.</para>
/// <para><b>Eigentum und Einzelfreigabe stehen davor</b>, wie in der Kaskade: Was jemandem
/// gehört oder ausdrücklich freigegeben ist, bleibt ihm auch bei einem verschlossenen Modul.
/// Bis zum 08.12.2026 nahm <see cref="None"/> nur das Schreiben; der Unterschied und seine
/// Auflösung stehen in <c>docs/datenmodell-berechtigungen.md</c>, Abschnitt 7.6.</para>
/// <para>Die Zahlenwerte sind festgeschrieben, weil sie in der Datenbank liegen.</para>
/// <para><b>Warum sie hier und nicht bei den Entitäten steht.</b> Seit es eine Bedienung für
/// Modulrechte gibt, steht die Stufe im Vertrag zwischen Server und Oberfläche. Zwei
/// Aufzählungen mit denselben Namen wären zwei Wahrheiten, die irgendwann auseinanderlaufen.</para>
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
/// <para><b>Eine Zugriffsdimension, und nur diese.</b> Das Konto führte bis zum 08.12.2026
/// eine eigene Aufzählung mit einem vierten Wert <c>Shared</c>, und der bedeutete
/// <em>Gemeinschaftskonto</em>: eine fachliche Aussage über das Einzahlungssoll, keine über
/// den Zugriff. Im Filter verhielt er sich wie <see cref="Named"/>, und eine Umrechnung
/// <c>Zugriff.Modus</c> hielt das fest.</para>
/// <para><b>Was die Vermischung gekostet hat, steht im Bestand.</b> Weil das Merkmal auf der
/// Zugriffsaufzählung mitritt, nahm ein Klick auf „Haushalt“ einem Gemeinschaftskonto seine
/// Eigenschaft — und die Einzahlungssollbeträge gingen mit. Am 14.11.2026 ist genau das
/// passiert. Seit Abschnitt 7.3 entschieden ist, trägt <c>Account.IsJointAccount</c> die
/// fachliche Aussage, und diese Aufzählung trägt nur noch den Zugriff.</para>
/// <para><b><see cref="Private"/> ist eigentümerrelativ</b> und darf nie global ausgewertet
/// werden: Die Sichtbarkeit entscheidet sich immer am angemeldeten Benutzer. Der Satz stand
/// bis zum 08.12.2026 am Erklärblock der gelöschten Kontoaufzählung — und wäre, als sie
/// fiel, beinahe mit ihr verschwunden.</para>
/// <para><b>Seit 08.12.2026 liegt sie in sieben Tabellen</b> — Versicherung, Fahrzeug, Darlehen,
/// Depot, Anschaffung, Arbeitsverhältnis, Arztrechnung. Darum stehen die Zahlenwerte jetzt
/// ausgeschrieben da: Wer die Reihenfolge ändert, deutet den Bestand um, und niemand bekäme
/// davon etwas mit. <see cref="Household"/> bleibt die 0, damit eine Spalte, die mit 0 angelegt
/// wird, „der ganze Haushalt“ heißt und nicht versehentlich eine Sperre.</para>
/// <para><b>Warum sie hier und nicht bei den Entitäten steht.</b> Dieselbe Begründung wie bei
/// <see cref="AccessLevel"/>: Seit es eine Bedienung für die Freigabe dieser sieben Sachen
/// gibt, steht der Modus im Vertrag zwischen Server und Oberfläche. Eine zweite Aufzählung
/// daneben wäre eine zweite Wahrheit.</para>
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

    /// <summary>
    /// Versicherungen — seit 08.12.2026 eigenständig.
    /// </summary>
    /// <remarks>
    /// Sie zählten zu <see cref="Finanzen"/>, und das war eine Annahme beim Bau von Stufe 5.
    /// Solange ein Modulrecht nur das Ändern nahm, war der grobe Schnitt verzeihlich; seit
    /// <see cref="AccessLevel.None"/> auch das Sehen nimmt, nicht mehr: In einer Berufsunfähig-
    /// keits- oder Krankenversicherung stehen Gesundheitsangaben, und die soll man enger halten
    /// können als ein Girokonto.
    /// <para>Die Zehn und nicht etwa eine Eins nach Finanzen: Die Zahlenwerte liegen in der
    /// Datenbank. Ein neues Modul wird angehängt, nie eingeschoben.</para>
    /// </remarks>
    Versicherungen = 10,

    /// <summary>
    /// Verträge — seit 09.12.2026 eigenständig.
    /// </summary>
    /// <remarks>
    /// <para>Ein laufender Vertrag — Strom, Internet, Wartung — passte in keines der elf Module,
    /// die es gab. <see cref="Wohnen"/> wäre falsch: Ein Teil der Verträge hängt an einer
    /// Immobilie, der Rest an nichts, und der Mobilfunkvertrag verschwände mit dem Haus.
    /// <see cref="Finanzen"/> legte ihn mit Konto, Darlehen, Depot und Anschaffung unter einen
    /// einzigen Schalter.</para>
    /// <para>Die Rechnung steht mit hier: Sie ist das, was ein Vertrag in Rechnung stellt, und
    /// die Händlerrechnung ohne Vertrag ist dieselbe Art Papier.</para>
    /// <para>Die Elf und nicht etwa eine Drei nach Dokumente: Die Zahlenwerte liegen in der
    /// Datenbank. Ein neues Modul wird angehängt, nie eingeschoben.</para>
    /// </remarks>
    Vertraege = 11,
}

/// <summary>
/// Die deutschen Namen der Module und Stufen — eine Stelle, zwei Leser.
/// </summary>
/// <remarks>
/// Die Oberfläche braucht sie für die Rechtetafel, das Protokoll für seine Zeilen. Stünden sie
/// zweimal da, hieße dasselbe Recht an zwei Stellen verschieden, und niemand bemerkte es.
/// </remarks>
public static class Berechtigungsnamen
{
    /// <summary>Alle Module in der Reihenfolge, in der sie dastehen sollen.</summary>
    public static IReadOnlyList<AppModule> Module { get; } =
    [
        AppModule.Finanzen, AppModule.Versicherungen, AppModule.Vertraege, AppModule.Dokumente,
        AppModule.Wohnen, AppModule.Fahrzeuge, AppModule.Gesundheit, AppModule.Beruf,
        AppModule.Steuern, AppModule.Aufgaben, AppModule.Auswertungen, AppModule.System,
    ];

    /// <summary>
    /// Wie ein Modul heißt.
    /// </summary>
    /// <remarks>
    /// Die Aufzählung ist selbst schon deutsch, darum steht hier keine Liste mit zwölf Zeilen,
    /// die jede für sich „Finanzen“ auf „Finanzen“ abbildet. So etwas sieht aus, als täte es
    /// etwas, und muss beim Lesen Zeile für Zeile gegen die Aufzählung gehalten werden.
    /// <para>Genannt wird nur, was anders heißen muss, als es im Quelltext heißt. Seit dem
    /// 09.12.2026 ist das einer: Ein C#-Bezeichner trägt kein Ä, und „Vertraege“ auf einem
    /// Bildschirm sähe nach einem Versehen aus.</para>
    /// <para>Der Auffangfall nennt den Bezeichner. Das ist hier die richtige Richtung — ein
    /// neues Modul steht dann sichtbar und etwas kantig da, statt still falsch beschriftet zu
    /// sein.</para>
    /// </remarks>
    public static string Name(AppModule modul) => modul switch
    {
        AppModule.Vertraege => "Verträge",
        _ => modul.ToString(),
    };

    /// <summary>
    /// Was die Stufe beschreibt — in Begriffen des Haushalts, nicht des Modells.
    /// </summary>
    /// <remarks>
    /// „Nichts“ und nicht „None“: Wer die Tafel liest, hat den Quelltext nicht daneben liegen.
    /// </remarks>
    public static string Name(AccessLevel stufe) => stufe switch
    {
        AccessLevel.None => "Nichts",
        AccessLevel.Read => "Lesen",
        AccessLevel.Write => "Ändern",
        AccessLevel.Manage => "Verwalten",
        _ => stufe.ToString(),
    };
}
