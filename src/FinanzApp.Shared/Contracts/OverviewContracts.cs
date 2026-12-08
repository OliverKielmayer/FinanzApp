namespace FinanzApp.Shared.Contracts;

/// <summary>
/// Die Kennzahlen der Anwendung in einem Zug — Antwort von <c>GET /api/overview</c>.
/// </summary>
/// <remarks>
/// <para>Zwei Leser, nicht einer: die Seitennavigation nimmt <see cref="Nav"/> samt den drei
/// Zählern daneben, die Einstellungsseite nimmt Import, Dokumenttypen, Sicherheit und noch
/// einmal dieselben Zähler. Darum heißt der Typ nach dem, was er führt, und nicht nach einem
/// seiner beiden Leser — ein Name, der auf einen von zweien zeigt, ist in der anderen Hälfte
/// des Hauses eine Fehlauskunft.</para>
/// <para>Davor hießen Datei und Typ nach der Sammelseite „Mehr“. Die ist am 08.12.2026
/// entfallen, die Zahlen blieben — und ein Name, der auf nichts zeigt, ist eine Fährte.</para>
/// </remarks>
public sealed record AppOverviewDto
{
    public required PensionSummaryDto Pension { get; init; }
    public required LoanSummaryDto Loan { get; init; }
    public required ImportSummaryDto Import { get; init; }
    public required int CategoryCount { get; init; }
    public required int RuleCount { get; init; }

    /// <summary>Gepflegte Dokumenttypen — Kennzahl der Einstellungszeile.</summary>
    public required int DocumentTypeCount { get; init; }

    /// <summary>Benutzer im Haushalt — Untertitel der Zeile „Benutzer &amp; Anmeldung“.</summary>
    public required int HouseholdMemberCount { get; init; }

    /// <summary>Die Zahlen rechts in der Seitennavigation.</summary>
    public required NavCountsDto Nav { get; init; }
    public required SecuritySummaryDto Security { get; init; }
}

/// <summary>Die Zahlen rechts an den Einträgen der Seitennavigation.</summary>
/// <remarks>
/// <para>Einzige Ausnahme vom Namen: die Einstellungsseite leiht sich
/// <see cref="DocumentCount"/> für ihre Zeile „Dokumentablage“ — dieselbe Zahl, zweimal
/// gezeigt, nicht zweimal gerechnet.</para>
/// <para>Hieß bis zum 08.12.2026 <c>AreaCountsDto</c> und trug damit das Wort der am selben
/// Tag entfernten <c>ScreenCatalog.Areas</c> weiter — gleichlautend mit
/// <see cref="DocumentTypeOverviewDto.Areas"/>, das lebt und die Dokumentbereiche
/// führt.</para>
/// </remarks>
public sealed record NavCountsDto
{
    public required int DocumentCount { get; init; }
    public required int MissingFileCount { get; init; }
    /// <summary>Kapitalbildende Verträge — Bereich „Vorsorge &amp; Kapital“.</summary>
    public required int PensionCount { get; init; }

    /// <summary>Verträge ohne Vermögenswert — Bereich „Absicherung“.</summary>
    public required int ProtectionCount { get; init; }
    public required int OpenMedicalBillCount { get; init; }
    public required int PropertyCount { get; init; }
    public required int ContractCount { get; init; }
    public required int OpenTaskCount { get; init; }

    /// <summary>Noch nicht zugeordnete Scans.</summary>
    public required int ScanInboxCount { get; init; }

    /// <summary>Objekte im Bestand über alle Klassen — Kennzahl der Zeile „Alle Objekte“.</summary>
    public required int HoldingCount { get; init; }

    /// <summary>
    /// Das Nettovermögen — die Kennzahl des Bereichs „Vermögen“.
    /// </summary>
    /// <remarks>
    /// Sie kommt aus derselben Rechnung wie die Zahl auf dem Dashboard. Sie hier noch einmal
    /// zu rechnen hieße, zwei Wege zu derselben Größe zu haben — und dann steht eines Tages
    /// in der Navigation etwas anderes als eine Bildschirmbreite daneben.
    /// </remarks>
    public required decimal NetWorth { get; init; }

    /// <summary>Kategorien, die um mehr als die Schwelle steigen — Kennzahl der Auswertungen.</summary>
    public required int RisingCategoryCount { get; init; }

    /// <summary>
    /// Laufende Arbeitsverhältnisse — Kennzahl der Zeile „Arbeit &amp; Beruf“.
    /// </summary>
    /// <remarks>
    /// Ausdrücklich nur die laufenden, und die Zeile schreibt es dazu. Der Bestand-Chip zählt
    /// daneben alle Zeilen; ein nackter Zähler, der etwas anderes zählt als der neben ihm, ist
    /// ein Fehler.
    /// </remarks>
    public required int ActiveEmploymentCount { get; init; }
}

/// <summary>Kopfzahl der Vorsorge: Summe der erreichten Werte, immer mit Stichtag.</summary>
public sealed record PensionSummaryDto
{
    public required string Provider { get; init; }

    /// <summary>Summe der erreichten Werte — Rückkaufswert, Guthaben, Ansammlung.</summary>
    public required decimal TotalValue { get; init; }

    /// <summary>Ältester Stichtag. So alt ist die Summe mindestens.</summary>
    public required DateOnly ValuationDate { get; init; }
}

public sealed record LoanSummaryDto
{
    public required int LoanId { get; init; }
    public required string Lender { get; init; }
    public required decimal Installment { get; init; }

    /// <summary>Restschuld, positiv geführt.</summary>
    public required decimal RemainingDebt { get; init; }
}

public sealed record ImportSummaryDto
{
    public required int ProfileCount { get; init; }
    public required string Formats { get; init; }
}

public sealed record SecuritySummaryDto
{
    public required bool TwoFactorEnabled { get; init; }
    public required DateTime LastBackup { get; init; }
}
