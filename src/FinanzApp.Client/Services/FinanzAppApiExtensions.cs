using System.Globalization;
using System.Net.Http.Headers;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Client.Services;

/// <summary>
/// Die Aufrufe der Erweiterung — Dokumente, Vorgänge, Gesundheit, Versicherungen, Wohnen,
/// Liquidität. Eigene Datei, damit der Bestand von <see cref="FinanzAppApi"/> übersichtlich bleibt.
/// </summary>
public static class FinanzAppApiExtensions
{
    // ── Anschaffungen ──────────────────────────────────────────────────────────────────────

    public static Task<IReadOnlyList<PurchaseListItemDto>> GetPurchasesAsync(
        this FinanzAppApi api, CancellationToken ct = default)
        => api.GetAsync<IReadOnlyList<PurchaseListItemDto>>("api/purchases", ct);

    public static Task<PurchaseDetailDto> GetPurchaseAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.GetAsync<PurchaseDetailDto>($"api/purchases/{id}", ct);

    // ── Dokumente ──────────────────────────────────────────────────────────────────────────

    public static Task<DocumentPageDto> GetDocumentsAsync(
        this FinanzAppApi api, DocumentArea? area = null, string? search = null,
        bool withoutLink = false, int? propertyId = null,
        int? folderId = null, bool folderView = false, bool withoutType = false,
        CancellationToken ct = default)
    {
        var query = new List<string>();
        if (propertyId is { } objekt)
        {
            query.Add("objekt=" + objekt);
        }

        if (area is { } value)
        {
            query.Add("area=" + value);
        }

        if (withoutLink)
        {
            query.Add("ohneObjekt=true");
        }

        if (withoutType)
        {
            query.Add("ohneArt=true");
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            query.Add("search=" + Uri.EscapeDataString(search));
        }

        // Die Ordnersicht steht ausdruecklich am Draht und wird nicht aus dem Ordner
        // abgeleitet: Ohne Ordner und mit Sicht sind die Belege gemeint, die unmittelbar im
        // Bereich liegen -- ohne Ordner und ohne Sicht alle. Das sind zwei Dinge, und eine
        // abgeleitete Annahme koennte nur eines davon.
        if (folderView)
        {
            query.Add("ordnersicht=true");

            if (folderId is { } fach)
            {
                query.Add("ordner=" + fach);
            }
        }

        return api.GetAsync<DocumentPageDto>(
            "api/documents" + (query.Count == 0 ? string.Empty : "?" + string.Join('&', query)), ct);
    }

    /// <summary>
    /// Die vergebbaren Dokumenttypen — für Auswahllisten.
    /// </summary>
    /// <remarks>
    /// Nicht <c>GetDocumentTypesAsync</c>: so heißt die Typenverwaltung, und die liefert die
    /// Übersicht samt Verwendungszahlen und stillgelegten Einträgen. Zwei gleich benannte
    /// Methoden mit verschiedenen Ergebnissen wären eine Falle — die Instanzmethode gewänne
    /// stillschweigend gegen die Erweiterung.
    /// </remarks>
    public static Task<IReadOnlyList<DocumentTypeDto>> GetAssignableDocumentTypesAsync(
        this FinanzAppApi api, CancellationToken ct = default)
        => api.GetAsync<IReadOnlyList<DocumentTypeDto>>("api/documents/types", ct);

    public static Task<DocumentSearchResultDto> SearchDocumentsAsync(
        this FinanzAppApi api, string term, CancellationToken ct = default)
        => api.GetAsync<DocumentSearchResultDto>("api/documents/search?q=" + Uri.EscapeDataString(term), ct);

    public static Task<DocumentDetailDto> GetDocumentAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.GetAsync<DocumentDetailDto>($"api/documents/{id}", ct);

    public static Task<DocumentDetailDto> UpdateDocumentAsync(
        this FinanzAppApi api, int id, UpdateDocumentRequest request, CancellationToken ct = default)
        => api.SendAsync<UpdateDocumentRequest, DocumentDetailDto>(
            HttpMethod.Put, $"api/documents/{id}", request, ct);

    public static Task<DocumentDetailDto> FixDocumentPathAsync(
        this FinanzAppApi api, int id, string relativePath, CancellationToken ct = default)
        => api.SendAsync<FixDocumentPathRequest, DocumentDetailDto>(
            HttpMethod.Put, $"api/documents/{id}/path", new FixDocumentPathRequest { RelativePath = relativePath }, ct);

    /// <summary>Legt einen Beleg nach der Vorlage seiner Belegart neu ab.</summary>
    /// <remarks>
    /// Hier bewegt sich eine Datei auf der Platte. Der Schirm nennt den Zielpfad vorher —
    /// er steht als <c>RefileTarget</c> am Beleg.
    /// </remarks>
    public static Task RefileDocumentAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.SendWithoutResultAsync<object?>(
            HttpMethod.Post, $"api/documents/{id}/neu-ablegen", null, ct);

    /// <summary>Vorsorge: Zuwachs gegen Beitrag.</summary>
    public static Task<PensionGrowthDto> GetPensionGrowthAsync(
        this FinanzAppApi api, CancellationToken ct = default)
        => api.GetAsync<PensionGrowthDto>("api/reports/pension-growth", ct);

    /// <summary>Holt den gelesenen Text für Dokumente nach, die noch keinen haben.</summary>
    public static Task<BackfillResultDto> BackfillDocumentTextAsync(
        this FinanzAppApi api, int limit = 50, CancellationToken ct = default)
        => api.SendAsync<object?, BackfillResultDto>(
            HttpMethod.Post, $"api/documents/volltext?limit={limit}", null, ct);

    /// <summary>Zieht Datum und Namen für den Bestand nach, der vor beidem abgelegt wurde.</summary>
    public static Task<BackfillDatesAndNamesResultDto> BackfillDocumentDatesAndNamesAsync(
        this FinanzAppApi api, CancellationToken ct = default)
        => api.SendAsync<object?, BackfillDatesAndNamesResultDto>(
            HttpMethod.Post, "api/documents/nachziehen", null, ct);

    /// <summary>Lässt das Sprachmodell Schreiben daraufhin ansehen, ob sie etwas verlangen.</summary>
    public static Task<ActionScanResultDto> ScanDocumentActionsAsync(
        this FinanzAppApi api, int limit = 20, CancellationToken ct = default)
        => api.SendAsync<object?, ActionScanResultDto>(
            HttpMethod.Post, $"api/documents/durchsehen?limit={limit}", null, ct);

    /// <summary>Was zu einem Beleg an Werten dasteht — gelesen wie eingetragen.</summary>
    public static Task<IReadOnlyList<DocumentFieldDto>> GetDocumentFieldsAsync(
        this FinanzAppApi api, int documentId, CancellationToken ct = default)
        => api.GetAsync<IReadOnlyList<DocumentFieldDto>>(
            $"api/documents/{documentId}/felder", ct);

    /// <summary>Schreibt ein Paar zum Beleg dazu — oder berichtigt eins.</summary>
    public static Task<DocumentFieldDto> AddDocumentFieldAsync(
        this FinanzAppApi api, int documentId, AddDocumentFieldRequest request,
        CancellationToken ct = default)
        => api.SendAsync<AddDocumentFieldRequest, DocumentFieldDto>(
            HttpMethod.Post, $"api/documents/{documentId}/felder", request, ct);

    /// <summary>Nimmt ein eingetragenes Paar wieder weg.</summary>
    /// <remarks>
    /// Über <c>SendWithoutResultAsync</c>: Der Endpunkt antwortet 204, und ein leerer Rumpf
    /// ohne Inhaltsart ist kein JSON. Der andere Helfer liest die Antwort und meldete einen
    /// Fehlschlag, nachdem der Server das Paar längst weggenommen hatte — schlimmer als ein
    /// Fehler, weil die Anzeige dann das Gegenteil von dem sagt, was geschehen ist.
    /// </remarks>
    public static Task RemoveDocumentFieldAsync(
        this FinanzAppApi api, int documentId, string key, CancellationToken ct = default)
        => api.SendWithoutResultAsync(
            HttpMethod.Post, $"api/documents/{documentId}/felder/entfernen",
            new RemoveDocumentFieldRequest { Key = key }, ct);

    /// <summary>Schreibt die eigene Notiz an eine Buchung. Leer nimmt sie weg.</summary>
    public static Task<TransactionDto?> SetTransactionNoteAsync(
        this FinanzAppApi api, int id, string? note, CancellationToken ct = default)
        => api.SendAsync<SetTransactionNoteRequest, TransactionDto?>(
            HttpMethod.Patch,
            $"api/transactions/{id}/note",
            new SetTransactionNoteRequest { Note = note },
            ct);

    /// <summary>Wer diesen Beleg läse — sonst erscheint der Knopf nicht.</summary>
    public static Task<DocumentReaderStateDto> GetDocumentReaderStateAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.GetAsync<DocumentReaderStateDto>($"api/documents/{id}/lesedienst", ct);

    /// <summary>
    /// Lässt einen einzelnen Beleg von Claude lesen.
    /// </summary>
    /// <remarks>
    /// Je Beleg, nie über den Bestand: Hier verlässt ein Blatt das Haus, und das soll man
    /// jedes Mal tun, nicht einmal für hundert.
    /// </remarks>
    public static Task<DocumentReadingDto?> ReadDocumentAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.SendAsync<object?, DocumentReadingDto?>(
            HttpMethod.Post, $"api/documents/{id}/lesen", null, ct);

    /// <summary>
    /// Schickt einen Beleg noch einmal durch die Texterkennung.
    /// </summary>
    /// <remarks>
    /// Anders als <see cref="ReadDocumentAsync"/> verlässt dabei nichts den Rechner: Gelesen
    /// wird die abgelegte Datei durch dieselbe Erkennung wie beim Einliefern, nur mit dem
    /// Stand von heute.
    /// </remarks>
    public static Task<TextRereadResultDto?> RereadDocumentTextAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.SendAsync<object?, TextRereadResultDto?>(
            HttpMethod.Post, $"api/documents/{id}/text-neu", null, ct);

    /// <summary>Stellt ein Dokument auf „nur ich“ oder zurück auf den Haushalt.</summary>
    public static Task SetDocumentSharingAsync(
        this FinanzAppApi api, int id, DocumentSharing sharing, CancellationToken ct = default)
        => api.SendWithoutResultAsync<DocumentSharingRequest>(
            HttpMethod.Put, $"api/documents/{id}/freigabe",
            new DocumentSharingRequest { Sharing = sharing }, ct);

    /// <summary>
    /// Belege, die ein Objekt bei seiner Nummer nennen und an keinem hängen.
    /// </summary>
    /// <remarks>
    /// Durchsucht den Text aller abgelegten Belege und kann deshalb einen Moment brauchen.
    /// Wer sie ruft, zeigt vorher an, dass gearbeitet wird.
    /// </remarks>
    public static Task<IReadOnlyList<DocumentSuggestionDto>> GetLinkSuggestionsAsync(
        this FinanzAppApi api, CancellationToken ct = default)
        => api.GetAsync<IReadOnlyList<DocumentSuggestionDto>>("api/documents/vorschlaege", ct);

    /// <summary>Belege ohne Art, zu denen ihr Text eine benennt.</summary>
    /// <remarks>
    /// Geht wie die Objektvorschläge den Text des ganzen Bestands durch und braucht deshalb
    /// einen Moment. Wer sie ruft, zeigt vorher an, dass gearbeitet wird.
    /// </remarks>
    public static Task<TypeSuggestionsDto> GetTypeSuggestionsAsync(
        this FinanzAppApi api, CancellationToken ct = default)
        => api.GetAsync<TypeSuggestionsDto>("api/documents/typvorschlaege", ct);

    /// <summary>Trägt die fehlende Art überall ein, wo sie ohne Rückfrage feststeht.</summary>
    public static Task<TypeSuggestionResultDto> ApplyTypeSuggestionsAsync(
        this FinanzAppApi api, CancellationToken ct = default)
        => api.SendAsync<object?, TypeSuggestionResultDto>(
            HttpMethod.Post, "api/documents/typvorschlaege/uebernehmen", null, ct);

    /// <summary>Trägt die vorgeschlagene Art an einem einzelnen Beleg ein.</summary>
    public static Task ApplyTypeSuggestionAsync(
        this FinanzAppApi api, int documentId, CancellationToken ct = default)
        => api.SendWithoutResultAsync<object?>(
            HttpMethod.Post, $"api/documents/{documentId}/typvorschlag", null, ct);

    public static Task<DocumentLinkDto> LinkDocumentAsync(
        this FinanzAppApi api, int id, LinkTargetType type, int targetId, CancellationToken ct = default)
        => api.SendAsync<CreateDocumentLinkRequest, DocumentLinkDto>(
            HttpMethod.Post,
            $"api/documents/{id}/links",
            new CreateDocumentLinkRequest { TargetType = type, TargetId = targetId },
            ct);

    public static Task UnlinkDocumentAsync(this FinanzAppApi api, int linkId, CancellationToken ct = default)
        => api.SendWithoutResultAsync<object?>(HttpMethod.Delete, $"api/documents/links/{linkId}", null, ct);

    /// <summary>Lädt eine Datei hoch und legt dazu einen Dokumenteintrag an.</summary>
    public static async Task<DocumentUploadResultDto> UploadDocumentAsync(
        this FinanzAppApi api,
        Stream content,
        string fileName,
        DocumentArea area,
        string? title = null,
        int? documentTypeId = null,
        DateOnly? documentDate = null,
        CancellationToken ct = default)
    {
        using var form = new MultipartFormDataContent();
        using var file = new StreamContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);

        var query = new List<string> { "area=" + area };
        if (!string.IsNullOrWhiteSpace(title))
        {
            query.Add("title=" + Uri.EscapeDataString(title));
        }

        if (documentTypeId is { } typeId)
        {
            query.Add("documentTypeId=" + typeId);
        }

        if (documentDate is { } date)
        {
            query.Add("documentDate=" + date.ToString("yyyy-MM-dd"));
        }

        return await api.PostFormAsync<DocumentUploadResultDto>(
            "api/documents?" + string.Join('&', query), form, ct);
    }

    // ── Vorgänge ───────────────────────────────────────────────────────────────────────────

    public static Task<TaskListDto> GetTasksAsync(
        this FinanzAppApi api, TaskState? state = null, CancellationToken ct = default)
        => api.GetAsync<TaskListDto>("api/tasks" + (state is { } s ? "?state=" + s : string.Empty), ct);

    public static Task<OpenWorkSummaryDto> GetWorkSummaryAsync(
        this FinanzAppApi api, CancellationToken ct = default)
        => api.GetAsync<OpenWorkSummaryDto>("api/tasks/summary", ct);

    // ── Die KI-Anbindung ─────────────────────────────────────────────────────────

    /// <summary>Was eingestellt ist — ohne den Schlüssel, den gibt kein Endpunkt heraus.</summary>
    public static Task<AiSettingsDto> GetAiSettingsAsync(
        this FinanzAppApi api, CancellationToken ct = default)
        => api.GetAsync<AiSettingsDto>("api/ki", ct);

    /// <summary>Klopft beim auswärtigen Modell an. Kostet einen Aufruf.</summary>
    public static Task<AiProbeDto> ProbeAiAsync(
        this FinanzAppApi api, CancellationToken ct = default)
        => api.SendAsync<object?, AiProbeDto>(HttpMethod.Post, "api/ki/probe", null, ct);

    public static Task<AiSettingsDto> SaveAiSettingsAsync(
        this FinanzAppApi api, SaveAiSettingsRequest request, CancellationToken ct = default)
        => api.SendAsync<SaveAiSettingsRequest, AiSettingsDto>(
            HttpMethod.Put, "api/ki", request, ct);

    // ── Die Verteiler ──────────────────────────────────────────────────────────────────────

    public static Task<List<NewsletterDto>> GetNewslettersAsync(
        this FinanzAppApi api, CancellationToken ct = default)
        => api.GetAsync<List<NewsletterDto>>("api/verteiler", ct);

    /// <summary>Entscheidet, ob Post von diesem Verteiler weiter einen Vorgang erzeugt.</summary>
    public static Task<NewsletterDto> KeepNewsletterAsync(
        this FinanzAppApi api, int id, bool keep, CancellationToken ct = default)
        => api.SendAsync<object?, NewsletterDto>(
            HttpMethod.Post, $"api/verteiler/{id}/behalten?wert={(keep ? "true" : "false")}", null, ct);

    /// <summary>Schickt die Abmeldung ab — nur dort, wo ein Druck sie erledigt.</summary>
    public static Task<NewsletterUnsubscribeResultDto> UnsubscribeNewsletterAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.SendAsync<object?, NewsletterUnsubscribeResultDto>(
            HttpMethod.Post, $"api/verteiler/{id}/abmelden", null, ct);

    // ── Das Postfach ───────────────────────────────────────────────────────────────────────

    public static Task<List<MailAccountDto>> GetMailAccountsAsync(
        this FinanzAppApi api, CancellationToken ct = default)
        => api.GetAsync<List<MailAccountDto>>("api/postfaecher", ct);

    public static Task<MailAccountDto> CreateMailAccountAsync(
        this FinanzAppApi api, SaveMailAccountRequest request, CancellationToken ct = default)
        => api.SendAsync<SaveMailAccountRequest, MailAccountDto>(
            HttpMethod.Post, "api/postfaecher", request, ct);

    public static Task<MailAccountDto> UpdateMailAccountAsync(
        this FinanzAppApi api, int id, SaveMailAccountRequest request,
        CancellationToken ct = default)
        => api.SendAsync<SaveMailAccountRequest, MailAccountDto>(
            HttpMethod.Put, $"api/postfaecher/{id}", request, ct);

    public static Task DeleteMailAccountAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.SendWithoutResultAsync<object?>(
            HttpMethod.Delete, $"api/postfaecher/{id}", null, ct);

    /// <summary>Nachsehen, ob Verbindung und Anmeldung stehen.</summary>
    public static Task<MailProbeDto> ProbeMailAccountAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.SendAsync<object?, MailProbeDto>(
            HttpMethod.Post, $"api/postfaecher/{id}/probe", null, ct);

    public static Task<MailInboxDto> GetMailInboxAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.GetAsync<MailInboxDto>($"api/postfaecher/{id}/eingang", ct);

    public static Task<MailMessageDto> GetMailMessageAsync(
        this FinanzAppApi api, int id, uint uid, CancellationToken ct = default)
        => api.GetAsync<MailMessageDto>($"api/postfaecher/{id}/eingang/{uid}", ct);

    public static Task<List<MailFolderDto>> GetMailFoldersAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.GetAsync<List<MailFolderDto>>($"api/postfaecher/{id}/ordner", ct);

    public static Task MoveMailAsync(
        this FinanzAppApi api, int id, uint uid, string folder, CancellationToken ct = default)
        => api.SendWithoutResultAsync(
            HttpMethod.Post, $"api/postfaecher/{id}/eingang/{uid}/verschieben",
            new MoveMailRequest { Folder = folder }, ct);

    /// <summary>In den Papierkorb. Nicht endgültig löschen.</summary>
    public static Task TrashMailAsync(
        this FinanzAppApi api, int id, uint uid, CancellationToken ct = default)
        => api.SendWithoutResultAsync<object?>(
            HttpMethod.Post, $"api/postfaecher/{id}/eingang/{uid}/papierkorb", null, ct);

    /// <summary>
    /// Die Mail ins Haus holen. Die Nachricht bleibt liegen.
    /// </summary>
    /// <remarks>
    /// Mit Anhang gehen die Anhänge in den Beleg-Eingang; mit keinem wird die Mail selbst zum
    /// Vorgang. Was es wurde, sagt die Antwort.
    /// </remarks>
    public static Task<MailIntakeResultDto> TakeOverMailAsync(
        this FinanzAppApi api, int id, uint uid, CancellationToken ct = default)
        => api.SendAsync<object?, MailIntakeResultDto>(
            HttpMethod.Post, $"api/postfaecher/{id}/eingang/{uid}/vorgang", null, ct);

    /// <summary>Die Mail zu einem Vorgang — erst auf Verlangen.</summary>
    public static Task<TaskMailDto> GetTaskMailAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.GetAsync<TaskMailDto>($"api/tasks/{id}/mail", ct);

    public static Task<TaskItemDto> CreateTaskAsync(
        this FinanzAppApi api, CreateTaskRequest request, CancellationToken ct = default)
        => api.SendAsync<CreateTaskRequest, TaskItemDto>(HttpMethod.Post, "api/tasks", request, ct);

    public static Task SetTaskStateAsync(
        this FinanzAppApi api, int id, TaskState state, CancellationToken ct = default)
        => api.SendWithoutResultAsync(
            HttpMethod.Patch, $"api/tasks/{id}/state", new UpdateTaskStateRequest { State = state }, ct);

    /// <summary>Traegt Frist und Erinnerung an einem bestehenden Vorgang nach.</summary>
    /// <remarks>
    /// Beides in einem Zug: Ein Vorlauf ohne Frist greift nie, und zwei Abrufe koennten
    /// dazwischen genau diesen Zustand hinterlassen.
    /// </remarks>
    public static Task SetTaskDueAsync(
        this FinanzAppApi api, int id, DateOnly? dueOn, int? remindDaysBefore,
        CancellationToken ct = default)
        => api.SendWithoutResultAsync(
            HttpMethod.Patch, $"api/tasks/{id}/frist",
            new SetTaskDueRequest { DueOn = dueOn, RemindDaysBefore = remindDaysBefore }, ct);

    /// <summary>Setzt, was an einem Vorgang zu tun ist.</summary>
    public static Task SetTaskKindAsync(
        this FinanzAppApi api, int id, TaskKind kind, CancellationToken ct = default)
        => api.SendWithoutResultAsync(
            HttpMethod.Patch, $"api/tasks/{id}/art", new SetTaskKindRequest { Kind = kind }, ct);

    // ── Die Ordner der Ablage ────────────────────────────────────────────────────────────

    /// <summary>Die Ordner eines Bereichs — oder aller, wenn keiner genannt ist.</summary>
    public static Task<IReadOnlyList<DocumentFolderDto>?> GetDocumentFoldersAsync(
        this FinanzAppApi api, DocumentArea? area = null, CancellationToken ct = default)
        => api.GetAsync<IReadOnlyList<DocumentFolderDto>>(
            area is { } bereich ? $"api/documents/ordner?bereich={bereich}" : "api/documents/ordner",
            ct);

    /// <summary>Legt einen Ordner an.</summary>
    public static Task<DocumentFolderDto?> CreateDocumentFolderAsync(
        this FinanzAppApi api, DocumentArea area, int? parentId, string name,
        CancellationToken ct = default)
        => api.SendAsync<CreateDocumentFolderRequest, DocumentFolderDto>(
            HttpMethod.Post, "api/documents/ordner",
            new CreateDocumentFolderRequest { Area = area, ParentId = parentId, Name = name }, ct);

    /// <summary>Gibt dem Ordner einen anderen Namen.</summary>
    public static Task RenameDocumentFolderAsync(
        this FinanzAppApi api, int id, string name, CancellationToken ct = default)
        => api.SendWithoutResultAsync(
            HttpMethod.Patch, $"api/documents/ordner/{id}",
            new RenameDocumentFolderRequest { Name = name }, ct);

    /// <summary>Haengt den Ordner woanders ein.</summary>
    public static Task MoveDocumentFolderAsync(
        this FinanzAppApi api, int id, int? parentId, CancellationToken ct = default)
        => api.SendWithoutResultAsync(
            HttpMethod.Patch, $"api/documents/ordner/{id}/eltern",
            new MoveDocumentFolderRequest { ParentId = parentId }, ct);

    /// <summary>Nimmt den Ordner weg. Nur, wenn nichts mehr darin liegt.</summary>
    public static Task DeleteDocumentFolderAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.SendWithoutResultAsync<object?>(
            HttpMethod.Delete, $"api/documents/ordner/{id}", null, ct);

    /// <summary>Legt ein Dokument in einen Ordner — oder zurueck in den Bereich.</summary>
    public static Task SetDocumentFolderAsync(
        this FinanzAppApi api, int documentId, int? folderId, CancellationToken ct = default)
        => api.SendWithoutResultAsync(
            HttpMethod.Patch, $"api/documents/{documentId}/ordner",
            new SetDocumentFolderRequest { FolderId = folderId }, ct);

    /// <summary>Haengt mehrere Belege auf einmal an dasselbe Objekt.</summary>
    public static Task<BatchDocumentResultDto?> LinkDocumentsAsync(
        this FinanzAppApi api, IReadOnlyList<int> documentIds,
        LinkTargetType targetType, int targetId, CancellationToken ct = default)
        => api.SendAsync<BatchLinkDocumentsRequest, BatchDocumentResultDto?>(
            HttpMethod.Post, "api/documents/stapel/objekt",
            new BatchLinkDocumentsRequest
            {
                DocumentIds = documentIds,
                TargetType = targetType,
                TargetId = targetId,
            }, ct);

    /// <summary>Gibt mehreren Belegen auf einmal dieselbe Art.</summary>
    /// <remarks>
    /// Der Bereich folgt der Art, und die Datei zieht mit. Das unterscheidet diesen Weg von
    /// den beiden daneben, die nur sagen, wozu ein Beleg gehoert.
    /// </remarks>
    public static Task<BatchDocumentResultDto?> SetDocumentsTypeAsync(
        this FinanzAppApi api, IReadOnlyList<int> documentIds, int documentTypeId,
        CancellationToken ct = default)
        => api.SendAsync<BatchTypeDocumentsRequest, BatchDocumentResultDto?>(
            HttpMethod.Post, "api/documents/stapel/art",
            new BatchTypeDocumentsRequest
            {
                DocumentIds = documentIds,
                DocumentTypeId = documentTypeId,
            }, ct);

    /// <summary>Legt mehrere Belege auf einmal in einen Ordner — oder nimmt sie heraus.</summary>
    public static Task<BatchDocumentResultDto?> SetDocumentsFolderAsync(
        this FinanzAppApi api, IReadOnlyList<int> documentIds, int? folderId,
        CancellationToken ct = default)
        => api.SendAsync<BatchFolderDocumentsRequest, BatchDocumentResultDto?>(
            HttpMethod.Post, "api/documents/stapel/ordner",
            new BatchFolderDocumentsRequest { DocumentIds = documentIds, FolderId = folderId },
            ct);

    /// <summary>
    /// Wirft mehrere Belegeintraege auf einmal weg. Die Dateien bleiben liegen.
    /// </summary>
    public static Task<BatchDocumentResultDto?> DeleteDocumentsAsync(
        this FinanzAppApi api, IReadOnlyList<int> documentIds, CancellationToken ct = default)
        => api.SendAsync<BatchDeleteDocumentsRequest, BatchDocumentResultDto?>(
            HttpMethod.Post, "api/documents/stapel/loeschen",
            new BatchDeleteDocumentsRequest { DocumentIds = documentIds }, ct);

    /// <summary>
    /// Traegt das Datum aus dem Dateinamen nach, wo der Beleg noch auf dem Einlesetag steht.
    /// </summary>
    /// <param name="overwrite">
    /// Auch Belege anfassen, deren Datum nicht mehr auf dem Einlesetag steht.
    /// </param>
    /// <summary>Eine Scheibe Belege vom Sprachmodell auf diesem Rechner datieren lassen.</summary>
    public static Task<ModelDateResultDto?> ReadDocumentDatesAsync(
        this FinanzAppApi api, IReadOnlyList<int> documentIds,
        CancellationToken ct = default)
        => api.SendAsync<BatchModelDateRequest, ModelDateResultDto?>(
            HttpMethod.Post, "api/documents/stapel/lesedatum",
            new BatchModelDateRequest { DocumentIds = documentIds }, ct);

    public static Task<BatchDocumentResultDto?> SetDocumentDatesFromFileNameAsync(
        this FinanzAppApi api, IReadOnlyList<int> documentIds, bool overwrite = false,
        CancellationToken ct = default)
        => api.SendAsync<BatchDateFromFileNameRequest, BatchDocumentResultDto?>(
            HttpMethod.Post, "api/documents/stapel/datum",
            new BatchDateFromFileNameRequest { DocumentIds = documentIds, Overwrite = overwrite },
            ct);

    /// <summary>Ordnet einem Vorgang die Buchung zu, die ihn bezahlt hat, und schliesst ihn.</summary>
    public static Task AssignTaskPaymentAsync(
        this FinanzAppApi api, int taskId, int transactionId, CancellationToken ct = default)
        => api.SendWithoutResultAsync<object?>(
            HttpMethod.Post, $"api/tasks/{taskId}/zahlung/{transactionId}", null, ct);

    // ── Gesundheit / PKV ───────────────────────────────────────────────────────────────────

    public static Task<IReadOnlyList<MedicalBillListItemDto>> GetMedicalBillsAsync(
        this FinanzAppApi api, CancellationToken ct = default)
        => api.GetAsync<IReadOnlyList<MedicalBillListItemDto>>("api/health/bills", ct);

    /// <summary>Der Stand der Arztrechnungen, wie ihn der Vertrag zeigt.</summary>
    public static Task<PolicyHealthDto> GetPolicyHealthAsync(
        this FinanzAppApi api, CancellationToken ct = default)
        => api.GetAsync<PolicyHealthDto>("api/health/vertragsstand", ct);

    public static Task<MedicalBillDetailDto> GetMedicalBillAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.GetAsync<MedicalBillDetailDto>($"api/health/bills/{id}", ct);

    public static Task<MedicalBillDetailDto> CreateMedicalBillAsync(
        this FinanzAppApi api, CreateMedicalBillRequest request, CancellationToken ct = default)
        => api.SendAsync<CreateMedicalBillRequest, MedicalBillDetailDto>(
            HttpMethod.Post, "api/health/bills", request, ct);

    public static Task<MedicalBillDetailDto> AdvanceMedicalBillAsync(
        this FinanzAppApi api, int id, MedicalBillStatus status, CancellationToken ct = default)
        => api.SendAsync<AdvanceMedicalBillRequest, MedicalBillDetailDto>(
            HttpMethod.Patch,
            $"api/health/bills/{id}/status",
            new AdvanceMedicalBillRequest { Status = status },
            ct);

    public static Task<IReadOnlyList<PaymentCandidateDto>> GetBillPaymentCandidatesAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.GetAsync<IReadOnlyList<PaymentCandidateDto>>($"api/health/bills/{id}/payment-candidates", ct);

    /// <summary>Löscht eine erfasste Arztrechnung samt ihrer Vorgänge.</summary>
    public static Task DeleteMedicalBillAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.SendWithoutResultAsync<object?>(
            HttpMethod.Delete, $"api/health/bills/{id}", null, ct);

    public static Task<MedicalBillDetailDto> LinkBillPaymentAsync(
        this FinanzAppApi api, int id, int transactionId, CancellationToken ct = default)
        => api.SendAsync<LinkPaymentRequest, MedicalBillDetailDto>(
            HttpMethod.Post,
            $"api/health/bills/{id}/payment",
            new LinkPaymentRequest { TransactionId = transactionId },
            ct);

    /// <summary>Schickt einen Beleg zur Erkennung. Ohne angebundene Texterkennung kommt er leer zurück.</summary>
    public static async Task<ExtractedBillDto> ExtractBillAsync(
        this FinanzAppApi api, Stream content, string fileName, CancellationToken ct = default)
    {
        using var form = new MultipartFormDataContent();
        using var file = new StreamContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);

        return await api.PostFormAsync<ExtractedBillDto>("api/health/extract", form, ct);
    }

    /// <summary>
    /// Dieselbe Erkennung für einen Beleg, der schon in der Ablage liegt.
    /// </summary>
    /// <remarks>
    /// Was aus dem Scaneingang kommt, ist abgelegt und gelesen. Die Datei ein zweites Mal
    /// hochzuladen, nur um ihre Zahlen zu bekommen, wäre Arbeit für nichts.
    /// </remarks>
    public static Task<BillPrefillDto> ExtractBillFromDocumentAsync(
        this FinanzAppApi api, int documentId, CancellationToken ct = default)
        => api.GetAsync<BillPrefillDto>($"api/health/extract/{documentId}", ct);

    /// <summary>
    /// Der Steuerjahr-Bericht. Ohne Jahr das, für das es am meisten gibt.
    /// </summary>
    public static Task<TaxYearDto> GetTaxYearAsync(
        this FinanzAppApi api, int? year = null, CancellationToken ct = default)
        => api.GetAsync<TaxYearDto>(
            year is { } j ? $"api/reports/tax-year?jahr={j}" : "api/reports/tax-year", ct);

    /// <summary>Ordnet eine Kategorie steuerlich ein.</summary>
    public static Task SetCategoryTaxAsync(
        this FinanzAppApi api, int id, TaxCategory art, CancellationToken ct = default)
        => api.SendWithoutResultAsync(
            HttpMethod.Patch,
            $"api/categories/{id}/tax",
            new CategoryTaxRequest { TaxCategory = art },
            ct);

    /// <summary>Ordnet eine Kategorie dem Objekt zu oder nimmt sie heraus.</summary>
    public static Task SetCategoryPropertyRelatedAsync(
        this FinanzAppApi api, int id, bool objektbezogen, CancellationToken ct = default)
        => api.SendWithoutResultAsync(
            HttpMethod.Patch,
            $"api/categories/{id}/objekt",
            new CategoryPropertyRequest { PropertyRelated = objektbezogen },
            ct);

    /// <summary>
    /// Trägt ein, wessen Beitrag Zuflüsse dieser Kategorie sind — <c>null</c> nimmt die
    /// Person heraus.
    /// </summary>
    public static Task SetCategoryContributorAsync(
        this FinanzAppApi api, int id, int? userId, CancellationToken ct = default)
        => api.SendWithoutResultAsync(
            HttpMethod.Patch,
            $"api/categories/{id}/beitrag",
            new CategoryContributorRequest { ContributorUserId = userId },
            ct);

    /// <summary>
    /// Den Prüfschritt eines bereits abgelegten Belegs holen.
    /// </summary>
    /// <remarks>
    /// Der Weg für alles, was der Ordnerdienst eingeliefert hat: er legt ab und ordnet zu, die
    /// Werte übernimmt erst ein Mensch. Ohne diesen Aufruf gäbe es dafür keine Fläche.
    /// </remarks>
    /// <param name="neu">
    /// Die Datei noch einmal durch die Texterkennung schicken. Ohne das nimmt der Server den
    /// aufgehobenen Text — bei einem Scan mit vielen Seiten der Unterschied zwischen einer
    /// Sekunde und mehreren Minuten.
    /// </param>
    public static Task<ScanAnalysisDto> GetScanReviewAsync(
        this FinanzAppApi api, int documentId, bool neu = false, CancellationToken ct = default)
        => api.GetAsync<ScanAnalysisDto>(
            // Der Fragenteil steht neben dem Weg und nicht in ihm: Eine Zeichenkette innerhalb
            // der Einsetzung zerschneidet die Auslese, mit der EndpunktwegeTests Client und
            // Server gegeneinanderhält — und eine Prüfung, die den Weg nicht mehr lesen kann,
            // meldet ihn als Aufruf ohne Endpunkt.
            $"api/scan/{documentId}/review" + (neu ? "?neu=true" : string.Empty), ct);

    /// <summary>
    /// Denselben Prüfschritt noch einmal, mit von Hand eingetragenen Zeilen.
    /// </summary>
    /// <remarks>
    /// Die Summe und ihre Probe rechnet der Server, auch wenn die Zahl aus dem Schirm kommt.
    /// Zwei Rechenproben — eine im Browser, eine bei der Übernahme — wären eine zu viel.
    /// </remarks>
    public static Task<ScanAnalysisDto> ReviewScanAsync(
        this FinanzAppApi api,
        int documentId,
        IReadOnlyDictionary<int, string> rowValues,
        IReadOnlyDictionary<string, string> values,
        CancellationToken ct = default)
        => api.PostAsync<ScanReviewRequest, ScanAnalysisDto>(
            $"api/scan/{documentId}/review",
            new ScanReviewRequest { RowValues = rowValues, Values = values },
            ct);

    /// <summary>Entfernt einen gemeldeten Vertragsstand.</summary>
    public static Task DeletePolicyReportAsync(
        this FinanzAppApi api, int reportId, CancellationToken ct = default)
        => api.SendWithoutResultAsync<object?>(
            HttpMethod.Delete, $"api/policies/reports/{reportId}", null, ct);

    // ── Vermögensübersicht ────────────────────────────────────────────

    /// <summary>
    /// Lädt eine Vermögensübersicht hoch. Sie wird abgelegt, nicht übernommen.
    /// </summary>
    /// <remarks>
    /// Derselbe Weg wie bei der eingelieferten Datei, nur von Hand angestoßen — für die einmalige
    /// Historie aus der Tabellenkalkulation. Die Antwort nennt das Dokument, unter dem sie nun
    /// liegt; der Prüfschritt hängt daran.
    /// </remarks>
    public static async Task<ScanIntakeResultDto> UploadAssetSheetAsync(
        this FinanzAppApi api, Stream content, string fileName, CancellationToken ct = default)
    {
        using var form = new MultipartFormDataContent();
        using var file = new StreamContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        form.Add(file, "file", fileName);

        return await api.PostFormAsync<ScanIntakeResultDto>("api/policy-values/einlesen", form, ct);
    }

    /// <summary>Was in einer abgelegten Vermögensübersicht steht, neben dem, was im Bestand steht.</summary>
    public static Task<PolicyValueImportDto> GetPolicyValuesAsync(
        this FinanzAppApi api, int documentId, CancellationToken ct = default)
        => api.GetAsync<PolicyValueImportDto>($"api/policy-values/{documentId}", ct);

    /// <summary>Übernimmt die gewählten Verträge mit allen ihren Ständen.</summary>
    public static Task<PolicyValueResultDto> ConfirmPolicyValuesAsync(
        this FinanzAppApi api, ConfirmPolicyValuesRequest request, CancellationToken ct = default)
        => api.PostAsync<ConfirmPolicyValuesRequest, PolicyValueResultDto>(
            "api/policy-values/uebernehmen", request, ct);

    // ── Kurse ─────────────────────────────────────────────────────────

    /// <summary>Wie es um die Kurse steht.</summary>
    public static Task<QuoteBandDto> GetQuoteBandAsync(
        this FinanzAppApi api, CancellationToken ct = default)
        => api.GetAsync<QuoteBandDto>("api/quotes/band", ct);

    /// <summary>Der gespeicherte Kursverlauf eines Papiers.</summary>
    public static Task<QuoteSeriesDto> GetQuoteSeriesAsync(
        this FinanzAppApi api,
        string isin,
        QuoteRange range,
        decimal? averageCost,
        CancellationToken ct = default)
        => api.GetAsync<QuoteSeriesDto>(
            $"api/quotes/{Uri.EscapeDataString(isin)}?zeitraum={range}"
            + (averageCost is { } k ? $"&einstand={k.ToString(CultureInfo.InvariantCulture)}" : null),
            ct);

    /// <summary>Stößt einen Abruf an — der einzige Weg außer dem Zeitplan.</summary>
    public static Task<QuoteRefreshDto> RefreshQuotesAsync(
        this FinanzAppApi api, CancellationToken ct = default)
        => api.PostAsync<object, QuoteRefreshDto>("api/quotes/refresh", new { }, ct);

    // ── Belege einlesen ───────────────────────────────────────────────

    /// <summary>
    /// Schickt ein PDF zur Analyse. Die Datei wird dabei abgelegt, die Werte noch nicht
    /// übernommen.
    /// </summary>
    public static async Task<ScanAnalysisDto> AnalyseScanAsync(
        this FinanzAppApi api, Stream content, string fileName, CancellationToken ct = default)
    {
        using var form = new MultipartFormDataContent();
        using var file = new StreamContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);

        return await api.PostFormAsync<ScanAnalysisDto>("api/scan/analyse", form, ct);
    }

    /// <summary>Übernimmt die geprüften Werte ins Zielobjekt.</summary>
    public static Task<ScanResultDto> ConfirmScanAsync(
        this FinanzAppApi api, ConfirmScanRequest request, CancellationToken ct = default)
        => api.PostAsync<ConfirmScanRequest, ScanResultDto>("api/scan/confirm", request, ct);

    // ── Vorsorge & Absicherung ────────────────────────────────────────

    /// <summary>Einer der beiden Bereiche — dasselbe Modell, andere Kopfzahl.</summary>
    public static Task<PolicyOverviewDto> GetPoliciesAsync(
        this FinanzAppApi api, bool capitalForming, CancellationToken ct = default)
        => api.GetAsync<PolicyOverviewDto>(
            capitalForming ? "api/policies/vorsorge" : "api/policies/absicherung", ct);

    public static Task<PolicyDetailDto> GetPolicyAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.GetAsync<PolicyDetailDto>($"api/policies/{id}", ct);

    // ── Anlegen ───────────────────────────────────────────────────────────

    /// <summary>Die Feldliste eines Objekttyps, samt Auswahlwerten aus dem Bestand.</summary>
    /// <param name="documentId">
    /// Ein Beleg, aus dem vorbefüllt wird — der Weg vom Prüfplatz. Was auf dem Lieferschein
    /// steht, muss dann niemand abtippen.
    /// </param>
    /// <param name="transactionId">
    /// Eine Kontobuchung, aus der vorbefüllt wird — der Weg aus der Buchungsliste.
    /// </param>
    public static Task<CreateFormDto> GetCreateFormAsync(
        this FinanzAppApi api, CreateObjectType type, int? documentId = null,
        int? transactionId = null, CancellationToken ct = default)
        => api.GetAsync<CreateFormDto>(
            $"api/create/{type}{Anhang(documentId, transactionId)}", ct);

    /// <summary>Die Herkunft als Abfrageteil — beides zugleich kommt nicht vor.</summary>
    private static string Anhang(int? documentId, int? transactionId) => documentId switch
    {
        { } beleg => $"?documentId={beleg}",
        _ => transactionId is { } buchung ? $"?transactionId={buchung}" : string.Empty,
    };

    /// <summary>
    /// Legt an. Ein Fehlschlag kommt als Ergebnis zurück, nicht als Ausnahme — die Oberfläche
    /// braucht das bemängelte Feld, nicht einen Statuscode.
    /// </summary>
    /// <param name="documentId">
    /// Derselbe Beleg, aus dem vorbefüllt wurde. Der Server hängt das neue Objekt an ihn.
    /// </param>
    /// <param name="transactionId">
    /// Dieselbe Buchung, aus der vorbefüllt wurde. Der Server vermerkt sie an der Anschaffung.
    /// </param>
    public static Task<CreateResultDto> CreateObjectAsync(
        this FinanzAppApi api, CreateObjectType type, Dictionary<string, string?> values,
        int? documentId = null, int? transactionId = null, CancellationToken ct = default)
        => api.PostAsync<CreateRequest, CreateResultDto>(
            $"api/create/{type}{Anhang(documentId, transactionId)}",
            new CreateRequest { Values = values },
            ct);

    /// <summary>
    /// Löscht den Dokumenteintrag. Die Datei im Dokumentordner bleibt liegen.
    /// </summary>
    /// <remarks>
    /// <b>Ohne Ergebnis.</b> Der Endpunkt antwortet 204, und ein Leseversuch auf den leeren Rumpf
    /// endete in „Die Antwort des Servers war unlesbar“ — <em>nachdem</em> der Server gelöscht
    /// hatte. Der Schirm zeigte dann einen Fehler und behielt die Zeile: gelöscht war es, zu
    /// sehen war es nicht.
    /// </remarks>
    public static Task DeleteDocumentAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.SendWithoutResultAsync<object?>(HttpMethod.Delete, $"api/documents/{id}", null, ct);

    /// <summary>Dasselbe Formular, vorbefüllt — plus der Löschabschnitt.</summary>
    public static Task<CreateFormDto> GetEditFormAsync(
        this FinanzAppApi api, CreateObjectType type, int id, CancellationToken ct = default)
        => api.GetAsync<CreateFormDto>($"api/create/{type}/{id}", ct);

    public static Task<CreateResultDto> UpdateObjectAsync(
        this FinanzAppApi api, CreateObjectType type, int id, Dictionary<string, string?> values,
        CancellationToken ct = default)
        => api.SendAsync<CreateRequest, CreateResultDto>(
            HttpMethod.Put, $"api/create/{type}/{id}", new CreateRequest { Values = values }, ct);

    public static Task<DeleteResultDto> DeleteObjectAsync(
        this FinanzAppApi api, CreateObjectType type, int id, CancellationToken ct = default)
        => api.SendAsync<object?, DeleteResultDto>(
            HttpMethod.Delete, $"api/create/{type}/{id}", null, ct);

    /// <summary>
    /// Schickt eine Police zur Analyse. Die Datei wird in jedem Fall abgelegt; ohne angebundene
    /// Analyse kommt sie ohne erkannte Werte zurück.
    /// </summary>
    public static async Task<DocumentAnalysisDto> AnalysePolicyAsync(
        this FinanzAppApi api, CreateObjectType type, Stream content, string fileName,
        CancellationToken ct = default)
    {
        using var form = new MultipartFormDataContent();
        using var file = new StreamContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);

        return await api.PostFormAsync<DocumentAnalysisDto>($"api/create/{type}/analyse", form, ct);
    }

    /// <summary>
    /// Liefert einen Beleg ein — derselbe Weg, den auch der überwachte Ordner nimmt.
    /// </summary>
    /// <remarks>
    /// Kein eigener Leser je Dokumentart: Der Trichter dahinter erkennt Vermögensübersicht,
    /// Kontoauszug und Beleg selbst. Wer vorher wählen muss, was er in der Hand hält, ordnet
    /// ein, bevor die Maschine hingesehen hat.
    /// </remarks>
    public static async Task<ScanIntakeResultDto> TakeInScanAsync(
        this FinanzAppApi api, Stream content, string fileName, CancellationToken ct = default)
    {
        using var form = new MultipartFormDataContent();
        using var file = new StreamContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);

        return await api.PostFormAsync<ScanIntakeResultDto>(
            "api/scan/intake?source=Von%20Hand%20eingelesen", form, ct);
    }

    // ── Fahrzeuge und Scaneingang ──────────────────────────────────────────────

    public static Task<IReadOnlyList<VehicleListItemDto>> GetVehiclesAsync(
        this FinanzAppApi api, CancellationToken ct = default)
        => api.GetAsync<IReadOnlyList<VehicleListItemDto>>("api/vehicles", ct);

    public static Task<VehicleDetailDto> GetVehicleAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.GetAsync<VehicleDetailDto>($"api/vehicles/{id}", ct);

    public static Task<ScanInboxDto> GetScanInboxAsync(
        this FinanzAppApi api, CancellationToken ct = default)
        => api.GetAsync<ScanInboxDto>("api/scan-inbox", ct);

    /// <summary>Räumt einen Beleg weg, dessen Typ und Objekt schon stehen.</summary>
    public static Task FileScanInboxAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.SendWithoutResultAsync<object?>(
            HttpMethod.Post, $"api/scan-inbox/{id}/file", null, ct);

    /// <summary>
    /// Trägt Typ und Objekt nach und räumt den Beleg damit weg.
    /// </summary>
    /// <remarks>
    /// Ein Aufruf für beides. Zwei hintereinander hinterließen nach einem Fehlschlag einen
    /// halb geänderten Beleg — mit Typ, ohne Objekt, und weiter im Eingang.
    /// </remarks>
    public static Task AssignScanInboxAsync(
        this FinanzAppApi api, int id, AssignScanInboxRequest request, CancellationToken ct = default)
        => api.SendWithoutResultAsync(HttpMethod.Post, $"api/scan-inbox/{id}/assign", request, ct);

    // ── Wohnen ─────────────────────────────────────────────────────────────────────────────

    public static Task<IReadOnlyList<PropertyListItemDto>> GetPropertiesAsync(
        this FinanzAppApi api, CancellationToken ct = default)
        => api.GetAsync<IReadOnlyList<PropertyListItemDto>>("api/properties", ct);

    public static Task<PropertyDetailDto> GetPropertyAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.GetAsync<PropertyDetailDto>($"api/properties/{id}", ct);

    public static Task<ContractDetailDto> GetContractAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.GetAsync<ContractDetailDto>($"api/contracts/{id}", ct);

    public static Task<InvoiceDetailDto> GetInvoiceAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.GetAsync<InvoiceDetailDto>($"api/invoices/{id}", ct);

    // ── Steuerakte ─────────────────────────────────────────────────────────────────────

    public static Task<TaxYearFileDto> SaveTaxYearFileAsync(
        this FinanzAppApi api, int jahr, SaveTaxYearRequest request,
        CancellationToken ct = default)
        => api.SendAsync<SaveTaxYearRequest, TaxYearFileDto>(
            HttpMethod.Put, $"api/reports/tax-year/{jahr}/akte", request, ct);

    /// <summary>Macht aus einer fehlenden Unterlage einen Vorgang.</summary>
    public static Task<TaskItemDto> RequestTaxDocumentAsync(
        this FinanzAppApi api, SaveTaxDocumentTaskRequest request, CancellationToken ct = default)
        => api.PostAsync<SaveTaxDocumentTaskRequest, TaskItemDto>(
            "api/reports/tax-year/beleg-anfordern", request, ct);

    // ── Anlagen und Wartung ────────────────────────────────────────────────

    public static Task<IReadOnlyList<BuildingComponentDto>> GetBuildingComponentsAsync(
        this FinanzAppApi api, int propertyId, CancellationToken ct = default)
        => api.GetAsync<IReadOnlyList<BuildingComponentDto>>(
            $"api/anlagen/objekt/{propertyId}", ct);

    public static Task<BuildingComponentDto> AddBuildingComponentAsync(
        this FinanzAppApi api, int propertyId, SaveBuildingComponentRequest request,
        CancellationToken ct = default)
        => api.PostAsync<SaveBuildingComponentRequest, BuildingComponentDto>(
            $"api/anlagen/objekt/{propertyId}", request, ct);

    public static Task<BuildingComponentDto> UpdateBuildingComponentAsync(
        this FinanzAppApi api, int id, SaveBuildingComponentRequest request,
        CancellationToken ct = default)
        => api.SendAsync<SaveBuildingComponentRequest, BuildingComponentDto>(
            HttpMethod.Put, $"api/anlagen/{id}", request, ct);

    public static Task DeleteBuildingComponentAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.SendWithoutResultAsync<object?>(
            HttpMethod.Delete, $"api/anlagen/{id}", null, ct);

    /// <summary>Was an einer Sache getan wurde — Anlage, Fahrzeug oder Objekt.</summary>
    public static Task<IReadOnlyList<MaintenanceRecordDto>> GetMaintenanceAsync(
        this FinanzAppApi api, LinkTargetType art, int ziel, CancellationToken ct = default)
        => api.GetAsync<IReadOnlyList<MaintenanceRecordDto>>(
            $"api/anlagen/wartung/{art}/{ziel}", ct);

    public static Task<MaintenanceRecordDto> AddMaintenanceAsync(
        this FinanzAppApi api, SaveMaintenanceRequest request, CancellationToken ct = default)
        => api.PostAsync<SaveMaintenanceRequest, MaintenanceRecordDto>(
            "api/anlagen/wartung", request, ct);

    public static Task DeleteMaintenanceAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.SendWithoutResultAsync<object?>(
            HttpMethod.Delete, $"api/anlagen/wartung/{id}", null, ct);

    // ── Vertragskennzahlen ────────────────────────────────────────────────────

    // ── Überweisungen ────────────────────────────────────────────────────────

    public static Task<TransferDraftDto> GetTransferDraftAsync(
        this FinanzAppApi api, int invoiceId, CancellationToken ct = default)
        => api.GetAsync<TransferDraftDto>($"api/ueberweisungen/entwurf/{invoiceId}", ct);

    public static Task<IReadOnlyList<TransferDto>> GetTransfersAsync(
        this FinanzAppApi api, int accountId, CancellationToken ct = default)
        => api.GetAsync<IReadOnlyList<TransferDto>>($"api/ueberweisungen/konto/{accountId}", ct);

    public static Task<TransferDto> SubmitTransferAsync(
        this FinanzAppApi api, TransferRequest request, CancellationToken ct = default)
        => api.PostAsync<TransferRequest, TransferDto>("api/ueberweisungen", request, ct);

    public static Task RenameTaskAsync(
        this FinanzAppApi api, int id, string title, CancellationToken ct = default)
        => api.SendWithoutResultAsync(
            HttpMethod.Patch, $"api/tasks/{id}/titel", new RenameTaskRequest { Title = title }, ct);

    /// <summary>Ordnet einem Vorgang einen Beleg zu — <c>null</c> löst die Zuordnung.</summary>
    public static Task LinkTaskDocumentAsync(
        this FinanzAppApi api, int id, int? documentId, CancellationToken ct = default)
        => api.SendWithoutResultAsync(
            HttpMethod.Patch, $"api/tasks/{id}/beleg",
            new LinkTaskDocumentRequest { DocumentId = documentId }, ct);

    public static Task<ContractDetailDto> AddContractFactAsync(
        this FinanzAppApi api, int contractId, AddContractFactRequest request,
        CancellationToken ct = default)
        => api.PostAsync<AddContractFactRequest, ContractDetailDto>(
            $"api/contracts/{contractId}/kennzahlen", request, ct);

    /// <summary>Schreibt die aus einem Beleg gelesene Nummer in den Vertrag.</summary>
    /// <remarks>
    /// Ohne Rumpf: Welche Nummer es ist, steht beim Vertrag selbst. Der Browser soll sie
    /// nicht mitschicken dürfen.
    /// </remarks>
    public static Task<ContractDetailDto> AdoptContractNumberAsync(
        this FinanzAppApi api, int contractId, CancellationToken ct = default)
        => api.PostAsync<object?, ContractDetailDto>(
            $"api/contracts/{contractId}/nummer", null, ct);

    public static Task<ContractDetailDto> DeleteContractFactAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.SendAsync<object?, ContractDetailDto>(
            HttpMethod.Delete, $"api/contracts/kennzahlen/{id}", null, ct);

    // ── Depot: ausgeführte Orders ──────────────────────────────────────────────────────────

    public static Task<DepotTradesDto> GetDepotTradesAsync(
        this FinanzAppApi api, int depotId, int? jahr = null, CancellationToken ct = default)
        => api.GetAsync<DepotTradesDto>(
            jahr is { } j
                ? $"api/portfolio/{depotId}/trades?jahr={j}"
                : $"api/portfolio/{depotId}/trades",
            ct);

    public static Task<DepotImportResultDto> ImportDepotTradesAsync(
        this FinanzAppApi api, int depotId, Stream content, string fileName,
        CancellationToken ct = default)
    {
        var form = new MultipartFormDataContent();
        var datei = new StreamContent(content);

        datei.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        form.Add(datei, "file", fileName);

        return api.PostFormAsync<DepotImportResultDto>($"api/portfolio/{depotId}/trades", form, ct);
    }

    public static Task<DepotStatementsDto> GetDepotStatementsAsync(
        this FinanzAppApi api, int depotId, CancellationToken ct = default)
        => api.GetAsync<DepotStatementsDto>($"api/portfolio/{depotId}/statements", ct);

    public static Task<DepotStatementDto> CreateDepotStatementAsync(
        this FinanzAppApi api, int depotId, CreateDepotStatementRequest request,
        CancellationToken ct = default)
        => api.PostAsync<CreateDepotStatementRequest, DepotStatementDto>(
            $"api/portfolio/{depotId}/statements", request, ct);

    public static Task DeleteDepotStatementAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.SendWithoutResultAsync<object?>(
            HttpMethod.Delete, $"api/portfolio/statements/{id}", null, ct);

    // ── Arbeit & Beruf ─────────────────────────────────────────────────────────────────────

    public static Task<EmploymentOverviewDto> GetEmploymentsAsync(
        this FinanzAppApi api, CancellationToken ct = default)
        => api.GetAsync<EmploymentOverviewDto>("api/work", ct);

    public static Task<PayslipRowDto> CreatePayslipAsync(
        this FinanzAppApi api, CreatePayslipRequest request, CancellationToken ct = default)
        => api.PostAsync<CreatePayslipRequest, PayslipRowDto>("api/work/payslips", request, ct);

    /// <summary>
    /// Ordnet allen offenen Abrechnungen ihre Gutschrift zu, wo sie eindeutig ist — liefert,
    /// wie vielen.
    /// </summary>
    public static Task<int> AssignPayslipPaymentsAsync(
        this FinanzAppApi api, CancellationToken ct = default)
        => api.PostAsync<object?, int>("api/work/payslips/zahlungen-zuordnen", null, ct);

    public static Task<IReadOnlyList<PaymentCandidateDto>> GetPayslipPaymentCandidatesAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.GetAsync<IReadOnlyList<PaymentCandidateDto>>(
            $"api/work/payslips/{id}/payment-candidates", ct);

    public static Task<PayslipRowDto> LinkPayslipPaymentAsync(
        this FinanzAppApi api, int id, int transactionId, CancellationToken ct = default)
        => api.SendAsync<LinkPayslipPaymentRequest, PayslipRowDto>(
            HttpMethod.Post,
            $"api/work/payslips/{id}/payment",
            new LinkPayslipPaymentRequest { TransactionId = transactionId },
            ct);

    /// <summary>
    /// Löscht eine Lohnabrechnungszeile. Der Beleg bleibt, wo er liegt.
    /// </summary>
    /// <remarks>
    /// <b>Ohne Ergebnis.</b> Der Endpunkt antwortet 204; ein Leseversuch auf den leeren Rumpf
    /// endete in „Die Antwort des Servers war unlesbar“ — nachdem gelöscht war. Dieselbe Falle
    /// wie beim Dokument, und dieselbe Antwort darauf.
    /// </remarks>
    public static Task DeletePayslipAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.SendWithoutResultAsync<object?>(
            HttpMethod.Delete, $"api/work/payslips/{id}", null, ct);

    public static Task<PayslipRowDto> DetachPayslipPaymentAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.SendAsync<object?, PayslipRowDto>(
            HttpMethod.Delete, $"api/work/payslips/{id}/payment", null, ct);

    // ── Ladestrom ──────────────────────────────────────────────────────────────────────────

    public static Task<ChargingOverviewDto> GetChargingAsync(
        this FinanzAppApi api, int? employmentId = null, CancellationToken ct = default)
        => api.GetAsync<ChargingOverviewDto>(
            employmentId is { } id ? $"api/work/ladestrom?employmentId={id}" : "api/work/ladestrom",
            ct);

    public static Task<ChargingReadingDto> CreateChargingReadingAsync(
        this FinanzAppApi api, CreateChargingReadingRequest request, CancellationToken ct = default)
        => api.PostAsync<CreateChargingReadingRequest, ChargingReadingDto>(
            "api/work/ladestrom/ablesungen", request, ct);

    /// <summary>Löscht eine Ablesung. Ohne Ergebnis — der Endpunkt antwortet 204.</summary>
    public static Task DeleteChargingReadingAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.SendWithoutResultAsync<object?>(
            HttpMethod.Delete, $"api/work/ladestrom/ablesungen/{id}", null, ct);

    public static Task<ChargingRateDto> CreateChargingRateAsync(
        this FinanzAppApi api, CreateChargingRateRequest request, CancellationToken ct = default)
        => api.PostAsync<CreateChargingRateRequest, ChargingRateDto>(
            "api/work/ladestrom/saetze", request, ct);

    public static Task DeleteChargingRateAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.SendWithoutResultAsync<object?>(
            HttpMethod.Delete, $"api/work/ladestrom/saetze/{id}", null, ct);

    public static Task<ChargingStatementDto> CreateChargingStatementAsync(
        this FinanzAppApi api, CreateChargingStatementRequest request,
        CancellationToken ct = default)
        => api.PostAsync<CreateChargingStatementRequest, ChargingStatementDto>(
            "api/work/ladestrom/abrechnungen", request, ct);

    public static Task<ChargingStatementDto> AdvanceChargingStatementAsync(
        this FinanzAppApi api, int id, ChargingStatementStatus status,
        CancellationToken ct = default)
        => api.PostAsync<AdvanceChargingStatementRequest, ChargingStatementDto>(
            $"api/work/ladestrom/abrechnungen/{id}/station",
            new AdvanceChargingStatementRequest { Status = status }, ct);

    public static Task<IReadOnlyList<PaymentCandidateDto>> GetChargingPaymentCandidatesAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.GetAsync<IReadOnlyList<PaymentCandidateDto>>(
            $"api/work/ladestrom/abrechnungen/{id}/zahlungen", ct);

    public static Task<ChargingStatementDto> LinkChargingPaymentAsync(
        this FinanzAppApi api, int id, int transactionId, CancellationToken ct = default)
        => api.PostAsync<LinkPaymentRequest, ChargingStatementDto>(
            $"api/work/ladestrom/abrechnungen/{id}/zahlung",
            new LinkPaymentRequest { TransactionId = transactionId }, ct);

    public static Task<ChargingStatementDto> DetachChargingPaymentAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.SendAsync<object?, ChargingStatementDto>(
            HttpMethod.Delete, $"api/work/ladestrom/abrechnungen/{id}/zahlung", null, ct);

    public static Task DeleteChargingStatementAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.SendWithoutResultAsync<object?>(
            HttpMethod.Delete, $"api/work/ladestrom/abrechnungen/{id}", null, ct);

    public static Task<IReadOnlyList<PaymentCandidateDto>> GetInvoicePaymentCandidatesAsync(
        this FinanzAppApi api, int id, CancellationToken ct = default)
        => api.GetAsync<IReadOnlyList<PaymentCandidateDto>>($"api/invoices/{id}/payment-candidates", ct);

    /// <param name="note">
    /// Was zur Zahlung zu sagen war — nur für den Weg ohne Buchung. „Bar bezahlt“ neben einer
    /// zugeordneten Buchung wäre keine Auskunft, sondern ein Widerspruch.
    /// </param>
    public static Task<InvoiceDetailDto> PayInvoiceAsync(
        this FinanzAppApi api, int id, int? transactionId, string? note = null,
        CancellationToken ct = default)
        => api.SendAsync<PayInvoiceRequest, InvoiceDetailDto>(
            HttpMethod.Post,
            $"api/invoices/{id}/pay",
            new PayInvoiceRequest { TransactionId = transactionId, Note = note },
            ct);

    // ── Liquidität ─────────────────────────────────────────────────────────────────────────

    public static Task<LiquidityDto> GetLiquidityAsync(this FinanzAppApi api, CancellationToken ct = default)
        => api.GetAsync<LiquidityDto>("api/liquidity", ct);

    public static Task<CashFlowDto> GetCashFlowAsync(
        this FinanzAppApi api, int months, CancellationToken ct = default)
        => api.GetAsync<CashFlowDto>($"api/liquidity/cashflow?months={months}", ct);

    public static Task<SavingsPotentialDto> GetSavingsPotentialAsync(
        this FinanzAppApi api, CancellationToken ct = default)
        => api.GetAsync<SavingsPotentialDto>("api/liquidity/savings", ct);
}
