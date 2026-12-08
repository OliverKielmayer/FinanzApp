namespace FinanzApp.Shared.Contracts;

/// <summary>
/// Eine Zeile an einem Konto: ein Name, seine Stufe und — am Gemeinschaftskonto — sein
/// Einzahlungssoll.
/// </summary>
/// <param name="UserId">Der Berechtigte.</param>
/// <param name="Name">Sein Name, für die Klartextfolge der Freigabe.</param>
/// <param name="Level">
/// Wie weit er darf.
/// </param>
/// <param name="MonthlyTarget">
/// Sein Monatsbetrag am Gemeinschaftskonto — <c>null</c> heißt: nichts vereinbart.
/// </param>
/// <param name="DueDay">
/// Der Tag im Monat, an dem er fällig ist — <c>null</c> heißt: kein Termin vereinbart.
/// </param>
/// <remarks>
/// <para><b>Die Stufe steht seit Stufe 4 in der Tabelle und war bis zum 08.12.2026 nirgends
/// einstellbar</b> — jede Kontofreigabe war stillschweigend <c>Write</c>. Wer ein Konto
/// freigab, gab damit auch das Buchen frei, ohne gefragt zu werden.</para>
/// <para><see cref="AccessLevel.None"/> kommt hier nicht vor: Wer nichts darf, steht nicht in
/// der Liste. Eine Freigabe auf „nichts“ wäre nur ein umständlicher Weg, jemanden
/// auszutragen — und sie sähe in der Zeile aus wie eine Freigabe.</para>
/// <para><b>Zweierlei in einer Zeile</b>, und das ist Absicht: Beides hängt an derselben
/// Person am selben Konto. Getrennte Tabellen hätten zwei Wahrheiten darüber ergeben, wer an
/// diesem Konto hängt. Seit Entwurf 7.3 heißt eine Zeile in jedem Fall „diese Person sieht
/// das Konto“ — wer einzahlt, sieht es.</para>
/// </remarks>
public sealed record SharedWithDto(
    int UserId, string Name, AccessLevel Level, decimal? MonthlyTarget = null, int? DueDay = null);

/// <summary>Ob ein Konto ein Gemeinschaftskonto ist.</summary>
public sealed record JointAccountRequest(bool IsJointAccount);

/// <summary>
/// Das Einzahlungssoll einer Person an einem Gemeinschaftskonto.
/// </summary>
/// <param name="MonthlyTarget">Der Monatsbetrag — <c>null</c> heißt: nichts vereinbart.</param>
/// <param name="DueDay">Tag im Monat, 1 bis 31 — <c>null</c> heißt: kein Termin vereinbart.</param>
/// <remarks>
/// <b>Es gab diesen Weg bis zum 08.12.2026 nicht.</b> Die Anzeige stand seit dem Handoff
/// „Gemeinsame Immobilie“ vollständig da — Soll gegen Eingang, Jahresstand, Termin —, aber
/// gesetzt wurde das Soll nur in den Beispieldaten. Die beiden Beträge, die im Bestand standen,
/// müssen von Hand in die Datenbank geschrieben worden sein; als sie am 14.11.2026 verloren
/// gingen, gab es keinen Weg zurück.
/// </remarks>
public sealed record ContributionRequest(decimal? MonthlyTarget, int? DueDay);

/// <summary>Die Stufe einer bestehenden Freigabe ändern.</summary>
/// <remarks>
/// Eine Freigabe je Aufruf, wie bei den Modulrechten ein Modul je Aufruf. Die Antwort trägt
/// das ganze Konto zurück, und damit ist die Oberfläche nie im Ungewissen darüber, was gilt.
/// </remarks>
public sealed record ShareLevelRequest(AccessLevel Level);

/// <summary>Eine geänderte Freigabe.</summary>
/// <param name="Sharing">Die Stufe.</param>
/// <param name="UserIds">Die namentlich Berechtigten — nur bei <c>Named</c> ausgewertet.</param>
public sealed record AccountSharingRequest(SharingMode Sharing, IReadOnlyList<int> UserIds);

public sealed record AccountDto
{
    public required int Id { get; init; }
    public required string Name { get; init; }

    /// <summary>Kurzform für die Buchungsliste, z. B. „Sparkasse“.</summary>
    public required string ShortName { get; init; }

    /// <summary>IBAN bei Girokonten, sonst <c>null</c>.</summary>
    public string? Iban { get; init; }

    /// <summary>Nominalzins bei Tagesgeldkonten, sonst <c>null</c>.</summary>
    public decimal? InterestRatePercent { get; init; }

    /// <summary>Bisher gutgeschriebene Zinsen im laufenden Jahr.</summary>
    public decimal? InterestYearToDate { get; init; }

    public required decimal Balance { get; init; }

    /// <summary>Wem das Konto gehört. <c>null</c> bei Konten aus der Zeit vor den Freigaben.</summary>
    public int? OwnerUserId { get; init; }
    public string? OwnerName { get; init; }

    /// <summary>Ob der angemeldete Benutzer der Eigentümer ist — nur er darf die Freigabe ändern.</summary>
    public required bool IsMine { get; init; }

    /// <summary>
    /// Ob am Konto ein Bankzugang steht.
    /// </summary>
    /// <remarks>
    /// Nur ja oder nein. Benutzerkennung und Zugangsadresse bleiben am Server — die Oberfläche
    /// muss wissen, ob sie den Abruf anbieten kann, und sonst nichts. Ob der Zugang auch
    /// <em>vollständig</em> ist, sagt dieses Feld nicht; danach fragt die Seite erst, wenn
    /// jemand hinsieht.
    /// </remarks>
    public bool HasBankAccess { get; init; }

    public required SharingMode Sharing { get; init; }

    /// <summary>
    /// Gemeinschaftskonto — mehrere zahlen monatlich ein.
    /// </summary>
    /// <remarks>
    /// Steht seit dem 08.12.2026 neben <see cref="Sharing"/> statt als vierter Wert darin
    /// (Entwurf 7.3). Es ist eine fachliche Aussage und keine über den Zugriff: Ein
    /// Gemeinschaftskonto kann dem Haushalt offenstehen, benannt sein oder privat.
    /// </remarks>
    public bool IsJointAccount { get; init; }

    /// <summary>
    /// Die namentlich Berechtigten, wenn <see cref="Sharing"/> auf Named steht.
    /// </summary>
    /// <remarks>
    /// Namen statt eines fertigen Satzes: der Tag an der Kontozeile ist <em>perspektivisch</em> —
    /// dasselbe Konto heißt für den Eigentümer „geteilt mit Sabine“ und für Sabine „geteilt von
    /// Oliver“. Ein serverseitig fertiger Text wäre für eine der beiden Seiten falsch.
    /// </remarks>
    public IReadOnlyList<SharedWithDto> SharedWith { get; init; } = [];

    /// <summary>Stand des Saldos — die Oberfläche macht daraus „heute“ oder ein Datum.</summary>
    public required DateOnly BalanceAsOf { get; init; }

    /// <summary>
    /// Buchungen, die der jüngste Kontrollpunkt nicht mitzählt, obwohl sie erst nach ihm
    /// eingingen. <c>null</c>, wenn es keine gibt — der Normalfall.
    /// </summary>
    public UncountedBookingsDto? Uncounted { get; init; }
}

/// <summary>
/// Die Lücke, die ein Kontrollpunkt aufreißen kann — und die er sonst still verschluckt.
/// </summary>
/// <remarks>
/// <para><b>Wie sie entsteht.</b> Ein Kontrollpunkt sagt: An diesem Tag war es diese Zahl. Die
/// Rechnung zählt darum nur, was <em>nach</em> seinem Stichtag gebucht wurde — alles davor
/// steckt ja schon in der Zahl. Kommt aber später eine Buchung herein, deren Buchungstag auf
/// oder vor dem Stichtag liegt, war sie in der Zahl <em>nicht</em> drin und wird trotzdem nie
/// mitgezählt.</para>
/// <para><b>Nicht erfunden, passiert.</b> Ein Stand wurde eingetragen und kurz darauf ein
/// Auszug übernommen; dessen Buchungen trugen ältere Buchungstage und fehlten seitdem im
/// Saldo. Gemerkt hat es der Inhaber, nicht die Anwendung.</para>
/// <para><b>Gezählt, nicht gerechnet.</b> Die Anwendung addiert hier nichts dazu — ob die
/// Buchungen in der Zahl der Bank stecken, weiß nur die Bank. Sie sagt, dass etwas offen ist,
/// und überlässt die Entscheidung dem Inhaber: den Punkt zurücknehmen oder neu setzen.</para>
/// </remarks>
public sealed record UncountedBookingsDto
{
    public required int Count { get; init; }

    /// <summary>Vorzeichenbehaftet — die Summe kann in beide Richtungen fehlen.</summary>
    public required decimal Amount { get; init; }

    /// <summary>Der Stichtag des Kontrollpunkts, an dem sie hängenbleiben.</summary>
    public required DateOnly CheckpointAsOf { get; init; }
}

// ── Bankabruf ─────────────────────────────────────────────────────────────────────────────

/// <summary>
/// Was der Umsatzabruf braucht: die PIN und wahlweise einen Zeitraum.
/// </summary>
/// <remarks>
/// <para>Der Zeitraum ist freiwillig. Ohne ihn fragt der Abruf die letzten neunzig Tage ab —
/// weiter geben die meisten Banken ohnehin nicht her, und was doppelt kommt, erkennt die
/// Duplikatprüfung.</para>
/// <para>Eine eigene Anfrage und nicht dieselbe wie beim Saldo: Der Saldo kennt keinen
/// Zeitraum, und ein gemeinsames Feld, das bei der einen Hälfte der Aufrufe leer bleibt, sagt
/// niemandem mehr, wozu es da ist.</para>
/// </remarks>
/// <summary>
/// Was für eine Überweisung gebraucht wird.
/// </summary>
/// <remarks>
/// Die PIN kommt mit dem Auftrag und wird nirgends gespeichert — dieselbe Regel wie beim
/// Abruf. Sie lebt nur für den Dialog mit der Bank.
/// </remarks>
public sealed record TransferRequest
{
    public required int AccountId { get; init; }
    public required string Pin { get; init; }

    public required string ReceiverName { get; init; }
    public required string ReceiverIban { get; init; }

    /// <summary>Darf leer bleiben — im SEPA-Raum findet die Bank das Institut über die IBAN.</summary>
    public string? ReceiverBic { get; init; }

    public required decimal Amount { get; init; }
    public required string Purpose { get; init; }

    /// <summary>Der offene Posten, der damit bezahlt wird.</summary>
    public int? InvoiceId { get; init; }
}

/// <summary>Ein erteilter Überweisungsauftrag.</summary>
public sealed record TransferDto
{
    public required int Id { get; init; }
    public required int AccountId { get; init; }
    public required string ReceiverName { get; init; }
    public required string ReceiverIban { get; init; }
    public required decimal Amount { get; init; }
    public required string Purpose { get; init; }
    public required TransferState State { get; init; }
    public string? BankMessage { get; init; }
    public int? InvoiceId { get; init; }
    public required DateTime CreatedAt { get; init; }
}

/// <summary>Was zu einem offenen Posten schon bekannt ist, bevor jemand tippt.</summary>
public sealed record TransferDraftDto
{
    public required int InvoiceId { get; init; }

    /// <summary>Das Konto des Vertrags — leer, wenn keines feststeht.</summary>
    public int? AccountId { get; init; }

    public required string ReceiverName { get; init; }
    public required decimal Amount { get; init; }
    public required string Purpose { get; init; }

    /// <summary>
    /// Ob für diesen Posten schon ein Auftrag erteilt wurde.
    /// </summary>
    /// <remarks>
    /// Abgelehnte zählen nicht — sie sind nicht hinausgegangen. Alles andere schon, auch ein
    /// Auftrag ohne Antwort: Gerade bei dem ist die zweite Überweisung der teure Fehler.
    /// </remarks>
    public required bool AlreadyOrdered { get; init; }

    /// <summary>
    /// IBANs, die zu diesem Empfänger passen könnten — zum Antippen, nicht vorbelegt.
    /// </summary>
    /// <remarks>
    /// Vorbelegt wäre die Entscheidung schon gefallen, und zwar von einer Vermutung. Bei zwei
    /// Vorschlägen entscheidet der Mensch; bei einem auch.
    /// </remarks>
    public required IReadOnlyList<IbanSuggestionDto> IbanSuggestions { get; init; }
}

/// <summary>Ein Vorschlag, welche IBAN gemeint sein könnte — samt Herkunft.</summary>
/// <remarks>
/// Die Herkunft steht dabei, weil sie das Vertrauen begründet: Eine IBAN, an die schon
/// überwiesen wurde, ist durch die Wirklichkeit geprüft. Eine aus einem Belegtext nur durch
/// ihre Prüfziffer.
/// </remarks>
public sealed record IbanSuggestionDto
{
    public required string Iban { get; init; }

    /// <summary>Woher sie stammt — „Buchung“ oder „Beleg“.</summary>
    public required string Origin { get; init; }

    /// <summary>Was den Vorschlag stützt, in einem Satz.</summary>
    public required string Detail { get; init; }

    /// <summary>Ob schon einmal an sie überwiesen wurde.</summary>
    public required bool FromHistory { get; init; }
}

public sealed record StatementFetchRequest
{
    public required string Pin { get; init; }

    /// <summary>Erster Tag des Zeitraums. Leer heißt: neunzig Tage zurück.</summary>
    public DateOnly? From { get; init; }

    /// <summary>Letzter Tag des Zeitraums. Leer heißt: heute.</summary>
    public DateOnly? To { get; init; }
}

/// <summary>
/// Ein festgestellter Kontostand zu einem Stichtag.
/// </summary>
/// <remarks>
/// Beide Zahlen stehen nebeneinander, die der Bank und die der Anwendung. Die Differenz ist
/// nicht der Fehler, sondern der Befund: Sie beziffert, wie viel an Buchungen bis zu diesem Tag
/// fehlte oder zu viel dastand.
/// </remarks>
public sealed record BalanceCheckpointDto
{
    public required int Id { get; init; }
    public required int AccountId { get; init; }

    /// <summary>Der Tag, zu dem der Stand gilt.</summary>
    public required DateOnly AsOf { get; init; }

    /// <summary>Was tatsächlich auf dem Konto war.</summary>
    public required decimal Balance { get; init; }

    /// <summary>Was die Anwendung zu diesem Stichtag gerechnet hatte.</summary>
    public required decimal LedgerBalance { get; init; }

    public required BalanceCheckpointSource Source { get; init; }

    public string? Note { get; init; }

    public required DateTime CreatedAt { get; init; }

    /// <summary>Festgestellt minus gerechnet. Positiv heißt: es fehlten Eingänge.</summary>
    public decimal Difference => Balance - LedgerBalance;

    /// <summary>Ob beide Zahlen schon dasselbe sagten — dann war nichts auszugleichen.</summary>
    public bool WasAligned => Difference == 0m;
}

/// <summary>
/// Was ein neuer Kontrollpunkt braucht.
/// </summary>
/// <remarks>
/// Der Stichtag ist Pflicht und nicht vorbelegt: Ein Kontostand ohne Datum ist keine halbe
/// Auskunft, sondern gar keine. Wer den Stand von Hand abliest, liest ihn zu einem Tag ab.
/// </remarks>
public sealed record BalanceCheckpointRequest
{
    public required DateOnly AsOf { get; init; }

    public required decimal Balance { get; init; }

    /// <summary>
    /// Woher die Zahl stammt.
    /// </summary>
    /// <remarks>
    /// Vorbelegt mit „von Hand“, weil das der Weg ist, den ein Mensch nimmt. Die Oberfläche
    /// setzt ihn auf <c>BankFetch</c>, wenn der Wert aus einer Saldenabfrage übernommen wird.
    /// </remarks>
    public BalanceCheckpointSource Source { get; init; } = BalanceCheckpointSource.Manual;

    public string? Note { get; init; }
}
