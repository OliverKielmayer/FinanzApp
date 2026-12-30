using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Application;

public sealed class TransactionService(FinanzAppDbContext db, IClock clock)
{
    /// <summary>
    /// Buchungsliste mit Suche und Paging, dazu die Zähler für Kopfzeile und Triage-Banner.
    /// Die Suche greift auf Empfänger und Kategoriename, ohne Groß-/Kleinschreibung zu unterscheiden.
    /// </summary>
    /// <remarks>
    /// Gefiltert und geblättert wird im Speicher. Bei den Datenmengen einer persönlichen
    /// Finanzverwaltung ist das unkritisch und hält die Suchsemantik über alle Datenbanken gleich —
    /// SQLite kennt für <c>LIKE</c> nur ASCII-Groß-/Kleinschreibung. Sobald Jahre an Buchungen
    /// zusammenkommen, gehört die Filterung in SQL, mit einem Volltextindex auf dem Empfänger.
    /// </remarks>
    /// <summary>Dieselbe Grenze wie am Modell — siehe FinanzAppDbContext.</summary>
    private const int NoteMaxLength = 500;

    public async Task<TransactionPageDto> GetPageAsync(
        string? search,
        int? accountId = null,
        int? categoryId = null,
        TransactionKind? kind = null,
        bool uncategorizedOnly = false,
        int skip = 0,
        int take = 100,
        int? propertyId = null,
        CancellationToken ct = default)
    {
        var all = await LoadAsync(ct);

    // Angelegt statt hereingereicht: Der Matcher ist eine Regel ueber denselben Daten und
    // kein austauschbarer Mitspieler -- er haelt nichts, was zwischen zwei Aufrufen gelten
    // muesste. Haette er eine Stelle in der Verdrahtung, muesste jede Pruefstelle beider
    // Dienste ihn mitreichen, ohne dass irgendeine davon etwas anderes einsetzen wollte.
        //
        // Welche Buchungen zu einem Objekt gehoeren, entscheidet dieselbe Regel wie auf der
        // Objektseite -- eine zweite Fassung liefe auseinander, und auffallen wuerde es an
        // der selteneren Stelle: „Alle zwoelf ansehen" fuehrte dann auf neun.
        HashSet<int>? amObjekt = null;
        string? objektName = null;

        if (propertyId is { } objekt)
        {
            amObjekt = [.. (await new PropertyBookingMatcher(db).MatchesAsync(objekt, ct))
                .Select(m => m.TransactionId)];
            objektName = await db.Properties.AsNoTracking()
                .Where(x => x.Id == objekt).Select(x => x.Name).FirstOrDefaultAsync(ct);
        }

        IReadOnlyList<TransactionDto> filtered = [.. all.Where(t =>
            Matches(t, search)
            && (accountId is not { } account || t.AccountId == account)
            && (categoryId is not { } category || t.CategoryId == category)
            && (kind is not { } wanted || t.Kind == wanted)
            && (!uncategorizedOnly || t.IsUncategorized)
            && (amObjekt is null || amObjekt.Contains(t.Id)))];

        return new TransactionPageDto
        {
            PropertyName = objektName,
            Items = [.. filtered.Skip(skip).Take(take)],
            FilteredCount = filtered.Count,
            TotalCount = all.Count,
            UncategorizedCount = all.Count(t => t.IsUncategorized),
            FilteredUncategorizedCount = filtered.Count(t => t.IsUncategorized),
            Totals = Totals(filtered),
        };
    }

    /// <summary>
    /// Wonach die Suche greift.
    /// </summary>
    /// <remarks>
    /// Der Verwendungszweck gehört dazu: er ist oft das Einzige, was einen Einkauf benennt — bei
    /// einer Kartenzahlung steht der Laden dort und sonst nirgends. Wer ihn beim Import behalten
    /// hat, soll ihn auch wiederfinden.
    /// </remarks>
    private static bool Matches(TransactionDto transaction, string? search)
        => string.IsNullOrWhiteSpace(search)
           || transaction.Payee.Contains(search, StringComparison.OrdinalIgnoreCase)
           || (transaction.CategoryName?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
           || (transaction.Details?.Purpose?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false);

    /// <summary>
    /// Summen über den sichtbaren Ausschnitt. Umbuchungen bleiben draußen — sie sind weder
    /// Einnahme noch Ausgabe, sondern dasselbe Geld an einem anderen Ort.
    /// </summary>
    private static TransactionTotalsDto Totals(IReadOnlyList<TransactionDto> rows)
    {
        var real = rows.Where(t => BookingKinds.Counts(t.Kind)).ToList();
        var income = real.Where(t => t.Amount > 0).Sum(t => t.Amount);
        var expense = real.Where(t => t.Amount < 0).Sum(t => -t.Amount);

        return new TransactionTotalsDto
        {
            Income = income,
            Expense = expense,
            Balance = income - expense,
            TransferCount = rows.Count - real.Count,

            // Vorzeichenbehaftet und nicht als Betrag: Auf einem Konto kommen Umbuchungen an
            // und gehen ab, und nur die Summe mit Vorzeichen schliesst die Lücke zwischen
            // Saldo und Kontostand.
            TransferAmount = rows.Where(t => !BookingKinds.Counts(t.Kind)).Sum(t => t.Amount),
        };
    }

    /// <summary>
    /// Stapelvergabe. <b>Umbuchungen bleiben unverändert</b>, sofern nicht ausdrücklich
    /// „Umbuchung“ gewählt wurde.
    /// </summary>
    /// <remarks>
    /// Das ist keine Bequemlichkeit, sondern eine fachliche Regel: wer fünfzehn Zeilen markiert
    /// und „Wohnen“ wählt, meint nicht die Umbuchung aufs Tagesgeld, die zufällig dazwischen
    /// liegt. Sie stillschweigend mitzunehmen würde jede Auswertung verfälschen — deshalb bleibt
    /// sie stehen, und die Meldung sagt es.
    /// </remarks>
    public async Task<BatchAssignResultDto> AssignCategoryBatchAsync(
        BatchAssignRequest request, CancellationToken ct = default)
    {
        var ids = request.TransactionIds.Distinct().ToList();
        var rows = await db.Transactions.Where(t => ids.Contains(t.Id)).ToListAsync(ct);

        if (request.MarkAsTransfer)
        {
            foreach (var row in rows)
            {
                row.Kind = TransactionKind.Transfer;
                row.CategoryId = null;
            }

            await db.SaveChangesAsync(ct);
            return await ResultAsync(rows.Count, 0, $"{Plural(rows.Count)} als Umbuchung markiert", ids, ct);
        }

        if (request.MarkAsDeposit)
        {
            // Jede einzeln geprüft: Fällt eine durch, wird keine geschrieben. Ein halb
            // umgestellter Stapel wäre schlimmer als ein abgelehnter — er sähe aus, als hätte
            // es geklappt.
            foreach (var row in rows)
            {
                await MarkDepositAsync(row, request.DepositUserId, request.PropertyId, ct);
            }

            await db.SaveChangesAsync(ct);
            return await ResultAsync(rows.Count, 0, $"{Plural(rows.Count)} als Einlage markiert", ids, ct);
        }

        if (request.CategoryId is not { } categoryId)
        {
            throw new RuleViolationException("Ohne Kategorie lässt sich nichts zuweisen.");
        }

        var category = await db.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == categoryId, ct)
                       ?? throw new RuleViolationException("Unbekannte Kategorie.");

        // Was keine Kategorie trägt, bleibt unangetastet — und wird gezählt, damit die
        // Rückmeldung sagt, wie viele übersprungen wurden.
        var (targets, transfers) = (
            rows.Where(t => BookingKinds.TakesCategory(t.Kind)).ToList(),
            rows.Count(t => !BookingKinds.TakesCategory(t.Kind)));

        foreach (var row in targets)
        {
            row.CategoryId = categoryId;
        }

        await db.SaveChangesAsync(ct);

        var message = $"{targets.Count} × {category.Name}";
        if (transfers > 0)
        {
            message += $" · {transfers} {(transfers == 1 ? "Umbuchung" : "Umbuchungen")} geschützt";
        }

        return await ResultAsync(targets.Count, transfers, message, ids, ct);
    }

    /// <summary>
    /// Löscht Buchungen. Sie sind Tatsachen — gelöscht wird nur, was ausdrücklich gewählt wurde,
    /// und nichts hängt daran, was still mitverschwände.
    /// </summary>
    public async Task<int> DeleteAsync(IReadOnlyList<int> ids, CancellationToken ct = default)
    {
        var rows = await db.Transactions.Where(t => ids.Contains(t.Id)).ToListAsync(ct);
        db.Transactions.RemoveRange(rows);
        await db.SaveChangesAsync(ct);
        return rows.Count;
    }

    private static string Plural(int count)
        => count == 1 ? "1 Buchung" : $"{count} Buchungen";

    private async Task<BatchAssignResultDto> ResultAsync(
        int assigned, int protectedTransfers, string message, List<int> ids, CancellationToken ct)
        => new()
        {
            Assigned = assigned,
            ProtectedTransfers = protectedTransfers,
            Message = message,
            Items = [.. (await LoadAsync(ct)).Where(t => ids.Contains(t.Id))],
        };

    public async Task<TransactionDto?> GetAsync(int id, CancellationToken ct = default)
        => (await LoadAsync(ct)).FirstOrDefault(t => t.Id == id);

    /// <summary>
    /// Legt eine Buchung an. Wiederholte Aufrufe mit demselben <see cref="CreateTransactionRequest.RequestKey"/>
    /// liefern die bereits angelegte Buchung zurück, statt eine zweite anzulegen — ein
    /// abgebrochener Sendeversuch auf dem Handy darf keine Doppelbuchung erzeugen.
    /// </summary>
    /// <remarks>
    /// <para><b>Von außen derzeit nicht erreichbar.</b> Der Schirm „Buchung erfassen“ und sein
    /// Endpunkt sind entfernt: In der Ablage, für die diese Anwendung läuft, war keine einzige
    /// von 657 Buchungen von Hand erfasst — eingelesen wird aus dem Kontoauszug.</para>
    /// <para>Der Weg bleibt trotzdem stehen, weil an ihm die <b>Einlage</b> hängt: Nur hier
    /// bekommt eine Buchung Person und Objekt (<see cref="MarkDepositAsync"/>), und darauf
    /// rechnet der Ausgleichsstand einer gemeinsamen Immobilie. Ihn zu löschen hieße, die
    /// geprüften Regeln dahinter wegzuwerfen, um sie bei der nächsten Einlage neu zu
    /// erfinden.</para>
    /// </remarks>
    public async Task<TransactionDto> CreateAsync(CreateTransactionRequest request, CancellationToken ct = default)
    {
        var existing = await db.Transactions.AsNoTracking()
            .FirstOrDefaultAsync(t => t.RequestKey == request.RequestKey, ct);
        if (existing is not null)
        {
            return (await GetAsync(existing.Id, ct))!;
        }

        if (request.Amount <= 0)
        {
            throw new RuleViolationException("Der Betrag muss größer als null sein.");
        }

        var konto = await db.Accounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == request.AccountId, ct);

        if (konto is null)
        {
            throw new RuleViolationException("Unbekanntes Konto.");
        }

        // Umbuchung und Einlage tragen keine Kategorie — sie sind weder Einnahme noch Ausgabe.
        var categoryId = BookingKinds.TakesCategory(request.Kind) ? request.CategoryId : null;

        var (person, objekt) = request.Kind == TransactionKind.Deposit
            ? await CheckDepositAsync(request, ct)
            : (null, null);

        var entity = new Transaction
        {
            BookingDate = request.BookingDate ?? clock.Today,
            Payee = string.IsNullOrWhiteSpace(request.Note) ? "Manuelle Buchung" : request.Note.Trim(),
            Kind = request.Kind,
            Amount = Vorzeichen(request.Kind, konto) * request.Amount,
            AccountId = request.AccountId,
            CategoryId = categoryId,
            Note = request.Note?.Trim(),
            DepositUserId = person,
            PropertyId = objekt,
            RequestKey = request.RequestKey,
            CreatedAt = clock.Now,
        };

        db.Transactions.Add(entity);
        await db.SaveChangesAsync(ct);

        return (await GetAsync(entity.Id, ct))!;
    }

    /// <summary>
    /// In welche Richtung die Buchung auf diesem Konto wirkt.
    /// </summary>
    /// <remarks>
    /// <para>Eine Einnahme kommt an, alles andere geht ab — bis auf einen Fall: eine
    /// <b>Einlage auf ein Gemeinschaftskonto</b> ist ein Zufluss. Dort kommt das Geld an, das ein
    /// Beteiligter beisteuert; von seinem eigenen Konto aus wäre dieselbe Einlage ein Abfluss.</para>
    /// <para>Ohne die Unterscheidung stünde im Kontoblock „Eingang“, während der Saldo fällt —
    /// zwei Zahlen desselben Vorgangs, die einander widersprechen.</para>
    /// </remarks>
    private static int Vorzeichen(TransactionKind kind, Account konto)
    {
        if (kind == TransactionKind.Income)
        {
            return 1;
        }

        return kind == TransactionKind.Deposit && konto.IsJointAccount ? 1 : -1;
    }

    /// <summary>
    /// Macht aus einer eingelesenen Buchung eine Einlage.
    /// </summary>
    /// <remarks>
    /// <para><b>Der Betrag bleibt, wie er ist.</b> Er steht so im Auszug, und sein Vorzeichen
    /// trägt die Richtung. Ihn hier zu drehen hieße, einen Kontoauszug zu korrigieren.</para>
    /// <para>Geprüft wird dafür dreierlei: Das Konto muss ein <b>Gemeinschaftskonto</b> sein —
    /// anderswo gibt es keine Einlage, nur eine Überweisung. Die Buchung muss ein <b>Zufluss</b>
    /// sein, denn die Beteiligungsrechnung zählt nur Zuflüsse; ein Abfluss verschwände dort
    /// stillschweigend. Und die Person muss am Objekt <b>beteiligt</b> sein, sonst gibt es
    /// nichts, worauf sich die Einlage anrechnen ließe.</para>
    /// <para>Das Objekt darf fehlen, solange die Person an genau einem beteiligt ist. Bei
    /// mehreren fragt die Meldung danach, statt eines zu wählen.</para>
    /// </remarks>
    private async Task MarkDepositAsync(
        Transaction entity, int? depositUserId, int? propertyId, CancellationToken ct)
    {
        if (depositUserId is not { } person)
        {
            throw new RuleViolationException(
                "Eine Einlage braucht die Person, die eingezahlt hat.");
        }

        var konto = await db.Accounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == entity.AccountId, ct);

        if (konto?.IsJointAccount != true)
        {
            throw new RuleViolationException(
                "Eine Einlage gibt es nur auf einem Gemeinschaftskonto. "
                + "Auf einem anderen Konto ist dieselbe Zahlung eine Umbuchung.");
        }

        if (entity.Amount <= 0m)
        {
            throw new RuleViolationException(
                "Diese Buchung geht ab, sie kommt nicht an — eine Einlage ist ein Zufluss.");
        }

        var objekte = await db.PropertyShares.AsNoTracking()
            .Where(a => a.UserId == person)
            .Select(a => a.PropertyId)
            .Distinct()
            .ToListAsync(ct);

        if (objekte.Count == 0)
        {
            throw new RuleViolationException(
                "Die Person ist an keinem Objekt beteiligt — dann ist es keine Einlage.");
        }

        if (propertyId is { } gewaehlt)
        {
            if (!objekte.Contains(gewaehlt))
            {
                throw new RuleViolationException(
                    "Die Person ist an diesem Objekt nicht beteiligt — dann ist es keine Einlage.");
            }
        }
        else if (objekte.Count > 1)
        {
            throw new RuleViolationException(
                $"Die Person ist an {objekte.Count} Objekten beteiligt. Bitte eines wählen.");
        }

        // Eine Einlage trägt keine Kategorie — sie ist weder Einnahme noch Ausgabe.
        entity.Kind = TransactionKind.Deposit;
        entity.CategoryId = null;
        entity.DepositUserId = person;
        entity.PropertyId = propertyId ?? objekte[0];
    }

    /// <summary>
    /// Prüft Person und Objekt einer Einlage.
    /// </summary>
    /// <remarks>
    /// <para>Beides ist Pflicht: eine Einlage ohne Person ließe sich niemandem zurechnen, eine
    /// ohne Objekt nirgends verrechnen. Der Ausgleichsstand lebt von genau diesen zwei Angaben —
    /// eine Einlage, die keine davon trägt, wäre eine Zahl ohne Aussage.</para>
    /// <para>Und die Person muss am Objekt beteiligt sein. Wer keinen Anteil hat, zahlt nichts
    /// ein, sondern schenkt oder leiht — das wäre eine andere Buchung.</para>
    /// </remarks>
    private async Task<(int? Person, int? Objekt)> CheckDepositAsync(
        CreateTransactionRequest request, CancellationToken ct)
    {
        if (request.DepositUserId is not { } person)
        {
            throw new RuleViolationException(
                "Eine Einlage braucht die Person, die eingezahlt hat.");
        }

        if (request.PropertyId is not { } objekt)
        {
            throw new RuleViolationException(
                "Eine Einlage braucht das Objekt, für das eingezahlt wurde.");
        }

        var beteiligt = await db.PropertyShares.AsNoTracking()
            .AnyAsync(a => a.PropertyId == objekt && a.UserId == person, ct);

        if (!beteiligt)
        {
            throw new RuleViolationException(
                "Die Person ist an diesem Objekt nicht beteiligt — dann ist es keine Einlage.");
        }

        return (person, objekt);
    }

    /// <summary>
    /// Setzt die Kategorie einer Buchung und legt auf Wunsch eine Regel auf dem Empfänger-Präfix an.
    /// </summary>
    /// <summary>
    /// Schreibt die eigene Notiz an eine Buchung — oder nimmt sie weg.
    /// </summary>
    /// <remarks>
    /// <para><b>Fuer jede Buchung, auch eine abgerufene.</b> Bis zum 24.12.2026 liess sich
    /// eine Notiz nur bei der Anlage von Hand mitgeben. Da aber so gut wie jede Buchung aus
    /// dem Bankabruf stammt, trug im ganzen Bestand keine einzige eine. Die Anzeige zeigte
    /// seit jeher ein Feld, das nie etwas enthielt.</para>
    /// <para><b>Leer nimmt sie weg</b>, und zwar als <c>null</c> und nicht als leerer Text:
    /// Sonst gaebe es zwei Schreibweisen fuer „keine Notiz", und jede Abfrage muesste beide
    /// kennen.</para>
    /// <para><b>Der Zahlungspartner bleibt unberuehrt</b> — siehe
    /// <see cref="SetTransactionNoteRequest"/>.</para>
    /// </remarks>
    public async Task<TransactionDto?> SetNoteAsync(
        int id, SetTransactionNoteRequest request, CancellationToken ct = default)
    {
        var entity = await db.Transactions.FirstOrDefaultAsync(t => t.Id == id, ct);

        if (entity is null)
        {
            return null;
        }

        var text = request.Note?.Trim();

        // Die Grenze steht am Modell; SQLite setzt sie nicht durch. Ohne diese Stelle
        // kaeme sie als abgeschnittener Text oder als Fehler aus der Tiefe zurueck.
        if (text is { Length: > NoteMaxLength })
        {
            throw new RuleViolationException(
                $"Die Notiz ist zu lang — hoechstens {NoteMaxLength} Zeichen.");
        }

        entity.Note = text is { Length: > 0 } ? text : null;

        await db.SaveChangesAsync(ct);

        return await GetAsync(id, ct);
    }

    public async Task<TransactionDto?> AssignCategoryAsync(
        int id, AssignCategoryRequest request, CancellationToken ct = default)
    {
        var entity = await db.Transactions.FirstOrDefaultAsync(t => t.Id == id, ct);
        if (entity is null)
        {
            return null;
        }

        if (request.MarkAsTransfer)
        {
            // Eine Umbuchung ist weder Einnahme noch Ausgabe und trägt deshalb keine Kategorie.
            entity.Kind = TransactionKind.Transfer;
            entity.CategoryId = null;
            await db.SaveChangesAsync(ct);
            return await GetAsync(id, ct);
        }

        if (request.MarkAsDeposit)
        {
            await MarkDepositAsync(entity, request.DepositUserId, request.PropertyId, ct);
            await db.SaveChangesAsync(ct);
            return await GetAsync(id, ct);
        }

        if (request.CategoryId is { } categoryId && !await db.Categories.AnyAsync(c => c.Id == categoryId, ct))
        {
            throw new RuleViolationException("Unbekannte Kategorie.");
        }

        entity.CategoryId = request.CategoryId;
        if (request.CategoryId is not null && !BookingKinds.TakesCategory(entity.Kind))
        {
            // Eine zugeordnete Kategorie hebt die Umbuchung auf: die Buchung wird wieder
            // Einnahme oder Ausgabe. Wo die Grenze liegt, steht an einer Stelle — die Maske muss
            // vorher genau die Kategorien anbieten, die hier gleich gelten.
            entity.Kind = Categorization.KindOf(entity.Amount);
            entity.CounterAccountId = null;
        }

        if (request.CreateRule && request.CategoryId is { } ruleCategoryId)
        {
            await UpsertRuleAsync(Categorization.RulePatternFor(entity.Payee), ruleCategoryId, ct);
        }

        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    private async Task UpsertRuleAsync(string pattern, int categoryId, CancellationToken ct)
    {
        var rule = await db.CategorizationRules.FirstOrDefaultAsync(r => r.PayeePattern == pattern, ct);
        if (rule is null)
        {
            db.CategorizationRules.Add(new CategorizationRule { PayeePattern = pattern, CategoryId = categoryId });
        }
        else
        {
            rule.CategoryId = categoryId;
        }
    }

    private async Task<List<TransactionDto>> LoadAsync(CancellationToken ct)
        => await db.Transactions.AsNoTracking()
            .Include(t => t.Account)
            .Include(t => t.Category)
            .OrderByDescending(t => t.BookingDate)
            .ThenByDescending(t => t.Id)
            .Select(t => new TransactionDto
            {
                Id = t.Id,
                BookingDate = t.BookingDate,
                Payee = t.Payee,
                Kind = t.Kind,
                Amount = t.Amount,
                CategoryId = t.CategoryId,
                CategoryName = t.Category!.Name,
                AccountId = t.AccountId,
                AccountName = t.Account!.Name,
                AccountShortName = t.Account.ShortName,
                Note = t.Note,
                ImportReference = t.ImportReference,

                // Die Gegenrichtung zu „Als Anschaffung erfassen“. Als Unterabfrage und nicht
                // über eine Navigationseigenschaft: Die Anschaffung kennt ihre Buchung, die
                // Buchung weiß von keiner Anschaffung — und das soll so bleiben. Sie ist der
                // Beleg einer Zahlung und hängt nicht davon ab, was jemand daraus gemacht hat.
                Purchase = db.Purchases
                    .Where(p => p.TransactionId == t.Id)
                    .Select(p => new TransactionPurchaseDto { Id = p.Id, Name = p.Name })
                    .FirstOrDefault(),

                // Nur wenn wirklich etwas aus einem Auszug dransteht. Sonst bliebe ein leerer
                // Block übrig, und eine von Hand erfasste Buchung sähe aus, als hätte sie
                // Auszugsdaten.
                Details = t.ValueDate == null && t.Currency == null && t.Purpose == null
                          && t.BookingText == null && t.CounterpartyIban == null
                          && t.CounterpartyBic == null && t.BankTransactionCode == null
                          && t.ProprietaryCode == null && t.StatementId == null
                    ? null
                    : new StatementDetailsDto
                    {
                        ValueDate = t.ValueDate,
                        Currency = t.Currency,
                        CounterpartyIban = t.CounterpartyIban,
                        CounterpartyBic = t.CounterpartyBic,
                        Purpose = t.Purpose,
                        BookingText = t.BookingText,
                        BankTransactionCode = t.BankTransactionCode,
                        ProprietaryCode = t.ProprietaryCode,
                        StatementId = t.StatementId,
                    },
            })
            .ToListAsync(ct);
}
