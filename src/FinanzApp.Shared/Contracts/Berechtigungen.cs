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
/// <para><b>Woran die Stufe heute wirklich hängt.</b> Sie entscheidet über das <em>Ändern</em>:
/// Der Wächter in <c>SaveChanges</c> fragt die Kaskade, bevor er eine Änderung durchlässt. Was
/// jemand <em>sieht</em>, entscheidet dagegen allein der Abfragefilter — Haushalt, Eigentum,
/// Freigabe an der einzelnen Sache. Ein Modulrecht <see cref="None"/> nimmt heute also das
/// Schreiben und nicht das Sehen. Der Unterschied ist in
/// <c>docs/datenmodell-berechtigungen.md</c>, Abschnitt 7.6 festgehalten.</para>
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
        AppModule.Finanzen, AppModule.Dokumente, AppModule.Wohnen, AppModule.Fahrzeuge,
        AppModule.Gesundheit, AppModule.Beruf, AppModule.Steuern, AppModule.Aufgaben,
        AppModule.Auswertungen, AppModule.System,
    ];

    /// <summary>
    /// Wie ein Modul heißt.
    /// </summary>
    /// <remarks>
    /// Die Aufzählung ist selbst schon deutsch, darum steht hier keine Liste mit zehn Zeilen,
    /// die jede für sich „Finanzen“ auf „Finanzen“ abbildet. So etwas sieht aus, als täte es
    /// etwas, und muss beim Lesen Zeile für Zeile gegen die Aufzählung gehalten werden. Die
    /// Stelle bleibt trotzdem: Braucht ein Modul je einen anderen Anzeigenamen als seinen
    /// Bezeichner, steht sie hier und nicht verstreut auf den Screens.
    /// </remarks>
    public static string Name(AppModule modul) => modul.ToString();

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
