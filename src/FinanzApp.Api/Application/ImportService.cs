using System.Globalization;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace FinanzApp.Api.Application;

/// <summary>
/// Kontoauszug einlesen — Vorschau und Übernahme.
/// </summary>
/// <remarks>
/// <para>Die Duplikatprüfung läuft <b>gegen den Bestand</b>, nicht nur innerhalb der Datei.
/// Ein Satz gilt als <em>bereits vorhanden</em>, wenn seine Importreferenz schon gebucht ist —
/// das ist der verlässliche Weg, denn die Referenz vergibt die Bank. Er gilt als <em>mögliches
/// Duplikat</em>, wenn Tag, Empfänger und Betrag auf eine vorhandene Buchung passen, die Referenz
/// aber neu ist. Derselbe Auszug zweimal eingelesen ergibt beim zweiten Mal null Vorschläge.</para>
/// <para>Was übernommen wird, entscheidet allein die <b>Auswahl des Nutzers</b>. Der Dienst
/// schlägt vor — neue Sätze angehakt, Treffer abgewählt — und führt dann aus, was dasteht. Ein
/// zugeschaltetes Duplikat wird gebucht; sonst widerspräche der Knopf dem Kopf.</para>
/// <para>Zwischen Vorschau und Übernahme liegt die gelesene Datei im Zwischenspeicher, nicht beim
/// Client. Käme sie zurückgereicht, entschiede der Aufrufer über Beträge und Referenzen, und die
/// Duplikatprüfung liefe gegen Daten, die sie selbst nicht gelesen hat.</para>
/// </remarks>
public sealed class ImportService(
    FinanzAppDbContext db,
    IClock clock,
    IStatementParser parser,
    IMemoryCache cache,
    DocumentPathService paths,
    CurrentUser current)
{
    /// <summary>Der Text, der das Kriterium benennt — er gehört sichtbar an die Prüfung.</summary>
    private const string Criterion =
        "Geprüft gegen den Bestand: gleiche Importreferenz gilt als vorhanden, "
        + "gleicher Tag mit gleichem Empfänger und Betrag als mögliches Duplikat.";

    /// <summary>
    /// Ein gelesener Stapel — aus einer Datei oder aus der eingebauten Vorlage.
    /// </summary>
    /// <remarks>
    /// <c>DocumentId</c> steht nur, wenn der Stapel aus einem <b>abgelegten</b> Beleg kommt. Daran
    /// hängt, was die Übernahme mit diesem Beleg macht — ein hochgeladener Auszug hat keinen, und
    /// für ihn gibt es nichts zu erledigen.
    /// </remarks>
    private sealed record Batch(
        Guid Id,
        string FileName,
        string Format,
        string BankName,
        string? Iban,
        decimal? StatementBalance,
        DateOnly? StatementBalanceDate,
        string? Separator,
        IReadOnlyList<ImportRecord> Records,
        int SourceCount = 1,
        int? DocumentId = null);

    /// <summary>
    /// Liest eine hochgeladene Auszugsdatei und legt die Vorschau bereit.
    /// </summary>
    public Task<ImportPreviewDto> ReadAsync(
        Stream content, string fileName, CancellationToken ct = default)
        => ReadCoreAsync(content, fileName, documentId: null, ct);

    /// <summary>
    /// Legt die Vorschau für einen Auszug bereit, der nicht aus einer Datei stammt.
    /// </summary>
    /// <remarks>
    /// <para>Der Weg für den Bankabruf. Was die Bank schickt, ist camt wie jede Auszugsdatei und
    /// geht durch denselben Leser — hier kommt es schon gelesen an, und von da ab unterscheidet
    /// sich nichts: dieselbe Duplikatprüfung, dieselbe Vorschau, dieselbe Übernahme.</para>
    /// <para><b>Darum ist der Abruf so klein.</b> Die Frage „welche Buchungen habe ich schon?“
    /// war beantwortet, bevor es ihn gab; es fehlte allein eine Quelle. Hätte der Abruf eine
    /// eigene Prüfung bekommen, gäbe es zwei Antworten auf dieselbe Frage — und die zweite wäre
    /// die schlechtere, weil die Referenzen der Bibliothek andere sind als die des Lesers.</para>
    /// </remarks>
    public Task<ImportPreviewDto> ReadStatementAsync(
        ParsedStatement statement, CancellationToken ct = default)
        => PrepareAsync(statement, documentId: null, ct);

    private async Task<ImportPreviewDto> ReadCoreAsync(
        Stream content, string fileName, int? documentId, CancellationToken ct)
    {
        // Ein Archiv wird zu einem Auszug zusammengelegt: eine Vorschau, eine Übernahme. Die
        // Banken liefern Tagesauszüge als ZIP, und acht Dateien einzeln durch denselben Ablauf
        // zu schicken ist keine Arbeit, die jemand tun sollte.
        var statement = ZipStatementReader.IsArchive(fileName)
            ? await new ZipStatementReader(parser).ReadAsync(content, fileName, ct)
            : await ReadSingleAsync(content, fileName, ct);

        return await PrepareAsync(statement, documentId, ct);
    }

    /// <summary>
    /// Aus einem gelesenen Auszug wird ein Stapel mit Vorschau.
    /// </summary>
    /// <remarks>
    /// Eine Stelle für alle Herkünfte — hochgeladene Datei, abgelegter Beleg, Bankabruf. Der
    /// Stapel liegt im Arbeitsspeicher und nicht beim Aufrufer: Käme er zurückgereicht,
    /// entschiede dieser über Beträge und Referenzen, und die Duplikatprüfung liefe gegen
    /// Daten, die sie selbst nicht gelesen hat.
    /// </remarks>
    private async Task<ImportPreviewDto> PrepareAsync(
        ParsedStatement statement, int? documentId, CancellationToken ct)
    {
        var batch = new Batch(
            Id: Guid.NewGuid(),
            FileName: statement.FileName,
            Format: statement.Format,
            BankName: statement.BankName ?? "unbekannt",
            Iban: statement.Iban,
            StatementBalance: statement.ClosingBalance,
            StatementBalanceDate: statement.ClosingBalanceDate,
            Separator: null,
            Records: statement.Records,
            SourceCount: statement.SourceCount,
            DocumentId: documentId);

        cache.Set(KeyOf(batch.Id), batch, new MemoryCacheEntryOptions
        {
            SlidingExpiration = ImportPreviewCache.Lifetime,
            Size = batch.Records.Count,
        });

        return await BuildAsync(batch, ct);
    }

    /// <summary>
    /// Liest einen <b>bereits abgelegten</b> Auszug und legt die Vorschau bereit.
    /// </summary>
    /// <remarks>
    /// <para>Der Weg für alles, was der Ordnerdienst eingeliefert hat. Er legt ab und hört vor
    /// der Buchung auf — ein Dienst, dem niemand zusieht, bucht nichts. Ohne diese Stelle bliebe
    /// es dabei: die Datei läge richtig einsortiert da, und ihre Sätze kämen nie im Konto an.</para>
    /// <para>Gelesen wird die abgelegte Datei und nicht ein aufbewahrter Entwurf. Die Vorschau
    /// liegt im Arbeitsspeicher und läuft ab; die Datei liegt seit der Einlieferung und ändert
    /// sich nicht.</para>
    /// </remarks>
    public async Task<ImportPreviewDto> ReadFiledAsync(int documentId, CancellationToken ct = default)
    {
        var dokument = await db.Documents.AsNoTracking().FirstOrDefaultAsync(d => d.Id == documentId, ct)
                       ?? throw new RuleViolationException("Diesen Beleg gibt es nicht.");

        if (paths.Resolve(dokument.RelativePath) is not { } absolut || !File.Exists(absolut))
        {
            throw new RuleViolationException(
                $"Die abgelegte Datei fehlt: {dokument.RelativePath}. Ohne sie lässt sich nichts lesen.");
        }

        await using var datei = File.OpenRead(absolut);
        return await ReadCoreAsync(datei, dokument.FileName, dokument.Id, ct);
    }

    private async Task<ParsedStatement> ReadSingleAsync(
        Stream content, string fileName, CancellationToken ct)
    {
        if (!parser.CanRead(fileName))
        {
            throw new StatementFormatException(
                $"„{fileName}“ sieht nicht nach einem camt-Auszug aus — erwartet wird eine "
                + "XML-Datei oder ein ZIP-Archiv mit mehreren davon.");
        }

        return await parser.ParseAsync(content, fileName, ct);
    }

    /// <summary>Die eingebaute Beispielvorlage — für den Leerzustand und zum Ausprobieren.</summary>
    public Task<ImportPreviewDto> GetPreviewAsync(CancellationToken ct = default)
        => BuildAsync(DemoBatch(), ct);

    /// <summary>Ob im Haushalt noch keine einzige Buchung steht.</summary>
    private async Task<bool> LedgerIsEmptyAsync(CancellationToken ct)
        => !await db.Transactions.AnyAsync(ct);

    /// <summary>
    /// Ob diese Übernahme die eingebaute Vorlage in einen Haushalt trüge, der schon bucht.
    /// </summary>
    /// <remarks>
    /// <para>Die Vorlage ist zum Ausprobieren da, solange nichts gebucht ist. Ihre Vorschau-Id
    /// ist fest und damit bekannt; dass die Oberfläche den Schalter ausblendet, ist deshalb
    /// kein Riegel, sondern nur das Ausbleiben eines Angebots.</para>
    /// <para>Die Auskunft steht hier, der Riegel am Endpunkt. <see cref="CommitAsync"/> selbst
    /// sperrt nichts: Es ist der Weg, auf dem das Testgerüst den Import durchspielt, und eine
    /// Sperre dort nähme ihm das zweite Einlesen desselben Auszugs — die Probe auf die
    /// Duplikaterkennung.</para>
    /// </remarks>
    public async Task<bool> ExampleIntoRealBooksAsync(
        Guid previewId, CancellationToken ct = default)
        => previewId == DemoImportBatch.PreviewId && !await LedgerIsEmptyAsync(ct);

    /// <summary>
    /// Übernimmt die <b>gewählten</b> Sätze in einer Transaktion — entweder liegen danach alle im
    /// Bestand oder keiner.
    /// </summary>
    /// <remarks>
    /// Fehlerhafte Sätze lassen sich nicht zuschalten: aus einem unlesbaren Betrag wird keine
    /// Buchung, egal wie oft jemand darauf tippt. Alles andere folgt der Auswahl.
    /// </remarks>
    public async Task<ImportCommitResultDto> CommitAsync(
        ImportCommitRequest request, CancellationToken ct = default)
    {
        var batch = Recall(request.PreviewId)
                    ?? throw new RuleViolationException(
                        "Diese Vorschau gibt es nicht mehr. Bitte die Datei noch einmal einlesen.");

        var account = await db.Accounts.FirstOrDefaultAsync(a => a.Id == request.AccountId, ct)
                      ?? throw new RuleViolationException("Unbekanntes Zielkonto.");

        var rows = await ClassifyAsync(batch, ct);
        var chosen = request.Indexes.ToHashSet();

        // Was der Nutzer im Import gewählt hat, hat Vorrang vor jeder Regel.
        var byPayee = request.Choices
            .GroupBy(c => Categorization.Normalize(c.Payee))
            .ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);

        // Was der Nutzer je Satz anders entschieden hat als die Vorgabe.
        var overrides = request.KeepOverrides.ToDictionary(o => o.Index, o => o.Keep);

        // Zwischen Vorschau und Übernahme kann eine Kategorie gelöscht worden sein — ein
        // begonnener Import überdauert ja den Weg in die Kategorienverwaltung. Ungeprüft bräche
        // die Übernahme erst am Fremdschlüssel ab, mit einer Meldung, die niemandem sagt, was
        // zu tun ist. Der Filter des Haushalts gilt hier mit: eine fremde Kategorie ist
        // genauso unbekannt wie eine gelöschte.
        var gewaehlt = request.Choices.Select(c => c.CategoryId).Distinct().ToList();
        var bekannt = await db.Categories
            .Where(c => gewaehlt.Contains(c.Id))
            .CountAsync(ct);

        if (bekannt < gewaehlt.Count)
        {
            throw new RuleViolationException(
                "Eine gewählte Kategorie gibt es nicht mehr. "
                + "Bitte die betroffenen Empfänger noch einmal zuordnen.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var learned = await LearnAsync(request.Choices, ct);

        var imported = 0;
        var forced = 0;
        var withoutCategory = 0;

        foreach (var row in rows)
        {
            if (!chosen.Contains(row.Index) || row.State == ImportRowState.Error)
            {
                continue;
            }

            var record = batch.Records[row.Index];
            var categoryId = byPayee.TryGetValue(Categorization.Normalize(record.Payee), out var choice)
                ? choice.CategoryId
                : row.SuggestedCategoryId;

            var keep = overrides.TryGetValue(row.Index, out var eigene) ? eigene : request.Keep;
            var details = record.Details;

            db.Transactions.Add(new Transaction
            {
                BookingDate = record.BookingDate!.Value,
                Payee = record.Payee,
                Kind = record.Amount!.Value >= 0 ? TransactionKind.Income : TransactionKind.Expense,
                Amount = record.Amount.Value,
                AccountId = account.Id,
                CategoryId = categoryId,

                // Die Referenz ist das Duplikatkriterium. Wer sie abwählt, behält nur den
                // Notnagel aus Tag, Betrag und Empfänger.
                ImportReference = keep.Reference ? record.Reference : null,
                CreatedAt = clock.Now,

                // Was der Auszug nicht liefert, bleibt null — genau wie das, was der Nutzer
                // nicht behalten wollte. Die Anzeige unterscheidet beides an anderer Stelle.
                ValueDate = details?.ValueDate,
                Currency = details?.Currency,
                BookingText = details?.BookingText,
                BankTransactionCode = details?.BankTransactionCode,
                ProprietaryCode = details?.ProprietaryCode,
                StatementId = details?.StatementId,
                Purpose = keep.Purpose ? details?.Purpose : null,
                CounterpartyIban = keep.Counterparty ? details?.CounterpartyIban : null,
                CounterpartyBic = keep.Counterparty ? details?.CounterpartyBic : null,
            });

            imported++;
            if (categoryId is null)
            {
                withoutCategory++;
            }

            if (row.State is ImportRowState.Duplicate or ImportRowState.Existing)
            {
                forced++;
            }
        }

        await db.SaveChangesAsync(ct);

        // Und der Beleg, aus dem die Sätze kamen — falls es einen gibt.
        var erledigt = await SettleDocumentAsync(batch, rows, chosen, account, ct);

        await tx.CommitAsync(ct);

        // Nach der Übernahme ist die Vorschau verbraucht — ein zweiter Klick soll nicht dieselben
        // Sätze noch einmal buchen.
        cache.Remove(KeyOf(batch.Id));

        return new ImportCommitResultDto
        {
            ImportedCount = imported,
            ForcedDuplicates = forced,
            WithoutCategory = withoutCategory,
            LearnedRuleIds = [.. learned],
            DocumentFiled = erledigt,
        };
    }

    /// <summary>
    /// Schließt den abgelegten Auszug ab: verknüpft ihn mit dem Konto und räumt ihn aus dem
    /// Scaneingang, wenn von seinen Sätzen nichts mehr offen ist.
    /// </summary>
    /// <remarks>
    /// <para>Übernommen ist mehr als abgelegt — dieselbe Regel wie bei der Vermögensübersicht.
    /// Wartet der Auszug nach der Buchung weiter im Eingang, behauptet er „wartet auf Prüfung“
    /// über eine Datei, deren Sätze im Konto stehen. Genau daran ist der Weg beim ersten Test
    /// hängengeblieben: lesen ging, herauskommen nicht.</para>
    /// <para>Über das Feld und nicht über <see cref="ScanInboxService.FileAsync"/>: dessen
    /// Schwelle ist Dokumenttyp <em>und</em> Verknüpfung, und für einen Kontoauszug gibt es
    /// keinen Dokumenttyp — seine Einordnung ist das Konto.</para>
    /// <para>Das Konto kommt aus der Wahl des Nutzers in der Vorschau und nicht aus der IBAN der
    /// Datei. Dorthin wurde gebucht; ein Beleg, der an einem anderen Konto hinge als seine eigenen
    /// Buchungen, wäre eine zweite Wahrheit über dieselbe Sache.</para>
    /// <para><b>Offen</b> heißt: ein Satz, den die Vorschau als neu geführt hat und den niemand
    /// angehakt hat. Was schon gebucht war, was als Treffer gegen den Bestand dastand und was
    /// unlesbar ist, hat der Nutzer gesehen — daran ist nichts mehr zu tun. Ein übergangener
    /// neuer Satz dagegen steht in keinem Konto, und dann ist der Auszug nicht fertig.</para>
    /// </remarks>
    private async Task<bool> SettleDocumentAsync(
        Batch batch, List<ImportRowDto> rows, HashSet<int> chosen, Account account,
        CancellationToken ct)
    {
        // Zwischen Vorschau und Übernahme kann der Beleg gelöscht worden sein. Ungeprüft bräche
        // die Verknüpfung am Fremdschlüssel ab — und zwar nach der Buchung.
        if (batch.DocumentId is not { } belegId
            || !await db.Documents.AnyAsync(d => d.Id == belegId, ct))
        {
            return false;
        }

        if (!await db.DocumentLinks.AnyAsync(
                l => l.DocumentId == belegId
                     && l.TargetType == LinkTargetType.Account
                     && l.TargetId == account.Id, ct))
        {
            db.DocumentLinks.Add(new DocumentLink
            {
                DocumentId = belegId,
                TargetType = LinkTargetType.Account,
                TargetId = account.Id,
                CreatedAt = clock.Now,
            });
        }

        var offen = rows.Count(r => r.State == ImportRowState.New && !chosen.Contains(r.Index));

        var eingang = await db.ScanInbox.FirstOrDefaultAsync(
            x => x.DocumentId == belegId && x.FiledAt == null, ct);

        var erledigt = eingang is not null && offen == 0;

        if (erledigt)
        {
            eingang!.FiledAt = clock.Now;
        }

        await db.SaveChangesAsync(ct);
        return erledigt;
    }

    /// <summary>
    /// Legt die Regeln an, die der Nutzer sich merken lassen wollte.
    /// </summary>
    /// <remarks>
    /// Erst hier, nicht schon in der Vorschau: wer den Import verwirft, soll keine Regel
    /// hinterlassen haben. Ein durchgeführter Import macht sie dauerhaft.
    ///
    /// Eine bestehende Regel wird überschrieben statt verdoppelt — zwei Regeln auf dasselbe
    /// Muster wären ein Widerspruch, den niemand auflösen kann.
    /// </remarks>
    private async Task<List<int>> LearnAsync(
        IReadOnlyList<ImportCategoryChoice> choices, CancellationToken ct)
    {
        var wanted = choices.Where(c => c.RememberRule).ToList();
        if (wanted.Count == 0)
        {
            return [];
        }

        var existing = await db.CategorizationRules.ToListAsync(ct);
        var learned = new List<int>();

        foreach (var choice in wanted)
        {
            var pattern = Categorization.RulePatternFor(choice.Payee);
            var normalized = Categorization.Normalize(pattern);

            var rule = existing.FirstOrDefault(r =>
                Categorization.Normalize(r.PayeePattern) == normalized);

            if (rule is null)
            {
                rule = new CategorizationRule
                {
                    PayeePattern = pattern,
                    CategoryId = choice.CategoryId,
                    LearnedAt = clock.Now,
                };

                db.CategorizationRules.Add(rule);
                existing.Add(rule);
            }
            else
            {
                rule.CategoryId = choice.CategoryId;
                rule.LearnedAt = clock.Now;
            }

            learned.Add(rule.Id);
        }

        // Die Ids der neuen Regeln stehen erst nach dem Speichern fest.
        await db.SaveChangesAsync(ct);

        return [.. wanted
            .Select(c => Categorization.Normalize(Categorization.RulePatternFor(c.Payee)))
            .Distinct(StringComparer.Ordinal)
            .Select(n => existing.First(r => Categorization.Normalize(r.PayeePattern) == n).Id)];
    }

    public Task<int> GetProfileCountAsync(CancellationToken ct = default)
        => db.ImportProfiles.CountAsync(ct);

    public async Task<string> GetProfileFormatsAsync(CancellationToken ct = default)
    {
        var formats = await db.ImportProfiles.AsNoTracking()
            .Select(p => p.Format)
            .Distinct()
            .OrderBy(f => f)
            .ToListAsync(ct);

        // „CAMT.053“ und „CSV“ stehen in der Einstellungszeile „Importprofile“ als „CAMT & CSV“.
        return string.Join(" & ", formats.Select(f => f.Split('.')[0]));
    }

    private static Batch DemoBatch() => new(
        Id: DemoImportBatch.PreviewId,
        FileName: DemoImportBatch.FileName,
        Format: DemoImportBatch.Format,
        BankName: DemoImportBatch.BankName,
        Iban: null,
        StatementBalance: null,
        StatementBalanceDate: null,
        Separator: null,
        Records: DemoImportBatch.Records);

    /// <summary>
    /// Der Schlüssel trägt den Haushalt.
    /// </summary>
    /// <remarks>
    /// Damit kann eine fremde Vorschau-Id nichts erreichen: sie zeigt schlicht auf einen anderen
    /// Schlüssel. Eine Prüfung, die man vergessen kann, gibt es dadurch gar nicht erst.
    /// </remarks>
    private string KeyOf(Guid id)
        => string.Create(CultureInfo.InvariantCulture, $"import:{current.HouseholdId}:{id}");

    private Batch? Recall(Guid id)
    {
        if (id == DemoImportBatch.PreviewId)
        {
            return DemoBatch();
        }

        return cache.TryGetValue(KeyOf(id), out Batch? batch) ? batch : null;
    }

    private async Task<ImportPreviewDto> BuildAsync(Batch batch, CancellationToken ct)
    {
        var rows = await ClassifyAsync(batch, ct);

        var accounts = await db.Accounts.AsNoTracking()
            .OrderBy(a => a.Name)
            .Select(a => new ImportAccountDto { Id = a.Id, Name = a.Name, Iban = a.Iban })
            .ToListAsync(ct);

        var dated = rows.Where(r => r.BookingDate is not null).Select(r => r.BookingDate!.Value).ToList();

        return new ImportPreviewDto
        {
            Id = batch.Id,
            FileName = batch.FileName,
            SourceFileCount = batch.SourceCount,
            BankName = batch.BankName,
            Format = batch.Format,
            ProfileName = await ProfileNameAsync(batch, ct),
            From = dated.Count == 0 ? null : dated.Min(),
            To = dated.Count == 0 ? null : dated.Max(),

            // Der Saldo aus der Datei, wenn sie einen nennt — sonst die Summe der Sätze. Ein
            // gerechneter Saldo ist nicht derselbe Wert und darf sich nicht als einer ausgeben.
            StatementBalance = batch.StatementBalance
                               ?? (rows.Any(r => r.Amount is not null)
                                   ? rows.Where(r => r.Amount is not null).Sum(r => r.Amount!.Value)
                                   : null),

            // Nur wenn die Datei wirklich einen Saldo nannte. Der Ersatzwert eine Zeile höher
            // ist die Summe der Sätze — als festgestellter Kontostand wäre er eine Erfindung,
            // und ein Stichtag daneben machte sie glaubwürdig.
            StatementBalanceDate = batch.StatementBalance is null
                ? null
                : batch.StatementBalanceDate,
            Separator = batch.Separator,
            Accounts = accounts,
            SuggestedAccountId = Suggest(batch, accounts)?.Id,
            RecordCount = rows.Count,
            NewCount = rows.Count(r => r.State == ImportRowState.New),
            ExistingCount = rows.Count(r => r.State == ImportRowState.Existing),
            DuplicateCount = rows.Count(r => r.State == ImportRowState.Duplicate),
            ErrorCount = rows.Count(r => r.State == ImportRowState.Error),
            DuplicateCriterion = Criterion,
            Rows = rows,
            LastImport = await LastImportAsync(ct),
            LedgerIsEmpty = await LedgerIsEmptyAsync(ct),
        };
    }

    /// <summary>
    /// Das Konto, auf das der Auszug zeigt — zuerst über die IBAN, dann über den Namen der Bank.
    /// </summary>
    /// <remarks>
    /// Die IBAN steht in den Stammdaten mit Leerzeichen und in der Datei ohne. Ohne Normalisierung
    /// träfe der Vergleich nie zu, und die App schlüge stumm das falsche Konto vor.
    /// </remarks>
    private static ImportAccountDto? Suggest(Batch batch, List<ImportAccountDto> accounts)
    {
        if (Compact(batch.Iban) is { Length: > 0 } iban)
        {
            var match = accounts.FirstOrDefault(a =>
                string.Equals(Compact(a.Iban), iban, StringComparison.OrdinalIgnoreCase));

            if (match is not null)
            {
                return match;
            }
        }

        return accounts.FirstOrDefault(a => a.Name == DemoImportBatch.AccountName
                                            && batch.Id == DemoImportBatch.PreviewId)
               ?? accounts.FirstOrDefault(a =>
                   batch.BankName.Length > 0
                   && a.Name.Contains(FirstWord(batch.BankName), StringComparison.OrdinalIgnoreCase));
    }

    private static string? Compact(string? iban)
        => iban is null ? null : new string([.. iban.Where(c => !char.IsWhiteSpace(c))]);

    /// <summary>„Sparkasse Heidelberg“ soll auf das Konto „Sparkasse Giro“ treffen.</summary>
    private static string FirstWord(string text)
    {
        var space = text.IndexOf(' ', StringComparison.Ordinal);
        return space < 0 ? text : text[..space];
    }

    private async Task<string> ProfileNameAsync(Batch batch, CancellationToken ct)
    {
        if (batch.BankName is not { Length: > 0 } bank)
        {
            return "ohne Profil";
        }

        var word = FirstWord(bank);
        var profile = await db.ImportProfiles.AsNoTracking()
            .FirstOrDefaultAsync(p => p.BankName == word, ct);

        return profile?.Name ?? "ohne Profil";
    }

    /// <summary>
    /// Die Regel, die auf einen Empfänger greift.
    /// </summary>
    /// <remarks>
    /// Die längste zuerst: greifen „Amazon“ und „Amazon Prime“, ist die genauere gemeint. Ohne
    /// diese Ordnung entschiede die Reihenfolge in der Tabelle, und dieselbe Buchung landete je
    /// nach Anlagezeitpunkt woanders.
    /// </remarks>
    private static CategorizationRule? MatchRule(string payee, List<CategorizationRule> rules)
        => rules
            .Where(r => Categorization.Matches(payee, r.PayeePattern))
            .OrderByDescending(r => Categorization.Normalize(r.PayeePattern).Length)
            .FirstOrDefault();

    /// <summary>
    /// Der letzte tatsächlich erfolgte Import, abgeleitet aus den Buchungen mit Importreferenz.
    /// </summary>
    /// <remarks>
    /// Abgeleitet statt gespeichert: eine eigene Importhistorie wäre eine zweite Wahrheit über
    /// dasselbe Ereignis, und sie liefe der Wirklichkeit hinterher, sobald jemand eine der
    /// importierten Buchungen löscht.
    /// </remarks>
    private async Task<ImportHistoryDto?> LastImportAsync(CancellationToken ct)
    {
        var last = await db.Transactions.AsNoTracking()
            .Include(t => t.Account)
            .Where(t => t.ImportReference != null && t.ImportReference.StartsWith("CAMT"))
            .OrderByDescending(t => t.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (last is null)
        {
            return null;
        }

        var day = last.CreatedAt.Date;
        var count = await db.Transactions.CountAsync(
            t => t.ImportReference != null && t.CreatedAt.Date == day, ct);

        return new ImportHistoryDto
        {
            FileName = DemoImportBatch.FileName,
            ImportedOn = DateOnly.FromDateTime(last.CreatedAt),
            AccountName = last.Account?.Name ?? "—",
            RecordCount = count,
        };
    }

    private async Task<List<ImportRowDto>> ClassifyAsync(Batch batch, CancellationToken ct)
    {
        var knownReferences = (await db.Transactions.AsNoTracking()
                .Where(t => t.ImportReference != null)
                .Select(t => t.ImportReference!)
                .ToListAsync(ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var knownBookings = (await db.Transactions.AsNoTracking()
                .Select(t => new { t.BookingDate, t.Payee, t.Amount })
                .ToListAsync(ct))
            .Select(t => BookingKey(t.BookingDate, t.Payee, t.Amount))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var rules = await db.CategorizationRules.AsNoTracking()
            .Include(r => r.Category)
            .ToListAsync(ct);

        return
        [
            .. batch.Records.Select((record, index) =>
            {
                var match = MatchRule(record.Payee, rules);
                var state = record switch
                {
                    { Problem: not null } => ImportRowState.Error,
                    { BookingDate: null } or { Amount: null } => ImportRowState.Error,
                    _ when knownReferences.Contains(record.Reference) => ImportRowState.Existing,
                    _ when knownBookings.Contains(
                        BookingKey(record.BookingDate.Value, record.Payee, record.Amount.Value))
                        => ImportRowState.Duplicate,
                    _ => ImportRowState.New,
                };

                return new ImportRowDto
                {
                    Index = index,
                    BookingDate = record.BookingDate,
                    Payee = record.Payee,
                    Amount = record.Amount,
                    State = state,
                    Reference = record.Reference,
                    Details = Map(record.Details),
                    Problem = state != ImportRowState.Error
                        ? null
                        : record.Problem
                          ?? (record.BookingDate is null ? "Datum nicht lesbar" : "Betrag nicht lesbar"),
                    SuggestedCategoryId = state == ImportRowState.Error ? null : match?.CategoryId,
                    CategoryName = state == ImportRowState.Error ? null : match?.Category?.Name,
                    RuleId = state == ImportRowState.Error ? null : match?.Id,

                    // Neue Sätze angehakt, Treffer abgewählt — ein Vorschlag, keine Entscheidung.
                    PreSelected = state == ImportRowState.New,
                };
            }),
        ];
    }

    /// <summary>Die gelesenen Auszugsfelder in den Vertrag übersetzt.</summary>
    private static StatementDetailsDto? Map(StatementDetails? details)
        => details is null
            ? null
            : new StatementDetailsDto
            {
                ValueDate = details.ValueDate,
                Currency = details.Currency,
                CounterpartyIban = details.CounterpartyIban,
                CounterpartyBic = details.CounterpartyBic,
                Purpose = details.Purpose,
                BookingText = details.BookingText,
                BankTransactionCode = details.BankTransactionCode,
                ProprietaryCode = details.ProprietaryCode,
                StatementId = details.StatementId,
            };

    /// <summary>
    /// Schlüssel für die Duplikatprüfung.
    /// </summary>
    /// <remarks>
    /// Der Betrag wird fest auf zwei Nachkommastellen formatiert. <c>decimal</c> merkt sich seine
    /// Skala: <c>-92.30m</c> aus einem Literal und derselbe Wert aus der Datenbank
    /// (<c>-9230 / 100m</c>) sind zwar gleich, ergeben als Text aber „-92.30“ und „-92.3“.
    /// </remarks>
    private static string BookingKey(DateOnly date, string payee, decimal amount)
        => string.Create(
            CultureInfo.InvariantCulture,
            $"{date:yyyy-MM-dd}|{payee.Trim()}|{amount:0.00}");
}
