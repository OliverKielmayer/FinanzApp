namespace FinanzApp.Client.Components;

/// <summary>Was an einem Mailkonto geschehen ist.</summary>
/// <remarks>
/// Die Kontenverwaltung meldet nach oben, dass sich etwas geändert hat — aber nicht alle
/// Änderungen sind gleich. Wer speichert oder löscht, ist dort fertig; wer prüft, hat gerade
/// erst angefangen. Ohne diese Unterscheidung bliebe nur die Wahl zwischen „nie zurück"
/// (dann sieht es nach dem Speichern aus, als sei nichts geschehen) und „immer zurück"
/// (dann wirft „Prüfen" einen aus der Verwaltung, kaum dass das Ergebnis dasteht).
/// </remarks>
public enum MailAccountChange
{
    /// <summary>Ein Konto wurde angelegt oder geändert.</summary>
    Saved,

    /// <summary>Ein Konto wurde entfernt.</summary>
    Deleted,

    /// <summary>Ein Konto wurde angefragt, ohne es zu ändern.</summary>
    Probed,
}

/// <summary>Die eine Regel, wohin es nach einer Änderung zurückgeht.</summary>
public static class MailAccountChanges
{
    /// <summary>Ob die Verwaltung zugehen und der Eingang wieder erscheinen soll.</summary>
    /// <remarks>
    /// Solange die Verwaltung offen steht, ist der Eingang gar nicht gezeichnet. Er wird zwar
    /// neu geholt, aber niemand sieht es — und genau das wurde am 19.12.2026 berichtet: Der
    /// Ordner am Konto war längst geändert und der Abruf gelaufen, auf dem Schirm stand
    /// trotzdem weiter die Kontenliste.
    /// </remarks>
    public static bool BackToInbox(this MailAccountChange change)
        => change is not MailAccountChange.Probed;
}
