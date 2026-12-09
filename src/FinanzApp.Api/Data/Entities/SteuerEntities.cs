using FinanzApp.Shared.Contracts;

namespace FinanzApp.Api.Data.Entities;

/// <summary>
/// Die Akte zu einem Steuerjahr.
/// </summary>
/// <remarks>
/// <para><b>Sie rechnet nichts.</b> Was absetzbar ist, leitet <c>TaxYearService</c> jedes Mal
/// neu aus Verträgen, Buchungen und PKV-Vorgängen ab — der Grund steht dort: Zwei Quellen für
/// dieselbe Aussage waren schon einmal der Fehler, als PKV-Bilanz und Steuerbericht
/// verschiedene Zahlen nannten, weil eine davon abgetippt war.</para>
/// <para>Diese Akte hält fest, was mit dem gerechneten Stand <em>geschah</em>: wann abgegeben,
/// wann beschieden, was heraussprang. Das kann keine Ableitung wissen, denn es steht in einem
/// Brief vom Finanzamt und nirgends sonst.</para>
/// <para>Es gibt sie erst, wenn jemand etwas einträgt. Ein Jahr ohne Akte ist offen — leere
/// Zeilen für jedes Jahr seit 2019 anzulegen behauptete eine Beschäftigung, die nie stattfand.</para>
/// </remarks>
public sealed class TaxYear : IHouseholdOwned
{
    public int Id { get; set; }

    public int HouseholdId { get; set; }

    /// <summary>Das Jahr, um das es geht — nicht das Jahr der Abgabe.</summary>
    public int Year { get; set; }

    public TaxYearStatus Status { get; set; } = TaxYearStatus.Open;

    /// <summary>Wann abgegeben wurde.</summary>
    public DateOnly? FiledOn { get; set; }

    /// <summary>Das Datum auf dem Bescheid.</summary>
    public DateOnly? AssessedOn { get; set; }

    /// <summary>
    /// Was herauskam — positiv Erstattung, negativ Nachzahlung.
    /// </summary>
    /// <remarks>
    /// Ein Feld und nicht zwei. Zwei Felder lassen die Frage offen, was gilt, wenn beide gefüllt
    /// sind; ein Vorzeichen lässt sie nicht zu. Die Oberfläche nennt das Wort dazu, damit
    /// niemand das Minus übersieht.
    /// </remarks>
    public decimal? Result { get; set; }

    /// <summary>Was man im Folgejahr nachschlagen will: der Steuerberater, eine Rückfrage.</summary>
    public string? Note { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }
}
