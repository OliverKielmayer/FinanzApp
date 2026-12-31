using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using FinanzApp.Shared.Formatting;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Application;

/// <summary>
/// Der Vorgänge-Tab: alles Unerledigte aus allen Bereichen an einer Stelle.
/// </summary>
/// <remarks>
/// <para>Die meisten Einträge entstehen von selbst — aus Vertragsende minus Kündigungsfrist, aus
/// einer Rechnungsfälligkeit, aus einer Erstattung ohne Zahlungseingang. Erzeugt wird beim Lesen
/// der Liste; der eindeutige Index auf Quelle und Quell-Id sorgt dafür, dass daraus keine
/// Dubletten werden.</para>
/// <para>Der Erzeugungsgrund steht mit in der Aufgabe. Ohne ihn stünde im Vorgänge-Tab eine Zeile,
/// die niemand angelegt hat und deren Herkunft niemand erklären kann.</para>
/// </remarks>
public sealed class TaskService(
    FinanzAppDbContext db, IClock clock, ObjectLabelService labels)
{
    /// <summary>Wie früh vor einer Kündigungsfrist erinnert wird.</summary>
    private const int NoticeLeadDays = 90;

    /// <summary>Wie früh vor einer Rechnungsfälligkeit erinnert wird. Ein Monat Vorlauf reicht,
    /// um noch zu widersprechen oder Geld bereitzulegen.</summary>
    private const int InvoiceLeadDays = 30;

    /// <summary>Wie früh vor einer Frist aus einem Schreiben erinnert wird.</summary>
    private const int DocumentDueLeadDays = 30;

    /// <summary>
    /// Wie viele Zahlungsvorschläge höchstens an einer Zeile stehen.
    /// </summary>
    /// <remarks>
    /// Ein runder Betrag trifft auf einem Konto mit Jahren an Buchungen viele Male. Alle
    /// anzubieten hiesse, die Entscheidung durch eine Suchaufgabe zu ersetzen; die drei
    /// nächsten an der Frist sind die, die überhaupt in Frage kommen. Wer dort nichts findet,
    /// hakt den Vorgang von Hand ab — das kann er bei einem Schreiben ohnehin.
    /// </remarks>
    private const int MostSuggestions = 3;

    /// <summary>
    /// Wie lange eine abgelaufene Frist aus einem Schreiben noch auf dem Tisch bleibt.
    /// </summary>
    /// <remarks>
    /// Anders als bei einer erfassten Rechnung weiß die Anwendung hier nicht, ob bezahlt wurde
    /// — es gibt keinen Status, nur den Satz auf dem Papier. Ohne untere Grenze stünde der
    /// Vorgänge-Tab irgendwann voller Fristen aus abgelegten Jahren: Archäologie statt Arbeit.
    /// Einen Monat bleibt sie liegen, danach gilt sie als erledigt oder als verpasst, und
    /// beides ändert eine Aufgabe nicht mehr.
    /// </remarks>
    private const int DocumentDueGraceDays = 30;

    public async Task<TaskListDto> GetListAsync(TaskState? state = null, CancellationToken ct = default)
    {
        await SynchroniseAsync(ct);

        var today = clock.Today;
        var rows = await NurSichtbareAsync(
            await db.TaskItems.AsNoTracking().ToListAsync(ct), ct);

        var amounts = await LoadAmountsAsync(rows, ct);

        // Nur die Nummern, nie die Texte. Ein Include zöge achtunddreißig Mailtexte mit, von
        // denen höchstens einer gelesen wird.
        var mitMail = (await db.TaskMails.Select(m => m.TaskItemId).ToListAsync(ct)).ToHashSet();

        // Was nach dem Abgleich offen blieb: Treffer, die sich nicht von allein entscheiden
        // liessen. Sie gehören an die Zeile, zu der sie gehören, und nicht in eine eigene Liste
        // — der Vorgang ist die Frage, der Vorschlag ist die mögliche Antwort.
        var vorschlaege = await PaymentMatchesAsync(
            rows.Where(r => r.State != TaskState.Done).ToList(), ct);

        // Dieselbe Zeile wie beim Anlegen, und nur das darübergelegt, was allein die Liste
        // kennt. Bis zum 09.12.2026 stand hier eine zweite Aufzählung aller Felder — die
        // Bemerkung an ToDto versprach schon damals, es gebe nur eine. Zwei neue Felder gingen
        // der Liste dadurch verloren, und keine der Prüfungen sah es: Sie fragten nach der
        // Frist, und die stand in beiden Aufzählungen.
        var items = rows
            .Select(row => ToDto(row, today, mitMail.Contains(row.Id)) with
            {
                Amount = amounts.GetValueOrDefault(row.Id),
                PaymentSuggestions = vorschlaege.TryGetValue(row.Id, out var treffer)
                    ? [.. treffer.Take(MostSuggestions).Select(Zahlung)]
                    : [],
            })
            // Die Reihenfolge ist die Aussage der Liste. Überfällig steht ganz oben, weil
            // eine verpasste Frist nichts mehr besser macht; dann, was heute erinnert — genau
            // dazu dient der Vorlauf, sonst bliebe er ein Feld ohne Wirkung. Erst danach die
            // Einstufung, und als Letztes die Frist.
            //
            // Die Einstufung über die Frist: Sonst stünde eine wichtige Sache ohne Termin
            // wieder hinter allem, was einen hat — der Mangel, wegen dem es die Einstufung
            // überhaupt gibt.
            .OrderBy(i => i.State)
            .ThenByDescending(i => i.IsOverdue)
            .ThenByDescending(i => i.RemindsNow)
            .ThenByDescending(i => i.Priority)
            .ThenBy(i => i.DueOn ?? DateOnly.MaxValue)

            // Und zuletzt, damit es ein Zuletzt gibt.
            //
            // Hier hörte die Reihenfolge bisher auf, und fast jeder offene Vorgang kam erst
            // hier an: Ohne Frist, ohne Einstufung, nicht überfällig, unterscheidet keiner
            // der Schlüssel darüber sie noch. OrderBy ist stabil, also blieben sie stehen,
            // wie die Datenbank sie liefert — nach Id, also das Älteste zuerst. Ein eben
            // entstandener Vorgang landete dadurch als Letzter der ganzen Liste, und genau so
            // ging einer unter: Eine Mail kam ein zweites Mal herein, der neue Vorgang stand
            // ganz unten, und niemand sah ihn.
            //
            // Neueste zuerst, weil alles Dringende schon ein Schlüssel darüber heraushebt.
            // Was hier übrig bleibt, unterscheidet sich nur noch im Alter — und der Tag steht
            // seit dem 14.12.2026 an der Zeile, die Reihenfolge ist damit ablesbar und nicht
            // nur behauptet.
            //
            // Die Id danach, weil der Tag allein nicht reicht: Ein Abgleich legt alles, was er
            // findet, in derselben Minute an. Sie läuft mit der Entstehung — am Bestand
            // nachgezählt, keine größere Id ist älter — und ist das Einzige in dieser Liste,
            // was wirklich eindeutig ist. Ohne sie bliebe innerhalb eines Tages wieder die
            // Datenbank übrig, und der Mangel wäre nur kleiner, nicht weg.
            .ThenByDescending(i => i.CreatedOn)
            .ThenByDescending(i => i.Id)
            .ToList();

        return new TaskListDto
        {
            Items = [.. items.Where(i => state is null || i.State == state)],
            OpenCount = items.Count(i => i.State == TaskState.Open),
            WaitingCount = items.Count(i => i.State == TaskState.Waiting),
            DoneCount = items.Count(i => i.State == TaskState.Done),
        };
    }

    /// <summary>Die Mail zu einem Vorgang — oder <c>null</c>, wenn keine aufgehoben ist.</summary>
    /// <remarks>
    /// <b>Eigener Aufruf, weil der Text groß ist und selten gebraucht wird.</b> Er geht erst
    /// über die Leitung, wenn jemand ihn aufschlägt.
    /// </remarks>
    public async Task<TaskMailDto?> GetMailAsync(int taskId, CancellationToken ct = default)
    {
        var mail = await db.TaskMails.AsNoTracking()
            .FirstOrDefaultAsync(m => m.TaskItemId == taskId, ct);

        return mail is null
            ? null
            : new TaskMailDto
            {
                Subject = mail.Subject,
                From = mail.From,
                SentAt = mail.SentAt,
                Body = mail.Body,
                FromHtml = mail.FromHtml,
            };
    }

    /// <summary>Kurzfassung für das Banner auf dem Dashboard.</summary>
    public async Task<OpenWorkSummaryDto> GetSummaryAsync(CancellationToken ct = default)
    {
        await SynchroniseAsync(ct);

        var today = clock.Today;
        var open = await NurSichtbareAsync(
            await db.TaskItems.AsNoTracking()
                .Where(t => t.State != TaskState.Done)
                .ToListAsync(ct),
            ct);

        var expected = (await db.MedicalBills.AsNoTracking()
                .Where(b => b.Status != MedicalBillStatus.Completed && b.Status != MedicalBillStatus.Rejected)
                .ToListAsync(ct))
            .Sum(b => b.OpenAmount);

        var dueInvoices = await db.Invoices.AsNoTracking()
            .CountAsync(i => i.Status == InvoiceStatus.Open, ct);

        return new OpenWorkSummaryDto
        {
            OpenCount = open.Count,
            ExpectedReimbursement = expected,
            DueInvoiceCount = dueInvoices,
            OverdueCount = open.Count(t => t.DueOn is { } due && due < today),
        };
    }

    public async Task<TaskItemDto> CreateAsync(CreateTaskRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            throw new ArgumentException("Die Aufgabe braucht einen Titel.");
        }

        if (request.RepeatUnit is not null)
        {
            // Abgewiesen statt stillschweigend fallengelassen: Wer „jeden Monat“ einstellt und
            // keine erste Frist nennt, bekäme sonst einen Vorgang, der sich nie wiederholt,
            // und erführe es nie.
            if (request.DueOn is null)
            {
                throw new ArgumentException(
                    "Eine Wiederholung braucht eine erste Frist — von ihr aus wird gerechnet.");
            }

            if (request.RepeatEvery < 1)
            {
                throw new ArgumentException(
                    "Der Abstand einer Wiederholung ist mindestens eine Einheit.");
            }
        }

        if (request.RemindDaysBefore is { } vorlauf)
        {
            // Aus demselben Grund abgewiesen wie die Wiederholung ohne Frist: Ein Vorlauf ohne
            // Tag, von dem aus zu rechnen wäre, greift nie. Er stünde im Formular, der Vorgang
            // rückte nie vor, und niemand erführe warum.
            if (request.DueOn is null)
            {
                throw new ArgumentException(
                    "Eine Erinnerung braucht eine Frist — von ihr aus wird zurückgerechnet.");
            }

            if (vorlauf < 0)
            {
                throw new ArgumentException(
                    "Der Vorlauf einer Erinnerung ist null Tage oder mehr.");
            }
        }

        // Zeigt der Vorgang auf etwas, darf es ihn nur einmal geben. Der Grund ist kein
        // Schnheitsfehler, sondern eine Schleife: Kommt dieselbe Mail ein zweites Mal, ist ihr
        // Anhang eine Dublette und bekommt dieselbe Belegnummer. Ein zweiter Vorgang darauf
        // verstößt gegen den Mandantenindex, das Anlegen scheitert, die Mail bleibt liegen —
        // und beim nächsten Durchgang beginnt dasselbe von vorn.
        //
        // Zurückgegeben wird deshalb der vorhandene. Ein Aufrufer, der ein Ziel nennt, meint
        // „ein Vorgang zu dieser Sache“ und nicht „noch einer“.
        if (request.SourceType is { } art && request.SourceId is { } ziel)
        {
            // Nur die offenen zählen. Ein abgehakter Vorgang ist erledigt und nicht mehr „der
            // Vorgang zu dieser Sache“ — gäbe man ihn zurück, bekäme der Aufrufer eine
            // erledigte Zeile statt der Aufgabe, um die er gebeten hat, und bei einer
            // wiederkehrenden Reihe wäre es irgendeine aus der Vergangenheit.
            var vorhanden = await db.TaskItems.FirstOrDefaultAsync(
                t => t.Source == TaskSource.Manual && t.SourceType == art && t.SourceId == ziel
                     && t.State != TaskState.Done,
                ct);

            if (vorhanden is not null)
            {
                await NachtragenAsync(vorhanden, request, ct);

                return ToDto(
                    vorhanden,
                    clock.Today,
                    await db.TaskMails.AnyAsync(m => m.TaskItemId == vorhanden.Id, ct));
            }
        }

        // Der zweite Riegel, und der, der am 14.12.2026 gefehlt hat.
        //
        // Der Riegel darüber hängt am Ziel. Kommt dieselbe Mail ein zweites Mal und ist ihr
        // Anhang schon abgelegt, entsteht gar kein neuer Beleg — der Aufrufer nennt dann kein
        // Ziel, der Riegel greift nicht, und es entsteht ein zweiter Vorgang neben dem ersten.
        // Genau so standen an jenem Abend zwei Zeilen zur selben Mail da, mit demselben Datum,
        // und welche die neue war, stand nirgends.
        //
        // Ohne Message-Id-Kopf gibt es keine Wiedererkennung. Das ist die ehrliche Antwort:
        // Ein zweiter Vorgang ist besser als ein verschluckter, und eine erfundene Kennung
        // verschlucke den zweiten irgendwann zu Unrecht.
        if (request.Mail?.MessageId is { Length: > 0 } kennung)
        {
            var schon = await db.TaskMails
                .Include(m => m.TaskItem)
                .FirstOrDefaultAsync(
                    m => m.MessageId == kennung && m.TaskItem!.State != TaskState.Done, ct);

            // Gefunden wurde er über seine Mail, also hat er eine. Das ist keine Annahme,
            // sondern die Bedingung, unter der wir hier stehen.
            if (schon?.TaskItem is { } bekannt)
            {
                await NachtragenAsync(bekannt, request, ct);

                return ToDto(bekannt, clock.Today, hatMail: true);
            }
        }

        var item = new TaskItem
        {
            Title = request.Title.Trim(),
            Detail = request.Detail,
            DueOn = request.DueOn,
            State = TaskState.Open,
            Source = TaskSource.Manual,
            Kind = request.Kind,
            SourceType = request.SourceType,
            SourceId = request.SourceId,
            RepeatUnit = request.RepeatUnit,
            RepeatEvery = request.RepeatEvery,
            Priority = request.Priority,
            RemindDaysBefore = request.RemindDaysBefore,

            // Die erste Frist ist der Anker der ganzen Reihe. Siehe
            // <see cref="TaskItem.RepeatAnchor"/>: Von der Frist des Vorgängers aus gerechnet
            // wanderte ein Termin am Monatsletzten über die Jahre nach vorn.
            RepeatAnchor = request.RepeatUnit is null ? null : request.DueOn,
            CreatedAt = clock.Now,
        };

        db.TaskItems.Add(item);

        // In einem Zug mit dem Vorgang. Zwei Speicherungen hiessen: Der Vorgang steht, die Mail
        // fehlt — und übrig bliebe wieder eine Zeile, von der niemand weiss, worum es geht.
        // Der Umschlag: aus der Anfrage, sonst von dem Beleg, aus dem der Vorgang entsteht.
        // Seit dem 19.12.2026 geht ein Anhang aus dem Postfach zuerst in den Eingang, und die
        // Mail haengt bis dahin an ihm. Wer dort einen Vorgang anlegt, soll sie nicht noch
        // einmal mitschicken muessen — und wuerde es vergessen.
        var post = request.Mail ?? await VomBelegAsync(request, ct);

        if (post is not null)
        {
            db.TaskMails.Add(MailOrigins.FuerVorgang(item, post, clock.Now));
        }

        await db.SaveChangesAsync(ct);

        return ToDto(item, clock.Today, post is not null);
    }

    /// <summary>
    /// Auf die Länge bringen, die die Spalte hergibt.
    /// </summary>
    /// <remarks>
    /// Betreff und Absender kommen von fremden Servern und halten sich an keine Länge. Ohne
    /// das Kürzen scheitert das Speichern an der Spaltenbreite — und die Mail bliebe liegen,
    /// mit einer Meldung, aus der niemand ableitet, dass es an einem langen Betreff lag.
    /// </remarks>
    /// <summary>
    /// Der Umschlag des Belegs, aus dem der Vorgang entsteht.
    /// </summary>
    /// <remarks>
    /// Nur wenn die Quelle ein Beleg ist. Ein Vorgang, der von einem Vertrag oder einem
    /// Fahrzeug ausgeht, kam mit keiner Mail — dort waere die Frage sinnlos und die Abfrage
    /// Arbeit fuer nichts.
    /// </remarks>
    private async Task<MailOriginRequest?> VomBelegAsync(
        CreateTaskRequest request, CancellationToken ct)
    {
        if (request.SourceType != LinkTargetType.Document || request.SourceId is not { } beleg)
        {
            return null;
        }

        var umschlag = await db.DocumentMails
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.DocumentId == beleg, ct);

        return umschlag is null ? null : new MailOriginRequest
        {
            MessageId = umschlag.MessageId,
            Subject = umschlag.Subject,
            From = umschlag.From,
            SentAt = umschlag.SentAt,
            Body = umschlag.Body,
            FromHtml = umschlag.FromHtml,
        };
    }

    private static string Gekuerzt(string wert, int laenge)
    {
        var sauber = wert.Trim();

        return sauber.Length <= laenge ? sauber : sauber[..laenge];
    }

    /// <summary>Eine Aufgabe als Zeile — an einer Stelle, damit zwei Wege dasselbe liefern.</summary>
    /// <remarks>
    /// <paramref name="hatMail"/> steht als Parameter da und wird nicht im Vorgang
    /// nachgeschlagen: Die Liste lädt alle Vorgänge auf einmal, und eine Navigation darauf
    /// zöge jeden Mailtext mit. Als Parameter muss jeder Weg die Frage beantworten — dieselbe
    /// Entscheidung wie bei <c>required</c> am Vertrag, und aus demselben Grund: Zwei Wege zur
    /// selben Zeile vergessen sonst still ein Feld.
    /// </remarks>
    private static TaskItemDto ToDto(TaskItem item, DateOnly today, bool hatMail) => new()
    {
        Id = item.Id,
        Title = item.Title,
        TitleEdited = item.TitleEdited,
        Detail = item.Detail,
        Kind = item.Kind,
        CreatedOn = DateOnly.FromDateTime(item.CreatedAt),
        HasMail = hatMail,
        DueOn = item.DueOn,
        State = item.State,
        Source = item.Source,
        SourceType = item.SourceType,
        SourceId = item.SourceId,
        RepeatUnit = item.RepeatUnit,
        RepeatEvery = item.RepeatEvery,
        DaysOverdue = item.DueOn is { } due ? today.DayNumber - due.DayNumber : 0,
        Priority = item.Priority,
        RemindDaysBefore = item.RemindDaysBefore,
        RemindsNow = Erinnert(item, today),
    };

    /// <summary>
    /// Ob die Erinnerung eines Vorgangs heute greift.
    /// </summary>
    /// <remarks>
    /// <para>Ein erledigter erinnert an nichts mehr — sonst stünde er nach dem Abhaken noch
    /// wochenlang oben, und das Abhaken wäre folgenlos.</para>
    /// <para>Ein überfälliger ebenfalls nicht: Er wird schon als überfällig vorgezogen, und
    /// zweimal vorziehen hebt sich nicht gegenseitig auf, sondern verdoppelt nur die
    /// Begründung in der Zeile.</para>
    /// </remarks>
    private static bool Erinnert(TaskItem item, DateOnly today)
    {
        if (item.State == TaskState.Done
            || item.RemindDaysBefore is not { } vorlauf
            || item.DueOn is not { } frist)
        {
            return false;
        }

        // Ab dem Tag, an dem der Vorlauf beginnt, bis zur Frist. Danach übernimmt
        // „überfällig“.
        return today.DayNumber >= frist.DayNumber - vorlauf
               && today.DayNumber <= frist.DayNumber;
    }

    /// <summary>
    /// Gibt einem Vorgang einen anderen Titel.
    /// </summary>
    /// <remarks>
    /// <para><b>Warum es das braucht.</b> Jeder Vorgang, den die Anwendung selbst anlegt, trägt
    /// einen Titel aus zweiter Hand — einen Dateinamen vom Scanner, einen Mailbetreff. Daraus
    /// wird „Scannen_1“ oder „AB1 0000 1111 22“, und in einer Liste offener Vorgänge sagt das
    /// nichts. Was zu tun ist, weiß der Mensch, der das Blatt gelesen hat.</para>
    /// <para><b>Nur der Titel, und das Kennzeichen dazu.</b> Siehe
    /// <see cref="TaskItem.TitleEdited"/>: Ohne es schriebe der Abgleich den alten Titel beim
    /// nächsten Lesen zurück.</para>
    /// <para><b>Auch ein erledigter darf umbenannt werden.</b> Er steht in der Liste der
    /// erledigten, und auch dort ist „Scannen_1“ keine Auskunft.</para>
    /// </remarks>
    /// <returns><c>false</c>, wenn es den Vorgang nicht gibt.</returns>
    public async Task<bool> RenameAsync(int id, string? title, CancellationToken ct = default)
    {
        var sauber = (title ?? string.Empty).Trim();

        if (sauber.Length == 0)
        {
            throw new ArgumentException("Der Vorgang braucht einen Titel.");
        }

        // Dieselbe Grenze wie in der Datenbank. Abgeschnitten statt abgewiesen wäre die
        // schlechtere Antwort: Der Rest verschwände, ohne dass es jemand sagt.
        if (sauber.Length > 200)
        {
            throw new ArgumentException(
                $"Der Titel ist {sauber.Length} Zeichen lang. Höchstens 200 passen hinein.");
        }

        var item = await db.TaskItems.FirstOrDefaultAsync(t => t.Id == id, ct);

        if (item is null)
        {
            return false;
        }

        // Dieselbe Tür wie beim Lesen. Ein Filter, der nur die Liste kürzt, ist eine halbe:
        // Die Kennung steht in jedem Verweis, und wer sie hat, käme sonst weiter.
        if (!await SichtbarAsync(item, ct: ct))
        {
            return false;
        }

        item.Title = sauber;
        item.TitleEdited = true;

        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Ordnet einem selbst angelegten Vorgang einen Beleg aus der Ablage zu.
    /// </summary>
    /// <remarks>
    /// <para>Der Fall, aus dem es entstand: Eine von Hand eingetragene Mail nennt „1 Anhang“,
    /// der Anhang liegt längst in der Ablage — und die Zeile führt nirgendwohin, weil nichts
    /// die beiden verbindet. Beim Anlegen lässt sich ein Ziel mitgeben, danach bisher nie
    /// mehr.</para>
    /// <para><b>Nur selbst angelegte Vorgänge.</b> Was die Anwendung ableitet, bekommt sein
    /// Ziel bei jeder Neuberechnung frisch gesetzt; eine hier eingetragene Zuordnung wäre beim
    /// nächsten Blick auf die Liste spurlos weg. Lieber abgewiesen als lautlos verloren.</para>
    /// <para><c>null</c> löst die Zuordnung wieder.</para>
    /// </remarks>
    public async Task<bool> LinkDocumentAsync(
        int id, int? documentId, CancellationToken ct = default)
    {
        var item = await db.TaskItems.FirstOrDefaultAsync(t => t.Id == id, ct);

        if (item is null)
        {
            return false;
        }

        // Dieselbe Tuer wie beim Lesen. Ein Filter, der nur die Liste kuerzt, ist eine halbe.
        if (!await SichtbarAsync(item, ct: ct))
        {
            return false;
        }

        if (item.Source != TaskSource.Manual)
        {
            throw new ArgumentException(
                "Diesen Vorgang legt die Anwendung selbst an. Sein Ziel wird bei jeder "
                + "Neuberechnung neu gesetzt — eine Zuordnung von Hand hielte nicht.");
        }

        if (documentId is not { } beleg)
        {
            item.SourceType = null;
            item.SourceId = null;
            await db.SaveChangesAsync(ct);
            return true;
        }

        // Ueber den Dienst und nicht ueber die Kennung allein: Der Haushaltsfilter haengt am
        // Lesen, und eine fremde Nummer soll hier nicht ankommen.
        var da = await db.Documents.AnyAsync(d => d.Id == beleg, ct);

        if (!da)
        {
            throw new ArgumentException("Diesen Beleg gibt es nicht.");
        }

        item.SourceType = LinkTargetType.Document;
        item.SourceId = beleg;

        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Eine einzelne Zeile.
    /// </summary>
    /// <remarks>
    /// Ohne Ableitung: Wer nach einem bestimmten Vorgang fragt, kennt ihn schon und will nicht,
    /// dass das Lesen nebenbei schreibt. Die Liste leitet ab, diese Abfrage nicht.
    /// </remarks>
    public async Task<TaskItemDto?> GetAsync(int id, CancellationToken ct = default)
    {
        var zeile = await db.TaskItems.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == id, ct);

        return zeile is null
            ? null
            : ToDto(zeile, clock.Today, await db.TaskMails.AnyAsync(m => m.TaskItemId == zeile.Id, ct));
    }

    public async Task<bool> SetStateAsync(int id, TaskState state, CancellationToken ct = default)
    {
        var item = await db.TaskItems.FirstOrDefaultAsync(t => t.Id == id, ct);

        if (item is null)
        {
            return false;
        }

        // Dieselbe Tür wie beim Lesen. Ein Filter, der nur die Liste kürzt, ist eine halbe:
        // Die Kennung steht in jedem Verweis, und wer sie hat, käme sonst weiter.
        if (!await SichtbarAsync(item, ct: ct))
        {
            return false;
        }

        item.State = state;
        item.CompletedAt = state == TaskState.Done ? clock.Now : null;

        if (state == TaskState.Done)
        {
            Nachruecken(item);
            await WerteAbhakenAsync(item, ct);
        }

        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Hakt die gelesenen Werte mit ab, wenn ein Übernahme-Vorgang geschlossen wird.
    /// </summary>
    /// <remarks>
    /// <para><b>Weil es dieselbe Entscheidung ist.</b> Der Knopf an so einer Zeile heißt nicht
    /// „Erledigt“, sondern „Nichts zu übernehmen“ — wer ihn drückt, sagt, dass die gelesenen
    /// Angaben nicht ins Objekt gehören. Damit ist auch gesagt, dass sie niemand mehr
    /// bestätigen wird.</para>
    /// <para><b>Was ohne diesen Schritt dastand.</b> Der Vorgang verschwand, der Vermerk am
    /// Beleg blieb: Die Belegansicht zählte weiter „N gelesene Angaben stehen noch nicht im
    /// Objekt“, der Scaneingang zählte sie mit — und der einzige Weg, sie abzuhaken, war
    /// derselbe Vorgang, den man gerade geschlossen hatte. Eine Zahl, die niemand mehr auf
    /// null bringen kann, ist schlimmer als keine.</para>
    /// <para><b>Hier und nicht im Browser.</b> Zwei Rufe für eine Entscheidung liefen
    /// auseinander, sobald einer von beiden scheitert. So fällt beides in dieselbe
    /// Speicherung.</para>
    /// <para>Nur bei dieser Quelle. Ein abgehakter Zahlungsvorgang sagt nichts darüber, ob die
    /// an seinem Beleg gelesenen Werte irgendwo angekommen sind.</para>
    /// </remarks>
    private async Task WerteAbhakenAsync(TaskItem item, CancellationToken ct)
    {
        if (item.Source != TaskSource.DocumentValuesOpen || item.SourceId is not { } beleg)
        {
            return;
        }

        // Die Schranke spart nur Zeilen: Eine schon bestätigte noch einmal zu setzen änderte
        // nichts. Entsprechend fängt keine Prüfung ihr Fehlen — gemessen, nicht vermutet.
        var zeilen = await db.DocumentExtractions
            .Where(x => x.DocumentId == beleg && !x.Confirmed)
            .ToListAsync(ct);

        foreach (var zeile in zeilen)
        {
            zeile.Confirmed = true;
        }
    }

    /// <summary>
    /// Traegt eine Entscheidung an einem Vorgang nach, den es schon gab.
    /// </summary>
    /// <remarks>
    /// <para><b>Sonst verfiele sie stumm.</b> Beide Riegel darueber geben den vorhandenen
    /// Vorgang zurueck, statt einen zweiten anzulegen — richtig so. Was sie bis hierher
    /// nebenbei wegwarfen, war alles, was der Aufrufer sonst noch mitbrachte: Wer am
    /// Pruefschirm „bezahlen, bis Ende Januar“ waehlte und dabei auf einen Beleg sah, zu dem
    /// laengst ein Vorgang lief, bekam eine Bestaetigung und keine Wirkung.</para>
    /// <para><b>Nur was dasteht, wird nachgetragen.</b> Eine Art von „nur merken“ und eine
    /// fehlende Frist sind keine Entscheidung, sondern ihr Ausbleiben — die wuerden sonst eine
    /// Frist wegnehmen, die schon jemand gesetzt hat. Was einmal entschieden wurde,
    /// ueberschreibt nur eine neue Entscheidung und kein Nichts.</para>
    /// <para>Der Vorlauf haengt an der Frist und wandert nur mit ihr: Allein nachgetragen
    /// stuende er womoeglich an einem Vorgang ohne Frist, und dort greift er nie.</para>
    /// </remarks>
    private async Task NachtragenAsync(
        TaskItem vorhanden, CreateTaskRequest request, CancellationToken ct)
    {
        var geaendert = false;

        if (request.Kind is not TaskKind.None && vorhanden.Kind != request.Kind)
        {
            vorhanden.Kind = request.Kind;
            geaendert = true;
        }

        if (request.DueOn is { } neueFrist && vorhanden.DueOn != neueFrist)
        {
            vorhanden.DueOn = neueFrist;
            vorhanden.RemindDaysBefore = request.RemindDaysBefore;

            // Wie beim Verschieben einer Frist: Von ihr aus rechnet der Nachfolger.
            if (vorhanden.RepeatUnit is not null)
            {
                vorhanden.RepeatAnchor = neueFrist;
            }

            geaendert = true;
        }

        if (geaendert)
        {
            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>
    /// Traegt Frist und Vorlauf an einem bestehenden Vorgang nach — oder nimmt sie weg.
    /// </summary>
    /// <remarks>
    /// <para>Bisher liessen sich beide nur beim Anlegen setzen. Wer einen Vorgang ohne Frist
    /// hatte, konnte ihr keine geben. Ein Vorgang ohne Frist steht in keinem Kalender,
    /// denn dort steht einer genau dann, wenn er eine hat — und in einem gewachsenen
    /// Bestand ist das die Lage fast jedes offenen Vorgangs.</para>
    /// <para>Dieselben Schranken wie beim Anlegen, und aus denselben Gruenden: Ein Vorlauf
    /// ohne Frist greift nie, und eine Wiederholung ohne Frist wiederholt nichts. Die Frist
    /// wegzunehmen, waehrend eine Wiederholung dranhaengt, ist deshalb kein Loeschen eines
    /// Feldes, sondern das Abschalten der Wiederholung — und das sagt der Dienst, statt es
    /// still zu tun.</para>
    /// </remarks>
    public async Task<bool> SetDueAsync(
        int id, DateOnly? dueOn, int? remindDaysBefore, CancellationToken ct = default)
    {
        if (remindDaysBefore is { } vorlauf)
        {
            if (dueOn is null)
            {
                throw new RuleViolationException(
                    "Eine Erinnerung braucht eine Frist — von ihr aus wird zurückgerechnet.");
            }

            if (vorlauf < 0)
            {
                throw new RuleViolationException(
                    "Der Vorlauf einer Erinnerung ist null Tage oder mehr.");
            }
        }

        var item = await db.TaskItems.FirstOrDefaultAsync(t => t.Id == id, ct);

        if (item is null)
        {
            return false;
        }

        if (!await SichtbarAsync(item, ct: ct))
        {
            return false;
        }

        if (dueOn is null && item.RepeatUnit is not null)
        {
            throw new RuleViolationException(
                "Dieser Vorgang wiederholt sich. Ohne Frist gibt es keinen Tag, von dem aus "
                + "der nächste gerechnet würde.");
        }

        item.DueOn = dueOn;
        item.RemindDaysBefore = remindDaysBefore;

        // Der Anker der Wiederholung wandert mit: Von ihm aus rechnet der Nachfolger. Bliebe
        // er stehen, käme nach dem Verschieben einer Frist der alte Termin wieder heraus.
        if (item.RepeatUnit is not null)
        {
            item.RepeatAnchor = dueOn;
        }

        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Setzt, was an einem Vorgang zu tun ist.</summary>
    /// <remarks>
    /// Anders als die Quelle darf die Art sich aendern: Sie ist die Lesart eines Menschen und
    /// keine Herkunft. Wer beim Ansehen „bezahlen“ waehlte und spaeter merkt, dass erst zu
    /// antworten ist, soll das hinschreiben koennen, statt einen zweiten Vorgang anzulegen.
    /// </remarks>
    public async Task<bool> SetKindAsync(int id, TaskKind kind, CancellationToken ct = default)
    {
        var item = await db.TaskItems.FirstOrDefaultAsync(t => t.Id == id, ct);

        if (item is null || !await SichtbarAsync(item, ct: ct))
        {
            return false;
        }

        item.Kind = kind;
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Legt den Nachfolger eines wiederkehrenden Vorgangs an.
    /// </summary>
    /// <remarks>
    /// <para><b>Eine neue Zeile, keine verschobene Frist.</b> Der abgehakte bleibt stehen und
    /// ist die Antwort auf „wann war die letzte Wartung“ — ohne ihn wäre die Wiederholung nur
    /// ein Termin, der sich selbst vor sich herschiebt.</para>
    /// <para><b>Nur für von Hand angelegte.</b> Ein abgeleiteter Vorgang spiegelt den Stand
    /// einer Sache und entsteht beim nächsten Abgleich von selbst neu, solange sie offen ist.
    /// Ein Nachfolger wäre eine zweite Zeile zu derselben Rechnung — und ist sie bezahlt, eine
    /// Zeile, hinter der nichts mehr steht.</para>
    /// </remarks>
    private void Nachruecken(TaskItem erledigt)
    {
        if (erledigt.Source != TaskSource.Manual
            || erledigt.RepeatUnit is not { } einheit
            || erledigt.RepeatAnchor is not { } anker)
        {
            return;
        }

        // Ab der späteren der beiden Marken. Wäre es immer heute, käme bei einem pünktlich —
        // also vor der Frist — erledigten Vorgang der Termin heraus, den man gerade abgehakt
        // hat. Wäre es immer die eigene Frist, läge die nächste bei einem lange liegen
        // gebliebenen Vorgang schon wieder in der Vergangenheit.
        var ab = erledigt.DueOn is { } frist && frist > clock.Today ? frist : clock.Today;

        db.TaskItems.Add(new TaskItem
        {
            Title = erledigt.Title,
            TitleEdited = erledigt.TitleEdited,
            Detail = erledigt.Detail,
            DueOn = NaechsteFrist(anker, einheit, erledigt.RepeatEvery, ab),
            State = TaskState.Open,
            Source = TaskSource.Manual,
            SourceType = erledigt.SourceType,
            SourceId = erledigt.SourceId,
            RepeatUnit = einheit,
            RepeatEvery = erledigt.RepeatEvery,
            RepeatAnchor = anker,

            // Geerbt wie Titel und Takt. Ohne diese zwei Zeilen verfällt beides beim ersten
            // Abhaken: Die Reihe liefe weiter, aber die Wichtigkeit wäre auf normal
            // zurückgefallen und die Erinnerung ganz weg — lautlos, denn der Nachfolger sieht
            // aus wie ein ordentlicher Vorgang.
            Priority = erledigt.Priority,
            RemindDaysBefore = erledigt.RemindDaysBefore,
            CreatedAt = clock.Now,
        });
    }

    /// <summary>
    /// Die erste Fälligkeit der Reihe, die nach <paramref name="ab"/> liegt.
    /// </summary>
    /// <remarks>
    /// <para><b>Gerechnet wird vom Anker, nicht vom Vorgänger.</b> Der 31. Januar plus ein
    /// Monat ist der 28. Februar — kürzer geht der Monat nicht. Wer von dort weiterrechnet,
    /// landet am 28. März und bleibt für immer dort: Aus dem Monatsletzten würde nach einem
    /// Jahr der Achtundzwanzigste.</para>
    /// </remarks>
    internal static DateOnly NaechsteFrist(
        DateOnly anker, RecurrenceUnit einheit, int alle, DateOnly ab)
    {
        // Bei monatlich sind tausend Schritte dreiundachtzig Jahre. Wer einen täglichen
        // Vorgang drei Jahre liegen lässt, hat keine Reihe mehr, sondern einen neuen Anfang —
        // und bekommt ihn unten.
        const int Hoechstens = 1000;

        // Null Einheiten wären ein Schritt ohne Fortschritt, und die Schleife darunter liefe
        // für immer. Das Anlegen weist einen solchen Abstand ab; eine Zeile, die auf anderem
        // Weg in die Datenbank kam, darf den Dienst trotzdem nicht anhalten.
        alle = Math.Max(1, alle);

        for (var schritte = alle; schritte <= alle * Hoechstens; schritte += alle)
        {
            var kandidat = Vorruecken(anker, einheit, schritte);

            if (kandidat > ab)
            {
                return kandidat;
            }
        }

        return Vorruecken(ab, einheit, alle);
    }

    private static DateOnly Vorruecken(DateOnly von, RecurrenceUnit einheit, int schritte)
        => einheit switch
        {
            RecurrenceUnit.Day => von.AddDays(schritte),
            RecurrenceUnit.Week => von.AddDays(7 * schritte),
            RecurrenceUnit.Month => von.AddMonths(schritte),
            RecurrenceUnit.Year => von.AddYears(schritte),
            _ => throw new ArgumentOutOfRangeException(
                nameof(einheit), einheit, "Für diesen Takt ist nicht beantwortet, wie er zählt."),
        };

    /// <summary>
    /// Von den Vorgängen die, deren Quelle der Angemeldete sehen darf.
    /// </summary>
    /// <remarks>
    /// <para><b>Ein abgeleiteter Vorgang erbt die Sichtbarkeit seiner Quelle.</b> Die Ableitung
    /// läuft vor jedem Lesen der Liste, als der Lesende, und schreibt den Namen der Sache in den
    /// Titel — „Arztrechnung“ und den Anbieter dahinter. Die Zeile selbst liegt haushaltsweit.
    /// Ohne diesen Schritt genügte es, dass der Eigentümer seine Liste <em>einmal</em> öffnet;
    /// danach stand seine private Arztrechnung im Titel eines Vorgangs für alle da.</para>
    /// <para>Dieselbe Form wie die drei Lücken aus Abschnitt 7.5 des Entwurfs: Der Filter an der
    /// Sache steht richtig, und ein Dienst trägt ihren Inhalt an ihm vorbei. Gefunden wurde sie
    /// am 08.12.2026 nicht durch Nachdenken, sondern durch die Probe, die danach fragte.</para>
    /// <para><b>Gefragt wird je Ziel, nicht je Zeile</b> — zwei Vorgänge zur selben Rechnung
    /// kosten eine Abfrage. Dass nicht je <em>Art</em> gefragt wird, ist Absicht:
    /// <see cref="ObjectLabelService"/> führt die Zuordnung von Art zu Tabelle an einer Stelle,
    /// und eine zweite daneben liefe eines Tages von ihr weg.</para>
    /// </remarks>
    private async Task<List<TaskItem>> NurSichtbareAsync(
        IReadOnlyList<TaskItem> vorgaenge, CancellationToken ct)
    {
        var gemerkt = new Dictionary<(LinkTargetType, int), bool>();
        var sichtbar = new List<TaskItem>(vorgaenge.Count);

        foreach (var vorgang in vorgaenge)
        {
            if (await SichtbarAsync(vorgang, gemerkt, ct))
            {
                sichtbar.Add(vorgang);
            }
        }

        return sichtbar;
    }

    /// <summary>Ob dieser eine Vorgang gezeigt — und angefasst — werden darf.</summary>
    /// <remarks>
    /// Ein von Hand angelegter Vorgang hängt an nichts und gehört dem Haushalt. Nur das
    /// Abgeleitete erbt; sonst verschwände die eigene Merkliste vor den eigenen Augen.
    /// </remarks>
    private async Task<bool> SichtbarAsync(
        TaskItem vorgang,
        Dictionary<(LinkTargetType, int), bool>? gemerkt = null,
        CancellationToken ct = default)
    {
        if (vorgang.SourceType is not { } art || vorgang.SourceId is not { } kennung)
        {
            return true;
        }

        if (gemerkt is not null && gemerkt.TryGetValue((art, kennung), out var bekannt))
        {
            return bekannt;
        }

        // „Fort“ heißt: Die Sache ist gelöscht. Der Vorgang dazu steht als erledigt in der
        // Liste und bleibt dort — er ist die Spur einer Arbeit, die einmal auf dem Tisch lag.
        // Nur „Verborgen“ nimmt ihn weg.
        var sichtbar = await labels.StandAsync(art, kennung, ct) is not Zielstand.Verborgen;

        gemerkt?.Add((art, kennung), sichtbar);
        return sichtbar;
    }

    /// <summary>
    /// Die Quellen, die es gibt, die der Angemeldete aber nicht sehen darf.
    /// </summary>
    /// <remarks>
    /// <para>Für den Abgleich, nicht für die Anzeige. Beim Zeigen genügt „zeig ihn nicht“;
    /// beim Abgleich geht es um einen <em>Schreibvorgang</em>, und der trifft die Zeile des
    /// anderen. Darum wird hier nach „verborgen“ gefragt und nicht nach „sichtbar“: Ein
    /// gelöschter Beleg soll weiter abgehakt werden, ein fremder nie.</para>
    /// <para>Je Quelle eine Frage, nicht je Vorgang — zwei Vorgänge zu demselben Beleg kosten
    /// eine.</para>
    /// </remarks>
    private async Task<HashSet<(LinkTargetType, int)>> VerborgeneQuellenAsync(
        IReadOnlyList<TaskItem> vorgaenge, CancellationToken ct)
    {
        HashSet<(LinkTargetType, int)> verborgen = [];

        foreach (var quelle in vorgaenge
                     .Where(t => t.SourceType is not null && t.SourceId is not null)
                     .Select(t => (Art: t.SourceType!.Value, Kennung: t.SourceId!.Value))
                     .Distinct())
        {
            if (await labels.StandAsync(quelle.Art, quelle.Kennung, ct) is Zielstand.Verborgen)
            {
                verborgen.Add(quelle);
            }
        }

        return verborgen;
    }

    /// <summary>
    /// Leitet Aufgaben aus dem Bestand ab und hält sie aktuell. Läuft vor jedem Lesen der Liste.
    /// </summary>
    private async Task SynchroniseAsync(CancellationToken ct)
    {
        // **Das Lesen dieser Liste schreibt.** Die Ableitung legt an, benennt um und schließt
        // ab, und sie läuft vor jeder Liste. Wer Vorgänge nur lesen darf — ein Steuerbüro etwa,
        // oder wessen Modul auf „Lesen“ steht —, bekäme sonst statt der Seite eine Absage, und
        // zwar nicht immer, sondern genau dann, wenn gerade etwas abzuschließen war. Er sieht
        // die Liste jetzt so, wie sie steht; das ist für einen Lesenden das Richtige.
        //
        // Gefragt wird vorher und nicht im Fehlerfall: Eine abgefangene Absage verschlänge auch
        // die, die ein echter Fehler ist.
        if (!db.DarfSchreiben(typeof(TaskItem)))
        {
            return;
        }

        var today = clock.Today;
        var existing = await db.TaskItems.ToListAsync(ct);
        var verborgen = await VerborgeneQuellenAsync(existing, ct);

        TaskItem? Find(TaskSource source, LinkTargetType type, int id)
            => existing.FirstOrDefault(t => t.Source == source && t.SourceType == type && t.SourceId == id);

        var changed = false;

        void Upsert(
            TaskSource source, LinkTargetType type, int id, string title, string detail, DateOnly? due)
        {
            var item = Find(source, type, id);
            if (item is null)
            {
                db.TaskItems.Add(new TaskItem
                {
                    Title = title,
                    Detail = detail,
                    DueOn = due,
                    State = TaskState.Open,
                    Source = source,
                    SourceType = type,
                    SourceId = id,
                    CreatedAt = clock.Now,
                });
                changed = true;
                return;
            }

            if (item.State == TaskState.Done)
            {
                // Eine erledigte Aufgabe wird nicht wiederbelebt.
                return;
            }

            // Ein von Hand gegebener Titel gewinnt gegen den abgeleiteten — sonst wäre
            // Umbenennen eine Geste ohne Wirkung. Frist und Beschreibung wandern weiter mit:
            // Sie sind Tatsachen aus dem Bestand, und wer umbenennt, will sie nicht einfrieren.
            var titelFolgt = !item.TitleEdited && item.Title != title;

            if (titelFolgt || item.Detail != detail || item.DueOn != due)
            {
                if (titelFolgt)
                {
                    item.Title = title;
                }

                item.Detail = detail;
                item.DueOn = due;
                changed = true;
            }
        }

        void Close(TaskSource source, LinkTargetType type, int id)
        {
            // Was der Lesende nicht sehen darf, hat er auch nicht erledigt. Die Schleifen über
            // die Belege fragen durch den Lesefilter, und der sagt zu „gelöscht“ und „nicht für
            // dich“ dasselbe — ohne diese Zeile hakt ein fremder Blick den fremden Vorgang ab.
            if (verborgen.Contains((type, id)))
            {
                return;
            }

            var item = Find(source, type, id);
            if (item is { State: not TaskState.Done })
            {
                item.State = TaskState.Done;
                item.CompletedAt = clock.Now;
                changed = true;
            }
        }

        // Kündigungsfristen aus Absicherungsverträgen. Vorsorge bleibt draußen: dort ist das
        // Vertragsende der Ablauf, kein Kündigungstermin.
        foreach (var policy in await db.Policies.AsNoTracking()
                     .Where(p => !p.IsCapitalForming).ToListAsync(ct))
        {
            if (policy.NoticeDeadline is not { } deadline)
            {
                continue;
            }

            // Auf den Tisch kommt die Frist, wenn der Termin nah ist — oder wenn die gesetzte
            // Erinnerung in Sicht ist. Sonst verschwände ein Vertrag, dessen Vergleich jetzt
            // ansteht, nur weil sein Termin noch ein Jahr entfernt liegt.
            var reminderDays = policy.NoticeReminderOn is { } remind
                ? remind.DayNumber - today.DayNumber
                : int.MaxValue;

            var inSight = deadline.DayNumber - today.DayNumber <= NoticeLeadDays
                          || reminderDays <= NoticeLeadDays;

            if (inSight && deadline >= today.AddDays(-30))
            {
                var reason = reminderDays is > 0 and <= NoticeLeadDays
                    ? $"{policy.Provider} · Kündigung bis {Format(deadline)} · in {GermanFormat.Tagen(reminderDays)} erinnern"
                    : $"{policy.Provider} · Vertragsende {Format(policy.EndsOn)}";

                Upsert(
                    TaskSource.ContractNotice, LinkTargetType.Policy, policy.Id,
                    $"Kündigungsfrist {policy.Name}",
                    reason,
                    deadline);
            }
        }

        // Kündigungsfristen aus Versorgungsverträgen.
        foreach (var contract in await db.Contracts.AsNoTracking().ToListAsync(ct))
        {
            if (contract.NoticeDeadline is not { } deadline)
            {
                continue;
            }

            if (deadline.DayNumber - today.DayNumber <= NoticeLeadDays && deadline >= today.AddDays(-30))
            {
                // Der Kündigungstag steht nur da, wenn er nicht derselbe Tag ist wie die
                // Frist. Derselbe ist er immer dann, wenn am Vertrag keine Kündigungsfrist
                // eingetragen ist: Die Frist wird aus ihm zurückgerechnet, und ohne Monate
                // bleibt er unverändert stehen. Dann stand das Datum zweimal in einer Zeile —
                // einmal hier und einmal hinter „fällig in N Tagen". Im Bestand traf das am
                // 21.12.2026 auf jeden Vertrag mit Kündigungstag zu.
                Upsert(
                    TaskSource.ContractNotice, LinkTargetType.Contract, contract.Id,
                    $"Kündigungsfrist {contract.Name}",
                    contract.NoticeToDate == deadline
                        ? contract.Provider
                        : $"{contract.Provider} · kündbar zum {Format(contract.NoticeToDate)}",
                    deadline);
            }
        }

        // Offene Rechnungen mit näher rückender Fälligkeit.
        foreach (var invoice in await db.Invoices.AsNoTracking().Include(i => i.Contract).ToListAsync(ct))
        {
            if (invoice.Status != InvoiceStatus.Open)
            {
                Close(TaskSource.InvoiceDue, LinkTargetType.Invoice, invoice.Id);
                continue;
            }

            if (invoice.DueOn.DayNumber - today.DayNumber <= InvoiceLeadDays)
            {
                Upsert(
                    TaskSource.InvoiceDue, LinkTargetType.Invoice, invoice.Id,
                    invoice.Subject,
                    invoice.Contract is { } contract ? $"{contract.Provider} · offen" : "offen",
                    invoice.DueOn);
            }
        }

        // PKV-Vorgänge, die noch auf Geld warten.
        foreach (var bill in await db.MedicalBills.AsNoTracking().ToListAsync(ct))
        {
            if (bill.Status is MedicalBillStatus.Completed or MedicalBillStatus.Rejected)
            {
                Close(TaskSource.ReimbursementOverdue, LinkTargetType.MedicalBill, bill.Id);
                Close(TaskSource.MedicalBillOpen, LinkTargetType.MedicalBill, bill.Id);
                continue;
            }

            if (bill.SubmittedAt is { } submitted)
            {
                var due = DateOnly.FromDateTime(submitted).AddDays(MedicalBillService.UsualProcessingDays);
                Upsert(
                    TaskSource.ReimbursementOverdue, LinkTargetType.MedicalBill, bill.Id,
                    $"PKV-Erstattung {bill.Provider}",
                    $"eingereicht {Format(DateOnly.FromDateTime(submitted))} · übliche Dauer "
                        + $"{MedicalBillService.UsualProcessingDays} T",
                    due);
            }
            else
            {
                Upsert(
                    TaskSource.MedicalBillOpen, LinkTargetType.MedicalBill, bill.Id,
                    $"Arztrechnung {bill.Provider}",
                    "noch nicht eingereicht",
                    null);
            }
        }

        // Belege, deren gelesene Werte niemand übernommen hat.
        //
        // Der Scaneingang zeigt sie, solange sie dort stehen. Weggeräumt verschwinden sie
        // daraus, und danach zeigte nichts mehr auf sie: die Zahl steht am Beleg, aber nur,
        // wer ihn ohnehin öffnet, sieht sie. Genau so sind dreizehn Statusreporte eines
        // Vertrags durchgerutscht, und am Vertrag stand hinterher eine Null.
        //
        // Ohne Termin, als einzige Quelle hier — es läuft nichts ab, es bleibt nur etwas
        // liegen. Ein erfundenes Fälligkeitsdatum machte daraus eine Dringlichkeit, die das
        // Papier nicht hergibt.
        var offenJeBeleg = await db.DocumentExtractions.AsNoTracking()
            .Where(x => !x.Confirmed)
            .GroupBy(x => x.DocumentId)
            .Select(g => new { DocumentId = g.Key, Offen = g.Count() })
            .ToDictionaryAsync(g => g.DocumentId, g => g.Offen, ct);

        var belege = await db.Documents.AsNoTracking()
            .Where(d => offenJeBeleg.Keys.Contains(d.Id))
            .Select(d => new { d.Id, d.Title, d.ScanKind })
            .ToDictionaryAsync(d => d.Id, d => d, ct);

        // Der Stichtag unterscheidet die Zeilen.
        //
        // Am 16.12.2026 standen neun Abrechnungen in der Liste und hießen alle gleich: „Werte
        // übernehmen: Gehaltsabrechnung“. Der Titel des Belegs sagt, was für ein Papier es ist,
        // nicht welches. Darunter stand nur die Menge der offenen Angaben und das Alter des
        // Vorgangs — wer sie abarbeiten wollte, musste jeden Beleg öffnen, um zu sehen, welcher
        // es ist. Und Öffnen schreibt: Die Nachschau liest den Beleg neu ein und ersetzt dabei
        // den gespeicherten Leseabdruck.
        //
        // Dieselbe Überlegung wie bei den Forderungen weiter unten: Der Vorgang trägt mit,
        // woran er hängt. Hier ist das der Stichtag — der Monat einer Abrechnung, das Datum
        // einer Aufstellung. Er steht auf dem Papier, und er ist die eine Angabe, die diese
        // Belege voneinander trennt.
        //
        // Roh, wie er gelesen wurde, und nicht umformatiert: „Dezember 2024“ sagt an einer
        // Abrechnung mehr als „01.12.2024“, und eine zweite Schreibweise daneben wäre eine
        // zweite Lesart, die niemand prüfen kann.
        var stichtagsfeld = DocumentKindLibrary.All.ToDictionary(a => a.Key, a => a.AsOfField);
        var felder = stichtagsfeld.Values.Distinct().ToList();

        var stichtage = await db.DocumentExtractions.AsNoTracking()
            .Where(x => offenJeBeleg.Keys.Contains(x.DocumentId) && felder.Contains(x.FieldKey))
            .Select(x => new { x.DocumentId, x.FieldKey, x.Value })
            .ToListAsync(ct);

        foreach (var (belegId, offen) in offenJeBeleg)
        {
            // Ein Leseabdruck ohne Beleg ist nicht vorgesehen — der Fremdschlüssel räumt mit.
            // Kommt er doch vor, entsteht kein Vorgang, der ins Leere führt.
            if (!belege.TryGetValue(belegId, out var beleg))
            {
                continue;
            }

            var feld = beleg.ScanKind is { Length: > 0 } schluessel
                       && stichtagsfeld.TryGetValue(schluessel, out var benannt)
                ? benannt
                : null;

            var stichtag = feld is null
                ? null
                : stichtage.FirstOrDefault(x => x.DocumentId == belegId && x.FieldKey == feld)
                    ?.Value?.Trim();

            var menge = offen == 1
                ? "1 gelesene Angabe steht noch nicht im Objekt"
                : $"{offen} gelesene Angaben stehen noch nicht im Objekt";

            // Fehlt der Stichtag, sagt die Zeile das — und unterscheidet sich damit auch. Die
            // Übernahme bricht genau daran ab („ein Stand ohne Datum ist keiner“), und das
            // vorher zu wissen erspart den Weg dorthin.
            //
            // Nur bei bekannter Art: Ohne Art ist nicht der Stichtag das Problem, sondern dass
            // keine Regel greift. Der Hinweis zeigte dann auf die falsche Stelle.
            var fehlt = feld is not null && stichtag is not { Length: > 0 };

            Upsert(
                TaskSource.DocumentValuesOpen, LinkTargetType.Document, belegId,
                stichtag is { Length: > 0 }
                    ? $"Werte übernehmen: {beleg.Title} {stichtag}"
                    : $"Werte übernehmen: {beleg.Title}",
                fehlt ? $"Stichtag fehlt — ohne ihn wird nichts übernommen · {menge}" : menge,
                due: null);
        }

        // Geschlossen wird über die vorhandenen Vorgänge und nicht über die Belege: ein
        // gelöschter Beleg taucht in keiner Schleife über Belege mehr auf, und sein Vorgang
        // bliebe für immer offen und führte nirgendwohin.
        foreach (var vorgang in existing.Where(t =>
                     t.Source == TaskSource.DocumentValuesOpen
                     && t.SourceId is { } belegId
                     && !offenJeBeleg.ContainsKey(belegId)))
        {
            Close(TaskSource.DocumentValuesOpen, LinkTargetType.Document, vorgang.SourceId!.Value);
        }

        // Schreiben, die etwas verlangen.
        //
        // Die Forderung steht auf dem Papier und sonst nirgends — keine erfasste Rechnung
        // kennt sie, kein Vertrag, kein Status. Deshalb trägt der Vorgang die Zeile mit, aus
        // der sie stammt: Eine Forderung ohne ihren Satz ist eine Behauptung; mit ihm sieht
        // jeder in zwei Sekunden nach, ob richtig gelesen wurde, ohne den Beleg zu öffnen.
        var mitForderung = await db.Documents.AsNoTracking()
            .Where(d => d.ActionLine != null && d.ActionLine != "")
            .ToListAsync(ct);

        var imFenster = new HashSet<int>();

        foreach (var beleg in mitForderung)
        {
            // Mit Termin gilt das Fenster. Ohne Termin bleibt der Vorgang stehen, bis ihn
            // jemand erledigt: Es läuft nichts ab, es liegt nur etwas — und eine erfundene
            // Frist machte daraus eine Dringlichkeit, die das Papier nicht hergibt.
            //
            // Das Fenster gilt nur für Termine, die auf dem Papier stehen. Eine Frist, die aus
            // einer Spanne gerechnet wurde, ist unsere Rechnung und nicht die Aussage des
            // Absenders. Sie einen Vorgang schließen zu lassen wäre das Gegenteil dessen,
            // wofür sie da ist: Eine Arztrechnung vom Frühjahr mit „innerhalb von 14 Tagen“
            // liegt beim ersten Nachziehen weit außerhalb des Fensters, verschwände aus der
            // Liste — und erledigt bleibt erledigt. Vorher stand sie ohne Frist da und blieb
            // sichtbar; das Nachtragen darf sie nicht kosten.
            //
            // Sie steht danach überfällig in der Liste, und das ist richtig: Das Papier
            // verlangt etwas, der Termin ist verstrichen, und abhaken kann es nur ein Mensch.
            var genannt = ActionEvidence.StatesDate(beleg.ActionLine);

            if (beleg.DueDate is { } frist && genannt)
            {
                var tage = frist.DayNumber - today.DayNumber;
                if (tage > DocumentDueLeadDays || tage < -DocumentDueGraceDays)
                {
                    continue;
                }
            }

            imFenster.Add(beleg.Id);

            // Der hergeleitete Name und nicht der gespeicherte Titel: Ein Scanner nennt seine
            // Seiten durch, und „Zu erledigen: Scannen0003“ zwingt dazu, den Beleg zu öffnen,
            // nur um zu sehen, worum es geht. Elf der hundertfünfundfünfzig Belege im echten
            // Bestand heißen so.
            var name = BelegName.Fuer(
                beleg.Title, beleg.FileName, beleg.HasGeneratedName, beleg.DocumentDate);

            // Eine Frist, die der Satz nicht nennt, ist gerechnet — und das gehört dazu. Wer
            // sie am Papier nachschlägt, findet dort „innerhalb von 14 Tagen“ und kein Datum.
            var errechnet = beleg.DueDate is not null && !genannt;

            Upsert(
                TaskSource.DocumentAction, LinkTargetType.Document, beleg.Id,
                beleg.DueDate is null ? $"Zu erledigen: {name}" : $"Frist: {name}",
                (beleg.DueDate is { } termin
                        ? $"fällig {Format(termin)}"
                            + (errechnet ? " (vom Belegdatum errechnet)" : string.Empty)
                            + " · "
                        : string.Empty)
                    + $"gelesen aus: „{beleg.ActionLine}“"
                    + (beleg.ActionFromModel ? " · vom Sprachmodell gefunden" : string.Empty),
                beleg.DueDate);
        }

        // Auch hier über die vorhandenen Vorgänge und nicht über die Belege: Ein gelöschter
        // Beleg taucht in keiner Schleife über Belege mehr auf, und sein Vorgang bliebe für
        // immer offen und führte nirgendwohin.
        foreach (var vorgang in existing.Where(t =>
                     t.Source == TaskSource.DocumentAction
                     && t.SourceId is { } belegId
                     && !imFenster.Contains(belegId)))
        {
            Close(TaskSource.DocumentAction, LinkTargetType.Document, vorgang.SourceId!.Value);
        }

        // ── Die nächste Wartung ──
        //
        // Je Sache zählt der jüngste Eintrag, der überhaupt einen Termin nennt — und nicht der
        // früheste aller Termine. Wer im März eine Wartung mit Frist auf nächsten März einträgt
        // und im April eine Reparatur ohne Frist, hat den März-Termin nicht widerrufen.
        //
        // Der Vorgang hängt an der Sache und nicht an der Wartungszeile: Trägt jemand die
        // nächste Wartung ein, schließt sich der alte Vorgang von selbst, weil die Zeile
        // dahinter eine neue ist. Hinge er an der Zeile, stünden zwei nebeneinander.
        var faellig = await db.MaintenanceRecords.AsNoTracking()
            .Where(w => w.NextDueOn != null)
            .Select(w => new { w.TargetType, w.TargetId, w.PerformedOn, w.NextDueOn, w.Title })
            .ToListAsync(ct);

        HashSet<(LinkTargetType, int)> mitTermin = [];

        foreach (var gruppe in faellig.GroupBy(w => (w.TargetType, w.TargetId)))
        {
            var juengste = gruppe.OrderByDescending(w => w.PerformedOn).First();
            var name = await labels.ResolveAsync(gruppe.Key.TargetType, gruppe.Key.TargetId, ct);

            if (name is null)
            {
                continue;
            }

            mitTermin.Add(gruppe.Key);

            var titel = $"Wartung fällig: {name}";
            var text = $"zuletzt am {juengste.PerformedOn:dd.MM.yyyy} · {juengste.Title}";

            var offener = existing.FirstOrDefault(v =>
                v.Source == TaskSource.MaintenanceDue
                && v.SourceType == gruppe.Key.TargetType
                && v.SourceId == gruppe.Key.TargetId
                && v.State != TaskState.Done);

            if (offener is not null)
            {
                if (!offener.TitleEdited && offener.Title != titel) { offener.Title = titel; }

                if (offener.Detail != text || offener.DueOn != juengste.NextDueOn)
                {
                    offener.Detail = text;
                    offener.DueOn = juengste.NextDueOn;
                }

                changed = true;
                continue;
            }

            // **Kein Upsert, und das ist der ganze Punkt dieses Zweigs.** Upsert sucht die
            // Zeile ohne Rücksicht auf ihren Zustand und lässt eine erledigte stehen — „eine
            // erledigte Aufgabe wird nicht wiederbelebt“. Das ist überall sonst richtig: Der
            // Beleg, der den Vorgang auslöste, bleibt derselbe Beleg.
            //
            // Hier nicht. Der Vorgang hängt an der Anlage, und die bleibt ein Leben lang
            // dieselbe. Wer den März-Termin abhakt, die Wartung einträgt und dabei den
            // nächsten März nennt, bekäme nie wieder einen Vorgang — still, ohne Meldung, und
            // erst in einem Jahr zu merken.
            //
            // Ein erledigter mit genau diesem Termin heißt dagegen: Der Nutzer hat ihn
            // abgehakt, obwohl er noch aussteht. Das bleibt seine Entscheidung.
            var erledigt = existing.FirstOrDefault(v =>
                v.Source == TaskSource.MaintenanceDue
                && v.SourceType == gruppe.Key.TargetType
                && v.SourceId == gruppe.Key.TargetId
                && v.DueOn == juengste.NextDueOn);

            if (erledigt is not null)
            {
                continue;
            }

            // Zwei Zeilen zu derselben Sache gehen, weil der eindeutige Index die erledigten
            // ausnimmt. Ohne diesen Filter bräche hier das Speichern.
            db.TaskItems.Add(new TaskItem
            {
                Title = titel,
                Detail = text,
                DueOn = juengste.NextDueOn,
                State = TaskState.Open,
                Source = TaskSource.MaintenanceDue,
                SourceType = gruppe.Key.TargetType,
                SourceId = gruppe.Key.TargetId,
                CreatedAt = clock.Now,
            });

            changed = true;
        }

        // Wurde der Termin zurückgenommen oder die Wartung gelöscht, geht der Vorgang mit.
        // Dieselbe Überlegung wie oben beim Beleg: Über die vorhandenen Vorgänge und nicht über
        // die Wartungen — was gelöscht wurde, taucht in keiner Schleife über Wartungen auf.
        //
        // **Die verborgene Sache zählt als Termin.** Ein Blick, der die Anlage nicht sehen
        // darf, sieht auch ihre Wartungen nicht — für ihn stiege die Sache aus dem
        // Lesefilter und hätte damit scheinbar keinen Termin mehr. Er hakte den Vorgang ab,
        // der jemand anderem gehört. Genau das war der Befund vom 08.12.2026, und Close trägt
        // seitdem dieselbe Zeile; diese Schleife schließt selbst und braucht sie darum auch.
        foreach (var vorgang in existing.Where(t =>
                     t.Source == TaskSource.MaintenanceDue
                     && t.State != TaskState.Done
                     && t.SourceType is { } art
                     && t.SourceId is { } ziel
                     && !mitTermin.Contains((art, ziel))
                     && !verborgen.Contains((art, ziel))))
        {
            vorgang.State = TaskState.Done;
            vorgang.CompletedAt = clock.Now;
            changed = true;
        }

        if (changed)
        {
            await db.SaveChangesAsync(ct);
        }

        // Erst nach dem Speichern: Ein eben angelegter Vorgang hat vorher keine Id, und ohne
        // sie liesse er sich nicht schliessen.
        await MatchPaymentsAsync(ct);
    }

    /// <summary>
    /// Schliesst Vorgänge aus Schreiben, deren Zahlung eindeutig in den Buchungen steht.
    /// </summary>
    /// <remarks>
    /// <para><b>Die Lücke, die das schliesst:</b> Eine erfasste Rechnung weiss, ob sie bezahlt
    /// ist. Ein Bescheid weiss nichts — da steht ein Satz auf Papier. Der Vorgang blieb deshalb
    /// offen, bis ein Mensch ihn abhakte oder seine Frist aus dem Sichtfenster fiel, und das
    /// Geld war längst weg.</para>
    /// <para><b>Von allein nur, wo es nichts zu entscheiden gibt:</b> genau ein Treffer, und
    /// belegt durch eine Nummer, die in Verwendungszweck und Beleg steht. Alles andere bleibt
    /// stehen und wird in der Liste vorgeschlagen. Eine falsch geschlossene Forderung sieht
    /// nämlich genauso aus wie eine richtig geschlossene — siehe
    /// <see cref="PaymentMatching"/>.</para>
    /// </remarks>
    private async Task MatchPaymentsAsync(CancellationToken ct)
    {
        var offene = await NurSichtbareAsync(
            await db.TaskItems
                .Where(t => t.Source == TaskSource.DocumentAction
                            && t.State != TaskState.Done
                            && t.SourceId != null)
                .ToListAsync(ct),
            ct);

        if (offene.Count == 0)
        {
            return;
        }

        var treffer = await PaymentMatchesAsync(offene, ct);
        var belegIds = offene.Select(t => t.SourceId!.Value).ToList();

        var verlinkt = (await db.DocumentLinks.AsNoTracking()
                .Where(l => l.TargetType == LinkTargetType.Transaction
                            && belegIds.Contains(l.DocumentId))
                .Select(l => new { l.DocumentId, l.TargetId })
                .ToListAsync(ct))
            .Select(l => (l.DocumentId, l.TargetId))
            .ToHashSet();

        var geschlossen = false;

        foreach (var vorgang in offene)
        {
            if (!treffer.TryGetValue(vorgang.Id, out var kandidaten)
                || PaymentMatching.Certain(kandidaten) is not { } sicher)
            {
                continue;
            }

            Verbuche(vorgang, sicher, verlinkt);
            geschlossen = true;
        }

        if (geschlossen)
        {
            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>
    /// Schreibt die gefundene Zahlung an den Vorgang und schliesst ihn.
    /// </summary>
    /// <remarks>
    /// <para>Der Grund steht dabei. Ein Vorgang, der von selbst zuging und niemandem sagen kann
    /// warum, ist schlimmer als einer, der offen blieb: Beim offenen sieht man wenigstens, dass
    /// etwas fehlt.</para>
    /// <para>Der Beleg hängt sich an die Buchung — dasselbe, was jemand von Hand täte. Danach
    /// zeigt die Buchung das Schreiben, das sie verlangt hat, und nicht nur umgekehrt.</para>
    /// </remarks>
    private void Verbuche(
        TaskItem vorgang, PaymentMatch treffer, HashSet<(int Beleg, int Buchung)> verlinkt)
    {
        vorgang.State = TaskState.Done;
        vorgang.CompletedAt = clock.Now;
        vorgang.Detail = (vorgang.Detail is { Length: > 0 } bisher ? bisher + " · " : string.Empty)
                         + $"bezahlt: Buchung vom {Format(treffer.Booking.BookedOn)}"
                         + $", erkannt an {treffer.Evidence}";

        var belegId = vorgang.SourceId!.Value;

        if (verlinkt.Add((belegId, treffer.Booking.Id)))
        {
            db.DocumentLinks.Add(new DocumentLink
            {
                DocumentId = belegId,
                TargetType = LinkTargetType.Transaction,
                TargetId = treffer.Booking.Id,
                CreatedAt = clock.Now,
            });
        }
    }

    /// <summary>
    /// Zu jedem Vorgang aus einem Schreiben die Buchungen, die ihn bezahlt haben könnten.
    /// </summary>
    /// <remarks>
    /// Gelesen wird der Betrag von demselben Leser, der auch den Termin der Zeile liest — und
    /// notfalls den ganzen Beleg, siehe <see cref="ClaimedAmount"/>. Ohne Betrag gibt es nichts
    /// abzugleichen; das ist der Normalfall bei „Bitte stellen Sie Ihren Einzug um“ und
    /// bleibt es.
    /// </remarks>
    private async Task<Dictionary<int, IReadOnlyList<PaymentMatch>>> PaymentMatchesAsync(
        IReadOnlyCollection<TaskItem> vorgaenge, CancellationToken ct)
    {
        var ausSchreiben = vorgaenge
            .Where(t => t.Source == TaskSource.DocumentAction && t.SourceId is not null)
            .ToList();

        if (ausSchreiben.Count == 0)
        {
            return [];
        }

        var belegIds = ausSchreiben.Select(t => t.SourceId!.Value).Distinct().ToList();

        var belege = await db.Documents.AsNoTracking()
            .Where(d => belegIds.Contains(d.Id) && d.ActionLine != null && d.ActionLine != "")
            .Select(d => new { d.Id, d.ActionLine, d.DocumentDate, d.ContentText })
            .ToListAsync(ct);

        var belegJeId = belege.ToDictionary(d => d.Id);
        var forderungen = new Dictionary<int, PaymentClaim>();

        foreach (var vorgang in ausSchreiben)
        {
            if (!belegJeId.TryGetValue(vorgang.SourceId!.Value, out var beleg)
                || ClaimedAmount(beleg.ActionLine, beleg.ContentText) is not { } betrag
                || betrag <= 0m)
            {
                continue;
            }

            forderungen[vorgang.Id] =
                new PaymentClaim(betrag, vorgang.DueOn, beleg.DocumentDate, beleg.ContentText);
        }

        if (forderungen.Count == 0)
        {
            return [];
        }

        // Nur Buchungen, die der Höhe nach überhaupt in Frage kommen. Den ganzen Kontoauszug zu
        // laden, um ihn dann wegzuwerfen, hiesse ihn bei jedem Blick in die Liste zu lesen.
        var abgaenge = forderungen.Values.Select(f => -f.Amount).Distinct().ToList();

        var buchungen = await db.Transactions.AsNoTracking()
            .Where(t => abgaenge.Contains(t.Amount))
            .Select(t => new PaymentRecord(t.Id, t.BookingDate, t.Amount, t.Payee, t.Purpose))
            .ToListAsync(ct);

        if (buchungen.Count == 0)
        {
            return [];
        }

        var heute = clock.Today;

        return forderungen.ToDictionary(
            p => p.Key,
            p => PaymentMatching.For(p.Value, buchungen, heute));
    }

    /// <summary>
    /// Der geforderte Betrag: aus der Forderungszeile, sonst aus dem ganzen Beleg.
    /// </summary>
    /// <remarks>
    /// <para>Die Zeile zuerst, denn sie <em>ist</em> die Forderung. Steht der Betrag in ihr,
    /// sagt sie genau, worum es geht, und was sonst noch auf dem Blatt steht, geht sie nichts
    /// an.</para>
    /// <para><b>Nur sagt sie es oft nicht.</b> „Dieser Betrag ist am … zur Zahlung fällig“ zeigt
    /// auf eine Zahl, die eine Zeile höher steht; „den Rechnungsbetrag“ ebenso. An der echten
    /// Ablage gemessen: Ein Gebührenbescheid blieb offen, obwohl die Zahlung seit Wochen
    /// gebucht war — der Abgleich hat nicht eine einzige Buchung angesehen, weil er keinen
    /// Betrag hatte.</para>
    /// <para><b>Der Beleg wird nicht abgesucht, sondern gelesen.</b> Der Rechnungsleser sucht
    /// die Zeile an ihrer Beschriftung — Gesamtbetrag, Rechnungsbetrag, noch zu zahlen —,
    /// dieselbe Lesart, aus der die Anwendung auch sonst Beträge übernimmt. Die grösste Zahl
    /// im Blatt zu nehmen wäre das Gegenteil davon: Ein Bescheid trägt ein Dutzend Zahlen, und
    /// auf einem Steuerbescheid ist die grösste der Kaufpreis.</para>
    /// <para>Findet auch er nichts, bleibt es dabei. Ein geratener Betrag fände entweder gar
    /// nichts oder das Falsche, und das Falsche sieht aus wie das Richtige.</para>
    /// </remarks>
    private static decimal? ClaimedAmount(string? actionLine, string? paperText)
        => (actionLine is { Length: > 0 } zeile ? BillTextReader.AmountInLine(zeile) : null)
           ?? BillTextReader.Read(paperText).GrossAmount;

    /// <summary>Ein Treffer, wie ihn die Oberfläche braucht.</summary>
    private static TaskPaymentDto Zahlung(PaymentMatch treffer) => new()
    {
        TransactionId = treffer.Booking.Id,
        BookedOn = treffer.Booking.BookedOn,
        Amount = treffer.Booking.Amount,
        Payee = treffer.Booking.Payee,
        Purpose = treffer.Booking.Purpose,
        Evidence = treffer.Evidence,
    };

    /// <summary>
    /// Ordnet eine Buchung von Hand zu und schliesst den Vorgang.
    /// </summary>
    /// <remarks>
    /// Der Weg für alles, was sich nicht von allein entschied. Geprüft wird trotzdem, ob die
    /// Buchung überhaupt in Frage kommt: Ein Mensch, der auf eine Schaltfläche drückt, hat die
    /// Liste gesehen und nicht den Betrag nachgerechnet.
    /// </remarks>
    /// <returns><c>false</c>, wenn es den Vorgang oder den Treffer nicht gibt.</returns>
    public async Task<bool> AssignPaymentAsync(
        int taskId, int transactionId, CancellationToken ct = default)
    {
        var vorgang = await db.TaskItems.FirstOrDefaultAsync(
            t => t.Id == taskId && t.State != TaskState.Done, ct);

        if (vorgang is null || vorgang.Source != TaskSource.DocumentAction || vorgang.SourceId is null)
        {
            return false;
        }

        // Wer den Beleg nicht sehen darf, ordnet ihm auch keine Zahlung zu.
        if (!await SichtbarAsync(vorgang, ct: ct))
        {
            return false;
        }

        var treffer = await PaymentMatchesAsync([vorgang], ct);

        if (!treffer.TryGetValue(taskId, out var kandidaten)
            || kandidaten.FirstOrDefault(m => m.Booking.Id == transactionId) is not { } gewaehlt)
        {
            return false;
        }

        var verlinkt = (await db.DocumentLinks.AsNoTracking()
                .Where(l => l.TargetType == LinkTargetType.Transaction
                            && l.DocumentId == vorgang.SourceId)
                .Select(l => l.TargetId)
                .ToListAsync(ct))
            .Select(id => (vorgang.SourceId!.Value, id))
            .ToHashSet();

        Verbuche(vorgang, gewaehlt, verlinkt);
        await db.SaveChangesAsync(ct);

        return true;
    }

    /// <summary>Beträge zu den Aufgaben, aus dem jeweiligen Quellobjekt.</summary>
    private async Task<Dictionary<int, decimal?>> LoadAmountsAsync(
        List<TaskItem> items, CancellationToken ct)
    {
        var bills = await db.MedicalBills.AsNoTracking().ToDictionaryAsync(b => b.Id, ct);
        var invoices = await db.Invoices.AsNoTracking().ToDictionaryAsync(i => i.Id, ct);
        var policies = await db.Policies.AsNoTracking().ToDictionaryAsync(p => p.Id, ct);
        var contracts = await db.Contracts.AsNoTracking().ToDictionaryAsync(c => c.Id, ct);

        return items.ToDictionary(item => item.Id, item => (item.SourceType, item.SourceId) switch
        {
            (LinkTargetType.MedicalBill, { } id) when bills.TryGetValue(id, out var bill)
                => (decimal?)(bill.Status == MedicalBillStatus.Recorded ? bill.GrossAmount : bill.OpenAmount),
            (LinkTargetType.Invoice, { } id) when invoices.TryGetValue(id, out var invoice)
                => invoice.Amount,
            (LinkTargetType.Policy, { } id) when policies.TryGetValue(id, out var policy)
                => policy.Premium,
            (LinkTargetType.Contract, { } id) when contracts.TryGetValue(id, out var contract)
                => contract.MonthlyAmount,
            _ => null,
        });
    }

    private static string Format(DateOnly? date)
        => date?.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture) ?? "offen";
}
