using FinanzApp.Api.Application;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Api.Endpoints;

/// <summary>
/// Dokumente, Vorgänge, Gesundheit, Versicherungen, Wohnen und Liquidität.
/// </summary>
/// <remarks>
/// Wie die übrigen Endpunkte: keine Fachlogik, nur Parameter entgegennehmen und einen
/// Application-Service rufen. Alles verlangt eine Anmeldung, schreibende Aufrufe zusätzlich
/// <see cref="AuthPolicies.Write"/>. Welchen Haushalt eine Anfrage sieht, entscheidet weiterhin
/// nicht der Aufrufer, sondern der Mandantenfilter.
/// </remarks>
public static class ExtensionEndpoints
{
    public static void MapExtensions(this IEndpointRouteBuilder app)
    {
        MapDocuments(app);
        MapTasks(app);
        MapCalendar(app);
        MapHealth(app);
        MapPolicies(app);
        MapCreate(app);
        MapVehicles(app);
        MapPurchases(app);
        MapScanInbox(app);
        MapScan(app);
        MapHousing(app);
        MapAnlagen(app);
        MapLiquidity(app);
        MapWork(app);
    }

    private static void MapDocuments(IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/documents").WithTags("Dokumente").RequireAuthorization();

        api.MapGet("/", async (
                DocumentArea? area, string? search, bool? ohneObjekt, int? objekt,
                int? ordner, bool? ordnersicht, bool? ohneArt,
                DocumentService service, CancellationToken ct)
            => Results.Ok(await service.GetPageAsync(
                area, search, ohneObjekt ?? false, objekt, ordner, ordnersicht ?? false,
                ohneArt ?? false, ct)));

        // ── Die Ordner der Ablage ────────────────────────────────────────────────────────
        //
        // Unter /api/documents und nicht unter einem eigenen Stamm: Ein Ordner ohne Belege
        // ist nichts, und wer die Belege holt, holt gleich daneben die Faecher, in denen sie
        // liegen. Ein zweiter Stamm waere ein zweiter Ort, an dem dieselbe Berechtigung
        // getrennt richtig bleiben muesste.

        api.MapGet("/ordner", async (
                DocumentArea? bereich, DocumentFolderService service, CancellationToken ct)
            => Results.Ok(await service.ListAsync(bereich, ct)));

        api.MapPost("/ordner", async (
                CreateDocumentFolderRequest request, DocumentFolderService service,
                CancellationToken ct)
            => await Beanstandet(async () => await service.CreateAsync(request, ct)))
            .RequireAuthorization(AuthPolicies.Write);

        api.MapPatch("/ordner/{id:int}", async (
                int id, RenameDocumentFolderRequest request, DocumentFolderService service,
                CancellationToken ct)
            => await Beanstandet(async () => await service.RenameAsync(id, request.Name, ct)
                ? Results.NoContent() : Results.NotFound()))
            .RequireAuthorization(AuthPolicies.Write);

        api.MapPatch("/ordner/{id:int}/eltern", async (
                int id, MoveDocumentFolderRequest request, DocumentFolderService service,
                CancellationToken ct)
            => await Beanstandet(async () => await service.MoveAsync(id, request.ParentId, ct)
                ? Results.NoContent() : Results.NotFound()))
            .RequireAuthorization(AuthPolicies.Write);

        api.MapDelete("/ordner/{id:int}", async (
                int id, DocumentFolderService service, CancellationToken ct)
            => await Beanstandet(async () => await service.DeleteAsync(id, ct)
                ? Results.NoContent() : Results.NotFound()))
            .RequireAuthorization(AuthPolicies.Write);

        api.MapPatch("/{id:int}/ordner", async (
                int id, SetDocumentFolderRequest request, DocumentFolderService service,
                CancellationToken ct)
            => await Beanstandet(async () =>
                await service.SetDocumentFolderAsync(id, request.FolderId, ct)
                    ? Results.NoContent() : Results.NotFound()))
            .RequireAuthorization(AuthPolicies.Write);

        api.MapGet("/types", async (DocumentService service, CancellationToken ct)
            => Results.Ok(await service.GetTypesAsync(ct)));

        // ── Belege, die ihr Objekt bei der Nummer nennen ─────────────────────────────────
        //
        // Ein eigener Weg und nicht ein Filter an der Liste oben: Die Antwort traegt zu jedem
        // Beleg die gefundenen Objekte, und die stehen in keiner Belegzeile.
        //
        // Lesend, deshalb ohne Schreibrecht -- angehaengt wird ueber den vorhandenen Weg am
        // einzelnen Beleg, und der verlangt es.
        api.MapGet("/vorschlaege", async (DocumentService service, CancellationToken ct)
            => Results.Ok(await service.LinkSuggestionsAsync(ct)));

        // ── Belege ohne Art, zu denen der Text eine benennt ──────────────────────────────
        //
        // Derselbe Schirm und derselbe Grund wie oben: Die Antwort entsteht, indem der Text
        // des ganzen Bestands durchgegangen wird. Deshalb steht sie hier und nicht nebenbei
        // an der Belegliste, die am haeufigsten geoeffnet wird.
        api.MapGet("/typvorschlaege", async (DocumentService service, CancellationToken ct)
            => Results.Ok(await service.TypeSuggestionsAsync(ct)));

        // Der Sammellauf. Ohne Obergrenze, weil der gespeicherte Text gelesen wird und nicht
        // die Datei -- kein Blatt geht durch eine Erkennung.
        api.MapPost("/typvorschlaege/uebernehmen", async (
                DocumentService service, CancellationToken ct)
            => Results.Ok(new TypeSuggestionResultDto
            {
                Applied = await service.ApplyTypeSuggestionsAsync(ct),
            }))
            .RequireAuthorization(AuthPolicies.Write);

        // Der einzelne Streitfall, den ein Mensch gelesen und gedrueckt hat. Nicht ueber den
        // allgemeinen Aenderungsweg: Der verlangt den ganzen Datensatz, und was die Zeile
        // nicht mitschickt, waere danach geloescht.
        api.MapPost("/{id:int}/typvorschlag", async (
                int id, DocumentService service, CancellationToken ct)
            => await service.ApplyTypeSuggestionAsync(id, ct)
                ? Results.NoContent()
                : Results.NotFound())
            .RequireAuthorization(AuthPolicies.Write);

        // Was zu einem Beleg an Werten dasteht, gelesen wie eingetragen.
        api.MapGet("/{id:int}/felder", async (
                int id, DocumentService service, CancellationToken ct)
            => Results.Ok(await service.FieldsAsync(id, ct)));

        // Ein Paar dazuschreiben. Derselbe Name berichtigt, statt danebenzustellen.
        api.MapPost("/{id:int}/felder", async (
                int id, AddDocumentFieldRequest request, DocumentService service,
                CancellationToken ct)
            => await service.AddFieldAsync(id, request, ct) is { } feld
                ? Results.Ok(feld)
                : Results.BadRequest())
            .RequireAuthorization(AuthPolicies.Write);

        // Ein eingetragenes Paar wieder wegnehmen. Der Schlüssel steht im Rumpf: Er trägt
        // einen getippten Namen mit, und Adressen landen in Protokollen.
        api.MapPost("/{id:int}/felder/entfernen", async (
                int id, RemoveDocumentFieldRequest request, DocumentService service,
                CancellationToken ct)
            => await service.RemoveFieldAsync(id, request.Key, ct)
                ? Results.NoContent()
                : Results.NotFound())
            .RequireAuthorization(AuthPolicies.Write);

        // Freigabe eines Dokuments: Haushalt oder nur ich.
        api.MapPut("/{id:int}/freigabe", async (
                int id, DocumentSharingRequest request, DocumentService service, CancellationToken ct)
            => await service.SetSharingAsync(id, request.Sharing, ct)
                ? Results.NoContent()
                : Results.NotFound())
            .RequireAuthorization(AuthPolicies.Write);

        // Den Text nachholen, für alles, was vor der Suche nach Text abgelegt wurde. Die
        // Obergrenze steht da, damit der Aufruf endet statt in eine Zeitüberschreitung zu laufen.
        api.MapPost("/volltext", async (int? limit, DocumentService service, CancellationToken ct)
            => Results.Ok(new BackfillResultDto { Gelesen = await service.BackfillTextAsync(limit ?? 50, ct) }))
            .RequireAuthorization(AuthPolicies.Write);

        // Einen einzelnen Beleg noch einmal durch die Texterkennung schicken — auch wenn
        // schon Text da ist. Der Nachlauf oben nimmt nur, wo gar nichts steht; ein Blatt, das
        // verdreht gelesen wurde, trägt aber Text, nur falschen. Ohne diesen Weg bliebe es
        // für immer dabei.
        //
        // Je Beleg und nicht über den Bestand: Jeder Lauf kostet die Erkennung Sekunden, und
        // wer ihn drückt, hat den falschen Text vor sich.
        api.MapPost("/{id:int}/text-neu", async (
                int id, DocumentService service, CancellationToken ct)
            => await service.RereadTextAsync(id, ct) is { } ergebnis
                ? Results.Ok(ergebnis)
                : Results.NotFound())
            .RequireAuthorization(AuthPolicies.Write);

        // Datum und Namen nachziehen, für alles, was vor dem Lesen des Datums abgelegt wurde.
        // Ohne Obergrenze: Gelesen wird der gespeicherte Text, nicht die Datei.
        api.MapPost("/nachziehen", async (DocumentService service, CancellationToken ct)
            => Results.Ok(await service.BackfillDatesAndNamesAsync(ct)))
            .RequireAuthorization(AuthPolicies.Write);

        // Schreiben durch das Sprachmodell ansehen lassen. In Schüben, wie beim Volltext: Jeder
        // Beleg kostet das Modell ein bis zwei Sekunden.
        api.MapPost("/durchsehen", async (
                int? limit, DocumentActionService service, CancellationToken ct)
            => Results.Ok(await service.ScanAsync(limit ?? 20, ct)))
            .RequireAuthorization(AuthPolicies.Write);

        // Wer diesen einen Beleg läse, und ob er dabei den Rechner verlässt. Je Beleg und
        // nicht einmal für alle: Ein Blatt ohne Textebene kann der örtliche Leser nicht
        // lesen, ein auswärtiges Modell schon — und was am Knopf steht, muss für das Blatt
        // gelten, das darunter liegt.
        //
        // Antwortet niemand, fällt der Knopf weg: Einer, der sicher scheitert, ist schlimmer
        // als keiner.
        api.MapGet("/{id:int}/lesedienst", async (
                int id, DocumentReadingService service, CancellationToken ct)
            => await service.ZustandFuerAsync(id, ct) is { } zustand
                ? Results.Ok(zustand)
                : Results.NotFound());

        // Einen einzelnen Beleg lesen lassen. Bewusst je Beleg und ohne Sammellauf: Ein Knopf,
        // der hundert Belege auf einmal hinausschickt, ist etwas anderes als einer, der einen
        // schickt, auch wenn beide gleich aussehen. Gespeichert wird hier nichts.
        api.MapPost("/{id:int}/lesen", async (
                int id, DocumentReadingService service, CancellationToken ct)
            => await service.ReadAsync(id, ct) is { } gelesen
                ? Results.Ok(gelesen)
                : Results.NotFound())
            .RequireAuthorization(AuthPolicies.Write);

        api.MapGet("/search", async (string q, DocumentService service, CancellationToken ct)
            => Results.Ok(await service.SearchAsync(q, ct)));

        api.MapGet("/for/{targetType}/{targetId:int}", async (
                LinkTargetType targetType, int targetId, DocumentService service, CancellationToken ct)
            => Results.Ok(await service.GetForTargetAsync(targetType, targetId, ct)));

        api.MapGet("/{id:int}", async (int id, DocumentService service, CancellationToken ct) =>
        {
            var document = await service.GetAsync(id, ct);
            return document is null ? Results.NotFound() : Results.Ok(document);
        });

        // Liefert die Datei aus. Fehlt sie, ist das kein Serverfehler, sondern der gestaltete
        // Zustand „Datei nicht gefunden“ — der Client zeigt ihn im Detail an.
        //
        // Ohne „download“ geht sie zum **Anzeigen** hinaus: mit Dateinamen im Kopf der Antwort
        // setzt ASP.NET „Content-Disposition: attachment“, und dann lädt der Browser die Datei
        // herunter, statt sie zu zeigen — die Vorschau blieb dadurch leer. Der Download hat
        // seine eigene Adresse und behält den Dateinamen.
        api.MapGet("/{id:int}/file", async (
            int id, bool? download, DocumentService service, CancellationToken ct) =>
        {
            var file = await service.OpenAsync(id, forDisplay: download != true, ct);

            if (file is null)
            {
                return Results.NotFound();
            }

            return download == true
                ? Results.File(file.Value.Content, file.Value.ContentType, file.Value.FileName)
                : Results.File(file.Value.Content, file.Value.ContentType, enableRangeProcessing: true);
        });

        // Dateiannahme. Der Schutz vor fremden Formularen liegt beim Anmelde-Cookie mit
        // SameSite=Strict — ein anderer Ursprung bekommt es nicht mitgeschickt.
        api.MapPost("/", async (
            IFormFile file,
            DocumentArea area,
            string? title,
            int? documentTypeId,
            DateOnly? documentDate,
            DocumentService service,
            DocumentPathService paths,
            CancellationToken ct) =>
        {
            if (file.Length == 0)
            {
                return Results.Problem("Die Datei ist leer.", statusCode: StatusCodes.Status400BadRequest);
            }

            if (file.Length > paths.MaxFileSizeBytes)
            {
                return Results.Problem(
                    $"Die Datei ist größer als {paths.MaxFileSizeBytes / 1024 / 1024} MB.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            try
            {
                await using var content = file.OpenReadStream();
                var result = await service.UploadAsync(
                    content, file.FileName, area, title, documentTypeId, documentDate, ct: ct);

                return Results.Ok(result);
            }
            catch (ArgumentException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write).DisableAntiforgery();

        api.MapPut("/{id:int}", async (
            int id, UpdateDocumentRequest request, DocumentService service, CancellationToken ct) =>
        {
            var document = await service.UpdateAsync(id, request, ct);
            return document is null ? Results.NotFound() : Results.Ok(document);
        }).RequireAuthorization(AuthPolicies.Write);

        api.MapPut("/{id:int}/path", async (
            int id, FixDocumentPathRequest request, DocumentService service, CancellationToken ct) =>
        {
            try
            {
                var document = await service.FixPathAsync(id, request.RelativePath, ct);
                return document is null ? Results.NotFound() : Results.Ok(document);
            }
            catch (ArgumentException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        // Neu ablegen nach der Vorlage der Belegart.
        //
        // Eigener Aufruf und nicht Teil des Speicherns: Hier bewegt sich eine Datei auf der
        // Platte, und das soll ein Mensch auslösen, der den Zielpfad vorher gelesen hat.
        api.MapPost("/{id:int}/neu-ablegen", async (
                int id, DocumentService service, CancellationToken ct)
            => await service.RefileToKindAsync(id, ct) is { } ziel
                ? Results.Ok(new { Pfad = ziel })
                : Results.NoContent())
            .RequireAuthorization(AuthPolicies.Write);

        api.MapPost("/{id:int}/links", async (
            int id, CreateDocumentLinkRequest request, DocumentService service, CancellationToken ct) =>
        {
            try
            {
                var link = await service.LinkAsync(id, request.TargetType, request.TargetId, ct);
                return link is null ? Results.NotFound() : Results.Ok(link);
            }
            catch (ArgumentException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        // ── Stapelvergabe ───────────────────────────────────────────────────────────────
        //
        // Zwei Wege und nicht einer mit Weiche: Ein Objekt anhaengen und in einen Ordner legen
        // sind verschiedene Dinge — das eine sagt, worum es geht, das andere, wo es liegt. Ein
        // gemeinsamer Endpunkt mit „entweder Ziel oder Ordner“ haette beide Regeln in einen
        // Rumpf gezwungen und jeden Aufrufer zwingen muessen, die unbenutzte Haelfte leer zu
        // lassen.
        //
        // Schreibrecht an beiden: Hier entsteht etwas, anders als bei den Vorschlaegen.
        api.MapPost("/stapel/objekt", async (
                BatchLinkDocumentsRequest request, DocumentService service,
                CancellationToken ct)
            => await Beanstandet(() => service.LinkBatchAsync(request, ct)))
            .RequireAuthorization(AuthPolicies.Write);

        // Die Art zieht den Bereich nach sich und damit die Datei — anders als Objekt und
        // Ordner, die nur sagen, wozu ein Beleg gehört. Deshalb ein eigener Weg und keine
        // Weiche im Objektweg: Zwei Dinge, die verschieden wirken, gehören nicht in einen Rumpf.
        api.MapPost("/stapel/art", async (
                BatchTypeDocumentsRequest request, DocumentService service,
                CancellationToken ct)
            => await Beanstandet(() => service.SetTypeBatchAsync(request, ct)))
            .RequireAuthorization(AuthPolicies.Write);

        api.MapPost("/stapel/ordner", async (
                BatchFolderDocumentsRequest request, DocumentFolderService service,
                CancellationToken ct)
            => await Beanstandet(() => service.SetDocumentFolderBatchAsync(request, ct)))
            .RequireAuthorization(AuthPolicies.Write);

        // Ein POST und kein DELETE: Der Stapel nennt seine Nummern im Rumpf, und einen
        // Nachtragen und nicht ueberschreiben: Der Dienst fasst nur an, was noch auf dem
        // Einlesetag steht. Ein POST aus demselben Grund wie die Stapelwege darueber.
        api.MapPost("/stapel/datum", async (
                BatchDateFromFileNameRequest request, DocumentService service,
                CancellationToken ct)
            => await Beanstandet(() => service.SetDateFromFileNameBatchAsync(request, ct)))
            .RequireAuthorization(AuthPolicies.Write);

        // Derselbe Nachtrag, anderer Zeuge: Was im Dateinamen nicht steht, steht vielleicht
        // auf dem Blatt. Der Weg nebenan -- "/{id}/lesen" -- fragt bewusst je Beleg, weil er
        // einen Beleg hinausschicken kann; dieser kann es nicht. Er fragt nur das Modell auf
        // diesem Rechner und laesst liegen, was es nicht lesen kann.
        //
        // Der Aufrufer schneidet die Menge selbst zu. Ein Durchgang ueber hundert Belege
        // stuende Minuten offen und liefe in die Zeitgrenze des Browsers.
        api.MapPost("/stapel/lesedatum", async (
                BatchModelDateRequest request, DocumentReadingService service,
                CancellationToken ct)
            => await Beanstandet(() => service.DateFromModelBatchAsync(request, ct)))
            .RequireAuthorization(AuthPolicies.Write);

        // DELETE mit Rumpf duerfen Zwischenstellen unterwegs streichen. Die Stapelwege
        // darueber sind aus demselben Grund POST.
        api.MapPost("/stapel/loeschen", async (
                BatchDeleteDocumentsRequest request, DocumentService service,
                CancellationToken ct)
            => await Beanstandet(() => service.DeleteBatchAsync(request, ct)))
            .RequireAuthorization(AuthPolicies.Write);

        api.MapDelete("/links/{linkId:int}", async (
                int linkId, DocumentService service, CancellationToken ct)
            => await service.UnlinkAsync(linkId, ct) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(AuthPolicies.Write);

        api.MapDelete("/{id:int}", async (int id, DocumentService service, CancellationToken ct)
                => await service.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(AuthPolicies.Write);
    }

    /// <summary>Der Kalender und die Termine darin.</summary>
    private static void MapCalendar(IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/kalender").WithTags("Kalender").RequireAuthorization();

        // Der Zeitraum kommt von der Ansicht, nicht vom Monat: Ein Monatsgitter zeigt vorn und
        // hinten Tage der Nachbarmonate, und die blieben sonst immer leer.
        api.MapGet("/", async (
            DateOnly von, DateOnly bis, CalendarService service, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.GetRangeAsync(von, bis, ct));
            }
            catch (ArgumentException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        api.MapPost("/termine", async (
            CreateAppointmentRequest request, CalendarService service, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.CreateAsync(request, ct));
            }
            catch (ArgumentException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        api.MapDelete("/termine/{id:int}", async (
                int id, CalendarService service, CancellationToken ct)
            => await service.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(AuthPolicies.Write);
    }

    private static void MapTasks(IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/tasks").WithTags("Vorgänge").RequireAuthorization();

        api.MapGet("/", async (TaskState? state, TaskService service, CancellationToken ct)
            => Results.Ok(await service.GetListAsync(state, ct)));

        api.MapGet("/summary", async (TaskService service, CancellationToken ct)
            => Results.Ok(await service.GetSummaryAsync(ct)));

        // Die Mail zum Vorgang. Eigener Aufruf, weil der Text groß ist und selten gebraucht
        // wird — an der Zeile hinge er bei jedem Seitenaufruf mit auf der Leitung.
        api.MapGet("/{id:int}/mail", async (int id, TaskService service, CancellationToken ct)
            => await service.GetMailAsync(id, ct) is { } mail
                ? Results.Ok(mail)
                : Results.NotFound());

        api.MapPost("/", async (CreateTaskRequest request, TaskService service, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.CreateAsync(request, ct));
            }
            catch (ArgumentException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        api.MapPatch("/{id:int}/state", async (
                int id, UpdateTaskStateRequest request, TaskService service, CancellationToken ct)
            => await service.SetStateAsync(id, request.State, ct) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(AuthPolicies.Write);

        // Frist und Erinnerung nachtragen. Bis hierher ließen sie sich nur beim Anlegen
        // setzen: Wer einen Vorgang ohne Frist hatte, konnte ihr keine geben — und ein
        // Vorgang ohne Frist steht in keinem Kalender.
        api.MapPatch("/{id:int}/frist", async (
                int id, SetTaskDueRequest request, TaskService service, CancellationToken ct)
            => await Beanstandet(async () => await service.SetDueAsync(
                    id, request.DueOn, request.RemindDaysBefore, ct)
                ? Results.NoContent()
                : Results.NotFound()))
            .RequireAuthorization(AuthPolicies.Write);

        api.MapPatch("/{id:int}/art", async (
                int id, SetTaskKindRequest request, TaskService service, CancellationToken ct)
            => await service.SetKindAsync(id, request.Kind, ct)
                ? Results.NoContent()
                : Results.NotFound())
            .RequireAuthorization(AuthPolicies.Write);

        // Umbenennen. Was die Anwendung selbst anlegt, heißt nach einem Dateinamen oder einem
        // Mailbetreff — „Scannen_1“ sagt in einer Liste offener Vorgänge nichts.
        api.MapPatch("/{id:int}/beleg", async (
                int id, LinkTaskDocumentRequest request, TaskService service,
                CancellationToken ct)
            => await Beanstandet(async () => await service.LinkDocumentAsync(
                    id, request.DocumentId, ct)
                ? Results.NoContent()
                : Results.NotFound()))
            .RequireAuthorization(AuthPolicies.Write);

        api.MapPatch("/{id:int}/titel", async (
            int id, RenameTaskRequest request, TaskService service, CancellationToken ct) =>
        {
            try
            {
                return await service.RenameAsync(id, request.Title, ct)
                    ? Results.NoContent()
                    : Results.NotFound();
            }
            catch (ArgumentException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        // Einen Vorschlag annehmen: Buchung zuordnen, Vorgang schliessen. Nur für die Treffer,
        // die sich nicht von allein entschieden haben — die anderen sind längst zu.
        api.MapPost("/{id:int}/zahlung/{transactionId:int}", async (
                int id, int transactionId, TaskService service, CancellationToken ct)
            => await service.AssignPaymentAsync(id, transactionId, ct)
                ? Results.NoContent()
                : Results.NotFound())
            .RequireAuthorization(AuthPolicies.Write);
    }

    /// <summary>
    /// Die Anlagen in den Gebäuden und das, was an ihnen getan wurde.
    /// </summary>
    /// <remarks>
    /// Der Lebenslauf liegt unter derselben Gruppe wie die Anlagen, obwohl er auch an Fahrzeug
    /// und Objekt hängt: Es ist eine Tabelle und ein Dienst, und zwei Pfade dafür hießen, dass
    /// ein Leser raten muss, welcher die Wahrheit sagt.
    /// </remarks>
    private static void MapAnlagen(IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/anlagen").WithTags("Anlagen").RequireAuthorization();

        api.MapGet("/objekt/{propertyId:int}", async (
                int propertyId, AnlagenService service, CancellationToken ct)
            => Results.Ok(await service.GetListAsync(propertyId, ct)));

        api.MapPost("/objekt/{propertyId:int}", async (
            int propertyId, SaveBuildingComponentRequest request,
            AnlagenService service, CancellationToken ct) =>
        {
            try
            {
                return await service.CreateAsync(propertyId, request, ct) is { } anlage
                    ? Results.Ok(anlage)
                    : Results.NotFound();
            }
            catch (ArgumentException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        api.MapPut("/{id:int}", async (
            int id, SaveBuildingComponentRequest request,
            AnlagenService service, CancellationToken ct) =>
        {
            try
            {
                return await service.UpdateAsync(id, request, ct) is { } anlage
                    ? Results.Ok(anlage)
                    : Results.NotFound();
            }
            catch (ArgumentException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        api.MapDelete("/{id:int}", async (int id, AnlagenService service, CancellationToken ct)
            => await service.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(AuthPolicies.Write);

        // ── Was getan wurde ──

        api.MapGet("/wartung/{art}/{ziel:int}", async (
                LinkTargetType art, int ziel, AnlagenService service, CancellationToken ct)
            => Results.Ok(await service.GetMaintenanceAsync(art, ziel, ct)));

        api.MapPost("/wartung", async (
            SaveMaintenanceRequest request, AnlagenService service, CancellationToken ct) =>
        {
            try
            {
                return await service.AddMaintenanceAsync(request, ct) is { } zeile
                    ? Results.Ok(zeile)
                    : Results.NotFound();
            }
            catch (ArgumentException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        api.MapDelete("/wartung/{id:int}", async (
                int id, AnlagenService service, CancellationToken ct)
            => await service.DeleteMaintenanceAsync(id, ct)
                ? Results.NoContent()
                : Results.NotFound())
            .RequireAuthorization(AuthPolicies.Write);
    }

    private static void MapHealth(IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/health").WithTags("Gesundheit").RequireAuthorization();

        api.MapGet("/bills", async (MedicalBillService service, CancellationToken ct)
            => Results.Ok(await service.GetListAsync(ct)));

        // Der Auszug für den Krankenversicherungsvertrag. Eigener Abruf und nicht Teil des
        // Vertrags: Sonst müsste der Vertragsdienst von Arztrechnungen wissen, und das ist
        // nicht sein Gegenstand. Geholt wird er nur bei genau einer Vertragsart.
        api.MapGet("/vertragsstand", async (
                int? jahr, HealthBalanceService service, CancellationToken ct)
            => Results.Ok(await service.ForPolicyAsync(jahr, ct)));

        api.MapGet("/bills/{id:int}", async (int id, MedicalBillService service, CancellationToken ct) =>
        {
            var bill = await service.GetAsync(id, ct);
            return bill is null ? Results.NotFound() : Results.Ok(bill);
        });

        api.MapPost("/bills", async (
            CreateMedicalBillRequest request, MedicalBillService service, CancellationToken ct) =>
        {
            try
            {
                var bill = await service.CreateAsync(request, ct);
                return Results.Created($"/api/health/bills/{bill.Id}", bill);
            }
            catch (ArgumentException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        api.MapPatch("/bills/{id:int}/status", async (
            int id, AdvanceMedicalBillRequest request, MedicalBillService service, CancellationToken ct) =>
        {
            var bill = await service.AdvanceAsync(id, request.Status, ct);
            return bill is null ? Results.NotFound() : Results.Ok(bill);
        }).RequireAuthorization(AuthPolicies.Write);

        // Löschen gibt es nur für den Fehlgriff — eine Rechnung mit zugeordneter Buchung
        // weist der Dienst ab. Siehe <see cref="MedicalBillService.DeleteAsync"/>.
        api.MapDelete("/bills/{id:int}", async (
            int id, MedicalBillService service, CancellationToken ct) =>
        {
            try
            {
                return await service.DeleteAsync(id, ct)
                    ? Results.NoContent()
                    : Results.NotFound();
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        api.MapGet("/bills/{id:int}/payment-candidates", async (
                int id, MedicalBillService service, CancellationToken ct)
            => Results.Ok(await service.GetPaymentCandidatesAsync(id, ct)));

        api.MapPost("/bills/{id:int}/payment", async (
            int id, LinkPaymentRequest request, MedicalBillService service, CancellationToken ct) =>
        {
            try
            {
                var bill = await service.LinkPaymentAsync(id, request, ct);
                return bill is null ? Results.NotFound() : Results.Ok(bill);
            }
            catch (ArgumentException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        // Belegerkennung. Ohne angebundene Texterkennung antwortet sie leer — die Maske ist
        // dieselbe, nur unausgefüllt.
        api.MapPost("/extract", async (IFormFile file, IBillTextExtractor extractor, CancellationToken ct) =>
        {
            await using var content = file.OpenReadStream();
            return Results.Ok(await extractor.ExtractAsync(content, file.FileName, ct));
        }).RequireAuthorization(AuthPolicies.Write).DisableAntiforgery();

        // Dieselbe Erkennung für einen Beleg, der schon abgelegt ist.
        //
        // Der Weg über die hochgeladene Datei setzt voraus, dass der Beleg noch beim Benutzer
        // liegt. Was aus dem Scaneingang kommt, liegt aber längst in der Ablage und ist
        // gelesen — dieselbe Datei ein zweites Mal hochzuladen, nur um ihre Zahlen zu
        // bekommen, wäre Arbeit für nichts. Der gespeicherte Text genügt.
        api.MapGet("/extract/{documentId:int}", async (
            int documentId, DocumentService documents, MedicalBillService bills, IClock clock,
            CancellationToken ct) =>
        {
            // Holt den Text nach, falls er fehlt — ein Beleg kann abgelegt worden sein, bevor
            // es eine Erkennung gab.
            await documents.EnsureTextAsync(documentId, ct: ct);

            var text = await documents.TextOfAsync(documentId, ct);
            if (text is null)
            {
                return Results.NotFound();
            }

            var gelesen = BillTextReader.Read(text);

            // Der Deckel gilt je Kalenderjahr, und zwar dem der Rechnung. Steht keins im
            // Beleg, bleibt das laufende — dasselbe, was die Maske als Datum vorgibt.
            var jahr = gelesen.BillDate?.Year ?? clock.Now.Year;

            return Results.Ok(new BillPrefillDto
            {
                Bill = gelesen,
                OwnShare = await bills.OwnShareRuleAsync(jahr, ct),
            });
        }).RequireAuthorization(AuthPolicies.Write);
    }

    /// <summary>
    /// Arbeit &amp; Beruf. Die Zuordnung schlägt vor; bestätigt wird sie von Hand, und sie ist
    /// wieder lösbar — dieselbe Mechanik wie bei PKV-Vorgängen und Rechnungen.
    /// </summary>
    private static void MapWork(IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/work").WithTags("Arbeit").RequireAuthorization();

        api.MapGet("/", async (EmploymentService service, CancellationToken ct)
            => Results.Ok(await service.GetAsync(ct)));

        api.MapPost("/payslips", async (
                CreatePayslipRequest request, EmploymentService service, CancellationToken ct)
            => await Guarded(() => service.CreatePayslipAsync(request, ct)))
            .RequireAuthorization(AuthPolicies.Write);

        api.MapDelete("/payslips/{id:int}", async (int id, EmploymentService service, CancellationToken ct)
            => await service.DeletePayslipAsync(id, ct) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(AuthPolicies.Write);

        // Alles zuordnen, was eindeutig ist. Der Weg für einen Bestand, der vor der
        // Automatik entstanden ist: zehnmal dieselbe eindeutige Entscheidung einzeln zu
        // treffen ist keine Entscheidung mehr.
        api.MapPost("/payslips/zahlungen-zuordnen", async (
                EmploymentService service, CancellationToken ct)
            => Results.Ok(await service.AutoAssignAllAsync(ct)))
            .RequireAuthorization(AuthPolicies.Write);

        api.MapGet("/payslips/{id:int}/payment-candidates", async (
                int id, EmploymentService service, CancellationToken ct)
            => Results.Ok(await service.GetPaymentCandidatesAsync(id, ct)));

        api.MapPost("/payslips/{id:int}/payment", async (
                int id, LinkPayslipPaymentRequest request, EmploymentService service, CancellationToken ct)
            => await Guarded(() => service.LinkPaymentAsync(id, request.TransactionId, ct)))
            .RequireAuthorization(AuthPolicies.Write);

        api.MapDelete("/payslips/{id:int}/payment", async (
                int id, EmploymentService service, CancellationToken ct)
            => await Guarded(() => service.DetachPaymentAsync(id, ct)))
            .RequireAuthorization(AuthPolicies.Write);

        // Der Ladestrom des Dienstwagens. Er hängt hier und nicht am Fahrzeug: Erstattet wird
        // vom Arbeitgeber, und der Zähler an der Wand bleibt, wenn der Wagen wechselt.
        api.MapGet("/ladestrom", async (
                int? employmentId, ChargingService service, CancellationToken ct)
            => Results.Ok(await service.GetAsync(employmentId, ct)));

        api.MapPost("/ladestrom/ablesungen", async (
                CreateChargingReadingRequest request, ChargingService service, CancellationToken ct)
            => await Beanstandet(() => service.AddReadingAsync(request, ct)))
            .RequireAuthorization(AuthPolicies.Write);

        api.MapDelete("/ladestrom/ablesungen/{id:int}", async (
                int id, ChargingService service, CancellationToken ct)
            => await service.DeleteReadingAsync(id, ct) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(AuthPolicies.Write);

        api.MapPost("/ladestrom/saetze", async (
                CreateChargingRateRequest request, ChargingService service, CancellationToken ct)
            => await Beanstandet(() => service.AddRateAsync(request, ct)))
            .RequireAuthorization(AuthPolicies.Write);

        api.MapDelete("/ladestrom/saetze/{id:int}", async (
                int id, ChargingService service, CancellationToken ct)
            => await service.DeleteRateAsync(id, ct) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(AuthPolicies.Write);

        // Die Abrechnung: der Zeitraum, der noch offen ist, festgeschrieben.
        api.MapPost("/ladestrom/abrechnungen", async (
                CreateChargingStatementRequest request, ChargingService service,
                CancellationToken ct)
            => await Beanstandet(() => service.CreateStatementAsync(request, ct)))
            .RequireAuthorization(AuthPolicies.Write);

        api.MapPost("/ladestrom/abrechnungen/{id:int}/station", async (
                int id, AdvanceChargingStatementRequest request, ChargingService service,
                CancellationToken ct)
            => await Beanstandet(async () => await service.AdvanceAsync(id, request.Status, ct)))
            .RequireAuthorization(AuthPolicies.Write);

        api.MapGet("/ladestrom/abrechnungen/{id:int}/zahlungen", async (
                int id, ChargingService service, CancellationToken ct)
            => Results.Ok(await service.GetPaymentCandidatesAsync(id, ct)));

        api.MapPost("/ladestrom/abrechnungen/{id:int}/zahlung", async (
                int id, LinkPaymentRequest request, ChargingService service, CancellationToken ct)
            => await Beanstandet(() => service.LinkPaymentAsync(id, request.TransactionId, ct)))
            .RequireAuthorization(AuthPolicies.Write);

        api.MapDelete("/ladestrom/abrechnungen/{id:int}/zahlung", async (
                int id, ChargingService service, CancellationToken ct)
            => await Beanstandet(() => service.DetachPaymentAsync(id, ct)))
            .RequireAuthorization(AuthPolicies.Write);

        api.MapDelete("/ladestrom/abrechnungen/{id:int}", async (
                int id, ChargingService service, CancellationToken ct) =>
            {
                try
                {
                    return await service.DeleteStatementAsync(id, ct)
                        ? Results.NoContent()
                        : Results.NotFound();
                }
                catch (ArgumentException ex)
                {
                    return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
                }
            })
            .RequireAuthorization(AuthPolicies.Write);
    }

    /// <summary>
    /// Wie <see cref="Guarded{T}"/>, nur auch für <see cref="ArgumentException"/>.
    /// </summary>
    /// <remarks>
    /// Ein verlesener Zählerstand ist ein Einwand gegen die Eingabe, kein Regelverstoß im Sinn
    /// von <see cref="RuleViolationException"/> — und schon gar kein Absturz. Der Mensch soll
    /// lesen, was nicht stimmt, und es berichtigen können.
    /// </remarks>
    private static async Task<IResult> Beanstandet<T>(Func<Task<T>> work)
    {
        try
        {
            return Results.Ok(await work());
        }
        catch (Exception ex) when (ex is ArgumentException or RuleViolationException)
        {
            return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    /// <summary>Fachliche Verstöße kommen als lesbare 400er zurück, nicht als Absturz.</summary>
    private static async Task<IResult> Guarded<T>(Func<Task<T>> work)
    {
        try
        {
            return Results.Ok(await work());
        }
        catch (RuleViolationException ex)
        {
            return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    /// <summary>Anschaffungen — der Platz für Lieferscheine, Rechnungen und Garantiekarten.</summary>
    private static void MapPurchases(IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/purchases").WithTags("Anschaffungen").RequireAuthorization();

        api.MapGet("/", async (PurchaseService service, CancellationToken ct)
            => Results.Ok(await service.GetListAsync(ct)));

        api.MapGet("/{id:int}", async (int id, PurchaseService service, CancellationToken ct) =>
        {
            var purchase = await service.GetAsync(id, ct);
            return purchase is null ? Results.NotFound() : Results.Ok(purchase);
        });
    }

    /// <summary>Fahrzeuge — dieselbe Form wie Immobilien, weil es dieselbe Art Objekt ist.</summary>
    private static void MapVehicles(IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/vehicles").WithTags("Fahrzeuge").RequireAuthorization();

        api.MapGet("/", async (VehicleService service, CancellationToken ct)
            => Results.Ok(await service.GetListAsync(ct)));

        api.MapGet("/{id:int}", async (int id, VehicleService service, CancellationToken ct) =>
        {
            var vehicle = await service.GetAsync(id, ct);
            return vehicle is null ? Results.NotFound() : Results.Ok(vehicle);
        });
    }

    /// <summary>Der Scaneingang. Wegräumen geht erst, wenn Typ und Objekt stehen.</summary>
    private static void MapScanInbox(IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/scan-inbox").WithTags("Scaneingang").RequireAuthorization();

        api.MapGet("/", async (ScanInboxService service, CancellationToken ct)
            => Results.Ok(await service.GetAsync(ct)));

        api.MapPost("/{id:int}/file", async (int id, ScanInboxService service, CancellationToken ct)
            => await service.FileAsync(id, ct)
                ? Results.NoContent()
                : Results.Problem(
                    "Der Beleg bleibt im Eingang, bis Typ und Objekt bestimmt sind.",
                    statusCode: StatusCodes.Status409Conflict))
            .RequireAuthorization(AuthPolicies.Write);

        // Typ und Objekt nachtragen und den Beleg in einem Zug wegräumen — der Weg für alles,
        // was die Einlieferung nicht selbst zuordnen konnte.
        api.MapPost("/{id:int}/assign", async (
            int id, AssignScanInboxRequest request, ScanInboxService service, CancellationToken ct) =>
        {
            try
            {
                return await service.AssignAsync(id, request, ct)
                    ? Results.NoContent()
                    : Results.NotFound();
            }
            catch (ArgumentException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);
    }

    /// <summary>
    /// Belege einlesen — Abschnitt 14 des v5-Handoffs.
    /// </summary>
    /// <remarks>
    /// Zwei Endpunkte für alle Dokumenttypen: analysieren und übernehmen. Welche Felder ein Typ
    /// hat, wohin er gehört und was die Übernahme bewirkt, steht im Typ-Datensatz — nicht in der
    /// Route und nicht in einem Bildschirm.
    /// </remarks>
    private static void MapScan(IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/scan").WithTags("Belege").RequireAuthorization();

        // Der Weg von Hand: Hier hat jemand die Kamera gehalten oder eine Datei gewählt.
        // Das steht fest, weil nur die Oberfläche diesen Endpunkt ruft — der Dienst nimmt
        // „/intake“ und sagt dort selbst, woher er kommt.
        api.MapPost("/analyse", async (
            IFormFile file, DocumentScanService service, CancellationToken ct) =>
        {
            await using var content = file.OpenReadStream();

            try
            {
                return Results.Ok(
                    await service.AnalyseAsync(content, file.FileName, IntakeSource.Camera, ct: ct));
            }
            catch (ArgumentException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write).DisableAntiforgery();

        // Die Einlieferung aus einem überwachten Ordner. Sie geht denselben Weg wie „analyse“
        // und hört am selben Punkt auf: abgelegt, zugeordnet, im Scaneingang. Ein Dienst, der
        // niemanden fragt, darf nichts übernehmen.
        //
        // Größe und Dateiart werden hier geprüft und nicht erst in der Ablage: der Aufrufer ist
        // ein Dienst, der aus der Antwort ableiten muss, ob ein zweiter Versuch Sinn hat. 400
        // heißt „diese Datei nie wieder“, 500 heißt „gleich noch einmal“.
        api.MapPost("/intake", async (
            IFormFile file, string? source, IntakeSource? via, ScanIntakeService service,
            DocumentPathService paths, CancellationToken ct) =>
        {
            if (file.Length == 0)
            {
                return Results.Problem("Die Datei ist leer.", statusCode: StatusCodes.Status400BadRequest);
            }

            if (file.Length > paths.MaxFileSizeBytes)
            {
                return Results.Problem(
                    $"Die Datei ist größer als {paths.MaxFileSizeBytes / 1024 / 1024} MB.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            try
            {
                await using var content = file.OpenReadStream();
                return Results.Ok(await service.TakeInAsync(
                    content, file.FileName, source, via ?? IntakeSource.None, ct: ct));
            }
            catch (ArgumentException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write).DisableAntiforgery();

        // Ein Durchgang durch die gewachsene Ablage. Er nimmt sich eine begrenzte Zahl Belege
        // vor und hört dann auf — ein Aufruf, der eine Viertelstunde läuft, sagt niemandem, wie
        // weit er ist, und ein Abbruch in der Mitte sähe aus wie „nichts passiert“. Wiederholt
        // aufgerufen setzt er fort: Was schon abgelegt ist, erkennt die Dublettenprüfung am
        // Abdruck der Datei, lange bevor sie gelesen wird.
        // Was fehlt, bevor jemand drückt. Ordner und Texterkennung stehen beide ausserhalb
        // der Anwendung; wer nur einen Knopf sieht, drückt ihn und weiss hinterher nicht,
        // woran es lag.
        api.MapGet("/bestand", (ArchiveImportService service)
                => Results.Ok(service.State()))
            .RequireAuthorization(AuthPolicies.Write);

        api.MapPost("/bestand", async (
                int? max, int? ab, ArchiveImportService service, CancellationToken ct)
                => Results.Ok(await service.RunAsync(
                    Math.Clamp(max ?? 50, 1, 500), Math.Max(ab ?? 0, 0), ct)))
            .RequireAuthorization(AuthPolicies.Write);

        // Der Prüfschritt für einen bereits abgelegten Beleg — der Weg für alles, was der
        // Ordnerdienst eingeliefert hat. Ohne ihn bliebe ein eingelieferter Beleg für immer
        // unübernommen: er liegt richtig einsortiert da, und keine Fläche führt zur Bestätigung.
        //
        // Schreibend, obwohl es sich wie Lesen anfühlt: die Nachschau liest die abgelegte Datei
        // mit den Regeln von heute und ersetzt damit den gespeicherten Leseabdruck.
        //
        // Gelesen wird die Datei nur beim ersten Mal: Der Text wird aufgehoben, die Leseregeln
        // laufen trotzdem jedes Mal vollständig darüber. <c>neu=true</c> erzwingt das Lesen.
        api.MapGet("/{documentId:int}/review", async (
            int documentId, DocumentScanService service, bool? neu, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.ReviewAsync(documentId, neuLesen: neu == true, ct: ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        // Dieselbe Nachschau, mit von Hand eingetragenen Zeilen. Gerechnet wird hier und nicht
        // im Browser: es soll eine Rechenprobe geben und nicht zwei, von denen die sichtbare
        // die unverbindliche wäre.
        //
        // Übernommen wird auch hier nichts — der Prüfschritt zeigt nur, was dabei herauskäme.
        api.MapPost("/{documentId:int}/review", async (
            int documentId, ScanReviewRequest request, DocumentScanService service,
            CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(
                    await service.ReviewAsync(
                        documentId, request.RowValues, request.Values, ct: ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        // Erst hier verändert sich eine Vermögenszahl, und nur, weil ein Mensch es gesagt hat.
        api.MapPost("/confirm", async (
            ConfirmScanRequest request, DocumentScanService service, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.ConfirmAsync(request, ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);
    }

    /// <summary>
    /// Die Anlege-Flows. Ein Paar Endpunkte für alle Objekttypen: das Formular beschreiben,
    /// das Formular annehmen. Welche Felder es gibt, sagt der Dienst — nicht die Route.
    /// </summary>
    private static void MapCreate(IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/create").WithTags("Anlegen").RequireAuthorization();

        // documentId: der Weg vom Prüfplatz. Liegt ein Beleg daneben, kommt das Formular
        // vorbefüllt zurück — Händler, Kaufdatum und Preis stehen ja auf dem Blatt.
        //
        // transactionId: der Weg aus der Buchungsliste. Eine Bestellung fällt meist erst auf,
        // wenn die Abbuchung im Konto steht — Betrag, Tag und Händler stehen dann schon da.
        api.MapGet("/{type}", async (
            CreateObjectType type, int? documentId, int? transactionId,
            CreateFormService service, CancellationToken ct) =>
        {
            var form = await service.GetFormAsync(type, null, documentId, transactionId, ct);
            return form is null ? Results.NotFound() : Results.Ok(form);
        });

        // Dasselbe Formular, vorbefüllt - plus der Löschabschnitt.
        api.MapGet("/{type}/{id:int}", async (
            CreateObjectType type, int id, CreateFormService service, CancellationToken ct) =>
        {
            var form = await service.GetFormAsync(type, id, null, null, ct);
            return form is null ? Results.NotFound() : Results.Ok(form);
        });

        api.MapPut("/{type}/{id:int}", async (
            CreateObjectType type, int id, CreateRequest request,
            CreateFormService service, CancellationToken ct)
            => Results.Ok(await service.UpdateAsync(type, id, request.Values, ct)))
            .RequireAuthorization(AuthPolicies.Write);

        api.MapDelete("/{type}/{id:int}", async (
            CreateObjectType type, int id, CreateFormService service, CancellationToken ct)
            => Results.Ok(await service.DeleteAsync(type, id, ct)))
            .RequireAuthorization(AuthPolicies.Write);

        // Police oder Beleg einlesen. Ohne angebundene Analyse antwortet er leer — die Datei
        // ist trotzdem abgelegt, und die Maske ist dieselbe, nur unausgefüllt.
        api.MapPost("/{type}/analyse", async (
            CreateObjectType type, IFormFile file, CreateFormService service, CancellationToken ct) =>
        {
            await using var content = file.OpenReadStream();
            try
            {
                return Results.Ok(await service.AnalyseAsync(type, content, file.FileName, ct));
            }
            catch (ArgumentException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write).DisableAntiforgery();

        // Übernahme bestätigen. Vorher verändert kein gelesener Wert irgendetwas.
        api.MapPost("/extractions/{documentId:int}/confirm", async (
                int documentId, CreateFormService service, CancellationToken ct)
            => Results.Ok(await service.ConfirmExtractionsAsync(documentId, ct)))
            .RequireAuthorization(AuthPolicies.Write);

        // documentId: derselbe Beleg wie beim Formular. Was aus ihm entsteht, hängt der Dienst
        // gleich an ihn — sonst stünde der neue Posten da, ohne das Schreiben zu kennen, aus
        // dem er stammt.
        api.MapPost("/{type}", async (
            CreateObjectType type, int? documentId, int? transactionId, CreateRequest request,
            CreateFormService service, CancellationToken ct) =>
        {
            var result = await service.CreateAsync(
                type, request.Values, documentId, transactionId, ct);

            // Auch das Scheitern ist eine gültige Antwort: die Oberfläche braucht das Feld,
            // nicht nur einen Statuscode.
            return Results.Ok(result);
        }).RequireAuthorization(AuthPolicies.Write);
    }

    private static void MapPolicies(IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/policies").WithTags("Vorsorge & Absicherung").RequireAuthorization();

        api.MapGet("/vorsorge", async (PolicyService service, CancellationToken ct)
            => Results.Ok(await service.GetOverviewAsync(capitalForming: true, ct)));

        api.MapGet("/absicherung", async (PolicyService service, CancellationToken ct)
            => Results.Ok(await service.GetOverviewAsync(capitalForming: false, ct)));

        api.MapGet("/{id:int}", async (int id, PolicyService service, CancellationToken ct) =>
        {
            var policy = await service.GetAsync(id, ct);
            return policy is null ? Results.NotFound() : Results.Ok(policy);
        });

        // Einen gemeldeten Stand wieder entfernen. Danach zählt der neueste verbliebene; war es
        // der letzte, hat der Vertrag keinen erreichten Wert mehr.
        api.MapDelete("/reports/{reportId:int}", async (
                int reportId, PolicyService service, CancellationToken ct)
            => await service.DeleteReportAsync(reportId, ct)
                ? Results.NoContent()
                : Results.NotFound()).RequireAuthorization(AuthPolicies.Write);

        MapPolicyValues(app);
    }

    /// <summary>
    /// Die Vermögensübersicht: lesen, prüfen, übernehmen.
    /// </summary>
    /// <remarks>
    /// Zwei Wege hinein, einer hindurch. Die Monatsdatei kommt über den überwachten Ordner und
    /// liegt dann schon als Dokument; die einmalige Historie lädt jemand von Hand hoch. Beide
    /// enden bei derselben Vorschau, weil es dasselbe Format ist — und nur so gilt für beide
    /// dieselbe Schwelle vor der Übernahme.
    /// </remarks>
    private static void MapPolicyValues(IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/policy-values")
            .WithTags("Vorsorge & Absicherung")
            .RequireAuthorization();

        // Der Weg von Hand: die Datei wird abgelegt und in den Scaneingang gestellt, genau wie
        // die eingelieferte. Nichts wird übernommen — die Antwort nennt nur, wo sie nun liegt.
        api.MapPost("/einlesen", async (
            IFormFile file, ScanIntakeService service, DocumentPathService paths,
            CancellationToken ct) =>
        {
            if (file.Length == 0)
            {
                return Results.Problem("Die Datei ist leer.", statusCode: StatusCodes.Status400BadRequest);
            }

            if (file.Length > paths.MaxFileSizeBytes)
            {
                return Results.Problem(
                    $"Die Datei ist größer als {paths.MaxFileSizeBytes / 1024 / 1024} MB.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            try
            {
                await using var content = file.OpenReadStream();
                return Results.Ok(await service.TakeInAsync(
                    content, file.FileName, null, IntakeSource.Camera, ct: ct));
            }
            catch (Exception ex) when (ex is ArgumentException or StatementFormatException)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write).DisableAntiforgery();

        // Der Prüfschritt. Er liest die abgelegte Datei bei jedem Aufruf neu und stellt daneben,
        // was im Bestand steht — lesend, es verändert nichts.
        api.MapGet("/{documentId:int}", async (
            int documentId, PolicyValueImportService service, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.PreviewAsync(documentId, ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        // Erst hier verändert sich eine Vermögenszahl, und nur, weil ein Mensch es gesagt hat.
        api.MapPost("/uebernehmen", async (
            ConfirmPolicyValuesRequest request, PolicyValueImportService service,
            CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.ConfirmAsync(request, ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);
    }

    private static void MapHousing(IEndpointRouteBuilder app)
    {
        var properties = app.MapGroup("/api/properties").WithTags("Wohnen").RequireAuthorization();

        properties.MapGet("/", async (PropertyService service, CancellationToken ct)
            => Results.Ok(await service.GetListAsync(ct)));

        properties.MapGet("/{id:int}", async (int id, PropertyService service, CancellationToken ct) =>
        {
            var property = await service.GetAsync(id, ct);
            return property is null ? Results.NotFound() : Results.Ok(property);
        });

        var contracts = app.MapGroup("/api/contracts").WithTags("Wohnen").RequireAuthorization();

        contracts.MapGet("/{id:int}", async (int id, PropertyService service, CancellationToken ct) =>
        {
            var contract = await service.GetContractAsync(id, ct);
            return contract is null ? Results.NotFound() : Results.Ok(contract);
        });

        // Die Kennzahlen eines Vertrags — was ihn mit einem anderen vergleichbar macht.
        contracts.MapPost("/{id:int}/kennzahlen", async (
                int id, AddContractFactRequest request, PropertyService service,
                CancellationToken ct)
            => await Beanstandet(() => service.AddContractFactAsync(id, request, ct)))
            .RequireAuthorization(AuthPolicies.Write);

        contracts.MapPost("/{id:int}/nummer", async (
                int id, PropertyService service, CancellationToken ct)
            => await Beanstandet(() => service.AdoptContractNumberAsync(id, ct)))
            .RequireAuthorization(AuthPolicies.Write);

        contracts.MapDelete("/kennzahlen/{id:int}", async (
                int id, PropertyService service, CancellationToken ct)
            => await Beanstandet(() => service.DeleteContractFactAsync(id, ct)))
            .RequireAuthorization(AuthPolicies.Write);

        // ── Überweisungen ──────────────────────────────────────────────────────
        //
        // Hier geht Geld hinaus. Der Auftrag braucht deshalb dieselbe Schreibberechtigung wie
        // jede Änderung — und die PIN, die der Inhaber je Auftrag eintippt.
        var transfers = app.MapGroup("/api/ueberweisungen").WithTags("Konten")
            .RequireAuthorization();

        transfers.MapGet("/entwurf/{invoiceId:int}", async (
            int invoiceId, TransferService service, CancellationToken ct) =>
        {
            var entwurf = await service.PrepareAsync(invoiceId, ct);
            return entwurf is null ? Results.NotFound() : Results.Ok(entwurf);
        });

        transfers.MapGet("/konto/{accountId:int}", async (
                int accountId, TransferService service, CancellationToken ct)
            => Results.Ok(await service.GetListAsync(accountId, ct)));

        transfers.MapPost("/", async (
                TransferRequest request, TransferService service, CancellationToken ct)
            => await Beanstandet(() => service.SubmitAsync(request, ct)))
            .RequireAuthorization(AuthPolicies.Write);

        var invoices = app.MapGroup("/api/invoices").WithTags("Wohnen").RequireAuthorization();

        invoices.MapGet("/{id:int}", async (int id, PropertyService service, CancellationToken ct) =>
        {
            var invoice = await service.GetInvoiceAsync(id, ct);
            return invoice is null ? Results.NotFound() : Results.Ok(invoice);
        });

        invoices.MapGet("/{id:int}/payment-candidates", async (
                int id, PropertyService service, CancellationToken ct)
            => Results.Ok(await service.GetPaymentCandidatesAsync(id, ct)));

        invoices.MapPost("/{id:int}/pay", async (
            int id, PayInvoiceRequest request, PropertyService service, CancellationToken ct) =>
        {
            try
            {
                var invoice = await service.PayAsync(id, request, ct);
                return invoice is null ? Results.NotFound() : Results.Ok(invoice);
            }
            catch (Exception ex) when (ex is ArgumentException or RuleViolationException)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);
    }

    private static void MapLiquidity(IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/liquidity").WithTags("Liquidität").RequireAuthorization();

        api.MapGet("/", async (LiquidityService service, CancellationToken ct)
            => Results.Ok(await service.GetAsync(ct)));

        api.MapGet("/cashflow", async (int? months, LiquidityService service, CancellationToken ct)
            => Results.Ok(await service.GetCashFlowAsync(months ?? LiquidityService.DefaultMonths, ct)));

        api.MapGet("/savings", async (LiquidityService service, CancellationToken ct)
            => Results.Ok(await service.GetSavingsPotentialAsync(ct)));
    }
}
