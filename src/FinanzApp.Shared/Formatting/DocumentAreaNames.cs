using FinanzApp.Shared.Contracts;

namespace FinanzApp.Shared.Formatting;

/// <summary>
/// Die Bereiche der Ablage im Klartext.
/// </summary>
/// <remarks>
/// <para>Bewusst <em>nicht</em> der Ordnername aus <c>DocumentPathService.FolderFor</c>: Der muss
/// auf der Platte stabil bleiben, weil ein umbenannter Ordner jeden hinterlegten Pfad
/// entwertete. Diese Beschriftung darf jederzeit umformuliert werden.</para>
/// <para>Hier und nicht dreimal verteilt. Vorher stand sie in der Typenverwaltung, in der
/// Auswertung und in der Dokumentliste — und war schon auseinandergelaufen: zweimal
/// „Versicherung“, einmal „Absicherung“. Derselbe Bereich hieß also je nach Bildschirm anders,
/// und niemand konnte sagen, welches der richtige Name war.</para>
/// </remarks>
public static class DocumentAreaNames
{
    /// <summary>Alle Bereiche in der Reihenfolge, in der sie als Chipreihe stehen.</summary>
    /// <remarks>
    /// <para>Neben den Namen und nicht neben einem der beiden Schirme: Die Typenverwaltung
    /// zählt damit ihre Bereichsreihe, der Prüfschirm zeichnet damit seine Wahl. Standen
    /// zwei Listen da, trug ein neuer Bereich sich irgendwann nur in eine ein — und der
    /// andere Schirm kennte ihn nicht, ohne dass etwas bricht.</para>
    /// <para><c>Other</c> steht hinten. Er ist kein Bereich neben den anderen, sondern das,
    /// was übrig bleibt; vorn gereiht wäre er ein Angebot.</para>
    /// </remarks>
    public static readonly IReadOnlyList<DocumentArea> All =
    [
        DocumentArea.Work,
        DocumentArea.Insurance,
        DocumentArea.Health,
        DocumentArea.Housing,
        DocumentArea.Finance,
        DocumentArea.Vehicle,
        DocumentArea.Personal,
        DocumentArea.Other,
    ];

    public static string Label(DocumentArea area) => area switch
    {
        DocumentArea.Insurance => "Versicherung",
        DocumentArea.Health => "Gesundheit",
        DocumentArea.Housing => "Wohnen",
        DocumentArea.Work => "Arbeit",
        DocumentArea.Finance => "Finanzen",
        DocumentArea.Vehicle => "Fahrzeuge",
        DocumentArea.Personal => "Persönlich",
        _ => "Sonstiges",
    };
}
