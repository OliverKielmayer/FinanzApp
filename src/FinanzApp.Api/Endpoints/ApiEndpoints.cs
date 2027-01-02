using FinanzApp.Api.Application;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;

namespace FinanzApp.Api.Endpoints;

/// <summary>
/// Die HTTP-Oberfläche der Anwendung. Die Endpunkte enthalten keine Fachlogik — sie nehmen
/// Parameter entgegen, rufen einen Application-Service und geben dessen Ergebnis zurück.
/// </summary>
/// <remarks>
/// Die ganze Gruppe verlangt eine Anmeldung; welchen Haushalt eine Anfrage sieht, entscheidet
/// nicht der Aufrufer, sondern der Mandantenfilter im <c>DbContext</c>. Schreibende Endpunkte
/// verlangen zusätzlich <see cref="AuthPolicies.Write"/>.
/// </remarks>
public static class ApiEndpoints
{
    /// <summary>Wie viele Buchungen ein Abruf hoechstens traegt.</summary>
    /// <remarks>
    /// Nicht geschaetzt, sondern gegen einen echten Bestand gerechnet: Zwei Girokonten
    /// eines Haushalts tragen in wenigen Jahren mehr Buchungen, als die alte Grenze
    /// zuliess — sie lag unter dem vorhandenen Bestand, und die Maske konnte die
    /// aelteren Buchungen damit gar nicht mehr erreichen. Diese hier traegt ein
    /// Vielfaches davon.
    ///
    /// Wer sie neu beurteilt, misst die Haeufigkeit je Buchungsart gegen den Bestand und
    /// schaetzt sie nicht: Ausgaben und Eingaenge liegen fast eine Zehnerpotenz
    /// auseinander, und eine zu enge Grenze reisst lautlos.
    ///
    /// Sie ist eine Schranke gegen Unfug, keine Seitenlaenge: Die Maske holt in Schueben
    /// von hundert und kommt hier nur an, wenn jemand sehr oft nachlegt.
    /// </remarks>
    private const int MostTransactions = 5000;

    public static void MapApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").WithTags("FinanzApp").RequireAuthorization();

        // Das Protokoll der Rechteaenderungen. Nur der Inhaber — und der Abfragefilter sagt
        // dasselbe noch einmal, damit kein anderer Weg daran vorbeifuehrt.
        api.MapGet("/audit", async (AuditService service, int? menge, CancellationToken ct) =>
            Results.Ok(await service.GetAsync(menge, ct)))
            .RequireAuthorization(AuthPolicies.ManageUsers);

        // ── Der Freigabeschirm ────────────────────────────────────────────────────────────
        //
        // Acht Arten von Sachen, eine Bedienung. Lesen darf jeder Angemeldete: Der
        // Abfragefilter hat laengst entschieden, was er zu sehen bekommt, und dieselbe
        // Entscheidung traegt den Schirm. Aendern verlangt Schreibrecht am Endpunkt — und am
        // Ende des Weges verlangt der Waechter im Speichern Verwalten an der einzelnen Sache.
        api.MapGet("/freigaben", async (FreigabeService service, CancellationToken ct)
            => Results.Ok(await service.GetAsync(ct)));

        // Fuer wen die Sache grundsaetzlich offensteht.
        api.MapPut("/freigaben/{art}/{id:int}/sichtbarkeit", async (
            Ressourcenart art, int id, FreigabestufeRequest request, FreigabeService service,
            CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.SetSharingAsync(art, id, request.Sharing, ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        // Wem sie gehoert — mit null: niemandem mehr.
        api.MapPut("/freigaben/{art}/{id:int}/eigentuemer", async (
            Ressourcenart art, int id, EigentuemerRequest request, FreigabeService service,
            CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.SetOwnerAsync(art, id, request.UserId, ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        // Wer namentlich heran darf, und wie weit. Mit Level = null: heraus aus der Liste.
        api.MapPut("/freigaben/{art}/{id:int}/benannt", async (
            Ressourcenart art, int id, BenannteFreigabeRequest request, FreigabeService service,
            CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(
                    await service.SetShareAsync(art, id, request.UserId, request.Level, ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        api.MapGet("/dashboard", async (DashboardService service, CancellationToken ct)
            => Results.Ok(await service.GetAsync(ct)));

        api.MapGet("/accounts", async (AccountService service, CancellationToken ct)
            => Results.Ok(await service.GetAccountsAsync(ct)));

        // Was dem Abruf eines Kontos noch fehlt — ohne abzurufen und ohne PIN. Damit die
        // Oberfläche den Schalter gar nicht erst anbietet, wo er nur in eine Fehlermeldung
        // führte.
        api.MapGet("/accounts/{id:int}/bankzugang", async (
                int id, BankAccessService service, CancellationToken ct)
            => Results.Ok(await service.ProblemsAsync(id, ct)));

        // ── Kontrollpunkte ────────────────────────────────────────────────────────────────
        //
        // Der Abgleich zwischen dem, was die Anwendung rechnet, und dem, was auf dem Konto
        // steht. Bewusst ein eigener Schritt und nicht die Nebenwirkung eines Abrufs: Eine
        // Zahl zum Saldo zu erheben verschiebt alles, was die Anwendung künftig über dieses
        // Konto sagt.

        api.MapGet("/accounts/{id:int}/kontrollpunkte", async (
                int id, BalanceCheckpointService service, CancellationToken ct)
            => Results.Ok(await service.ListAsync(id, ct)));

        // Schreiben, und zwar an jedem Konto — auch an einem ohne Bankzugang. Das ist der
        // Punkt: Wo nichts abzurufen ist, bleibt die Tastatur, und sie ist kein zweitklassiger
        // Weg.
        api.MapPost("/accounts/{id:int}/kontrollpunkte", async (
            int id, BalanceCheckpointRequest request, BalanceCheckpointService service,
            CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.AddAsync(id, request, ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        api.MapDelete("/accounts/{id:int}/kontrollpunkte/{checkpointId:int}", async (
            int id, int checkpointId, BalanceCheckpointService service,
            CancellationToken ct) =>
        {
            try
            {
                await service.RemoveAsync(id, checkpointId, ct);
                return Results.NoContent();
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        // Die Umsätze holen. Die PIN steht im Rumpf, aus demselben Grund wie beim Saldo.
        //
        // Hier reicht Lesen nicht: Der Abruf legt eine Vorschau an, und aus ihr wird gebucht.
        // Gebucht wird zwar erst im Übernahmeschritt, aber wer die Vorschau anlegen darf,
        // bestimmt, was dort zur Übernahme steht.
        api.MapPost("/accounts/{id:int}/umsaetze", async (
            int id, StatementFetchRequest request, BankStatementService service,
            CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(
                    await service.FetchAsync(id, request.Pin, request.From, request.To, ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
            catch (StatementFormatException ex)
            {
                // Die Bank hat geantwortet, nur nicht so, wie ihr Format es verlangt. Das ist
                // kein Fehler des Aufrufers und keiner der Verbindung.
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status502BadGateway);
            }
            catch (BankAccessException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status502BadGateway);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        // Die Gemeinschaftskonten mit Soll und Eingang. Fertig gerechnet: der Schirm stellt
        // gegenüber, er rechnet nicht.
        api.MapGet("/accounts/gemeinschaft", async (
                ParticipationService service, IClock clock, CancellationToken ct)
            => Results.Ok(await service.JointAccountsAsync(clock.Today, ct)));

        api.MapGet("/transactions", async (
                string? search, int? account, int? category, TransactionKind? kind, bool? offen,
                int? skip, int? take, int? objekt, TransactionService service, CancellationToken ct)
            => Results.Ok(await service.GetPageAsync(
                search, account, category, kind, offen ?? false,
                skip ?? 0, Math.Clamp(take ?? 100, 1, MostTransactions), objekt, ct)));

        api.MapDelete("/transactions/{id:int}", async (
                int id, TransactionService service, CancellationToken ct)
            => await service.DeleteAsync([id], ct) > 0 ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(AuthPolicies.Write);

        api.MapPost("/transactions/batch-delete", async (
                BatchAssignRequest request, TransactionService service, CancellationToken ct)
            => Results.Ok(await service.DeleteAsync(request.TransactionIds, ct)))
            .RequireAuthorization(AuthPolicies.Write);

        api.MapPost("/transactions/batch-category", async (
            BatchAssignRequest request, TransactionService service, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.AssignCategoryBatchAsync(request, ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        api.MapPatch("/transactions/{id:int}/category", async (
            int id, AssignCategoryRequest request, TransactionService service, CancellationToken ct) =>
        {
            try
            {
                var updated = await service.AssignCategoryAsync(id, request, ct);
                return updated is null ? Results.NotFound() : Results.Ok(updated);
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        // Die eigene Notiz an einer Buchung. Leerer Text nimmt sie weg; einen eigenen
        // Loeschweg gibt es dafuer nicht.
        api.MapPatch("/transactions/{id:int}/note", async (
            int id, SetTransactionNoteRequest request, TransactionService service,
            CancellationToken ct) =>
        {
            try
            {
                var geaendert = await service.SetNoteAsync(id, request, ct);

                return geaendert is null ? Results.NotFound() : Results.Ok(geaendert);
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        api.MapGet("/categories", async (
                CategoryDirection? direction, CatalogService service, CancellationToken ct)
            => Results.Ok(await service.GetCategoriesAsync(direction, ct)));

        // Kategorien sind Daten, keine Konstante im Code: sie speisen die Chips bei Erfassung,
        // Kategorie-Sheet, Import und Budgetanlage.
        // Die Freigabe eines Kontos aendern. Wer nicht Eigentuemer ist, wird abgewiesen -
        // der Filter im DbContext schuetzt das Lesen, diese Pruefung das Schreiben.
        api.MapPut("/accounts/{id:int}/sharing", async (
            int id, AccountSharingRequest request, AccountService service, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.SetSharingAsync(id, request.Sharing, request.UserIds, ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        // Wie weit ein namentlich Berechtigter darf. Getrennt vom Endpunkt darüber: Jener
        // sagt, wer herankommt, dieser, wie weit.
        api.MapPut("/accounts/{id:int}/sharing/{userId:int}", async (
            int id, int userId, ShareLevelRequest request, AccountService service,
            CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.SetShareLevelAsync(id, userId, request.Level, ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        // Ob ein Konto ein Gemeinschaftskonto ist. Eigener Endpunkt und nicht Teil der
        // Freigabe: Das eine sagt, wer herankommt, das andere, wie das Konto gefuehrt wird.
        // Bis zum 08.12.2026 war beides derselbe Wert - und darum hat ein Klick auf die
        // Freigabe Einzahlungssollbetraege geloescht (Entwurf 7.3).
        api.MapPut("/accounts/{id:int}/gemeinschaft", async (
            int id, JointAccountRequest request, AccountService service,
            CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.SetJointAccountAsync(id, request.IsJointAccount, ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        // Das Einzahlungssoll einer Person. Den Weg gab es bis zum 08.12.2026 nicht: Die
        // Anzeige stand vollstaendig da, gesetzt wurde der Wert nur in den Beispieldaten.
        api.MapPut("/accounts/{id:int}/beitrag/{userId:int}", async (
            int id, int userId, ContributionRequest request, AccountService service,
            CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.SetContributionAsync(
                    id, userId, request.MonthlyTarget, request.DueDay, ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        // Administration: der Pflegescreen gehört hinter dieselbe Schranke wie die
        // Benutzerverwaltung. Lesen darf jeder — die Typen stehen ohnehin an jedem Dokument.
        api.MapGet("/document-types", async (DocumentTypeService service, CancellationToken ct)
            => Results.Ok(await service.GetAsync(ct)));

        api.MapPost("/document-types", async (
            DocumentTypeNameRequest request, DocumentTypeService service, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.CreateAsync(request, ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.ManageUsers);

        api.MapPatch("/document-types/{id:int}", async (
            int id, DocumentTypeNameRequest request, DocumentTypeService service,
            CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.RenameAsync(id, request.Name, ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.ManageUsers);

        // Eigener Weg und nicht derselbe wie das Umbenennen: Der Name-Vertrag trägt einen
        // vorbelegten Bereich, und ein Umbenennen, das ihn mitschickt, schöbe den Typ
        // stillschweigend nach „Sonstiges“.
        api.MapPatch("/document-types/{id:int}/area", async (
            int id, DocumentTypeAreaRequest request, DocumentTypeService service,
            CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(
                    await service.MoveAsync(id, request.Area, request.MoveDocuments, ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.ManageUsers);

        api.MapDelete("/document-types/{id:int}", async (
            int id, DocumentTypeService service, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.DeleteAsync(id, ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status404NotFound);
            }
        }).RequireAuthorization(AuthPolicies.ManageUsers);

        api.MapGet("/categories/usage", async (
                CategoryDirection direction, CatalogService service, CancellationToken ct)
            => Results.Ok(await service.GetUsageAsync(direction, ct)));

        api.MapPost("/categories", async (
            CategoryNameRequest request, CatalogService service, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.CreateAsync(request.Name, request.Direction, ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        // Anlegen oder finden — der Import braucht beides in einem Schritt.
        api.MapPost("/categories/ensure", async (
            CategoryNameRequest request, CatalogService service, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.EnsureAsync(request.Name, request.Direction, ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        api.MapPatch("/categories/{id:int}", async (
            int id, CategoryNameRequest request, CatalogService service, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.RenameAsync(id, request.Name, ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        // Die steuerliche Einordnung. Ohne sie bleiben Handwerkerleistungen und
        // Werbungskosten im Steuerjahr leer, und niemand kann sagen warum.
        api.MapPatch("/categories/{id:int}/tax", async (
            int id, CategoryTaxRequest request, CatalogService service, CancellationToken ct) =>
        {
            try
            {
                return await service.SetTaxCategoryAsync(id, request.TaxCategory, ct)
                    ? Results.NoContent()
                    : Results.NotFound();
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        // Objektbezogen oder Lebenshaltung. Ohne die Trennung wäre jede €/m²-Zahl falsch,
        // weil Lebensmittel vom selben Konto abgehen wie der Strom für das Haus.
        api.MapPatch("/categories/{id:int}/objekt", async (
            int id, CategoryPropertyRequest request, CatalogService service, CancellationToken ct) =>
        {
            try
            {
                return await service.SetPropertyRelatedAsync(id, request.PropertyRelated, ct)
                    ? Results.NoContent()
                    : Results.NotFound();
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        // Wessen Beitrag Zuflüsse dieser Kategorie sind. Steht die Person an der Kategorie,
        // tragen die Kategorieregeln sie an jede künftige Buchung weiter — statt sie Monat
        // für Monat an jeder einzelnen Buchung nachzutragen.
        api.MapPatch("/categories/{id:int}/beitrag", async (
            int id, CategoryContributorRequest request, CatalogService service,
            CancellationToken ct) =>
        {
            try
            {
                return await service.SetContributorAsync(id, request.ContributorUserId, ct)
                    ? Results.NoContent()
                    : Results.NotFound();
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        api.MapDelete("/categories/{id:int}", async (
            int id, CatalogService service, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.DeleteAsync(id, ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        api.MapDelete("/rules/{id:int}", async (int id, CatalogService service, CancellationToken ct)
                => await service.DeleteRuleAsync(id, ct) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(AuthPolicies.Write);

        api.MapGet("/rules", async (CatalogService service, CancellationToken ct)
            => Results.Ok(await service.GetRulesAsync(ct)));

        api.MapGet("/budgets", async (PeriodScope? period, BudgetService service, CancellationToken ct)
            => Results.Ok(await service.GetOverviewAsync(period ?? PeriodScope.Month, ct)));

        // Als POST, weil die Ausschlussliste beliebig lang wird — in einer Abfragezeichenkette
        // waere sie irgendwann abgeschnitten, und ein Bericht rechnete stillschweigend anders,
        // als die Oberflaeche zeigt.
        api.MapPost("/reports/cost-trend", async (
                CostTrendRequest request, ReportService service, CancellationToken ct)
            => Results.Ok(await service.GetCostTrendAsync(request, ct)));

        api.MapPost("/reports/fixed-costs", async (
                FixedCostsRequest request, ReportService service, CancellationToken ct)
            => Results.Ok(await service.GetFixedCostsAsync(request, ct)));

        // Haushaltskonto: wer bringt was ein, wofür geht es ab. Als POST wie die beiden
        // darüber — der Bericht nimmt Konto, Zeitraum und Vergleich entgegen.
        api.MapPost("/reports/haushaltskonto", async (
                JointReportRequest request, ReportService service, CancellationToken ct)
            => Results.Ok(await service.GetJointReportAsync(request, ct)));

        // Vorsorge: Zuwachs gegen Beitrag. Ohne Argumente - der Bericht nimmt je Vertrag die
        // beiden jüngsten Stände, und die stehen je Vertrag woanders.
        api.MapGet("/reports/pension-growth", async (
                PensionGrowthService service, CancellationToken ct)
            => Results.Ok(await service.GetAsync(ct)));

        // Ohne Depot im Bestand gibt es nichts zu berichten — 404 statt einer Hülle aus Nullen.
        api.MapGet("/reports/portfolio-gain", async (
            int? depot, ReportService service, CancellationToken ct) =>
        {
            var gewinn = await service.GetPortfolioGainAsync(depot, ct);
            return gewinn is null ? Results.NotFound() : Results.Ok(gewinn);
        });

        // Kalenderjahr statt Berichtsrahmen: Eigenanteile und Beiträge zählen jahresweise.
        api.MapGet("/reports/health-balance", async (
                int? jahr, bool? alle, HealthBalanceService service, CancellationToken ct)
            => Results.Ok(await service.GetAsync(jahr, alle == true, ct)));

        // ── Kurse ─────────────────────────────────────────────────────────────────────
        //
        // Abgerufen wird nur hier und nach Zeitplan, nie beim Seitenaufruf: die Quelle ist
        // inoffiziell, und ein Abruf je Betrachter wäre der schnellste Weg zur Sperre.
        api.MapGet("/quotes/band", async (QuoteService service, CancellationToken ct)
            => Results.Ok(await service.GetBandAsync(ct)));

        api.MapGet("/quotes/{isin}", async (
                string isin, QuoteRange? zeitraum, decimal? einstand,
                QuoteService service, CancellationToken ct)
            => Results.Ok(await service.GetSeriesAsync(
                isin, zeitraum ?? QuoteRange.Year, einstand, ct)));

        api.MapPost("/quotes/refresh", async (QuoteService service, CancellationToken ct)
                => Results.Ok(await service.RefreshAsync(manual: true, ct)))
            .RequireAuthorization(AuthPolicies.Write);

        // Kandidaten mit Belegbezug, keine Steuerberechnung — der Bericht sagt das auch selbst.
        api.MapGet("/reports/tax-year", async (
                int? jahr, TaxYearService service, CancellationToken ct)
            => Results.Ok(await service.GetAsync(jahr, ct)));

        // Was mit dem Jahr geschah: abgegeben, beschieden, was heraussprang. Unter demselben
        // Pfad wie der Bericht, weil es dasselbe Jahr ist - und PUT statt POST, weil es je
        // Jahr genau eine Akte gibt und ein zweiter Aufruf dieselbe aendert.
        api.MapPut("/reports/tax-year/{jahr:int}/akte", async (
            int jahr, SaveTaxYearRequest request,
            TaxYearService service, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.SaveFileAsync(jahr, request, ct));
            }
            catch (ArgumentException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        // Aus einer fehlenden Unterlage einen Vorgang. 404, wenn die Position im gerechneten
        // Bericht nicht (mehr) als fehlend steht - der Beleg kann inzwischen haengen.
        api.MapPost("/reports/tax-year/beleg-anfordern", async (
            SaveTaxDocumentTaskRequest request, TaxYearService service,
            TaskService vorgaenge, CancellationToken ct) =>
        {
            try
            {
                return await service.AddDocumentTaskAsync(request, vorgaenge, ct) is { } vorgang
                    ? Results.Ok(vorgang)
                    : Results.NotFound();
            }
            catch (ArgumentException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        // Ohne Objekt im Bestand gibt es nichts zu berichten — 404 statt einer Hülle aus Nullen.
        api.MapGet("/reports/objekt", async (
            int? objekt, ReportService service, CancellationToken ct) =>
        {
            var bericht = await service.GetPropertyReportAsync(objekt, ct);
            return bericht is null ? Results.NotFound() : Results.Ok(bericht);
        });

        api.MapGet("/reports/data-quality", async (ReportService service, CancellationToken ct)
            => Results.Ok(await service.GetDataQualityAsync(ct)));

        api.MapGet("/reports/views", async (ReportService service, CancellationToken ct)
            => Results.Ok(await service.GetViewsAsync(ct)));

        api.MapPost("/reports/views", async (
            SaveReportViewRequest request, ReportService service, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.SaveViewAsync(request, ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        });

        api.MapDelete("/reports/views/{id:int}", async (
                int id, ReportService service, CancellationToken ct)
            => await service.DeleteViewAsync(id, ct) ? Results.NoContent() : Results.NotFound());

        // Ein Aggregat statt sieben Abrufe, die der Client zusammenlegt.
        api.MapGet("/holdings", async (
                HoldingClass? klasse, HoldingsService service, CancellationToken ct)
            => Results.Ok(await service.GetAsync(klasse, ct)));

        api.MapGet("/portfolio", async (PortfolioService service, CancellationToken ct) =>
        {
            var portfolio = await service.GetAsync(ct);
            return portfolio is null ? Results.NotFound() : Results.Ok(portfolio);
        });

        api.MapGet("/portfolio/{depotId:int}/trades", async (
                int depotId, int? jahr, DepotTradeService service, CancellationToken ct)
            => Results.Ok(await service.GetAsync(depotId, jahr, ct)));

        // Der Import liegt bewusst nicht am Ende der Liste, sondern im Kopf des Reiters: bei
        // 26 Ausführungen wäre er noch zu finden, bei 800 nicht mehr.
        api.MapPost("/portfolio/{depotId:int}/trades", async (
            int depotId, IFormFile file, DepotTradeService service, CancellationToken ct) =>
        {
            if (file.Length == 0)
            {
                return Results.Problem(
                    "Die Datei ist leer.", statusCode: StatusCodes.Status400BadRequest);
            }

            if (file.Length > OrderCsvParser.MaxBytes)
            {
                return Results.Problem(
                    "Die Datei ist groesser als 4 MB.", statusCode: StatusCodes.Status400BadRequest);
            }

            await using var content = file.OpenReadStream();

            try
            {
                return Results.Ok(await service.ImportAsync(depotId, content, file.FileName, ct));
            }
            catch (Exception ex) when (ex is StatementFormatException or RuleViolationException)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write).DisableAntiforgery();

        api.MapGet("/portfolio/{depotId:int}/statements", async (
                int depotId, DepotStatementService service, CancellationToken ct)
            => Results.Ok(await service.GetAsync(depotId, ct)));

        api.MapPost("/portfolio/{depotId:int}/statements", async (
            int depotId, CreateDepotStatementRequest request, DepotStatementService service,
            CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.CreateAsync(depotId, request, ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        api.MapDelete("/portfolio/statements/{id:int}", async (
                int id, DepotStatementService service, CancellationToken ct)
            => await service.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(AuthPolicies.Write);

        // Muss vor der Id-Route stehen, damit „primary“ nicht als Id gelesen wird.
        api.MapGet("/loans/primary", async (int? months, LoanService service, CancellationToken ct) =>
        {
            var id = await service.GetPrimaryLoanIdAsync(ct);
            if (id is null)
            {
                return Results.NotFound();
            }

            var loan = await service.GetAsync(
                id.Value, Math.Clamp(months ?? LoanService.DefaultScheduleMonths, 1, 480), ct);
            return loan is null ? Results.NotFound() : Results.Ok(loan);
        });

        api.MapGet("/loans/{id:int}", async (int id, int? months, LoanService service, CancellationToken ct) =>
        {
            var loan = await service.GetAsync(id, Math.Clamp(months ?? LoanService.DefaultScheduleMonths, 1, 480), ct);
            return loan is null ? Results.NotFound() : Results.Ok(loan);
        });

        api.MapGet("/import/preview", async (ImportService service, CancellationToken ct)
            => Results.Ok(await service.GetPreviewAsync(ct)));

        // Eine hochgeladene Auszugsdatei. DisableAntiforgery wie bei den uebrigen Uploads:
        // der Schutz gegen fremde Formulare liegt am Anmelde-Cookie mit SameSite=Strict.
        api.MapPost("/import/read", async (
            IFormFile file, ImportService service, CancellationToken ct) =>
        {
            if (file.Length == 0)
            {
                return Results.Problem(
                    "Die Datei ist leer.", statusCode: StatusCodes.Status400BadRequest);
            }

            if (file.Length > CamtStatementParser.MaxBytes)
            {
                return Results.Problem(
                    "Die Datei ist groesser als 20 MB.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            await using var content = file.OpenReadStream();
            try
            {
                return Results.Ok(await service.ReadAsync(content, file.FileName, ct));
            }
            catch (StatementFormatException ex)
            {
                // Der Grund steht in der Meldung und gehoert dem Benutzer — er hat die
                // Datei ausgesucht und kann eine andere nehmen.
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write).DisableAntiforgery();

        // Derselbe Weg für eine Datei, die schon in der Ablage liegt — der Ordnerdienst hat
        // sie eingeliefert, gelesen wird sie erst jetzt, wenn ein Mensch hinsieht.
        api.MapPost("/import/read/{documentId:int}", async (
            int documentId, ImportService service, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await service.ReadFiledAsync(documentId, ct));
            }
            catch (Exception ex) when (ex is RuleViolationException or StatementFormatException)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        api.MapPost("/import/commit", async (
            ImportCommitRequest request, ImportService service, CancellationToken ct) =>
        {
            // Der Riegel steht hier und nicht im Dienst: Der Dienst führt dem Testgerüst
            // denselben Import zweimal hintereinander vor, und das muss er können.
            if (await service.ExampleIntoRealBooksAsync(request.PreviewId, ct))
            {
                return Results.Problem(
                    "Der Beispielauszug lässt sich nicht übernehmen: Seine Sätze sind erfunden, "
                    + "und in diesem Haushalt stehen schon Buchungen.",
                    statusCode: StatusCodes.Status400BadRequest);
            }

            try
            {
                return Results.Ok(await service.CommitAsync(request, ct));
            }
            catch (RuleViolationException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireAuthorization(AuthPolicies.Write);

        api.MapGet("/overview", async (OverviewService service, CancellationToken ct)
            => Results.Ok(await service.GetAsync(ct)));
    }
}
