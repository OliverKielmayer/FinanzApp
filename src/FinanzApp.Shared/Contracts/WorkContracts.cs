namespace FinanzApp.Shared.Contracts;

/// <summary>Eine Zeile im Vorgänge-Tab.</summary>
public sealed record TaskItemDto
{
    public required int Id { get; init; }
    public required string Title { get; init; }

    /// <summary>Ob den Titel ein Mensch gegeben hat — dann folgt er dem Bestand nicht mehr.</summary>
    public bool TitleEdited { get; init; }

    public string? Detail { get; init; }

    /// <summary>
    /// Ob zu diesem Vorgang eine Mail aufgehoben ist.
    /// </summary>
    /// <remarks>
    /// Nur das Ja oder Nein, nicht der Text: Der Knopf muss wissen, ob er dasteht, und sonst
    /// nichts. Gelesen wird die Mail über einen eigenen Aufruf, siehe <see cref="TaskMailDto"/>.
    /// </remarks>
    public required bool HasMail { get; init; }

    /// <summary>
    /// Der Tag, an dem der Vorgang entstand.
    /// </summary>
    /// <remarks>
    /// <para>Er steht an der Zeile, weil zwei Zeilen zu <em>derselben</em> Sache sonst gleich
    /// alt aussehen. Genau das trat am 14.12.2026 am lebenden Bestand ein: Eine wieder
    /// eingeworfene Mail erzeugte einen zweiten Vorgang, und auf dem Schirm trugen beide
    /// dasselbe Datum — das der Mail. Welcher der neue war, stand nirgends.</para>
    /// <para><b>Ein Tag und kein Zeitpunkt.</b> Die Uhrzeit beantwortet keine Frage, die in
    /// einer Liste gestellt wird, und sie legte sich als zweite Zahl neben die Frist.</para>
    /// </remarks>
    public required DateOnly CreatedOn { get; init; }

    public DateOnly? DueOn { get; init; }
    public required TaskState State { get; init; }
    public required TaskSource Source { get; init; }

    /// <summary>Was zu tun ist. <see cref="TaskKind.None"/> heisst: nur merken.</summary>
    public TaskKind Kind { get; init; }
    public LinkTargetType? SourceType { get; init; }
    public int? SourceId { get; init; }

    /// <summary>Betrag, wenn der Vorgang einen trägt — Erstattung, Rechnung.</summary>
    public decimal? Amount { get; init; }

    /// <summary>In welchem Takt der Vorgang wiederkehrt. <c>null</c> heißt: einmal.</summary>
    public RecurrenceUnit? RepeatUnit { get; init; }

    /// <summary>Wie viele Einheiten zwischen zwei Fälligkeiten liegen.</summary>
    public int RepeatEvery { get; init; } = 1;

    /// <summary>Tage seit der Fälligkeit. 0 oder kleiner heißt: noch nicht überfällig.</summary>
    public required int DaysOverdue { get; init; }

    /// <summary>Wie wichtig der Vorgang ist.</summary>
    public TaskPriority Priority { get; init; }

    /// <summary>Wie viele Tage vor der Frist er nach vorn rücken soll, oder <c>null</c>.</summary>
    public int? RemindDaysBefore { get; init; }

    /// <summary>
    /// Ob die Erinnerung heute greift.
    /// </summary>
    /// <remarks>
    /// Gerechnet beim Lesen, nicht gespeichert: Sonst hängt die Antwort daran, wann zuletzt
    /// jemand etwas geschrieben hat, und ein Bestand, den eine Woche niemand anfasst, erinnert
    /// an nichts.
    /// </remarks>
    public bool RemindsNow { get; init; }

    public bool IsOverdue => DaysOverdue > 0 && State != TaskState.Done;

    /// <summary>
    /// Darf dieser Vorgang von Hand abgehakt werden?
    /// </summary>
    /// <remarks>
    /// <para><b>Abhaken darf, wer sonst niemanden hat.</b> Die meisten Vorgänge spiegeln den
    /// Stand eines Objekts — eine offene Rechnung, eine nicht eingereichte Arztrechnung, eine
    /// Kündigungsfrist. Sie schließen sich dort, wo dieser Stand sich ändert. Hier abgehakt
    /// hieße: Die Rechnung bleibt offen, und der einzige Hinweis darauf ist weg — und da ein
    /// erledigter Vorgang nicht wiederbelebt wird, käme er auch nicht zurück.</para>
    /// <para>Ein Schreiben hat kein solches Objekt. Was es verlangt, steht auf dem Papier und
    /// sonst nirgends; ob es jemand getan hat, weiß nur er selbst. Dasselbe gilt für eine
    /// Aufgabe, die jemand von Hand angelegt hat.</para>
    /// <para><b>Und für einen Beleg, dessen Werte nicht ins Objekt gehören.</b> Ein
    /// <see cref="TaskSource.DocumentValuesOpen"/>-Vorgang spiegelt zwar einen Stand — die
    /// gelesenen Angaben stehen noch nicht im Objekt —, aber dieser Stand ändert sich bei
    /// manchen Belegen nie, weil er sich nicht ändern <em>soll</em>: ein Auftrag, dessen
    /// Bestätigung längst übernommen ist; ein zweites Schreiben zum selben Monat. Ohne Knopf
    /// stünde die Zeile für immer in der Liste und sagte bei jedem Blick dasselbe Falsche.</para>
    /// <para>Abgehakt ist hier nicht verschwunden: Die Zeile steht unter „Erledigt“ weiter da,
    /// mit dem Zeitpunkt. Zurückholen lässt sie sich nicht — <c>Upsert</c> belebt eine
    /// erledigte Aufgabe nicht wieder —, und genau deshalb heißt der Knopf an dieser Zeile
    /// nicht „Erledigt“: Übernommen wurde nichts, und das darf er nicht behaupten.</para>
    /// </remarks>
    public bool CanComplete => State != TaskState.Done
        && Source is TaskSource.Manual or TaskSource.DocumentAction
            or TaskSource.DocumentValuesOpen;

    /// <summary>
    /// Buchungen, die diese Forderung bezahlt haben könnten.
    /// </summary>
    /// <remarks>
    /// Nur Vorschläge: Was eindeutig belegt war, ist längst zugeordnet und der Vorgang
    /// geschlossen — hier steht, was übrig blieb und wofür ein Mensch gebraucht wird. Leer ist
    /// der Normalfall.
    /// </remarks>
    public IReadOnlyList<TaskPaymentDto> PaymentSuggestions { get; init; } = [];
}

/// <summary>Einem Vorgang einen Beleg aus der Ablage zuordnen — oder keinen mehr.</summary>
/// <remarks>
/// <para><c>null</c> löst die Zuordnung wieder. Wer falsch gegriffen hat, soll es zurücknehmen
/// können; eine Verknüpfung, die nur entsteht und nie vergeht, lädt zum Nichtstun ein.</para>
/// </remarks>
public sealed record LinkTaskDocumentRequest
{
    public int? DocumentId { get; init; }
}

/// <summary>Frist und Vorlauf an einem bestehenden Vorgang nachtragen.</summary>
/// <remarks>
/// Beides in einem Zug, weil der Vorlauf ohne Frist nichts ergibt: Zwei Abrufe koennten
/// zwischendurch einen Zustand hinterlassen, den der Dienst gar nicht zulaesst.
/// <c>null</c> in beiden nimmt Frist und Erinnerung weg.
/// </remarks>
public sealed record SetTaskDueRequest
{
    public DateOnly? DueOn { get; init; }
    public int? RemindDaysBefore { get; init; }
}

/// <summary>Setzt, was an einem Vorgang zu tun ist.</summary>
public sealed record SetTaskKindRequest
{
    public required TaskKind Kind { get; init; }
}

/// <summary>Einem Vorgang einen anderen Titel geben.</summary>
public sealed record RenameTaskRequest
{
    public required string Title { get; init; }
}

/// <summary>Eine Buchung, die zu einer Forderung aus einem Schreiben passt.</summary>
/// <remarks>
/// Verwendungszweck und Empfänger stehen dabei, weil nur sie die Entscheidung tragen: Betrag
/// und Tag passen bei jedem Vorschlag, sonst stünde er nicht da.
/// </remarks>
public sealed record TaskPaymentDto
{
    public required int TransactionId { get; init; }
    public required DateOnly BookedOn { get; init; }
    public required decimal Amount { get; init; }
    public string? Payee { get; init; }
    public string? Purpose { get; init; }

    /// <summary>
    /// Die Nummer, die in Verwendungszweck und Beleg steht — oder <c>null</c>.
    /// </summary>
    /// <remarks>
    /// Steht hier nichts, passt nur der Betrag im Zeitraum. Das kann jede andere Zahlung
    /// derselben Höhe auch, und deshalb ist dieser Vorschlag einer und keine Feststellung.
    /// </remarks>
    public string? Evidence { get; init; }
}

public sealed record TaskListDto
{
    public required IReadOnlyList<TaskItemDto> Items { get; init; }
    public required int OpenCount { get; init; }
    public required int WaitingCount { get; init; }
    public required int DoneCount { get; init; }
}

// ── Das Postfach ───────────────────────────────────────────────────────────────────────────

/// <summary>
/// Ein hinterlegtes Mailkonto — ohne Kennwort.
/// </summary>
/// <remarks>
/// <b>Hier gibt es mit Absicht kein Kennwortfeld.</b> Was nicht im Vertrag steht, kann der
/// Server nicht versehentlich herausgeben und der Browser nicht zwischenspeichern. Zum
/// Ändern wird es neu getippt; wer das Feld leer lässt, behält das alte.
/// </remarks>
public sealed record MailAccountDto
{
    public required int Id { get; init; }
    public required string Label { get; init; }
    public required string Host { get; init; }
    public required int Port { get; init; }
    public required bool UseSsl { get; init; }
    public required string Username { get; init; }
    public required string Folder { get; init; }

    /// <summary>Wann zuletzt eine Verbindung zustande kam.</summary>
    public DateTime? LastSeenAt { get; init; }

    /// <summary>Was beim letzten Versuch schiefging — oder <c>null</c>.</summary>
    public string? LastError { get; init; }

    /// <summary>Gesetzt, solange der Server die Anmeldung abgelehnt hat.</summary>
    /// <remarks>
    /// Für die Anzeige: Ein Konto mit Marke wird nicht mehr von selbst angefragt, und das
    /// soll dastehen — sonst sieht es aus, als werde es weiter versucht.
    /// </remarks>
    public DateTime? AuthRejectedAt { get; init; }
}

/// <summary>Ein Konto eintragen oder ändern.</summary>
/// <remarks>
/// <paramref name="Secret"/> ist der einzige Weg, auf dem ein Kennwort hereinkommt, und es
/// geht nie wieder hinaus. Beim Ändern darf es leer bleiben — dann bleibt das hinterlegte
/// stehen.
/// </remarks>
public sealed record SaveMailAccountRequest
{
    public required string Label { get; init; }
    public required string Host { get; init; }
    public required int Port { get; init; }
    public required bool UseSsl { get; init; }
    public required string Username { get; init; }
    public string? Secret { get; init; }

    /// <summary>Leer heißt Posteingang.</summary>
    public string? Folder { get; init; }
}

/// <summary>Was beim Nachsehen herauskam.</summary>
public sealed record MailProbeDto
{
    public required bool Ok { get; init; }

    /// <summary>Wie viele Nachrichten im Ordner liegen.</summary>
    public required int Count { get; init; }

    public string? Problem { get; init; }
}

/// <summary>Ein Ordner des Postfachs, als Ziel zum Verschieben.</summary>
public sealed record MailFolderDto
{
    /// <summary>
    /// Der volle Pfad, mit dem der Server ihn kennt.
    /// </summary>
    /// <remarks>
    /// Das ist der Wert, der zurückkommen muss. Der Name allein ist bei verschachtelten
    /// Ordnern mehrdeutig — „Rechnungen“ kann unter zwei Eltern hängen.
    /// </remarks>
    public required string Path { get; init; }

    public required string Name { get; init; }

    /// <summary>Wie tief er hängt — für die Einrückung in der Auswahl.</summary>
    public required int Depth { get; init; }
}

/// <summary>Wohin eine Nachricht soll.</summary>
public sealed record MoveMailRequest
{
    public required string Folder { get; init; }
}

/// <summary>Eine Zeile im Eingang.</summary>
public sealed record MailHeadlineDto
{
    /// <summary>
    /// Die Nummer der Nachricht im Ordner.
    /// </summary>
    /// <remarks>
    /// Gilt nur in diesem Ordner und nur so lange, wie die Nachricht darin liegt. Wer sie
    /// aufhebt und später wiederverwendet, greift ins Leere oder auf eine andere Mail.
    /// </remarks>
    public required uint Uid { get; init; }

    public required string Subject { get; init; }
    public required string From { get; init; }
    public required DateTimeOffset SentAt { get; init; }
    public required bool Seen { get; init; }
    public required int Attachments { get; init; }
}

/// <summary>Der Eingang eines Kontos.</summary>
public sealed record MailInboxDto
{
    public required int AccountId { get; init; }
    public required string Label { get; init; }
    public required IReadOnlyList<MailHeadlineDto> Items { get; init; }
}

/// <summary>Eine geöffnete Nachricht.</summary>
public sealed record MailMessageDto
{
    public required uint Uid { get; init; }
    public required string Subject { get; init; }
    public required string From { get; init; }
    public required DateTimeOffset SentAt { get; init; }
    public required int Attachments { get; init; }
    public required string Body { get; init; }
    public required bool FromHtml { get; init; }
}

/// <summary>
/// Die Mail eines Vorgangs, zum Lesen.
/// </summary>
/// <remarks>
/// <b>Eigener Aufruf und nicht an der Zeile.</b> Die Liste wird bei jedem Seitenaufruf ganz
/// geladen; hingen die Texte an den Zeilen, lägen bei achtunddreißig Vorgängen achtunddreißig
/// Mailtexte mit auf der Leitung, von denen höchstens einer gelesen wird.
/// </remarks>
public sealed record TaskMailDto
{
    public required string Subject { get; init; }
    public required string From { get; init; }
    public required DateTime SentAt { get; init; }
    public required string Body { get; init; }

    /// <summary>
    /// Ob der Text aus einer HTML-Fassung gewonnen wurde.
    /// </summary>
    /// <remarks>
    /// Gehört an die Anzeige. Aus HTML gewonnener Text verliert Tabellen und Einrückungen, und
    /// wer eine zerrupfte Rechnung sieht, soll wissen, dass nicht die Mail kaputt ist.
    /// </remarks>
    public required bool FromHtml { get; init; }
}

/// <summary>
/// Die Mail, aus der ein Vorgang entsteht — mit ihrem Text.
/// </summary>
/// <remarks>
/// <para>Sie reist mit dem Anlegen und nicht in einem zweiten Aufruf. Zwei Aufrufe hiessen:
/// Der Vorgang kann stehen und die Mail trotzdem fehlen, wenn der zweite scheitert — und dann
/// stünde wieder eine Zeile da, von der niemand weiss, worum es geht.</para>
/// <para><see cref="MessageId"/> dient zugleich der Wiedererkennung. Dieselbe Mail ein zweites
/// Mal eingeworfen bekommt keinen zweiten Vorgang.</para>
/// </remarks>
/// <summary>
/// Was aus einer uebernommenen Mail geworden ist.
/// </summary>
/// <remarks>
/// Zwei Ausgaenge, und sie schliessen einander aus. Brachte die Mail Anhaenge, liegen die
/// jetzt im Eingang und warten auf die Durchsicht — ein Vorgang entsteht erst dort, wenn
/// jemand Handlungsbedarf sieht. Brachte sie keine, ist die Mail selbst die Sache und wird
/// gleich zum Vorgang: Es gaebe nichts anzusehen.
/// </remarks>
public sealed record MailIntakeResultDto
{
    /// <summary>Wie viele Anhaenge jetzt im Eingang liegen.</summary>
    public required int Documents { get; init; }

    /// <summary>Der Vorgang — nur, wenn die Mail ohne Anhang kam.</summary>
    public TaskItemDto? Task { get; init; }

    /// <summary>
    /// Der Verteiler, an dem die Mail vermerkt wurde, statt einen Vorgang zu erzeugen.
    /// </summary>
    /// <remarks>
    /// Gesetzt heisst: Die Mail trug einen Abmeldekopf und steht nicht auf der Liste zum
    /// Behalten. Ohne dieses Feld sähe der Aufrufer nur, dass nichts entstand — und könnte
    /// einen stillen Fehlschlag nicht davon unterscheiden.
    /// </remarks>
    public string? NewsletterFrom { get; init; }
}

/// <summary>Ein Verteiler in der Liste.</summary>
public sealed record NewsletterDto
{
    public required int Id { get; init; }

    /// <summary>Die Absenderadresse, klein geschrieben.</summary>
    public required string Sender { get; init; }

    /// <summary>Wie der Absender sich nennt.</summary>
    public required string SenderName { get; init; }

    /// <summary>Der Betreff der zuletzt gesehenen Nachricht.</summary>
    public required string LastSubject { get; init; }

    public required DateTime LastSeenAt { get; init; }

    /// <summary>Wie oft Post von hier kam.</summary>
    public required int Seen { get; init; }

    /// <summary>Ob Post von hier weiter einen Vorgang erzeugt.</summary>
    public required bool Keep { get; init; }

    /// <summary>Ob ein einziger Druck die Abmeldung erledigt.</summary>
    public required bool OneClick { get; init; }

    /// <summary>Ob eine Abmeldeadresse im Netz vorliegt.</summary>
    public required bool HasUrl { get; init; }

    /// <summary>Ob eine Abmelde-Mailadresse vorliegt.</summary>
    public required bool HasMail { get; init; }

    /// <summary>Wann die Abmeldung abgeschickt wurde.</summary>
    public DateTime? UnsubscribedAt { get; init; }
}

/// <summary>Was ein Druck auf „Abmelden“ bewirkt hat.</summary>
public sealed record NewsletterUnsubscribeResultDto
{
    /// <summary>Ob die Abmeldung wirklich hinausging.</summary>
    public required bool Sent { get; init; }

    /// <summary>Was dem Menschen dazu zu sagen ist.</summary>
    public required string Message { get; init; }

    /// <summary>Die Abmeldeadresse, damit sie jemand selbst öffnen kann.</summary>
    public string? Url { get; init; }

    /// <summary>Die Abmelde-Mailadresse, falls es nur diesen Weg gibt.</summary>
    public string? Mailto { get; init; }
}

public sealed record MailOriginRequest
{
    /// <summary>
    /// Der <c>Message-Id</c>-Kopf der Nachricht. <c>null</c>, wenn sie keinen trägt.
    /// </summary>
    /// <remarks>
    /// <b>Nicht die IMAP-UID.</b> Die gilt nur im Ordner, in dem sie vergeben wurde, und wird
    /// beim Verschieben neu gesetzt — eine Wiedererkennung darauf erkennt nichts wieder.
    /// </remarks>
    public string? MessageId { get; init; }

    public required string Subject { get; init; }
    public required string From { get; init; }
    public required DateTimeOffset SentAt { get; init; }

    /// <summary>Der Text der Mail, als Klartext. Nie HTML.</summary>
    public required string Body { get; init; }

    /// <summary>Ob dieser Text aus einer HTML-Fassung gewonnen wurde.</summary>
    public bool FromHtml { get; init; }
}

public sealed record CreateTaskRequest
{
    public required string Title { get; init; }

    /// <summary>Was zu tun ist. Weggelassen heisst <see cref="TaskKind.None"/> — nur merken.</summary>
    public TaskKind Kind { get; init; }
    public string? Detail { get; init; }
    public DateOnly? DueOn { get; init; }

    /// <summary>
    /// Worauf der Vorgang zeigt — etwa der Beleg, der mit der Mail kam.
    /// </summary>
    /// <remarks>
    /// <para>Ohne Ziel führt der Tipp auf die Zeile nirgendwohin, und die Anwendung sagt
    /// „Zu dieser Aufgabe gibt es keinen eigenen Screen“. Das war bei jedem Vorgang aus dem
    /// Postfach so — obwohl der Anhang abgelegt daneben lag.</para>
    /// <para>Beide Felder oder keines. Eine Art ohne Nummer zeigt so wenig irgendwohin wie
    /// gar nichts.</para>
    /// </remarks>
    public LinkTargetType? SourceType { get; init; }

    public int? SourceId { get; init; }

    /// <summary>
    /// Die Mail, aus der der Vorgang entsteht. <c>null</c> bei allem, was nicht aus Post kommt.
    /// </summary>
    public MailOriginRequest? Mail { get; init; }

    /// <summary>
    /// In welchem Takt der Vorgang wiederkehren soll. <c>null</c> heißt: einmal und nie wieder.
    /// </summary>
    /// <remarks>
    /// Verlangt eine <see cref="DueOn"/>: Eine Wiederholung ohne erste Frist hat keinen Anker,
    /// von dem aus sie rechnen könnte.
    /// </remarks>
    public RecurrenceUnit? RepeatUnit { get; init; }

    /// <summary>Wie viele Einheiten zwischen zwei Fälligkeiten liegen — mindestens eine.</summary>
    public int RepeatEvery { get; init; } = 1;

    /// <summary>Wie wichtig der Vorgang ist. Ohne Angabe: normal.</summary>
    public TaskPriority Priority { get; init; }

    /// <summary>Wie viele Tage vor der Frist er nach vorn rücken soll.</summary>
    public int? RemindDaysBefore { get; init; }
}

public sealed record UpdateTaskStateRequest
{
    public required TaskState State { get; init; }
}

/// <summary>Kurzfassung der offenen Vorgänge für das Banner auf dem Dashboard.</summary>
public sealed record OpenWorkSummaryDto
{
    public required int OpenCount { get; init; }

    /// <summary>Summe der erwarteten Erstattungen.</summary>
    public required decimal ExpectedReimbursement { get; init; }

    public required int DueInvoiceCount { get; init; }
    public required int OverdueCount { get; init; }
}
