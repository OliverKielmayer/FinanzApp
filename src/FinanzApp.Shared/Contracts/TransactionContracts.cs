namespace FinanzApp.Shared.Contracts;

/// <summary>Eine eigene Notiz an einer Buchung.</summary>
/// <remarks>
/// <para><b>Leer heisst: weg.</b> Ein leeres Feld ist die einzige Geste, die jemand
/// natuerlich fuer „die Notiz soll nicht mehr dastehen" macht. Ein eigener Loeschknopf
/// daneben waere ein zweiter Weg zu derselben Zeile.</para>
/// <para><b>Der Zahlungspartner bleibt, wie er ist.</b> Bei einer von Hand erfassten Buchung
/// hat die Notiz bei der Anlage eine zweite Aufgabe — sie wird dort zum Namen des Partners,
/// wenn keiner angegeben ist. Nachtraeglich den Namen mitzuaendern waere eine Wirkung, die
/// niemand an einem Notizfeld erwartet.</para>
/// </remarks>
public sealed record SetTransactionNoteRequest
{
    public string? Note { get; init; }
}

public sealed record TransactionDto
{
    public required int Id { get; init; }
    public required DateOnly BookingDate { get; init; }
    public required string Payee { get; init; }
    public required TransactionKind Kind { get; init; }

    /// <summary>Vorzeichenbehaftet: Ausgaben und abgehende Umbuchungen negativ.</summary>
    public required decimal Amount { get; init; }

    public int? CategoryId { get; init; }
    public string? CategoryName { get; init; }
    public required int AccountId { get; init; }
    public required string AccountName { get; init; }
    public required string AccountShortName { get; init; }
    public string? Note { get; init; }

    /// <summary>Die Importreferenz, sofern sie beim Import behalten wurde.</summary>
    public string? ImportReference { get; init; }

    /// <summary>
    /// Die Auszugsfelder, so wie sie an der Buchung stehen.
    /// </summary>
    /// <remarks>
    /// Gelesen wird ausschließlich, was gespeichert wurde — nie eine Nachschlagetabelle über den
    /// Empfängernamen. Sonst trüge auch eine von Hand erfasste Buchung plötzlich Auszugsdaten samt
    /// erfundener Referenz.
    /// </remarks>
    public StatementDetailsDto? Details { get; init; }

    /// <summary>
    /// Die Anschaffung, die aus dieser Buchung entstanden ist — <c>null</c>, wenn keine.
    /// </summary>
    /// <remarks>
    /// Die Buchung war der Anlass: Eine Bestellung fällt meist erst auf, wenn die Abbuchung im
    /// Konto steht. Danach fehlte der Rückweg — an der Buchung stand weiter der Knopf
    /// „Als Anschaffung erfassen“, als wäre nie eine erfasst worden, und wer nachsehen wollte,
    /// musste sie in der Liste der Anschaffungen suchen.
    /// </remarks>
    public TransactionPurchaseDto? Purchase { get; init; }

    /// <summary>Ob überhaupt etwas aus einem Auszug an der Buchung steht.</summary>
    public bool HasStatementData => ImportReference is not null || Details is not null;

    /// <summary>Umbuchungen brauchen keine Kategorie und gelten nie als „nicht zugeordnet“.</summary>
    /// <remarks>
    /// Umbuchung und Einlage tragen keine Kategorie und fehlen deshalb nicht — sie zählen auch
    /// nicht in die Triage.
    /// </remarks>
    public bool IsUncategorized
        => Kind is TransactionKind.Expense or TransactionKind.Income && CategoryId is null;
}

/// <summary>Die Anschaffung an einer Buchung, so viel wie die Detailspalte braucht.</summary>
/// <remarks>
/// Name und Nummer, sonst nichts. Betrag und Tag stehen an der Buchung darüber schon — sie
/// hier zu wiederholen hieße, zwei Zahlen nebeneinander zu stellen, die auseinanderlaufen
/// können: Eine Anschaffung darf einen anderen Preis tragen als die Abbuchung, etwa bei einer
/// Teilzahlung.
/// </remarks>
public sealed record TransactionPurchaseDto
{
    public required int Id { get; init; }
    public required string Name { get; init; }
}

/// <summary>Eine Seite der Buchungsliste inklusive der Zähler für Kopfzeile und Triage-Banner.</summary>
public sealed record TransactionPageDto
{
    public required IReadOnlyList<TransactionDto> Items { get; init; }

    /// <summary>Treffer der aktuellen Suche.</summary>
    public required int FilteredCount { get; init; }

    /// <summary>
    /// Der Name des Objekts, auf das gefiltert wurde — sonst <c>null</c>.
    /// </summary>
    /// <remarks>
    /// Der Name kommt von hier und nicht aus einem zweiten Abruf des Clients: Ein Filter, der
    /// „Objekt 7“ anzeigt, ist für den Leser keiner, und zwei Abrufe könnten auseinanderlaufen
    /// — der Filter zeigte dann den Namen eines Objekts, nach dem gar nicht gefiltert wurde.
    /// Steht hier nichts, obwohl gefiltert wurde, gibt es das Objekt nicht.
    /// </remarks>
    public string? PropertyName { get; init; }

    /// <summary>Buchungen insgesamt, ohne Suchfilter.</summary>
    public required int TotalCount { get; init; }

    /// <summary>Buchungen ohne Kategorie, ohne Suchfilter.</summary>
    public required int UncategorizedCount { get; init; }

    /// <summary>
    /// Buchungen ohne Kategorie <em>im gewählten Ausschnitt</em> — das speist das Triage-Banner.
    /// </summary>
    /// <remarks>
    /// Der Handoff verlangt den Bezug auf die sichtbare Menge: ein Banner über fünf
    /// unkategorisierte Buchungen, von denen der Filter keine einzige zeigt, wäre eine
    /// Aufforderung ins Leere.
    /// </remarks>
    public required int FilteredUncategorizedCount { get; init; }

    /// <summary>Summen über den sichtbaren Ausschnitt.</summary>
    public required TransactionTotalsDto Totals { get; init; }
}

/// <summary>
/// Einnahmen, Ausgaben und Saldo des sichtbaren Ausschnitts.
/// </summary>
/// <remarks>
/// Umbuchungen zählen in keiner der drei Zahlen mit: Geld, das von einem eigenen Konto auf ein
/// anderes wandert, ist weder Einnahme noch Ausgabe. Sie werden deshalb nur gezählt, nicht summiert.
/// </remarks>
public sealed record TransactionTotalsDto
{
    public required decimal Income { get; init; }

    /// <summary>Positiv geführt — das Vorzeichen steht in der Beschriftung.</summary>
    public required decimal Expense { get; init; }

    public required decimal Balance { get; init; }

    /// <summary>Wie viele Umbuchungen im Ausschnitt liegen, die hier bewusst nicht mitzählen.</summary>
    public required int TransferCount { get; init; }

    /// <summary>
    /// Was diese Umbuchungen zusammen ausmachen, vorzeichenbehaftet.
    /// </summary>
    /// <remarks>
    /// <para><b>Die Zeile, die zwei Zahlen zusammenbringt.</b> Oben steht der Kontostand, unten
    /// der Saldo des Ausschnitts — und dazwischen klaffte eine Lücke, für die es keine
    /// Erklärung auf dem Schirm gab: ein tief negativer Saldo neben einem kleinen, freundlichen
    /// Kontostand. Die Differenz waren Umbuchungen, von denen die Karte nur die Anzahl nannte.
    /// Wer ein Haus kauft, schiebt sechsstellige Beträge zwischen eigenen Konten hin und her;
    /// die Karte sah danach aus, als sei das Konto um diesen Betrag im Minus.</para>
    /// <para>Sie zählen weiter in keiner der drei Zahlen mit — das ist richtig und bleibt. Aber
    /// ihre Summe zu verschweigen heißt, den Leser mit einer Differenz allein zu lassen, die er
    /// nicht ausrechnen kann.</para>
    /// </remarks>
    public required decimal TransferAmount { get; init; }
}

public sealed record CreateTransactionRequest
{
    /// <summary>Vom Client vergebener Schlüssel. Ein erneuter Aufruf mit demselben Schlüssel
    /// liefert die bereits angelegte Buchung zurück, statt eine zweite anzulegen.</summary>
    public required Guid RequestKey { get; init; }

    public required TransactionKind Kind { get; init; }

    /// <summary>Betrag ohne Vorzeichen; das Vorzeichen ergibt sich aus <see cref="Kind"/>.</summary>
    public required decimal Amount { get; init; }

    public required int AccountId { get; init; }
    public int? CategoryId { get; init; }
    public string? Note { get; init; }
    public DateOnly? BookingDate { get; init; }

    /// <summary>
    /// Wer eingezahlt hat — Pflicht bei einer Einlage, sonst ohne Bedeutung.
    /// </summary>
    /// <remarks>
    /// Ohne Person ließe sich die Einlage niemandem zurechnen, und genau davon lebt der
    /// Ausgleichsstand.
    /// </remarks>
    public int? DepositUserId { get; init; }

    /// <summary>Für welches Objekt eingezahlt wurde — Pflicht bei einer Einlage.</summary>
    public int? PropertyId { get; init; }
}

/// <summary>Stapelvergabe: eine Kategorie für mehrere Buchungen auf einmal.</summary>
public sealed record BatchAssignRequest
{
    public required IReadOnlyList<int> TransactionIds { get; init; }

    public int? CategoryId { get; init; }

    /// <summary>
    /// Stuft alle gewählten Buchungen als Umbuchung ein. Nur so werden bestehende Umbuchungen
    /// überhaupt angefasst.
    /// </summary>
    public bool MarkAsTransfer { get; init; }

    /// <summary>Stuft alle gewählten Buchungen als Einlage derselben Person ein.</summary>
    public bool MarkAsDeposit { get; init; }

    /// <summary>Wer eingezahlt hat. Pflicht bei <see cref="MarkAsDeposit"/>.</summary>
    public int? DepositUserId { get; init; }

    /// <summary>Für welches Objekt — nur nötig, wenn die Person an mehr als einem beteiligt ist.</summary>
    public int? PropertyId { get; init; }
}

/// <summary>
/// Was die Stapelvergabe getan hat — und was sie bewusst nicht angefasst hat.
/// </summary>
/// <remarks>
/// Die fachliche Regel des Handoffs: <b>Umbuchungen bleiben unverändert</b>, sofern nicht
/// ausdrücklich „Umbuchung“ gewählt wurde. Eine Umbuchung ist keine Ausgabe; sie nachträglich
/// in eine Kategorie zu zwingen, verfälschte jede Auswertung. Die Meldung nennt deshalb beides.
/// </remarks>
public sealed record BatchAssignResultDto
{
    /// <summary>Wie viele Buchungen die Kategorie bekommen haben.</summary>
    public required int Assigned { get; init; }

    /// <summary>Wie viele Umbuchungen unangetastet blieben.</summary>
    public required int ProtectedTransfers { get; init; }

    /// <summary>Der Satz für die Meldung, z. B. „6 × Wohnen · 1 Umbuchung geschützt“.</summary>
    public required string Message { get; init; }

    public required IReadOnlyList<TransactionDto> Items { get; init; }
}

public sealed record AssignCategoryRequest
{
    /// <summary><c>null</c> hebt die Zuordnung wieder auf.</summary>
    public int? CategoryId { get; init; }

    /// <summary>Legt zusätzlich eine Regel auf dem Empfänger-Präfix an.</summary>
    public bool CreateRule { get; init; }

    /// <summary>Stuft die Buchung als Umbuchung ein statt ihr eine Kategorie zu geben.
    /// Schließt <see cref="CategoryId"/> aus.</summary>
    public bool MarkAsTransfer { get; init; }

    /// <summary>
    /// Stuft die Buchung als <b>Einlage</b> auf ein Gemeinschaftskonto ein.
    /// </summary>
    /// <remarks>
    /// <para>Bisher ging das nur beim Erfassen von Hand. Eine eingelesene Einzahlung ließ sich
    /// nur als Umbuchung markieren — damit war sie wenigstens keine Einnahme, tauchte aber in
    /// der Beteiligungsrechnung nicht auf. Wer seine Einlagen importiert, hatte die
    /// Gegenüberstellung von Soll und Eingang also leer.</para>
    /// <para>Braucht <see cref="DepositUserId"/>: eine Einlage ohne Person ließe sich niemandem
    /// zurechnen.</para>
    /// </remarks>
    public bool MarkAsDeposit { get; init; }

    /// <summary>Wer eingezahlt hat. Pflicht bei <see cref="MarkAsDeposit"/>.</summary>
    public int? DepositUserId { get; init; }

    /// <summary>
    /// Für welches Objekt. Nur nötig, wenn die Person an mehr als einem beteiligt ist.
    /// </summary>
    public int? PropertyId { get; init; }
}
