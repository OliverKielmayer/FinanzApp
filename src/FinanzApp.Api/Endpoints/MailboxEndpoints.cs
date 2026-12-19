using FinanzApp.Api.Application;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Mail;
using FinanzApp.Shared.Contracts;
using MimeKit;

namespace FinanzApp.Api.Endpoints;

/// <summary>
/// Das Postfach: Konten hinterlegen, den Eingang ansehen, eine Mail übernehmen.
/// </summary>
/// <remarks>
/// <para><b>Nichts hier verändert das Postfach.</b> Gelesen wird mit einer Verbindung, die
/// nur lesen darf; kein Aufruf markiert, verschiebt oder löscht. Das ist keine Vergesslichkeit,
/// sondern Stufe zwei von dreien — Verschieben und Löschen kommen danach und ausdrücklich.</para>
/// <para><b>Das Kennwort geht nie hinaus.</b> Es gibt keinen Endpunkt, der es herausgäbe, und
/// der Vertrag für die Kontenliste hat kein Feld dafür. Herein kommt es über
/// <see cref="SaveMailAccountRequest.Secret"/>, und dort darf es beim Ändern leer bleiben.</para>
/// </remarks>
public static class MailboxEndpoints
{
    public static void MapMailbox(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/postfaecher").WithTags("Postfach").RequireAuthorization();

        api.MapGet("/", async (MailAccountService service, CancellationToken ct)
            => Results.Ok(await service.GetListAsync(ct)));

        api.MapPost("/", async (
                SaveMailAccountRequest request, MailAccountService service, CancellationToken ct)
            => await Beanstandet(async () => Results.Ok(await service.CreateAsync(request, ct))))
            .RequireAuthorization(AuthPolicies.Write);

        api.MapPut("/{id:int}", async (
                int id, SaveMailAccountRequest request, MailAccountService service,
                CancellationToken ct)
            => await Beanstandet(async () => await service.UpdateAsync(id, request, ct) is { } k
                ? Results.Ok(k)
                : Results.NotFound()))
            .RequireAuthorization(AuthPolicies.Write);

        api.MapDelete("/{id:int}", async (
                int id, MailAccountService service, CancellationToken ct)
            => await service.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(AuthPolicies.Write);

        // Nachsehen, ob Verbindung und Anmeldung stehen. Schreibend, weil der Befund am Konto
        // festgehalten wird — und weil ein Anmeldeversuch beim Anbieter kein Lesevorgang ist.
        api.MapPost("/{id:int}/probe", async (
                int id, MailAccountService service, CancellationToken ct)
            => await service.ProbeAsync(id, ct) is { } ergebnis
                ? Results.Ok(ergebnis)
                : Results.NotFound())
            .RequireAuthorization(AuthPolicies.Write);

        api.MapGet("/{id:int}/eingang", async (
                int id, MailAccountService service, CancellationToken ct)
            => await Erreichbar(async () => await service.GetInboxAsync(id, ct) is { } eingang
                ? Results.Ok(eingang)
                : Results.NotFound()));

        api.MapGet("/{id:int}/eingang/{uid:long}", async (
                int id, long uid, MailAccountService service, CancellationToken ct)
            => Nummer(uid) is not { } nummer
                ? Results.NotFound()
                : await Erreichbar(
                    async () => await service.GetMessageAsync(id, nummer, ct) is { } mail
                        ? Results.Ok(mail)
                        : Results.NotFound()));

        api.MapGet("/{id:int}/ordner", async (
                int id, MailAccountService service, CancellationToken ct)
            => await Erreichbar(async () => await service.GetFoldersAsync(id, ct) is { } ordner
                ? Results.Ok(ordner)
                : Results.NotFound()));

        // Verschieben. Schreibend am Postfach, und darum auch hier schreibend berechtigt:
        // Wer in dieser Anwendung nichts ändern darf, räumt auch kein fremdes Postfach um.
        api.MapPost("/{id:int}/eingang/{uid:long}/verschieben", async (
                int id, long uid, MoveMailRequest request, MailAccountService service,
                CancellationToken ct) =>
            Nummer(uid) is not { } nummer
                ? Results.NotFound()
                : await Beanstandet(async () => await Erreichbar(async () =>
                    await service.MoveAsync(id, nummer, request.Folder, ct) switch
                    {
                        null => Results.NotFound(),
                        false => Results.Problem(
                            "Diese Nachricht liegt nicht mehr im Ordner.",
                            statusCode: StatusCodes.Status404NotFound),
                        true => Results.NoContent(),
                    })))
            .RequireAuthorization(AuthPolicies.Write);

        // „Löschen“ heißt: in den Papierkorb. Der Weg heißt deshalb auch so — ein Pfad namens
        // „loeschen“ verspräche etwas anderes, als er tut, und das wäre die falsche Richtung
        // für eine Handlung, bei der es auf den Unterschied ankommt.
        api.MapPost("/{id:int}/eingang/{uid:long}/papierkorb", async (
                int id, long uid, MailAccountService service, CancellationToken ct) =>
            Nummer(uid) is not { } nummer
                ? Results.NotFound()
                : await Erreichbar(async () =>
                {
                    try
                    {
                        return await service.TrashAsync(id, nummer, ct) switch
                        {
                            null => Results.NotFound(),
                            false => Results.Problem(
                                "Diese Nachricht liegt nicht mehr im Ordner.",
                                statusCode: StatusCodes.Status404NotFound),
                            true => Results.NoContent(),
                        };
                    }
                    catch (InvalidOperationException ex)
                    {
                        // Kein Papierkorb. Das ist kein Serverfehler, sondern eine Lage, die
                        // der Mensch kennen muss — die Nachricht liegt noch da.
                        return Results.Problem(
                            ex.Message, statusCode: StatusCodes.Status409Conflict);
                    }
                }))
            .RequireAuthorization(AuthPolicies.Write);

        MapTakeover(api);
    }

    /// <summary>
    /// Eine Mail zum Vorgang machen.
    /// </summary>
    /// <remarks>
    /// <para><b>Anhänge zuerst, Vorgang zuletzt</b> — dieselbe Reihenfolge wie im Ordnerdienst
    /// und aus demselben Grund: Erst danach gibt es den Beleg, auf den der Vorgang zeigen
    /// kann. Umgekehrt zeigte er auf nichts, und wer die Zeile anfasste, landete im Leeren,
    /// während der Anhang zwei Klicks weiter in der Ablage lag.</para>
    /// <para><b>Die Mail bleibt liegen.</b> Übernehmen heißt hier: eine Abschrift anlegen.
    /// Was mit der Nachricht im Postfach geschieht, entscheidet der Mensch in Stufe drei.</para>
    /// </remarks>
    private static void MapTakeover(IEndpointRouteBuilder api)
    {
        api.MapPost("/{id:int}/eingang/{uid:long}/vorgang", async (
            int id, long uid, MailAccountService konten, TaskService vorgaenge,
            ScanIntakeService belege, ILoggerFactory protokoll, CancellationToken ct) =>
        {
            if (Nummer(uid) is not { } nummer
                || await konten.GetAccessAsync(id, ct) is not { } zugang)
            {
                return Results.NotFound();
            }

            var log = protokoll.CreateLogger("Postfach.Uebernahme");

            MimeMessage? nachricht;
            try
            {
                nachricht = await MailboxReader.FetchAsync(zugang, nummer, ct);
            }
            catch (Exception ex)
            {
                return Results.Problem(
                    "Das Postfach war nicht erreichbar: " + ex.Message,
                    statusCode: StatusCodes.Status502BadGateway);
            }

            if (nachricht is null)
            {
                return Results.Problem(
                    "Diese Nachricht liegt nicht mehr im Ordner.",
                    statusCode: StatusCodes.Status404NotFound);
            }

            var (text, ausHtml) = MailText.Read(nachricht);
            var betreff = string.IsNullOrWhiteSpace(nachricht.Subject)
                ? MailText.OhneBetreff
                : nachricht.Subject.Trim();
            var von = Absender(nachricht);

            // Einmal gebaut und zweimal gebraucht: Der Umschlag haengt sich an jeden Anhang,
            // und wenn keiner kam, an den Vorgang.
            var umschlag = new MailOriginRequest
            {
                MessageId = nachricht.MessageId?.Trim(),
                Subject = betreff,
                From = von,
                SentAt = nachricht.Date,
                Body = text,
                FromHtml = ausHtml,
            };

            // Die Anhänge gehen denselben Weg wie jeder andere Beleg: durch den Eingang, mit
            // Dublettenprüfung am Abdruck. Was der Eingang nicht will, bleibt liegen — ohne
            // die Übernahme zu verhindern, denn die Mail selbst ist die Sache.
            var abgelegt = new List<int>();
            var versucht = 0;
            foreach (var teil in nachricht.Attachments.OfType<MimePart>())
            {
                if (string.IsNullOrWhiteSpace(teil.FileName))
                {
                    continue;
                }

                versucht++;

                try
                {
                    using var speicher = new MemoryStream();
                    await teil.Content.DecodeToAsync(speicher, ct);
                    speicher.Position = 0;

                    var ergebnis = await belege.TakeInAsync(
                        speicher,
                        teil.FileName,
                        $"Postfach: „{betreff}“ von {von} ({nachricht.Date:dd.MM.yyyy})",
                        IntakeSource.Mailbox,

                        // Der Betreff als Titel — ausdruecklich weitergereicht und nicht
                        // aus dem Herkunftssatz darueber gelesen. Ein Filter, der an einer
                        // Formulierung haengt, zerbricht beim ersten Umformulieren.
                        titel: MailTitle.Fuer(betreff),

                        // Der Umschlag haengt am Beleg und nicht am Vorgang: Den gibt es
                        // jetzt noch nicht, und bei einer Rechnung oder einer Frist steht
                        // sie oft nur in der Mail und nicht im Anhang.
                        post: umschlag,
                        ct: ct);

                    if (ergebnis.DocumentId is { } nr)
                    {
                        abgelegt.Add(nr);
                    }
                }
                catch (Exception ex)
                {
                    log.LogWarning(
                        ex, "Anhang {Datei} aus „{Betreff}“ nicht abgelegt.",
                        teil.FileName, betreff);
                }
            }

            // Hier endet die Uebernahme, wenn etwas mitkam: Die Anhaenge liegen im Eingang
            // und werden dort angesehen. Ein Vorgang entsteht erst, wenn jemand ihn dort
            // anlegt — vorher weiss niemand, ob es ueberhaupt Handlungsbedarf gibt.
            if (abgelegt.Count > 0)
            {
                return Results.Ok(new MailIntakeResultDto { Documents = abgelegt.Count });
            }

            // Ohne Anhang ist die Mail selbst die Sache. Es gaebe nichts anzusehen, also
            // entsteht der Vorgang gleich — wie bisher.
            try
            {
                var vorgang = await vorgaenge.CreateAsync(
                    new CreateTaskRequest
                    {
                        Title = betreff,
                        // Nicht pauschal „ohne Anhang“: Kam einer und liess sich nicht
                        // ablegen, stuende hier das Gegenteil der Wahrheit, und niemand
                        // suchte danach.
                        Detail = $"Mail von {von} vom {nachricht.Date:dd.MM.yyyy} · "
                                 + (versucht == 0 ? "ohne Anhang" : "Anhang nicht übernommen"),

                        // Keine Quelle: Es gibt keinen Beleg.
                        Mail = umschlag,
                    },
                    ct);

                return Results.Ok(new MailIntakeResultDto { Documents = 0, Task = vorgang });
            }
            catch (ArgumentException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);
    }

    // ── Innen ──────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Die Nachrichtennummer aus dem Pfad.
    /// </summary>
    /// <remarks>
    /// IMAP zählt mit vorzeichenlosen Zweiunddreißigbit-Zahlen, die Route nimmt
    /// <c>long</c>: Ein <c>:int</c> wiese die obere Hälfte des gültigen Bereichs ab, und
    /// zwar als „gibt es nicht“ statt als „zu groß“.
    /// </remarks>
    private static uint? Nummer(long wert)
        => wert is > 0 and <= uint.MaxValue ? (uint)wert : null;

    /// <summary>Wie der Absender dasteht: Name und Anschrift, sonst nur die Anschrift.</summary>
    private static string Absender(MimeMessage nachricht)
    {
        if (nachricht.From.Mailboxes.FirstOrDefault() is not { } von)
        {
            return "(ohne Absender)";
        }

        return string.IsNullOrWhiteSpace(von.Name) ? von.Address : $"{von.Name} <{von.Address}>";
    }

    private static async Task<IResult> Beanstandet(Func<Task<IResult>> was)
    {
        try
        {
            return await was();
        }
        catch (ArgumentException ex)
        {
            return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }
    }

    /// <summary>
    /// Ein Postfach, das nicht antwortet, ist kein Fehler dieser Anwendung.
    /// </summary>
    /// <remarks>
    /// 502 und nicht 500: Der Unterschied zwischen „der Anbieter ist gerade nicht da“ und
    /// „hier ist etwas kaputt“ entscheidet, ob jemand es gleich noch einmal versucht oder
    /// anfängt zu suchen. Der Grund steht dabei — sonst bliebe nur „ging nicht“.
    /// </remarks>
    private static async Task<IResult> Erreichbar(Func<Task<IResult>> was)
    {
        try
        {
            return await was();
        }
        catch (Exception ex)
        {
            return Results.Problem(
                "Das Postfach war nicht erreichbar: " + ex.Message,
                statusCode: StatusCodes.Status502BadGateway);
        }
    }
}
