using System.Globalization;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using FinanzApp.Shared.Formatting;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Application;

/// <summary>
/// Die Anlege-Flows aller Objekttypen — ein Dienst, eine Feldliste je Typ.
/// </summary>
/// <remarks>
/// <para>Der Handoff verlangt „ein gemeinsamer Formularscreen, gesteuert über eine Feldliste je
/// Objekttyp“. Genau so ist es gebaut: <see cref="GetFormAsync"/> beschreibt das Formular,
/// <see cref="CreateAsync"/> prüft gegen <em>dieselbe</em> Beschreibung. Damit kann die Meldung
/// das fehlende Feld bei dem Namen nennen, den der Benutzer gesehen hat, und ein neues Feld
/// wird an einer Stelle ergänzt statt an zweien.</para>
/// <para>Jeder Flow schreibt wirklich: ein neues Konto steht danach in der Kontoliste und ist in
/// der Vertragsanlage wählbar, ein neues Budget verändert Plan und Verbleibend. Deshalb gibt es
/// hier keine Attrappen.</para>
/// </remarks>
public sealed class CreateFormService(
    FinanzAppDbContext db,
    IClock clock,
    DocumentService documents,
    ObjectLabelService labels,
    IPolicyDocumentAnalyzer analyzer)
{
    /// <summary>
    /// Beschreibt das Formular eines Typs, samt der Auswahlwerte aus dem Bestand. Mit
    /// <paramref name="id"/> wird daraus das Bearbeiten-Formular: dieselben Felder, vorbefüllt,
    /// andere Beschriftungen — und der Löschabschnitt.
    /// </summary>
    /// <param name="fromDocumentId">
    /// Ein Beleg, aus dem vorbefüllt wird. Der Weg vom Prüfplatz: Der Lieferschein liegt daneben,
    /// und was darauf steht, muss niemand abtippen. Gilt nur beim Anlegen — wer ein bestehendes
    /// Objekt bearbeitet, will seine Angaben sehen und nicht die eines Belegs.
    /// </param>
    /// <param name="fromTransactionId">
    /// Eine Kontobuchung, aus der vorbefüllt wird. Der Weg aus dem Alltag: Eine Bestellung
    /// fällt meist erst auf, wenn die Abbuchung im Konto steht — und dann steht alles schon
    /// da, was die Anschaffung braucht. Gilt wie der Beleg nur beim Anlegen.
    /// </param>
    public async Task<CreateFormDto?> GetFormAsync(
        CreateObjectType type, int? id = null, int? fromDocumentId = null,
        int? fromTransactionId = null, CancellationToken ct = default)
    {
        var form = await BuildFormAsync(type, ct);
        if (form is null || id is not { } editing)
        {
            if (form is not null && fromTransactionId is { } buchung)
            {
                return form with
                {
                    Fields = await AusBuchungAsync(type, buchung, form.Fields, ct),
                };
            }

            return form is not null && fromDocumentId is { } beleg
                ? form with { Fields = await VorbefuellenAsync(type, beleg, form.Fields, ct) }
                : form;
        }

        var values = await ReadValuesAsync(type, editing, ct);
        if (values is null)
        {
            return null;
        }

        var impact = await DeleteImpactAsync(type, editing, ct);

        return form with
        {
            Kicker = "Bearbeiten",
            Title = form.Title.Replace(" anlegen", " bearbeiten"),
            SubmitLabel = "Änderungen speichern",
            Hint = EditHint(type),
            EditingId = editing,
            Values = values,
            DeleteImpact = impact,

            // Ein gepflegter Name wird beim Bearbeiten nicht neu zusammengesetzt — sonst würde
            // aus „Risikoleben“ beim bloßen Öffnen und Speichern „Risikoleben Musterstädter“.
            // Deshalb gibt es die Bezeichnung hier als echtes Feld.
            Fields = NameField(type) is { } name ? [name, .. form.Fields] : form.Fields,
        };
    }

    /// <summary>
    /// Setzt die Angaben einer Kontobuchung als Vorgabewerte in die Felder.
    /// </summary>
    /// <remarks>
    /// <para><b>Nur was in der Buchung steht.</b> Betrag, Tag und Zahlungsempfänger — mehr
    /// weiß sie nicht. Der Name der Anschaffung ist derselbe Empfänger: Was gekauft wurde,
    /// sagt kein Kontoauszug, und „Amazon“ als Name ist ehrlicher als ein geratener
    /// Gegenstand. Wer es besser weiß, überschreibt ihn im Feld.</para>
    /// <para><b>Nur bei Abgängen.</b> Eine Gutschrift ist keine Anschaffung, und der Betrag
    /// geht ohne Vorzeichen ins Feld: Der Kaufpreis ist eine positive Zahl, auch wenn die
    /// Buchung negativ ist.</para>
    /// <para>Der Verweis auf die Buchung reist <em>nicht</em> im Formular mit, sondern als
    /// eigener Parameter bis zum Anlegen — denselben Weg geht der Beleg. Als Feld wäre es
    /// eine Kennziffer, die niemand von Hand einträgt und jeder überschreiben könnte.</para>
    /// </remarks>
    private async Task<IReadOnlyList<CreateFieldDto>> AusBuchungAsync(
        CreateObjectType type, int transactionId, IReadOnlyList<CreateFieldDto> felder,
        CancellationToken ct)
    {
        if (type != CreateObjectType.Purchase)
        {
            return felder;
        }

        var buchung = await db.Transactions.AsNoTracking()
            .Where(t => t.Id == transactionId && t.Amount < 0m)
            .Select(t => new { t.Id, t.Amount, t.BookingDate, t.Payee })
            .FirstOrDefaultAsync(ct);

        if (buchung is null)
        {
            return felder;
        }

        var vorschlaege = new Dictionary<string, string?>
        {
            ["name"] = buchung.Payee,
            ["vendor"] = buchung.Payee,
            ["purchase"] = Iso(buchung.BookingDate),
            ["price"] = Money(Math.Abs(buchung.Amount)),
        };

        return
        [
            .. felder.Select(f => vorschlaege.TryGetValue(f.Key, out var wert)
                ? f with { DefaultValue = wert }
                : f),
        ];
    }

    /// <summary>
    /// Setzt die Vorschläge eines Belegs als Vorgabewerte in die Felder.
    /// </summary>
    /// <remarks>
    /// <para>Gelesen wird der gespeicherte Text des Belegs und nicht die Datei: Er steht seit der
    /// Einlieferung am Dokument, und dort ist er auch schon einmal durch die Texterkennung
    /// gegangen. Ein zweites Lesen kostete Sekunden und brächte dasselbe.</para>
    /// <para>Der Vorschlag überschreibt eine vorhandene Vorgabe. Die ist allgemein — das
    /// heutige Datum etwa —, der Beleg ist dieser eine Fall.</para>
    /// </remarks>
    private async Task<IReadOnlyList<CreateFieldDto>> VorbefuellenAsync(
        CreateObjectType type, int documentId, IReadOnlyList<CreateFieldDto> felder,
        CancellationToken ct)
    {
        var beleg = await db.Documents.AsNoTracking()
            .Where(d => d.Id == documentId)
            .Select(d => new { d.ContentText, d.DueDate, d.ActionLine })
            .FirstOrDefaultAsync(ct);

        if (beleg is null)
        {
            return felder;
        }

        var vorschlaege = beleg.ContentText is { Length: > 0 } text
            ? new Dictionary<string, string>(
                BillFormProposals.For(type, BillTextReader.Read(text)), StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);

        // Die Frist, die am Beleg schon steht.
        //
        // Der Grund: Zwei Leser sehen dasselbe Blatt an. Der eine sucht die Fälligkeit an einer
        // Beschriftung („zahlbar bis“, „Zahlungsziel“) — eine Rechnung, die sie in einen Satz
        // packt („Wir bitten um Überweisung des Gesamtbetrages bis …“), trägt keine davon.
        // Der andere ist die Fundzeile des Belegs; sie steht am Dokument, aus ihr entsteht der
        // Vorgang mit seinem Termin, und sie kannte den Tag längst. Das Formular las nur den
        // ersten — und ließ das Feld leer, während die Antwort zwei Zentimeter daneben auf
        // demselben Schirm stand.
        //
        // <b>Nur eine abgelesene Frist, keine gerechnete.</b> Eine aus „innerhalb von 14 Tagen“
        // hochgerechnete Frist steht so nicht auf dem Papier; an ihr mäße sich danach, ob ein
        // Posten überfällig ist. Diese Unterscheidung beantwortet
        // <see cref="ActionEvidence.StatesDate"/> aus der Fundzeile selbst.
        //
        // Der gelesene Betrag gewinnt, wo es ihn gibt: Er stammt aus der Zeile mit der
        // Beschriftung und ist die genauere Quelle.
        if (!vorschlaege.ContainsKey("due")
            && beleg.DueDate is { } frist
            && ActionEvidence.StatesDate(beleg.ActionLine))
        {
            vorschlaege["due"] = frist.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        return vorschlaege.Count == 0
            ? felder
            : [.. felder.Select(f => vorschlaege.TryGetValue(f.Key, out var wert)
                ? f with { DefaultValue = wert }
                : f)];
    }

    private async Task<CreateFormDto?> BuildFormAsync(CreateObjectType type, CancellationToken ct)
        => type switch
        {
            CreateObjectType.Account => await AccountFormAsync(ct),
            CreateObjectType.Depot => await DepotFormAsync(ct),
            CreateObjectType.Pension => await PensionFormAsync(ct),
            CreateObjectType.Protection => await ProtectionFormAsync(ct),
            CreateObjectType.Property => await PropertyFormAsync(ct),
            CreateObjectType.Contract => await ContractFormAsync(ct),
            CreateObjectType.Budget => await BudgetFormAsync(ct),
            CreateObjectType.Vehicle => await VehicleFormAsync(ct),
            CreateObjectType.Purchase => await PurchaseFormAsync(ct),
            CreateObjectType.Invoice => InvoiceForm(),
            CreateObjectType.Employment => EmploymentForm(),
            CreateObjectType.Loan => await LoanFormAsync(ct),
            _ => null,
        };

    /// <param name="fromDocumentId">
    /// Der Beleg, aus dem vorbefüllt wurde. Was aus ihm entsteht, hängt sich gleich an ihn —
    /// siehe <see cref="MitZielAsync"/>.
    /// </param>
    /// <param name="fromTransactionId">
    /// Die Kontobuchung, aus der vorbefüllt wurde. Sie wird an der Anschaffung vermerkt —
    /// wer sie vor sich hatte, <em>weiß</em>, welche Zahlung es war, und das soll nicht
    /// hinterher wieder erraten werden müssen.
    /// </param>
    public async Task<CreateResultDto> CreateAsync(
        CreateObjectType type, IReadOnlyDictionary<string, string?> values,
        int? fromDocumentId = null, int? fromTransactionId = null,
        CancellationToken ct = default)
    {
        var form = await BuildFormAsync(type, ct);
        if (form is null)
        {
            return Fail(null, "Diesen Objekttyp gibt es noch nicht.");
        }

        // Erst die Pflichtfelder, und zwar in der Reihenfolge des Formulars — so springt die
        // Meldung nicht zwischen den Feldern hin und her.
        foreach (var field in form.Fields.Where(f => f.Required))
        {
            if (string.IsNullOrWhiteSpace(Value(values, field.Key)))
            {
                return Fail(field.Key, $"{field.Label} fehlt");
            }
        }

        var ergebnis = type switch
        {
            CreateObjectType.Account => await CreateAccountAsync(values, ct),
            CreateObjectType.Depot => await CreateDepotAsync(values, ct),
            CreateObjectType.Pension => await CreatePolicyAsync(values, capitalForming: true, ct),
            CreateObjectType.Protection => await CreatePolicyAsync(values, capitalForming: false, ct),
            CreateObjectType.Property => await CreatePropertyAsync(values, ct),
            CreateObjectType.Contract => await CreateContractAsync(values, ct),
            CreateObjectType.Budget => await CreateBudgetAsync(values, ct),
            CreateObjectType.Vehicle => await CreateVehicleAsync(values, ct),
            CreateObjectType.Purchase => await CreatePurchaseAsync(values, fromTransactionId, ct),
            CreateObjectType.Invoice => await CreateInvoiceAsync(values, ct),
            CreateObjectType.Employment => await CreateEmploymentAsync(values, ct),
            CreateObjectType.Loan => await CreateLoanAsync(values, ct),
            _ => Fail(null, "Diesen Objekttyp gibt es noch nicht."),
        };

        return await MitZielAsync(type, ergebnis, fromDocumentId, ct);
    }

    /// <summary>
    /// Trägt am Ergebnis nach, was gerade entstanden ist: Zielart und Name — und hängt den
    /// Beleg daran, aus dem es entstanden ist.
    /// </summary>
    /// <remarks>
    /// <para>Hier und nicht in den zehn Anlegemethoden. Die geben alle über dieselbe kleine
    /// Hilfe zurück, die den Namen nicht kennt; ihn durch zehn Methoden zu fädeln hieße,
    /// zehnmal dasselbe vergessen zu können.</para>
    /// <para><b>Die Verknüpfung hier und nicht in der Oberfläche.</b> Ein zweiter Aufruf von
    /// dort könnte scheitern, und zurück bliebe ein Posten, dem niemand ansieht, aus welchem
    /// Schreiben er stammt — während der Beleg weiter aussieht, als hinge er an nichts.</para>
    /// </remarks>
    private async Task<CreateResultDto> MitZielAsync(
        CreateObjectType type, CreateResultDto ergebnis, int? fromDocumentId, CancellationToken ct)
    {
        if (ergebnis is not { Ok: true, Id: { } id } || Zielart(type) is not { } ziel)
        {
            return ergebnis;
        }

        if (fromDocumentId is { } beleg)
        {
            await documents.LinkAsync(beleg, ziel, id, ct);
        }

        return ergebnis with
        {
            LinkTarget = ziel,
            Label = await labels.ResolveAsync(ziel, id, ct),
        };
    }

    /// <summary>
    /// Welche Verknüpfungsart ein Anlegeweg hervorbringt.
    /// </summary>
    /// <remarks>
    /// <c>null</c> für Wege, an die sich nichts hängen lässt: Ein Budget ist eine Vorgabe und
    /// kein Gegenstand, an dem ein Beleg hinge.
    /// </remarks>
    private static LinkTargetType? Zielart(CreateObjectType type) => type switch
    {
        CreateObjectType.Account => LinkTargetType.Account,
        CreateObjectType.Depot => LinkTargetType.Portfolio,
        CreateObjectType.Pension or CreateObjectType.Protection => LinkTargetType.Policy,
        CreateObjectType.Property => LinkTargetType.Property,
        CreateObjectType.Contract => LinkTargetType.Contract,
        CreateObjectType.Vehicle => LinkTargetType.Vehicle,
        CreateObjectType.Purchase => LinkTargetType.Purchase,
        CreateObjectType.Invoice => LinkTargetType.Invoice,
        CreateObjectType.Employment => LinkTargetType.EmploymentContract,
        CreateObjectType.Loan => LinkTargetType.Loan,
        _ => null,
    };

    // ── Bearbeiten und Löschen ──────────────────────────────────────────────

    /// <summary>
    /// Ändert ein vorhandenes Objekt. Geprüft wird gegen dieselbe Feldliste wie beim Anlegen —
    /// bis auf die Bezeichnung, die es nur hier gibt.
    /// </summary>
    public async Task<CreateResultDto> UpdateAsync(
        CreateObjectType type, int id, IReadOnlyDictionary<string, string?> values,
        CancellationToken ct = default)
    {
        var form = await GetFormAsync(type, id, null, null, ct);
        if (form is null)
        {
            return Fail(null, "Diesen Datensatz gibt es nicht (mehr).");
        }

        foreach (var field in form.Fields.Where(f => f.Required))
        {
            if (string.IsNullOrWhiteSpace(Value(values, field.Key)))
            {
                return Fail(field.Key, $"{field.Label} fehlt");
            }
        }

        return type switch
        {
            CreateObjectType.Account => await UpdateAccountAsync(id, values, ct),
            CreateObjectType.Depot => await UpdateDepotAsync(id, values, ct),
            CreateObjectType.Pension => await UpdatePolicyAsync(id, values, capitalForming: true, ct),
            CreateObjectType.Protection => await UpdatePolicyAsync(id, values, capitalForming: false, ct),
            CreateObjectType.Property => await UpdatePropertyAsync(id, values, ct),
            CreateObjectType.Contract => await UpdateContractAsync(id, values, ct),
            CreateObjectType.Budget => await UpdateBudgetAsync(id, values, ct),
            CreateObjectType.Vehicle => await UpdateVehicleAsync(id, values, ct),
            CreateObjectType.Purchase => await UpdatePurchaseAsync(id, values, ct),
            CreateObjectType.Invoice => await UpdateInvoiceAsync(id, values, ct),
            CreateObjectType.Employment => await UpdateEmploymentAsync(id, values, ct),
            CreateObjectType.Loan => await UpdateLoanAsync(id, values, ct),
            _ => Fail(null, "Diesen Objekttyp gibt es noch nicht."),
        };
    }

    /// <summary>Löscht ein Objekt und räumt auf, was daran hängt.</summary>
    public async Task<DeleteResultDto> DeleteAsync(
        CreateObjectType type, int id, CancellationToken ct = default)
        => type switch
        {
            CreateObjectType.Account => await DeleteAccountAsync(id, ct),
            CreateObjectType.Depot => await DeleteSimpleAsync(db.Depots, id, "Depot gelöscht", "/depot", ct),
            CreateObjectType.Pension => await DeleteSimpleAsync(db.Policies, id, "Vertrag gelöscht", "/vorsorge", ct),
            CreateObjectType.Protection => await DeleteSimpleAsync(db.Policies, id, "Vertrag gelöscht", "/absicherung", ct),
            CreateObjectType.Property => await DeleteSimpleAsync(db.Properties, id, "Immobilie gelöscht", "/wohnen", ct),
            CreateObjectType.Contract => await DeleteSimpleAsync(db.Contracts, id, "Vertrag gelöscht", "/wohnen", ct),
            CreateObjectType.Budget => await DeleteSimpleAsync(db.Budgets, id, "Budget gelöscht", "/budgets", ct),
            CreateObjectType.Vehicle => await DeleteSimpleAsync(db.Vehicles, id, "Fahrzeug gelöscht", "/fahrzeuge", ct),
            CreateObjectType.Purchase => await DeleteSimpleAsync(
                db.Purchases, id, "Anschaffung gelöscht", "/anschaffungen", ct),
            CreateObjectType.Invoice => await DeleteSimpleAsync(
                db.Invoices, id, "Offener Posten gelöscht", "/vorgaenge", ct),
            CreateObjectType.Employment => await DeleteSimpleAsync(
                db.Employments, id, "Arbeitsverhältnis gelöscht", "/arbeit", ct),

            // Die Verknüpfung einer Immobilie wird dabei auf null gesetzt, nicht die Immobilie
            // gelöscht: das Fremdschlüsselverhalten steht auf SetNull.
            CreateObjectType.Loan => await DeleteSimpleAsync(db.Loans, id, "Darlehen gelöscht", "/darlehen", ct),

            _ => new DeleteResultDto { Ok = false, Message = "Diesen Objekttyp gibt es nicht." },
        };

    private async Task<DeleteResultDto> DeleteSimpleAsync<T>(
        DbSet<T> set, int id, string message, string route, CancellationToken ct)
        where T : class
    {
        var entity = await set.FindAsync([id], ct);
        if (entity is null)
        {
            return new DeleteResultDto { Ok = false, Message = "Der Datensatz ist bereits fort." };
        }

        set.Remove(entity);
        await db.SaveChangesAsync(ct);
        return new DeleteResultDto { Ok = true, Message = message, Route = route };
    }

    private const string OrphanAccountName = "Ohne Konto";

    /// <summary>
    /// Ein Konto zu löschen darf keine Buchungen mitnehmen — sie sind Tatsachen, das Konto war
    /// nur ihre Schublade. Sie werden deshalb auf „Ohne Konto“ umgeschrieben.
    /// </summary>
    private async Task<DeleteResultDto> DeleteAccountAsync(int id, CancellationToken ct)
    {
        var account = await db.Accounts.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (account is null)
        {
            return new DeleteResultDto { Ok = false, Message = "Das Konto ist bereits fort." };
        }

        var affected = await db.Transactions.CountAsync(t => t.AccountId == id, ct);
        if (affected > 0)
        {
            var orphan = await db.Accounts.FirstOrDefaultAsync(a => a.Name == OrphanAccountName, ct);
            if (orphan is null)
            {
                orphan = new Account
                {
                    Name = OrphanAccountName,
                    ShortName = OrphanAccountName,
                    BankName = "—",
                    Kind = AccountKind.Checking,
                    BalanceAsOf = clock.Today,
                };

                db.Accounts.Add(orphan);
                await db.SaveChangesAsync(ct);
            }

            foreach (var row in await db.Transactions.Where(t => t.AccountId == id).ToListAsync(ct))
            {
                row.AccountId = orphan.Id;
            }
        }

        db.Accounts.Remove(account);
        await db.SaveChangesAsync(ct);

        return new DeleteResultDto
        {
            Ok = true,
            Route = "/konten",
            Message = affected == 0
                ? "Konto gelöscht"
                : $"Konto gelöscht · {Plural(affected)} auf „{OrphanAccountName}“ gesetzt",
        };
    }

    /// <summary>
    /// Die Bezeichnung gibt es nur im Bearbeiten-Formular. Beim Anlegen wird sie abgeleitet, beim
    /// Bearbeiten nie wieder — sonst überschriebe ein bloßes Öffnen und Speichern einen
    /// gepflegten Namen: aus „Risikoleben“ würde „Risikoleben Musterstädter“.
    /// </summary>
    private static CreateFieldDto? NameField(CreateObjectType type) => type switch
    {
        // Nur wo die Bezeichnung beim Anlegen abgeleitet wurde. Immobilie, Fahrzeug und Vertrag
        // tragen sie ohnehin als eigenes Feld; ein Budget heißt wie seine Kategorie, ein
        // eigener Name wäre dort eine zweite Wahrheit.
        CreateObjectType.Account or CreateObjectType.Depot
            or CreateObjectType.Pension or CreateObjectType.Protection
            => Text("displayName", "Bezeichnung", required: true),
        _ => null,
    };

    /// <summary>Der Einleitungstext sagt im Bearbeiten-Modus, was die Änderung bewirkt.</summary>
    private static string EditHint(CreateObjectType type) => type switch
    {
        CreateObjectType.Account => "Ein neuer Startsaldo gilt ab seinem Stichtag; Buchungen davor bleiben unberührt.",
        CreateObjectType.Depot => "Der angegebene Wert zählt nur, solange keine Positionen erfasst sind.",
        CreateObjectType.Pension => "Ein neuer Wert mit Stichtag ersetzt den bisherigen im Vermögen.",
        CreateObjectType.Protection => "Beitrag und Frist gelten ab sofort; gebuchte Beiträge bleiben, wie sie sind.",
        CreateObjectType.Property => "Das verknüpfte Darlehen bleibt unverändert.",
        CreateObjectType.Contract => "Erfasste Rechnungen bleiben erhalten.",
        CreateObjectType.Budget => "Die bisher verbrauchte Summe bleibt erhalten.",
        CreateObjectType.Vehicle => "Die verknüpfte Versicherung bleibt unverändert unter Absicherung.",
        CreateObjectType.Employment => "Ein neues Gehalt gilt ab sofort; erfasste Abrechnungen bleiben, wie sie sind.",
        CreateObjectType.Loan => "Restschuld, Zins und Rate gelten ab sofort; der Tilgungsplan rechnet von hier an neu.",
        _ => "Änderungen gelten ab sofort.",
    };

    /// <summary>
    /// Was das Löschen nach sich zieht — mit <b>gezählten</b> Bezügen, nicht mit behaupteten.
    /// Ein Satz wie „Sind noch Buchungen verknüpft?“ ohne nachzusehen klingt nach Sorgfalt und
    /// ist keine.
    /// </summary>
    private async Task<DeleteImpactDto?> DeleteImpactAsync(
        CreateObjectType type, int id, CancellationToken ct)
    {
        switch (type)
        {
            case CreateObjectType.Account:
            {
                var bookings = await db.Transactions.CountAsync(t => t.AccountId == id, ct);
                return Impact("Konto löschen", bookings == 0
                    ? "An diesem Konto hängt keine Buchung."
                    : $"{Plural(bookings)} hängen an diesem Konto — sie bleiben erhalten und werden auf "
                      + $"„{OrphanAccountName}“ gesetzt.");
            }

            case CreateObjectType.Depot:
            {
                var positions = await db.PortfolioPositions.CountAsync(x => x.DepotId == id, ct);
                return Impact("Depot löschen",
                    "Das Depot verschwindet aus dem Vermögen"
                    + (positions == 0 ? string.Empty : $" samt seinen {positions} Positionen")
                    + ". Buchungen auf dem Verrechnungskonto bleiben unberührt.");
            }

            case CreateObjectType.Pension:
                return Impact("Vertrag löschen",
                    "Sein Wert zählt nicht mehr ins Vermögen. Statusberichte bleiben in den Dokumenten.");

            case CreateObjectType.Protection:
            {
                var vehicles = await db.Vehicles.CountAsync(v => v.PolicyId == id, ct);
                return Impact("Vertrag löschen",
                    "Vertrag und Frist entfallen, gebuchte Beiträge bleiben."
                    + (vehicles == 0
                        ? string.Empty
                        : $" {vehicles} {(vehicles == 1 ? "Fahrzeug verliert" : "Fahrzeuge verlieren")} die Verknüpfung."));
            }

            case CreateObjectType.Property:
            {
                var contracts = await db.Contracts.CountAsync(c => c.PropertyId == id, ct);
                var hasLoan = await db.Properties.AnyAsync(x => x.Id == id && x.LoanId != null, ct);

                // Die Anschaffungen bleiben — sie sind Tatsachen, das Objekt war nur ihre
                // Schublade. Nur ihre Investitionssumme hat danach kein Zuhause mehr.
                var anschaffungen = await db.Purchases.CountAsync(p => p.PropertyId == id, ct);

                return Impact("Immobilie löschen",
                    "Das Objekt entfällt."
                    + (hasLoan ? " Das verknüpfte Darlehen bleibt und steht weiter unter Darlehen." : string.Empty)
                    + (contracts == 0
                        ? string.Empty
                        : $" {contracts} {(contracts == 1 ? "Vertrag verliert" : "Verträge verlieren")} die Zuordnung.")
                    + (anschaffungen == 0
                        ? string.Empty
                        : $" {anschaffungen} {(anschaffungen == 1 ? "Anschaffung bleibt" : "Anschaffungen bleiben")} "
                          + "erhalten, zählen danach aber zu keinem Objekt mehr."));
            }

            case CreateObjectType.Contract:
            {
                var invoices = await db.Invoices.CountAsync(x => x.ContractId == id, ct);
                return Impact("Vertrag löschen",
                    "Der Vertrag entfällt."
                    + (invoices == 0
                        ? " Es hängt keine Rechnung daran."
                        : $" {invoices} erfasste {(invoices == 1 ? "Rechnung bleibt" : "Rechnungen bleiben")} erhalten, ebenso die Buchungen."));
            }

            case CreateObjectType.Budget:
            {
                var categoryId = await db.Budgets.AsNoTracking()
                    .Where(x => x.Id == id).Select(x => x.CategoryId).FirstOrDefaultAsync(ct);
                var booked = await db.Transactions.CountAsync(t => t.CategoryId == categoryId, ct);
                return Impact("Budget löschen",
                    $"Nur die Planung entfällt. {Plural(booked)} in dieser Kategorie bleiben.");
            }

            case CreateObjectType.Vehicle:
            {
                // Mit dem Arbeitsverhältnis geladen, weil der geldwerte Vorteil daran hängt:
                // ohne es käme der Wegzuschlag nicht zustande, und der Satz nennte zu wenig.
                var fahrzeug = await db.Vehicles.AsNoTracking()
                    .Include(v => v.Employment)
                    .FirstOrDefaultAsync(v => v.Id == id, ct);

                if (fahrzeug is null)
                {
                    return Impact("Fahrzeug löschen", "Das Fahrzeug ist bereits fort.");
                }

                var belege = await db.DocumentLinks.CountAsync(
                    l => l.TargetType == LinkTargetType.Vehicle && l.TargetId == id, ct);

                // Beim Namen genannt, nicht als „die Versicherung“: Wer zwei Fahrzeuge hält,
                // soll sehen, welcher Vertrag gemeint ist, der bleibt.
                var police = fahrzeug.PolicyId is { } policyId
                    ? await db.Policies.AsNoTracking()
                        .Where(p => p.Id == policyId).Select(p => p.Name).FirstOrDefaultAsync(ct)
                    : null;

                var vorteil = VehicleService.Benefit(fahrzeug);

                return Impact("Fahrzeug löschen",
                    "Die Kostenübersicht entfällt."
                    + (vorteil is null
                        ? string.Empty
                        : $" Der geldwerte Vorteil von {GermanFormat.Euro(vorteil.PerMonth)} im Monat"
                          + " zählt dann nirgends mehr mit.")
                    + (police is null
                        ? " Es ist keine Versicherung verknüpft."
                        : $" Die Versicherung „{police}“ bleibt und steht weiter unter Absicherung.")

                    // Dieselbe Auskunft wie bei der Anschaffung, und aus demselben Grund: Der
                    // Beleg überlebt, seine Zuordnung nicht — das ist der eigentliche Verlust.
                    + (belege == 0
                        ? " Es hängt kein Beleg daran."
                        : $" {belege} {(belege == 1 ? "Beleg bleibt" : "Belege bleiben")} erhalten, "
                          + $"{(belege == 1 ? "steht" : "stehen")} danach aber ohne Objekt da."));
            }

            case CreateObjectType.Purchase:
            {
                // Die Dokumente bleiben — aber ihre Verknüpfung nicht, und das ist der
                // eigentliche Verlust: Der Lieferschein liegt danach wieder ohne Objekt da.
                var belege = await db.DocumentLinks.CountAsync(
                    l => l.TargetType == LinkTargetType.Purchase && l.TargetId == id, ct);

                return Impact("Anschaffung löschen",
                    belege == 0
                        ? "Es hängt kein Beleg daran."
                        : $"{belege} {(belege == 1 ? "Beleg bleibt" : "Belege bleiben")} erhalten, "
                          + $"{(belege == 1 ? "steht" : "stehen")} danach aber ohne Objekt da.");
            }

            case CreateObjectType.Invoice:
            {
                var posten = await db.Invoices.AsNoTracking()
                    .FirstOrDefaultAsync(i => i.Id == id, ct);

                // Ein bezahlter Posten ist Geschichte, ein offener eine Zusage an sich selbst.
                // Was beim Löschen verloren geht, ist deshalb verschieden.
                return Impact("Offenen Posten löschen",
                    posten is { Status: InvoiceStatus.Open }
                        ? "Die Nachverfolgung entfällt — der Vorgang verschwindet aus der Liste, "
                          + "die Rechnung bleibt unbezahlt. Der Beleg bleibt erhalten."
                        : "Die Zahlung bleibt gebucht, nur ihr Bezug zur Rechnung entfällt. "
                          + "Der Beleg bleibt erhalten.");
            }

            case CreateObjectType.Employment:
            {
                var payslips = await db.Payslips.CountAsync(x => x.EmploymentId == id, ct);
                var agreements = await db.WorkAgreements.CountAsync(x => x.EmploymentId == id, ct);

                return Impact("Arbeitsverhältnis löschen",
                    "Das Arbeitsverhältnis entfällt."
                    + (payslips == 0
                        ? " Es ist keine Abrechnung erfasst."
                        : $" {payslips} erfasste {(payslips == 1 ? "Lohnabrechnung bleibt" : "Lohnabrechnungen bleiben")} "
                          + "samt Belegen erhalten.")
                    + (agreements == 0
                        ? string.Empty
                        : $" {agreements} {(agreements == 1 ? "Vereinbarung entfällt" : "Vereinbarungen entfallen")} mit."));
            }

            case CreateObjectType.Loan:
            {
                var objekte = await db.Properties.CountAsync(p => p.LoanId == id, ct);
                return Impact("Darlehen löschen",
                    "Restschuld und Tilgungsplan entfallen."
                    + (objekte == 0
                        ? " Es hängt keine Immobilie daran."
                        : $" {objekte} {(objekte == 1
                            ? "Immobilie verliert die Verknüpfung, bleibt aber bestehen."
                            : "Immobilien verlieren die Verknüpfung, bleiben aber bestehen.")}"));
            }

            default:
                return null;
        }
    }

    /// <summary>
    /// Die Rohfelder eines Objekts, so wie das Formular sie erwartet.
    /// </summary>
    /// <remarks>
    /// Gelesen wird aus den gespeicherten Feldern, <b>nie</b> aus einer Anzeigezeile. Ein
    /// Vertragsname wie „Risikoleben“ trägt keinen Versicherer im Namen — wer ihn dort
    /// herausparsen wollte, ließe das Pflichtfeld leer und das Formular unbenutzbar.
    /// </remarks>
    private async Task<Dictionary<string, string?>?> ReadValuesAsync(
        CreateObjectType type, int id, CancellationToken ct)
    {
        switch (type)
        {
            case CreateObjectType.Account:
            {
                var a = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
                return a is null ? null : new()
                {
                    ["displayName"] = a.Name,
                    ["kind"] = a.Kind == AccountKind.Savings ? "savings" : "checking",
                    ["bank"] = a.BankName,
                    ["iban"] = a.Iban,
                    ["opening"] = Money(a.OpeningBalance),
                    ["asOf"] = Iso(a.BalanceAsOf),
                    ["blz"] = a.Blz,
                    ["bic"] = a.Bic,
                    ["fintsUrl"] = a.FinTsUrl,
                    ["fintsUser"] = a.FinTsUserId,
                    ["fintsCustomer"] = a.FinTsCustomerId,
                    ["fintsTan"] = a.FinTsTanMethod?.ToString(CultureInfo.InvariantCulture),
                };
            }

            case CreateObjectType.Depot:
            {
                var d = await db.Depots.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
                return d is null ? null : new()
                {
                    ["displayName"] = d.Name,
                    ["broker"] = d.Broker,
                    ["number"] = d.Number,
                    ["depotKind"] = d.DepotKind,
                    ["value"] = d.StatedValue is { } v ? Money(v) : null,
                    ["asOf"] = Iso(d.ValuationDate),
                    ["account"] = d.AccountId?.ToString(),
                    ["quotes"] = d.QuoteSource,
                };
            }

            case CreateObjectType.Pension:
            case CreateObjectType.Protection:
            {
                var x = await db.Policies.AsNoTracking().FirstOrDefaultAsync(y => y.Id == id, ct);
                if (x is null || x.IsCapitalForming != (type == CreateObjectType.Pension))
                {
                    return null;
                }

                return new()
                {
                    ["displayName"] = x.Name,
                    ["kind"] = x.Kind.ToString(),
                    ["provider"] = x.Provider,
                    ["number"] = x.PolicyNumber,
                    ["premium"] = x.Premium == 0m ? null : Money(x.Premium),
                    ["interval"] = x.PremiumInterval.ToString(),

                    // Die Bestandteile gehören in die Maske zurück. Ohne sie stünde die
                    // Bearbeitung leer da, der Anwender speicherte, und aus zwei erfassten
                    // Zahlen würde wieder eine einzelne — Abschnitt 19.4.
                    ["baseValue"] = x.BaseValue is { } basis ? Money(basis) : null,
                    ["accruedBonus"] = x.AccruedBonus is { } bonus ? Money(bonus) : null,

                    ["startsOn"] = Iso(x.StartsOn),
                    ["value"] = x.CurrentValue is { } value ? Money(value) : null,
                    ["asOf"] = Iso(x.ValuationDate),
                    ["maturesOn"] = Iso(x.MaturesOn),
                    ["endsOn"] = Iso(x.EndsOn),
                    ["report"] = Iso(x.NoticeReminderOn?.AddYears(-1)),
                    ["sumInsured"] = x.SumInsured is { } summe ? Money(summe) : null,
                    ["notice"] = x.NoticePeriodMonths == 0 ? null : x.NoticePeriodMonths.ToString(),
                    ["costGroup"] = x.CostGroup,
                    ["account"] = x.AccountId?.ToString(),
                };
            }

            case CreateObjectType.Property:
            {
                var x = await db.Properties.AsNoTracking()
                    .Include(y => y.Shares)
                    .FirstOrDefaultAsync(y => y.Id == id, ct);

                if (x is null)
                {
                    return null;
                }

                var werte = new Dictionary<string, string?>
                {
                    ["name"] = x.Name,
                    ["address"] = x.Address,
                    ["kind"] = x.Kind.ToString(),
                    ["purchase"] = Iso(x.PurchaseDate),
                    ["market"] = x.MarketValue == 0m ? null : Money(x.MarketValue),
                    ["loan"] = x.LoanId?.ToString(),
                    ["area"] = NumberValue(x.LivingArea),
                    ["reserve"] = x.MonthlyReserve is { } ruecklage ? Money(ruecklage) : null,
                };

                // Die gepflegten Anteile zurück in die Maske: wer nur den Marktwert korrigiert,
                // darf die Beteiligung dabei nicht verlieren.
                foreach (var anteil in x.Shares)
                {
                    werte[$"share.{anteil.UserId}"] = NumberValue(anteil.Percent);
                    werte[$"equity.{anteil.UserId}"] = anteil.Equity == 0m ? null : Money(anteil.Equity);
                }

                return werte;
            }

            case CreateObjectType.Contract:
            {
                var x = await db.Contracts.AsNoTracking().FirstOrDefaultAsync(y => y.Id == id, ct);
                return x is null ? null : new()
                {
                    ["name"] = x.Name,
                    ["provider"] = x.Provider,
                    ["number"] = x.ContractNumber,
                    ["amount"] = Money(x.Amount),
                    ["rhythm"] = x.PaymentInterval.ToString(),
                    ["account"] = x.AccountId?.ToString(),
                    ["property"] = x.PropertyId?.ToString(),
                    ["objekt"] = x.PropertyRelated ? FlagOn : FlagOff,
                    ["bereich"] = x.Area.ToString(),
                    ["costGroup"] = x.CostGroup,
                    ["notice"] = x.NoticePeriodMonths == 0 ? null : x.NoticePeriodMonths.ToString(),
                    ["noticeTo"] = Iso(x.NoticeToDate),
                    ["startsOn"] = Iso(x.StartsOn),
                    ["endsOn"] = Iso(x.EndsOn),
                };
            }

            case CreateObjectType.Budget:
            {
                var x = await db.Budgets.AsNoTracking().FirstOrDefaultAsync(y => y.Id == id, ct);
                if (x is null)
                {
                    return null;
                }

                // Der Plan liegt je Monat; das Formular zeigt ihn im gewählten Zeitraum.
                var shown = x.Period switch
                {
                    PeriodScope.Quarter => x.PlannedPerMonth * 3m,
                    PeriodScope.Year => x.PlannedPerMonth * 12m,
                    _ => x.PlannedPerMonth,
                };

                return new()
                {
                    ["category"] = x.CategoryId.ToString(),
                    ["amount"] = Money(shown),
                    ["period"] = x.Period.ToString(),
                    ["validFrom"] = Iso(x.ValidFrom),
                    ["warn"] = x.WarnThresholdPercent.ToString(),
                };
            }

            case CreateObjectType.Employment:
            {
                var x = await db.Employments.AsNoTracking().FirstOrDefaultAsync(y => y.Id == id, ct);
                return x is null ? null : new()
                {
                    ["employer"] = x.Employer,
                    ["position"] = x.Position,
                    ["kind"] = x.Kind.ToString(),
                    ["start"] = Iso(x.StartsOn),
                    ["end"] = Iso(x.EndsOn),
                    ["hours"] = NumberValue(x.HoursPerWeek),
                    ["gross"] = Money(x.GrossMonthly),
                    ["net"] = x.NetMonthly is { } netto ? Money(netto) : null,
                    ["notice"] = x.NoticePeriodMonths == 0 ? null : x.NoticePeriodMonths.ToString(),
                    ["commuteKm"] = NumberValue(x.CommuteKilometres),
                    ["workDays"] = x.WorkDaysPerYear?.ToString(),
                };
            }

            case CreateObjectType.Vehicle:
            {
                var x = await db.Vehicles.AsNoTracking().FirstOrDefaultAsync(y => y.Id == id, ct);
                return x is null ? null : new()
                {
                    ["name"] = x.Name,
                    ["plate"] = x.Plate,
                    ["usage"] = x.Usage,
                    ["first"] = Iso(x.FirstRegistration),
                    ["mileage"] = x.Mileage?.ToString(),
                    ["policy"] = x.PolicyId?.ToString(),
                    ["listPrice"] = x.GrossListPrice is { } preis ? Money(preis) : null,
                    ["taxShare"] = NumberValue(x.TaxableSharePercent),
                    ["employment"] = x.EmploymentId?.ToString(),
                };
            }

            case CreateObjectType.Purchase:
            {
                var x = await db.Purchases.AsNoTracking().FirstOrDefaultAsync(y => y.Id == id, ct);
                return x is null ? null : new()
                {
                    ["name"] = x.Name,
                    ["purchase"] = Iso(x.PurchaseDate),
                    ["vendor"] = x.Vendor,
                    ["price"] = x.Price is { } preis ? Money(preis) : null,
                    ["warranty"] = Iso(x.WarrantyUntil),
                    ["property"] = x.PropertyId?.ToString(),
                    ["note"] = x.Note,
                };
            }

            case CreateObjectType.Invoice:
            {
                var x = await db.Invoices.AsNoTracking().FirstOrDefaultAsync(y => y.Id == id, ct);
                return x is null ? null : new()
                {
                    ["subject"] = x.Subject,
                    ["payee"] = x.Payee ?? x.Contract?.Provider,
                    ["amount"] = Money(x.Amount),
                    ["issued"] = Iso(x.IssuedOn),
                    ["due"] = Iso(x.DueOn),
                    ["number"] = x.Number,
                };
            }

            case CreateObjectType.Loan:
            {
                var x = await db.Loans.AsNoTracking().FirstOrDefaultAsync(y => y.Id == id, ct);
                return x is null ? null : new()
                {
                    ["name"] = x.Name,
                    ["lender"] = x.Lender,
                    ["debt"] = Money(x.RemainingDebt),
                    ["rate"] = NumberValue(x.InterestRatePercent),
                    ["installment"] = Money(x.Installment),
                    ["payment"] = Iso(x.NextPaymentDate),
                    ["account"] = x.AccountId?.ToString(),
                };
            }

            default:
                return null;
        }
    }

    // ── Ändern je Typ ───────────────────────────────────────────────────────

    private async Task<CreateResultDto> UpdateAccountAsync(
        int id, IReadOnlyDictionary<string, string?> values, CancellationToken ct)
    {
        var account = await db.Accounts.FirstOrDefaultAsync(a => a.Id == id, ct);
        if (account is null)
        {
            return Fail(null, "Das Konto gibt es nicht mehr.");
        }

        if (ParseMoney(Value(values, "opening")) is not { } opening)
        {
            return Fail("opening", "Startsaldo ist kein Betrag");
        }

        if (ParseDate(Value(values, "asOf")) is not { } asOf)
        {
            return Fail("asOf", "Stichtag ist kein Datum");
        }

        var name = Value(values, "displayName")!.Trim();
        if (await db.Accounts.AnyAsync(a => a.Id != id && a.Name == name, ct))
        {
            return Fail("displayName", $"Ein Konto „{name}“ besteht bereits.");
        }

        // Der Name wird übernommen, nicht neu gebildet — sonst überschriebe jedes Speichern
        // eine gepflegte Bezeichnung.
        account.Name = name;
        account.ShortName = Value(values, "bank")!.Trim();
        account.BankName = Value(values, "bank")!.Trim();
        account.Kind = Value(values, "kind") == "savings" ? AccountKind.Savings : AccountKind.Checking;
        account.Iban = Value(values, "iban")?.Trim();
        account.OpeningBalance = opening;
        account.BalanceAsOf = asOf;
        account.Blz = Value(values, "blz")?.Trim();
        account.Bic = Value(values, "bic")?.Trim();
        account.FinTsUrl = Value(values, "fintsUrl")?.Trim();
        account.FinTsUserId = Value(values, "fintsUser")?.Trim();
        account.FinTsCustomerId = Value(values, "fintsCustomer")?.Trim();
        account.FinTsTanMethod = ParseInt(Value(values, "fintsTan"));

        await db.SaveChangesAsync(ct);
        return Ok(id, "/konten");
    }

    private async Task<CreateResultDto> UpdateDepotAsync(
        int id, IReadOnlyDictionary<string, string?> values, CancellationToken ct)
    {
        var depot = await db.Depots.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (depot is null)
        {
            return Fail(null, "Das Depot gibt es nicht mehr.");
        }

        if (ParseMoney(Value(values, "value")) is not { } value)
        {
            return Fail("value", "Depotwert ist kein Betrag");
        }

        if (ParseDate(Value(values, "asOf")) is not { } asOf)
        {
            return Fail("asOf", "Stichtag ist kein Datum");
        }

        depot.Name = Value(values, "displayName")!.Trim();
        depot.Broker = Value(values, "broker")!.Trim();
        depot.Number = Value(values, "number")?.Trim();
        depot.DepotKind = Value(values, "depotKind")?.Trim();
        depot.StatedValue = value;
        depot.ValuationDate = asOf;
        depot.AccountId = ParseInt(Value(values, "account"));
        depot.QuoteSource = Value(values, "quotes")?.Trim();

        await db.SaveChangesAsync(ct);
        return Ok(id, "/depot");
    }

    private async Task<CreateResultDto> UpdatePolicyAsync(
        int id, IReadOnlyDictionary<string, string?> values, bool capitalForming, CancellationToken ct)
    {
        var policy = await db.Policies.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (policy is null || policy.IsCapitalForming != capitalForming)
        {
            return Fail(null, "Den Vertrag gibt es nicht mehr.");
        }

        if (!Enum.TryParse<PolicyKind>(Value(values, "kind"), out var kind))
        {
            return Fail("kind", capitalForming ? "Vertragsart fehlt" : "Art fehlt");
        }

        var anbieter = Value(values, "provider")!.Trim();
        var nummer = Value(values, "number")?.Trim();

        if (await DuplicatePolicyAsync(anbieter, nummer, id, ct) is { } doppelt)
        {
            return doppelt;
        }

        policy.Name = Value(values, "displayName")!.Trim();
        policy.Kind = kind;
        policy.Provider = anbieter;
        policy.PolicyNumber = nummer;
        policy.Premium = ParseMoney(Value(values, "premium")) ?? 0m;
        policy.AccountId = ParseInt(Value(values, "account"));

        // Vor der Verzweigung: Der Beginn gilt fuer Vorsorge wie fuer Absicherung.
        policy.StartsOn = ParseDate(Value(values, "startsOn"));

        if (capitalForming)
        {
            if (CapitalValue(policy, values) is { } problem)
            {
                return problem;
            }

            // Dasselbe wie beim Anlegen -- und bis zum 29.12.2026 fehlte es hier. Das Feld
            // "Statusbericht" stand im Bearbeiten-Formular, weil es aus demselben Bauer kommt,
            // nur gelesen wurde es nicht: Wer ein Datum eintrug und speicherte, verlor es
            // stillschweigend. Die Maske nahm die Eingabe an und warf sie weg.
            if (ParseDate(Value(values, "report")) is { } bericht)
            {
                policy.NoticeReminderOn = bericht.AddYears(1);
            }

            await RecordAsync(policy, ct);
        }
        else
        {
            policy.PremiumInterval = Enum.TryParse<PremiumInterval>(Value(values, "interval"), out var interval)
                ? interval
                : PremiumInterval.Yearly;
            policy.EndsOn = ParseDate(Value(values, "endsOn"));
            policy.SumInsured = ParseMoney(Value(values, "sumInsured"));
            policy.NoticePeriodMonths = ParseInt(Value(values, "notice")) ?? 0;
            policy.CostGroup = Value(values, "costGroup")?.Trim();
        }

        // Erst hier, nicht vor der Verzweigung: Das Ende wird im Absicherungszweig gesetzt,
        // und eine Prüfung davor sähe immer ein leeres Ende. Verdreht ergäbe die Spanne null
        // Monate — eine Position, die im Steuerbericht ohne Grund fehlt.
        if (policy.StartsOn is { } ab && policy.EndsOn is { } bis && bis < ab)
        {
            return Fail("startsOn", "Der Vertragsbeginn liegt nach dem Vertragsende.");
        }

        await db.SaveChangesAsync(ct);
        return Ok(id, $"/police/{id}");
    }

    private async Task<CreateResultDto> UpdatePropertyAsync(
        int id, IReadOnlyDictionary<string, string?> values, CancellationToken ct)
    {
        var property = await db.Properties
            .Include(p => p.Shares)
            .FirstOrDefaultAsync(p => p.Id == id, ct);

        if (property is null)
        {
            return Fail(null, "Die Immobilie gibt es nicht mehr.");
        }

        if (ParseDate(Value(values, "purchase")) is not { } purchase)
        {
            return Fail("purchase", "Kauf ist kein Datum");
        }

        property.Name = Value(values, "name")!.Trim();
        property.Address = Value(values, "address")?.Trim();
        property.Kind = Enum.TryParse<PropertyKind>(Value(values, "kind"), out var kind) ? kind : property.Kind;
        property.PurchaseDate = purchase;
        property.MarketValue = ParseMoney(Value(values, "market")) ?? 0m;
        property.LoanId = ParseInt(Value(values, "loan"));
        property.LivingArea = ParseMoney(Value(values, "area"));
        property.MonthlyReserve = ParseMoney(Value(values, "reserve"));

        if (await ApplySharesAsync(property, values, ct) is { } problem)
        {
            return problem;
        }

        await db.SaveChangesAsync(ct);
        return Ok(id, $"/wohnen/{id}");
    }

    private async Task<CreateResultDto> UpdateContractAsync(
        int id, IReadOnlyDictionary<string, string?> values, CancellationToken ct)
    {
        var contract = await db.Contracts.FirstOrDefaultAsync(c => c.Id == id, ct);
        if (contract is null)
        {
            return Fail(null, "Den Vertrag gibt es nicht mehr.");
        }

        if (ParseMoney(Value(values, "amount")) is not { } amount)
        {
            return Fail("amount", "Abschlag ist kein Betrag");
        }

        // Vor dem ersten Zuweisen geprüft: Ein abgewiesenes Formular darf keine halb geänderte
        // Entität zurücklassen.
        var objektbezogen = Flagged(values, "objekt", fallback: contract.PropertyRelated);
        if (await ObjektBrauchtObjektAsync(values, objektbezogen, ct) is { } widerspruch)
        {
            return widerspruch;
        }

        if (Laufzeit(values, out var beginn, out var ende) is { } verdreht)
        {
            return verdreht;
        }

        contract.Name = Value(values, "name")!.Trim();
        contract.Provider = Value(values, "provider")!.Trim();
        contract.ContractNumber = Value(values, "number")?.Trim();
        contract.Amount = amount;
        contract.PaymentInterval = Rhythm(values, contract.PaymentInterval);
        contract.Area = Bereich(values, contract.Area);
        contract.AccountId = ParseInt(Value(values, "account"));
        contract.PropertyId = ParseInt(Value(values, "property"));
        contract.PropertyRelated = objektbezogen;
        contract.CostGroup = Value(values, "costGroup")?.Trim();
        contract.NoticePeriodMonths = ParseInt(Value(values, "notice")) ?? 0;
        contract.NoticeToDate = ParseDate(Value(values, "noticeTo"));
        contract.StartsOn = beginn;
        contract.EndsOn = ende;

        await db.SaveChangesAsync(ct);
        return Ok(id, $"/vertraege/{id}");
    }

    /// <summary>
    /// Beginn und Ende eines Vertrags, gelesen und auf ihre Reihenfolge geprüft.
    /// </summary>
    /// <remarks>
    /// Verdreht ergäbe die Spanne null Monate. Der Steuerbericht rechnet Verträge anteilig
    /// nach den Monaten, die sie im Jahr liefen — eine Position fiele dort ohne erkennbaren
    /// Grund weg. Dieselbe Prüfung führt das Formular der Absicherung.
    /// </remarks>
    private static CreateResultDto? Laufzeit(
        IReadOnlyDictionary<string, string?> values, out DateOnly? beginn, out DateOnly? ende)
    {
        beginn = ParseDate(Value(values, "startsOn"));
        ende = ParseDate(Value(values, "endsOn"));

        return beginn is { } ab && ende is { } bis && bis < ab
            ? Fail("endsOn", "Das Vertragsende liegt vor dem Vertragsbeginn.")
            : null;
    }

    private async Task<CreateResultDto> UpdateBudgetAsync(
        int id, IReadOnlyDictionary<string, string?> values, CancellationToken ct)
    {
        var budget = await db.Budgets.FirstOrDefaultAsync(b => b.Id == id, ct);
        if (budget is null)
        {
            return Fail(null, "Das Budget gibt es nicht mehr.");
        }

        if (ParseInt(Value(values, "category")) is not { } categoryId)
        {
            return Fail("category", "Kategorie fehlt");
        }

        var category = await db.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == categoryId, ct);
        if (category is null)
        {
            return Fail("category", "Diese Kategorie gibt es nicht.");
        }

        if (ParseMoney(Value(values, "amount")) is not { } amount)
        {
            return Fail("amount", "Betrag ist kein Betrag");
        }

        if (await db.Budgets.AnyAsync(b => b.Id != id && b.CategoryId == categoryId, ct))
        {
            return Fail("category", $"Budget für {category.Name} besteht bereits");
        }

        var period = Enum.TryParse<PeriodScope>(Value(values, "period"), out var parsed)
            ? parsed
            : PeriodScope.Month;

        budget.Name = category.Name;
        budget.CategoryId = categoryId;
        budget.Period = period;
        budget.PlannedPerMonth = Math.Round(period switch
        {
            PeriodScope.Quarter => amount / 3m,
            PeriodScope.Year => amount / 12m,
            _ => amount,
        }, 2, MidpointRounding.AwayFromZero);
        budget.ValidFrom = ParseDate(Value(values, "validFrom"));
        budget.WarnThresholdPercent = ParseInt(Value(values, "warn")) ?? budget.WarnThresholdPercent;

        await db.SaveChangesAsync(ct);
        return Ok(id, "/budgets");
    }

    private async Task<CreateResultDto> UpdateVehicleAsync(
        int id, IReadOnlyDictionary<string, string?> values, CancellationToken ct)
    {
        var vehicle = await db.Vehicles.FirstOrDefaultAsync(v => v.Id == id, ct);
        if (vehicle is null)
        {
            return Fail(null, "Das Fahrzeug gibt es nicht mehr.");
        }

        var plate = Value(values, "plate")!.Trim();
        if (await db.Vehicles.AnyAsync(v => v.Id != id && v.Plate == plate, ct))
        {
            return Fail("plate", $"Ein Fahrzeug mit Kennzeichen „{plate}“ besteht bereits.");
        }

        vehicle.Name = Value(values, "name")!.Trim();
        vehicle.Plate = plate;
        vehicle.Usage = Value(values, "usage")?.Trim();
        vehicle.FirstRegistration = ParseDate(Value(values, "first"));
        vehicle.Mileage = ParseInt(Value(values, "mileage"));
        vehicle.PolicyId = ParseInt(Value(values, "policy"));
        vehicle.GrossListPrice = ParseMoney(Value(values, "listPrice"));
        vehicle.TaxableSharePercent = Share(vehicle.GrossListPrice, values);
        vehicle.EmploymentId = ParseInt(Value(values, "employment"));

        await db.SaveChangesAsync(ct);
        return Ok(id, $"/fahrzeuge/{id}");
    }

    /// <summary>
    /// Der Anteil des Listenpreises, der in die Bemessung geht.
    /// </summary>
    /// <remarks>
    /// Ohne Listenpreis bleibt er leer. Die Auswahl steht vorbelegt auf „Voll“, und ein
    /// gespeichertes „100“ an einem Privatwagen sähe aus, als wäre dort etwas entschieden
    /// worden — entschieden wird erst, wenn ein Preis dasteht.
    /// </remarks>
    private static decimal? Share(decimal? listPrice, IReadOnlyDictionary<string, string?> values)
        => listPrice is null ? null : ParseInt(Value(values, "taxShare")) ?? 100m;

    private static string Plural(int count) => count == 1 ? "1 Buchung" : $"{count} Buchungen";

    /// <summary>Betrag im Eingabeformat des Formulars — deutsch, ohne Tausendertrenner.</summary>
    private static string Money(decimal value)
        => value.ToString("0.00", CultureInfo.InvariantCulture).Replace('.', ',');

    private static string? Iso(DateOnly? value)
        => value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DeleteImpactDto Impact(string title, string consequence)
        => new() { Title = title, ActionLabel = title, Consequence = consequence };

    // ── Police / Beleg einlesen ──────────────────────────────────────────────

    /// <summary>
    /// Legt die Datei ab und lässt sie lesen. Beides in dieser Reihenfolge, denn die Ablage ist
    /// das Verlässliche — die Analyse darf fehlschlagen oder gar nicht da sein.
    /// </summary>
    /// <remarks>
    /// Gespeichert wird nur der relative Pfad, wie überall. Die gelesenen Werte landen als
    /// <c>DocumentExtraction</c> mit Herkunft und dem Vermerk <em>unbestätigt</em> — sie
    /// verändern nichts, solange niemand sie übernommen hat.
    /// </remarks>
    public async Task<DocumentAnalysisDto> AnalyseAsync(
        CreateObjectType type, Stream content, string fileName, CancellationToken ct = default)
    {
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);

        buffer.Position = 0;
        var upload = await documents.UploadAsync(
            buffer, fileName, DocumentArea.Insurance, title: null, documentTypeId: null,
            documentDate: null, ct: ct);

        buffer.Position = 0;
        var fields = await analyzer.AnalyseAsync(buffer, fileName, type, ct);

        foreach (var field in fields)
        {
            db.DocumentExtractions.Add(new DocumentExtraction
            {
                DocumentId = upload.DocumentId,
                FieldKey = field.Key,
                Label = field.Label,
                Value = field.Value,
                SourcePage = field.SourcePage,
                Confidence = field.Confidence,
                Confirmed = false,
                CreatedAt = clock.Now,
            });
        }

        await db.SaveChangesAsync(ct);

        return new DocumentAnalysisDto
        {
            HasContent = fields.Count > 0,
            FileName = fileName,
            RelativePath = upload.RelativePath,
            Fields = fields,
            Note = fields.Count > 0
                ? null
                : "Es ist keine Analyse angebunden. Die Datei ist abgelegt, die Werte bitte von Hand eintragen.",
        };
    }

    // ── Konto ──────────────────────────────────────────────────────────────────────────────

    private async Task<CreateFormDto> AccountFormAsync(CancellationToken ct)
    {
        var profiles = await db.ImportProfiles.AsNoTracking()
            .OrderBy(p => p.Name)
            .Select(p => new CreateOptionDto { Value = p.Id.ToString(), Label = p.Name, Hint = p.Format })
            .ToListAsync(ct);

        return new CreateFormDto
        {
            Type = CreateObjectType.Account,
            Kicker = "Neu",
            Title = "Konto anlegen",
            SubmitLabel = "Konto anlegen",
            Fields =
            [
                new CreateFieldDto
                {
                    Key = "kind",
                    Label = "Art",
                    Kind = CreateFieldKind.Choice,
                    Required = true,
                    Options =
                    [
                        new() { Value = "checking", Label = "Girokonto" },
                        new() { Value = "savings", Label = "Tagesgeld" },

                        // Ein Depot ist kein Konto, ein Darlehen erst recht nicht. Beide führen
                        // dorthin, wo sie hingehören, statt hier etwas Falsches anzulegen.
                        new() { Value = "depot", Label = "Depot", Hint = "eigener Flow", RedirectTo = "/neu/depot" },
                        new() { Value = "loan", Label = "Darlehen", Hint = "unter Finanzierungen", RedirectTo = "/neu/loan" },
                    ],
                },
                Text("bank", "Bank", required: true, placeholder: "z. B. Sparkasse Musterstadt"),
                Text("iban", "IBAN", required: false, placeholder: "DE.."),
                Money("opening", "Startsaldo", required: true,
                    help: "Der Stand zum Stichtag. Buchungen ab diesem Tag rechnen darauf auf."),
                Date("asOf", "Stichtag", required: true, defaultValue: clock.Today),
                Reference("profile", "Importprofil", required: false, profiles),

                // Der Bankzugang, alles freiwillig. Ein Konto ohne diese Angaben verhält sich
                // wie bisher: Auszüge werden als Datei eingelesen. Wer sie ausfüllt, bekommt
                // den Abruf — und erfährt beim ersten Versuch, was davon noch fehlt.
                Text("blz", "Bankleitzahl", required: false, placeholder: "12345678",
                    help: "Nur für den Abruf über FinTS. Steht im Zugangsdatenblatt der Bank."),
                Text("bic", "BIC", required: false, placeholder: "GENODEF1XXX",
                    help: "Steht auf jedem Kontoauszug. Die Saldenabfrage benennt das Konto "
                          + "mit IBAN und BIC; ohne sie weist die Bank die Nachricht ab."),
                Text("fintsUrl", "FinTS-Adresse", required: false,
                    placeholder: "https://banking.example.de/fints30"),
                Text("fintsUser", "Benutzerkennung", required: false,
                    help: "Der Anmeldename des Online-Bankings."),
                Text("fintsCustomer", "Kunden-ID", required: false,
                    help: "Leer lassen, wenn sie der Benutzerkennung entspricht — das ist bei "
                          + "den meisten Banken so."),
                Number("fintsTan", "TAN-Verfahren", required: false,
                    help: "Die Nummer der Bank, etwa 921 für pushTAN. Die PIN wird nicht "
                          + "hinterlegt, sondern bei jedem Abruf eingegeben."),
            ],
        };
    }

    private async Task<CreateResultDto> CreateAccountAsync(
        IReadOnlyDictionary<string, string?> values, CancellationToken ct)
    {
        var kindValue = Value(values, "kind");
        if (kindValue is "depot")
        {
            return Fail("kind", "Ein Depot wird über den Depot-Flow angelegt.");
        }

        if (kindValue is "loan")
        {
            return Fail("kind", "Ein Darlehen steht unter Finanzierungen, nicht unter Konten.");
        }

        var kind = kindValue == "savings" ? AccountKind.Savings : AccountKind.Checking;
        var bank = Value(values, "bank")!.Trim();

        if (ParseMoney(Value(values, "opening")) is not { } opening)
        {
            return Fail("opening", "Startsaldo ist kein Betrag");
        }

        if (ParseDate(Value(values, "asOf")) is not { } asOf)
        {
            return Fail("asOf", "Stichtag ist kein Datum");
        }

        var name = kind == AccountKind.Savings ? $"Tagesgeld {bank}" : $"{bank} Giro";
        if (await db.Accounts.AnyAsync(a => a.Name == name, ct))
        {
            return Fail("bank", $"Ein Konto „{name}“ besteht bereits.");
        }

        var account = new Account
        {
            Name = name,
            ShortName = bank,
            BankName = bank,
            Kind = kind,
            Iban = Value(values, "iban")?.Trim(),
            OpeningBalance = opening,
            BalanceAsOf = asOf,
            Blz = Value(values, "blz")?.Trim(),
            Bic = Value(values, "bic")?.Trim(),
            FinTsUrl = Value(values, "fintsUrl")?.Trim(),
            FinTsUserId = Value(values, "fintsUser")?.Trim(),
            FinTsCustomerId = Value(values, "fintsCustomer")?.Trim(),
            FinTsTanMethod = ParseInt(Value(values, "fintsTan")),
        };

        db.Accounts.Add(account);
        await db.SaveChangesAsync(ct);

        return Ok(account.Id, "/konten");
    }

    // ── Depot ──────────────────────────────────────────────────────────────────────────────

    private async Task<CreateFormDto> DepotFormAsync(CancellationToken ct)
        => new()
        {
            Type = CreateObjectType.Depot,
            Kicker = "Neu",
            Title = "Depot anlegen",
            SubmitLabel = "Depot anlegen",
            Hint = "Ohne erfasste Positionen zählt der angegebene Wert — mit Positionen rechnet der Bestand.",
            Fields =
            [
                Text("broker", "Broker", required: true, placeholder: "z. B. finanzen.net ZERO"),
                Text("number", "Depotnummer", required: false),
                new CreateFieldDto
                {
                    Key = "depotKind",
                    Label = "Depotart",
                    Kind = CreateFieldKind.Choice,
                    Required = false,
                    DefaultValue = "Einzeldepot",
                    Options =
                    [
                        new() { Value = "Einzeldepot", Label = "Einzeldepot" },
                        new() { Value = "Gemeinschaftsdepot", Label = "Gemeinschaftsdepot" },
                        new() { Value = "Kinderdepot", Label = "Kinderdepot" },
                    ],
                },
                Money("value", "Depotwert", required: true),
                Date("asOf", "Stichtag", required: true, defaultValue: clock.Today),
                Reference("account", "Verrechnungskonto", required: false, await AccountOptionsAsync(ct)),
                Text("quotes", "Kursdatenquelle", required: false, placeholder: "z. B. Anbieter-Export"),
            ],
        };

    private async Task<CreateResultDto> CreateDepotAsync(
        IReadOnlyDictionary<string, string?> values, CancellationToken ct)
    {
        var broker = Value(values, "broker")!.Trim();

        if (ParseMoney(Value(values, "value")) is not { } value)
        {
            return Fail("value", "Depotwert ist kein Betrag");
        }

        if (ParseDate(Value(values, "asOf")) is not { } asOf)
        {
            return Fail("asOf", "Stichtag ist kein Datum");
        }

        if (await db.Depots.AnyAsync(d => d.Name == broker, ct))
        {
            return Fail("broker", $"Ein Depot bei „{broker}“ besteht bereits.");
        }

        var depot = new Depot
        {
            Name = broker,
            Broker = broker,
            Number = Value(values, "number")?.Trim(),
            DepotKind = Value(values, "depotKind")?.Trim(),
            StatedValue = value,
            ValuationDate = asOf,
            AccountId = ParseInt(Value(values, "account")),
            QuoteSource = Value(values, "quotes")?.Trim(),
        };

        db.Depots.Add(depot);
        await db.SaveChangesAsync(ct);

        return Ok(depot.Id, "/depot");
    }

    // ── Vorsorge und Absicherung ───────────────────────────────────────────────────────────

    private async Task<CreateFormDto> PensionFormAsync(CancellationToken ct) => new()
    {
        Type = CreateObjectType.Pension,
        Kicker = "Neu",
        Title = "Vorsorgevertrag anlegen",
        SubmitLabel = "Vertrag anlegen",
        Hint = "Der erreichte Wert zählt zum Vermögen — deshalb ist der Stichtag Pflicht.",
        Fields =
        [
            Choice("kind", "Vertragsart", required: true,
            [
                new() { Value = nameof(PolicyKind.CapitalLife), Label = "Kapital-LV" },
                new() { Value = nameof(PolicyKind.Pension), Label = "Rentenversicherung" },
                new() { Value = nameof(PolicyKind.Riester), Label = "Riester-Rente" },
                new() { Value = nameof(PolicyKind.BuildingSociety), Label = "Bausparvertrag" },
                new() { Value = nameof(PolicyKind.OccupationalPension), Label = "bAV" },
            ]),
            Text("provider", "Anbieter", required: true),
            Text("number", "Vertragsnummer", required: false),
            Money("premium", "Beitrag", required: false, help: "Leer lassen, wenn kein laufender Beitrag erfasst ist."),

            // Der Beginn stand bis zum 09.12.2026 in keinem der beiden Formulare, obwohl die
            // Oberfläche ihn anzeigt („seit …" oder „Beginn offen"). In der echten Ablage trug
            // ihn deshalb kein einziger Vertrag — und der Steuerbericht bot nur das laufende
            // Jahr an, weil er die Jahre daraus ableitet.
            Date("startsOn", "Vertragsbeginn", required: false, help: "Seit wann der Vertrag läuft. Öffnet im Steuerbericht die Jahre, für die Beiträge zu berichten sind."),

            // Die beiden Bestandteile des erreichten Werts — Abschnitt 19.5. Ist einer gefüllt,
            // rechnet die Anwendung die Summe und schreibt sie ins Wertfeld. Die Bezeichnung
            // hängt an der Vertragsart und steht im Hinweis; ein Bausparvertrag hat keinen
            // Rückkaufswert und kein Ansammlungsguthaben.
            Money("baseValue", "Rückkaufswert / Deckungskapital / Sparguthaben", required: false,
                help: "Je nach Vertragsart. Zusammen mit dem Ansammlungsguthaben ergibt er den "
                      + "erreichten Wert."),
            Money("accruedBonus", "Ansammlungsguthaben", required: false,
                help: "Der erreichte Wert der Überschussbeteiligung. Bausparen und Riester "
                      + "führen keines — dann leer lassen."),

            // Nicht als Pflichtfeld beschrieben, aber Pflicht: sind die Bestandteile gefüllt,
            // entsteht er aus ihnen. Die allgemeine Pflichtprüfung kennt nur „gefüllt oder
            // nicht“ und wiese sonst eine vollständige Eingabe ab; die Bedingung „eines von
            // beidem“ prüft CapitalValue und benennt sie im Klartext.
            Money("value", "Erreichter Wert", required: false,
                help: "Zählt so ins Vermögen. Sind die Bestandteile darüber gefüllt, ist er "
                      + "ihre Summe — sonst trage ihn hier ein. Bewertungsreserven und "
                      + "Schlussüberschüsse gehören nicht dazu; der Bericht weist sie als "
                      + "nicht garantiert aus."),
            Date("asOf", "Stichtag", required: true),
            Date("maturesOn", "Ablauf", required: false),
            Date("report", "Statusbericht", required: false,
                help: "Datum des letzten Berichts. Daraus entsteht eine Frist für den nächsten."),

            // Wovon der Beitrag abgeht. Ohne diese Angabe kann die Fixkostenliste nicht nach
            // Konto gliedern — und sie zu erraten wäre in genau der Auswertung, die Konten
            // gegenüberstellt, der eine Fehler, der alle Zahlen darin wertlos machte.
            Reference("account", "Bankkonto", required: false, await AccountOptionsAsync(ct)),
        ],
    };

    private async Task<CreateFormDto> ProtectionFormAsync(CancellationToken ct) => new()
    {
        Type = CreateObjectType.Protection,
        Kicker = "Neu",
        Title = "Versicherung anlegen",
        SubmitLabel = "Versicherung anlegen",
        Hint = "Eine Absicherung leistet im Schadensfall. Sie trägt keinen Wert und erscheint nie im Vermögen.",
        Fields =
        [
            Choice("kind", "Art", required: true,
            [
                new() { Value = nameof(PolicyKind.TermLife), Label = "Risikoleben" },
                new() { Value = nameof(PolicyKind.DisabilityInsurance), Label = "Berufsunfähigkeit" },
                new() { Value = nameof(PolicyKind.Liability), Label = "Haftpflicht" },
                new() { Value = nameof(PolicyKind.HouseholdContents), Label = "Hausrat" },
                new() { Value = nameof(PolicyKind.Building), Label = "Wohngebäude" },
                new() { Value = nameof(PolicyKind.Vehicle), Label = "Kfz" },
                new() { Value = nameof(PolicyKind.Accident), Label = "Unfall" },
                new() { Value = nameof(PolicyKind.LegalExpenses), Label = "Rechtsschutz" },
                new() { Value = nameof(PolicyKind.Health), Label = "Kranken" },
            ]),
            Text("provider", "Versicherer", required: true),
            Text("number", "Versicherungsnummer", required: false),
            Money("premium", "Beitrag", required: true),
            Choice("interval", "Intervall", required: false,
            [
                new() { Value = nameof(PremiumInterval.Monthly), Label = "monatlich" },
                new() { Value = nameof(PremiumInterval.Quarterly), Label = "vierteljährlich" },
                new() { Value = nameof(PremiumInterval.HalfYearly), Label = "halbjährlich" },
                new() { Value = nameof(PremiumInterval.Yearly), Label = "jährlich" },
            ], defaultValue: nameof(PremiumInterval.Yearly)),
            Date("startsOn", "Vertragsbeginn", required: false, help: "Seit wann der Vertrag läuft. Öffnet im Steuerbericht die Jahre, für die Beiträge zu berichten sind."),
            Date("endsOn", "Vertragsende", required: false),

            // Angezeigt wurde sie seit jeher -- an der Police steht "Versicherungssumme" --
            // nur eintragen liess sie sich nirgends. Am 29.12.2026 nachgezaehlt: keine
            // einzige Police im Bestand trug eine, und der einzige Schreiber im ganzen
            // Server waren die Beispieldaten.
            Money("sumInsured", "Versicherungssumme", required: false,
                help: "Wofür die Versicherung im Schadensfall höchstens aufkommt."),

            Number("notice", "Kündigungsfrist in Monaten", required: false,
                help: "Aus Vertragsende minus Frist entsteht der Kündigungstermin. Er wird nicht eingegeben."),
            Text("costGroup", "Kostenart", required: false,
                placeholder: "leer: Vorsorge, Gesundheit, Wohnen je nach Art"),
            Reference("account", "Bankkonto", required: false, await AccountOptionsAsync(ct)),
        ],
    };

    /// <summary>
    /// Weist einen Vertrag ab, der schon mit derselben Nummer bei demselben Anbieter steht.
    /// </summary>
    /// <remarks>
    /// <para><b>Mehrere Verträge bei einem Anbieter sind der Normalfall</b> — zwei Autos, zwei
    /// Wohnungen, zwei Lebensversicherungen bei derselben Gesellschaft. Geprüft wurde vorher die
    /// <em>Bezeichnung</em>, und die ist beim Anlegen abgeleitet: bei einer Absicherung die
    /// Vertragsart, bei der Vorsorge der Anbieter. Damit wies die Anwendung die zweite Hausrat-
    /// oder die zweite Kfz-Police ab, obwohl es zwei verschiedene Verträge sind.</para>
    /// <para>Was einen Vertrag wirklich identifiziert, ist die <b>Versicherungsnummer beim
    /// Anbieter</b>. Ohne Nummer wird nichts abgewiesen: dann trägt der Bestand keine Angabe, an
    /// der sich eine Doppelung erkennen ließe, und ein Verdacht ist kein Grund.</para>
    /// </remarks>
    private async Task<CreateResultDto?> DuplicatePolicyAsync(
        string provider, string? number, int? exceptId, CancellationToken ct)
    {
        if (number is not { Length: > 0 })
        {
            return null;
        }

        var besteht = await db.Policies.AnyAsync(
            p => p.Id != exceptId && p.Provider == provider && p.PolicyNumber == number, ct);

        return besteht
            ? Fail("number", $"Ein Vertrag mit der Nummer „{number}“ bei „{provider}“ besteht bereits.")
            : null;
    }

    private async Task<CreateResultDto> CreatePolicyAsync(
        IReadOnlyDictionary<string, string?> values, bool capitalForming, CancellationToken ct)
    {
        if (!Enum.TryParse<PolicyKind>(Value(values, "kind"), out var kind))
        {
            return Fail("kind", capitalForming ? "Vertragsart fehlt" : "Art fehlt");
        }

        var provider = Value(values, "provider")!.Trim();
        var label = PolicyService.KindLabel(kind);
        var number = Value(values, "number")?.Trim();

        if (await DuplicatePolicyAsync(provider, number, null, ct) is { } doppelt)
        {
            return doppelt;
        }

        // Abgeleitet, nicht eingegeben: die Bezeichnung entsteht hier und lässt sich nachher im
        // Bearbeiten-Formular ändern. Zwei Verträge dürfen darum gleich heißen — die Metazeile
        // nennt Art, Anbieter und Nummer und hält sie auseinander.
        var name = capitalForming ? $"{provider}" : label;

        var policy = new Policy
        {
            Kind = kind,
            IsCapitalForming = capitalForming,
            Name = name,
            Provider = provider,
            PolicyNumber = Value(values, "number")?.Trim(),
            Premium = ParseMoney(Value(values, "premium")) ?? 0m,
            AccountId = ParseInt(Value(values, "account")),
            StartsOn = ParseDate(Value(values, "startsOn")),
        };

        if (capitalForming)
        {
            if (CapitalValue(policy, values) is { } problem)
            {
                return problem;
            }

            // Ein Statusbericht ist ein Jahresrhythmus: aus dem letzten entsteht die Erinnerung
            // an den nächsten.
            if (ParseDate(Value(values, "report")) is { } report)
            {
                policy.NoticeReminderOn = report.AddYears(1);
            }
        }
        else
        {
            policy.PremiumInterval = Enum.TryParse<PremiumInterval>(Value(values, "interval"), out var interval)
                ? interval
                : PremiumInterval.Yearly;
            policy.EndsOn = ParseDate(Value(values, "endsOn"));
            policy.SumInsured = ParseMoney(Value(values, "sumInsured"));
            policy.NoticePeriodMonths = ParseInt(Value(values, "notice")) ?? 0;
            policy.CostGroup = Value(values, "costGroup")?.Trim();
        }

        // Erst hier, nicht vor der Verzweigung: Das Ende wird im Absicherungszweig gesetzt,
        // und eine Prüfung davor sähe immer ein leeres Ende. Verdreht ergäbe die Spanne null
        // Monate — eine Position, die im Steuerbericht ohne Grund fehlt.
        if (policy.StartsOn is { } ab && policy.EndsOn is { } bis && bis < ab)
        {
            return Fail("startsOn", "Der Vertragsbeginn liegt nach dem Vertragsende.");
        }

        db.Policies.Add(policy);
        await db.SaveChangesAsync(ct);

        if (capitalForming)
        {
            await RecordAsync(policy, ct);
            await db.SaveChangesAsync(ct);
        }

        return Ok(policy.Id, $"/police/{policy.Id}");
    }

    /// <summary>
    /// Wert, Bestandteile und Stichtag eines wertbildenden Vertrags.
    /// </summary>
    /// <remarks>
    /// <para>Die Bestandteile zuerst: sind sie gefüllt, rechnet die Anwendung die Summe und
    /// schreibt sie ins Wertfeld — Abschnitt 19.5. Eine Kopfzahl, die neben ihrer eigenen Summe
    /// steht und ihr widerspricht, wäre die schlimmere Variante.</para>
    /// <para>Anlegen und Ändern teilen sich diese Stelle; zweimal gerechnet liefen sie
    /// irgendwann auseinander, und die Maske nähme beim Anlegen Zahlen an, aus denen sie nichts
    /// macht.</para>
    /// </remarks>
    private static CreateResultDto? CapitalValue(
        Policy policy, IReadOnlyDictionary<string, string?> values)
    {
        policy.BaseValue = ParseMoney(Value(values, "baseValue"));
        policy.AccruedBonus = ParseMoney(Value(values, "accruedBonus"));

        var summe = policy.BaseValue is null && policy.AccruedBonus is null
            ? (decimal?)null
            : (policy.BaseValue ?? 0m) + (policy.AccruedBonus ?? 0m);

        if ((summe ?? ParseMoney(Value(values, "value"))) is not { } value)
        {
            return Fail("value", "Erreichter Wert fehlt — trage ihn ein oder seine Bestandteile darüber.");
        }

        if (ParseDate(Value(values, "asOf")) is not { } asOf)
        {
            return Fail("asOf", "Stichtag ist kein Datum");
        }

        policy.CurrentValue = value;
        policy.ValuationDate = asOf;
        policy.MaturesOn = ParseDate(Value(values, "maturesOn"));
        return null;
    }

    /// <summary>
    /// Schreibt den erfassten Stand in die Berichtsreihe des Vertrags.
    /// </summary>
    /// <remarks>
    /// Auch von Hand gepflegte Stände sind Stände. Ohne diesen Eintrag überschriebe jede
    /// Bearbeitung den vorigen Wert spurlos, und ein Vertrag, den niemand einliest, bekäme nie
    /// einen Verlauf — obwohl jemand ihn Jahr für Jahr gepflegt hat.
    /// </remarks>
    private Task RecordAsync(Policy policy, CancellationToken ct)
        => (policy.CurrentValue, policy.ValuationDate) is ({ } wert, { } stichtag)
            ? PolicyService.RecordReportAsync(
                db, clock, policy.Id, stichtag, wert, "erfasst", ct,
                policy.BaseValue, policy.AccruedBonus)
            : Task.CompletedTask;

    // ── Immobilie ──────────────────────────────────────────────────────────────────────────

    private async Task<CreateFormDto> PropertyFormAsync(CancellationToken ct)
    {
        var loans = await db.Loans.AsNoTracking()
            .OrderBy(l => l.Name)
            .Select(l => new CreateOptionDto
            {
                Value = l.Id.ToString(),
                Label = l.Name,
                Hint = l.Lender,
            })
            .ToListAsync(ct);

        return new CreateFormDto
        {
            Type = CreateObjectType.Property,
            Kicker = "Neu",
            Title = "Immobilie anlegen",
            SubmitLabel = "Immobilie anlegen",
            Hint = "Ein bestehendes Darlehen wird verknüpft, nicht kopiert — es bleibt unter Finanzierungen.",
            Fields =
            [
                Text("name", "Bezeichnung", required: true, placeholder: "z. B. Haus Hauptstraße 118"),
                Text("address", "Adresse", required: false),
                Choice("kind", "Typ", required: false,
                [
                    new() { Value = nameof(PropertyKind.House), Label = "Haus" },
                    new() { Value = nameof(PropertyKind.Apartment), Label = "Wohnung" },
                    new() { Value = nameof(PropertyKind.Land), Label = "Grundstück" },
                    new() { Value = nameof(PropertyKind.Other), Label = "Sonstiges" },
                ], defaultValue: nameof(PropertyKind.House)),
                Date("purchase", "Kauf", required: true),
                Money("market", "Marktwert", required: false),
                Reference("loan", "Bestehendes Darlehen", required: false, loans),

                // Beide nur für den Objektbericht: die Fläche ist der Nenner der €/m²-Zahl, die
                // Rücklage der Posten, der zu den Objektkosten zählt und das Konto nicht verlässt.
                Number("area", "Wohnfläche in m²", required: false,
                    help: "Ohne sie nennt der Objektbericht keine €/m²-Zahl."),
                Money("reserve", "Instandhaltungsrücklage je Monat", required: false,
                    help: "Zählt zu den Objektkosten und verlässt das Konto nicht."),

                .. await ShareFieldsAsync(ct),
            ],
        };
    }

    /// <summary>
    /// Die Beteiligung am Objekt: je Person Eigentumsanteil und eingebrachtes Eigenkapital.
    /// </summary>
    /// <remarks>
    /// <para>Nur bei mehr als einer schreibberechtigten Person im Haushalt — allein besitzt man
    /// nichts zu Anteilen, und zwei leere Felder wären dort nur Ballast.</para>
    /// <para>Alle Anteile leer heißt: das Objekt gehört dem Haushalt, und der ganze Wert zählt.
    /// Stehen Anteile, müssen sie 100 % ergeben; sonst rechnete das Vermögen mit einer
    /// Teilsumme, ohne dass es jemand merkt.</para>
    /// </remarks>
    private async Task<List<CreateFieldDto>> ShareFieldsAsync(CancellationToken ct)
    {
        var personen = await ShareUsersAsync(ct);

        if (personen.Count < 2)
        {
            return [];
        }

        var felder = new List<CreateFieldDto>();

        foreach (var person in personen)
        {
            felder.Add(Number($"share.{person.Id}", $"Eigentumsanteil {person.Name}", required: false,
                help: "in Prozent — die Anteile eines Objekts ergeben zusammen 100"));

            felder.Add(Money($"equity.{person.Id}", $"Eigenkapital beim Kauf {person.Name}",
                required: false,
                help: "einmalig eingebracht. Daraus entsteht der Ausgleichsstand."));
        }

        return felder;
    }

    /// <summary>Wer als Beteiligter in Frage kommt.</summary>
    /// <remarks>
    /// Nur Eigentümer und Mitglieder: ein Lesezugriff — das Steuerbüro — besitzt keine
    /// Immobilie mit.
    /// </remarks>
    private async Task<List<User>> ShareUsersAsync(CancellationToken ct)
        => await db.Users.AsNoTracking()

            // Benutzer tragen keinen Mandantenfilter — sie werden gebraucht, bevor ein Haushalt
            // feststeht, und ihre Abfragen müssen die Bedingung deshalb selbst mitbringen.
            // Diese hier tat es nicht: Das Anlegeformular führte die Namen fremder Haushalte
            // auf, und die Anteilsfelder heißen nach der Benutzerkennung — ein Eigentumsanteil
            // wäre auf eine Person außerhalb des Haushalts buchbar gewesen.
            .Where(u => u.HouseholdId == db.CurrentHouseholdId)
            .Where(u => u.Role == HouseholdRole.Owner || u.Role == HouseholdRole.Member)
            .OrderBy(u => u.Id)
            .ToListAsync(ct);

    private async Task<CreateResultDto> CreatePropertyAsync(
        IReadOnlyDictionary<string, string?> values, CancellationToken ct)
    {
        var name = Value(values, "name")!.Trim();

        if (ParseDate(Value(values, "purchase")) is not { } purchase)
        {
            return Fail("purchase", "Kauf ist kein Datum");
        }

        if (await db.Properties.AnyAsync(p => p.Name == name, ct))
        {
            return Fail("name", $"Eine Immobilie „{name}“ besteht bereits.");
        }

        var property = new Property
        {
            Name = name,
            Address = Value(values, "address")?.Trim(),
            Kind = Enum.TryParse<PropertyKind>(Value(values, "kind"), out var kind) ? kind : PropertyKind.House,
            PurchaseDate = purchase,
            MarketValue = ParseMoney(Value(values, "market")) ?? 0m,
            LoanId = ParseInt(Value(values, "loan")),
            LivingArea = ParseMoney(Value(values, "area")),
            MonthlyReserve = ParseMoney(Value(values, "reserve")),
        };

        if (await ApplySharesAsync(property, values, ct) is { } problem)
        {
            return problem;
        }

        db.Properties.Add(property);
        await db.SaveChangesAsync(ct);

        return Ok(property.Id, $"/wohnen/{property.Id}");
    }

    /// <summary>
    /// Übernimmt die Anteile am Objekt und prüft ihre Summe.
    /// </summary>
    /// <remarks>
    /// <para><b>Entweder ganz oder gar nicht.</b> Stehen Anteile, müssen sie 100 % ergeben — die
    /// Anwendung speichert sonst nicht. Mit 90 % gerechnet fehlte ein Zehntel des Objekts in
    /// jeder Vermögenssumme, und niemand sähe es der Zahl an.</para>
    /// <para>Eigenkapital ohne Anteil wird abgewiesen: es gehört zu einem Anteil, sonst lässt
    /// sich kein Ausgleich daraus rechnen.</para>
    /// </remarks>
    private async Task<CreateResultDto?> ApplySharesAsync(
        Property property, IReadOnlyDictionary<string, string?> values, CancellationToken ct)
    {
        var personen = await ShareUsersAsync(ct);

        if (personen.Count < 2)
        {
            return null;
        }

        var anteile = new List<PropertyShare>();

        foreach (var person in personen)
        {
            var prozent = ParseMoney(Value(values, $"share.{person.Id}"));
            var eigenkapital = ParseMoney(Value(values, $"equity.{person.Id}")) ?? 0m;

            if (prozent is null && eigenkapital > 0m)
            {
                return Fail($"share.{person.Id}",
                    $"Ohne Eigentumsanteil lässt sich das Eigenkapital von {person.Name} nicht zuordnen.");
            }

            if (prozent is not { } wert || wert <= 0m)
            {
                continue;
            }

            if (wert > 100m)
            {
                return Fail($"share.{person.Id}", "Ein Anteil über 100 % gibt es nicht.");
            }

            anteile.Add(new PropertyShare
            {
                UserId = person.Id,
                Percent = wert,
                Equity = eigenkapital,
            });
        }

        if (anteile.Count == 0)
        {
            property.Shares.Clear();
            return null;
        }

        var summe = anteile.Sum(a => a.Percent);

        if (summe != 100m)
        {
            return Fail($"share.{anteile[0].UserId}",
                $"Die Eigentumsanteile ergeben {GermanNumber(summe)} % statt 100 %.");
        }

        property.Shares.Clear();
        property.Shares.AddRange(anteile);
        return null;
    }

    // ── Vertrag (Wohnen) ───────────────────────────────────────────────────────────────────

    private async Task<CreateFormDto> ContractFormAsync(CancellationToken ct)
    {
        var properties = await PropertyOptionsAsync(ct);

        return new CreateFormDto
        {
            Type = CreateObjectType.Contract,
            Kicker = "Neu",
            Title = "Vertrag anlegen",
            SubmitLabel = "Vertrag anlegen",
            Fields =
            [
                Text("provider", "Anbieter", required: true, placeholder: "z. B. Stadtwerke Musterstadt"),

                // Freier Text statt der acht festen Arten.
                //
                // Die Auswahl kannte Strom, Gas, Wasser, Internet, Mobilfunk, Abfall, Wartung
                // und Sonstiges — und sonst nichts. Eine Kontoführungsgebühr hieß damit
                // „Sonstiges“, im Fixkostenbericht wie überall, und eine zweite Gebühr bei
                // derselben Bank ließ sich gar nicht erst anlegen: Die Doppelprüfung läuft über
                // Bezeichnung und Anbieter, und beide hießen „Sonstiges“.
                //
                // Geprüft wurde die Auswahl ohnehin nie — über die Schnittstelle ging jeder
                // Text durch. Die Beschränkung saß allein im Formular und kostete nur die, die
                // es benutzten.
                Text("name", "Bezeichnung", required: true,
                    placeholder: "z. B. Strom, Abfall, Kontoführung",
                    help: "Der Name, unter dem der Vertrag in den Fixkosten steht."),
                Text("number", "Vertragsnummer", required: false),
                Money("amount", "Betrag je Zahlung", required: true,
                    help: "So, wie er vom Konto abgeht — nicht umgerechnet."),
                Choice("rhythm", "Zahlungsweise", required: false,
                [
                    new() { Value = nameof(PremiumInterval.Monthly), Label = "monatlich" },
                    new() { Value = nameof(PremiumInterval.Quarterly), Label = "vierteljährlich" },
                    new() { Value = nameof(PremiumInterval.HalfYearly), Label = "halbjährlich" },
                    new() { Value = nameof(PremiumInterval.Yearly), Label = "jährlich" },
                ], defaultValue: nameof(PremiumInterval.Monthly)),
                Reference("account", "Bankkonto", required: false, await AccountOptionsAsync(ct)),
                Reference("property", "Immobilie", required: false, properties),
                Flag("objekt", "Kosten zählen", "objektbezogen", "Lebenshaltung",
                    help: "Objektbezogen zählt in die Objektkosten und in €/m². "
                          + "Der Internetanschluss hängt am Haus und zieht doch mit um.",
                    defaultOn: true),
                // Der Bereich stand bisher nicht im Formular und blieb deshalb immer auf
                // „Wohnen“ — der Vorgabe der Entität. Eine Bankgebühr trug damit die
                // Anmerkung „Wohnen“, und niemand konnte es ändern.
                Choice("bereich", "Bereich", required: false,
                [
                    new() { Value = nameof(DocumentArea.Housing), Label = "Wohnen" },
                    new() { Value = nameof(DocumentArea.Finance), Label = "Finanzen" },
                    new() { Value = nameof(DocumentArea.Insurance), Label = "Versicherung" },
                    new() { Value = nameof(DocumentArea.Health), Label = "Gesundheit" },
                    new() { Value = nameof(DocumentArea.Vehicle), Label = "Fahrzeuge" },
                    new() { Value = nameof(DocumentArea.Work), Label = "Arbeit" },
                    new() { Value = nameof(DocumentArea.Personal), Label = "Persönlich" },
                    new() { Value = nameof(DocumentArea.Other), Label = "Sonstiges" },
                ], defaultValue: nameof(DocumentArea.Housing),
                    help: "Steht als Anmerkung am Posten und gilt, solange keine Kostenart "
                          + "gepflegt ist."),
                Text("costGroup", "Kostenart", required: false,
                    placeholder: "z. B. Wohnen, Streaming, Mobilfunk"),
                Number("notice", "Kündigungsfrist in Monaten", required: false,
                    help: "Wirkt nur zusammen mit dem Tag darunter: Aus beiden entsteht der "
                          + "letzte Tag, an dem noch gekündigt werden kann."),

                // Der Kündigungstag hatte Leser und keinen Schreiber: Er kam allein aus den
                // Startdaten herein, und was dort nicht stand, war nicht nachzutragen. Damit
                // war auch die Frist darüber wirkungslos - sie wird von diesem Tag
                // zurückgerechnet, und ohne ihn gibt es nichts, wovon.
                Date("noticeTo", "Kündigung möglich zum", required: false,
                    help: "Der Tag, zu dem der Vertrag endet, wenn rechtzeitig gekündigt wird."),

                // Beide Daten standen bisher in keiner Maske. Der Beginn kam nur beim
                // Übernehmen eines Vertragsschreibens herein, das Ende von nirgends — es war
                // ein Feld mit Lesern und ohne Schreiber. Für einen Vertrag, der vorbei ist,
                // gab es damit keine Möglichkeit, das zu sagen.
                Date("startsOn", "Vertragsbeginn", required: false,
                    help: "Ab wann der Vertrag gilt. Ein übernommenes Vertragsschreiben "
                          + "setzt ihn auch von selbst."),
                Date("endsOn", "Vertragsende", required: false,
                    help: "Der letzte Tag, an dem er gilt. Danach zählt er in keiner "
                          + "Kostensumme mehr mit — er verschwindet aber nicht."),
            ],
        };
    }

    private async Task<CreateResultDto> CreateContractAsync(
        IReadOnlyDictionary<string, string?> values, CancellationToken ct)
    {
        var provider = Value(values, "provider")!.Trim();
        var name = Value(values, "name")!.Trim();

        if (ParseMoney(Value(values, "amount")) is not { } amount)
        {
            return Fail("amount", "Abschlag ist kein Betrag");
        }

        if (await db.Contracts.AnyAsync(c => c.Name == name && c.Provider == provider, ct))
        {
            return Fail("provider", $"Ein Vertrag „{name}“ bei „{provider}“ besteht bereits.");
        }

        var objektbezogen = Flagged(values, "objekt", fallback: true);
        if (await ObjektBrauchtObjektAsync(values, objektbezogen, ct) is { } widerspruch)
        {
            return widerspruch;
        }

        if (Laufzeit(values, out var beginn, out var ende) is { } verdreht)
        {
            return verdreht;
        }

        var contract = new Contract
        {
            Name = name,
            Provider = provider,
            ContractNumber = Value(values, "number")?.Trim(),
            Amount = amount,
            PaymentInterval = Rhythm(values, PremiumInterval.Monthly),
            Area = Bereich(values, DocumentArea.Housing),
            AccountId = ParseInt(Value(values, "account")),
            PropertyId = ParseInt(Value(values, "property")),
            PropertyRelated = objektbezogen,
            CostGroup = Value(values, "costGroup")?.Trim(),
            NoticePeriodMonths = ParseInt(Value(values, "notice")) ?? 0,
            NoticeToDate = ParseDate(Value(values, "noticeTo")),
            StartsOn = beginn,
            EndsOn = ende,
        };

        db.Contracts.Add(contract);
        await db.SaveChangesAsync(ct);

        return Ok(contract.Id, $"/vertraege/{contract.Id}");
    }

    /// <summary>
    /// Die gewählte Zahlungsweise. Ohne Angabe bleibt die bisherige stehen.
    /// </summary>
    /// <remarks>
    /// Ein fehlender Wert darf nicht „monatlich“ bedeuten: Ein Formular, das das Feld nicht
    /// mitschickt, machte sonst aus einer Jahresrechnung stillschweigend eine Monatsrechnung —
    /// und zwölffachte sie in jeder Hochrechnung.
    /// </remarks>
    private static PremiumInterval Rhythm(
        IReadOnlyDictionary<string, string?> values, PremiumInterval fallback)
        => Enum.TryParse<PremiumInterval>(Value(values, "rhythm"), out var takt) ? takt : fallback;

    /// <summary>
    /// Der gewählte Bereich. Ohne Angabe bleibt der bisherige stehen.
    /// </summary>
    /// <remarks>
    /// Dieselbe Vorsicht wie beim Takt: Ein Formular, das das Feld nicht mitschickt, darf
    /// einen gepflegten Bereich nicht stillschweigend auf „Wohnen“ zurücksetzen.
    /// </remarks>
    private static DocumentArea Bereich(
        IReadOnlyDictionary<string, string?> values, DocumentArea fallback)
        => Enum.TryParse<DocumentArea>(Value(values, "bereich"), out var bereich) ? bereich : fallback;

    // ── Budget ─────────────────────────────────────────────────────────────────────────────

    private async Task<CreateFormDto> BudgetFormAsync(CancellationToken ct)
    {
        // Nur Ausgabekategorien: ein Budget für Einnahmen ergibt keinen Sinn.
        var categories = await db.Categories.AsNoTracking()
            .Where(c => c.Direction == CategoryDirection.Expense)
            .OrderBy(c => c.Name)
            .Select(c => new CreateOptionDto { Value = c.Id.ToString(), Label = c.Name })
            .ToListAsync(ct);

        return new CreateFormDto
        {
            Type = CreateObjectType.Budget,
            Kicker = "Neu",
            Title = "Budget anlegen",
            SubmitLabel = "Budget anlegen",
            Fields =
            [
                Reference("category", "Kategorie", required: true, categories),
                Money("amount", "Betrag", required: true),
                Choice("period", "Zeitraum", required: false,
                [
                    new() { Value = nameof(PeriodScope.Month), Label = "je Monat" },
                    new() { Value = nameof(PeriodScope.Quarter), Label = "je Quartal" },
                    new() { Value = nameof(PeriodScope.Year), Label = "je Jahr" },
                ], defaultValue: nameof(PeriodScope.Month)),
                Date("validFrom", "Gilt ab", required: false, defaultValue: FirstOfMonth(clock.Today)),
                Choice("warn", "Warnschwelle", required: false,
                [
                    new() { Value = "80", Label = "80 %" },
                    new() { Value = "90", Label = "90 %" },
                    new() { Value = "100", Label = "100 %" },
                ], defaultValue: "90"),
            ],
        };
    }

    private async Task<CreateResultDto> CreateBudgetAsync(
        IReadOnlyDictionary<string, string?> values, CancellationToken ct)
    {
        if (ParseInt(Value(values, "category")) is not { } categoryId)
        {
            return Fail("category", "Kategorie fehlt");
        }

        var category = await db.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == categoryId, ct);
        if (category is null)
        {
            return Fail("category", "Diese Kategorie gibt es nicht.");
        }

        if (ParseMoney(Value(values, "amount")) is not { } amount)
        {
            return Fail("amount", "Betrag ist kein Betrag");
        }

        // Zwei Budgets auf dieselbe Kategorie hieße zwei Wahrheiten über dasselbe Geld.
        if (await db.Budgets.AnyAsync(b => b.CategoryId == categoryId, ct))
        {
            return Fail("category", $"Budget für {category.Name} besteht bereits");
        }

        var period = Enum.TryParse<PeriodScope>(Value(values, "period"), out var parsed)
            ? parsed
            : PeriodScope.Month;

        // Intern wird immer je Monat geführt; Quartal und Jahr rechnen herunter.
        var perMonth = period switch
        {
            PeriodScope.Quarter => amount / 3m,
            PeriodScope.Year => amount / 12m,
            _ => amount,
        };

        var budget = new Budget
        {
            Name = category.Name,
            CategoryId = categoryId,
            PlannedPerMonth = Math.Round(perMonth, 2, MidpointRounding.AwayFromZero),
            Period = period,
            ValidFrom = ParseDate(Value(values, "validFrom")),
            WarnThresholdPercent = ParseInt(Value(values, "warn")) ?? 90,
            SortOrder = await db.Budgets.CountAsync(ct) + 1,
        };

        db.Budgets.Add(budget);
        await db.SaveChangesAsync(ct);

        return Ok(budget.Id, "/budgets");
    }

    // ── Fahrzeug ───────────────────────────────────────────────────────────

    /// <summary>
    /// Das Formular eines offenen Postens.
    /// </summary>
    /// <remarks>
    /// <para>Die Fälligkeit ist Pflicht, und sie wird nicht vorgeschlagen. An ihr hängt die
    /// ganze Nachverfolgung: Der Vorgang meldet sich, wenn sie näher rückt, und gilt als
    /// überfällig, wenn sie vorbei ist. Ein geratenes Datum — etwa das Belegdatum — ließe einen
    /// Posten am Tag seiner Erfassung überfällig aussehen oder, schlimmer, gar nicht.</para>
    /// <para>Der Empfänger ist kein Pflichtfeld, aber der Hinweis sagt, was er bewirkt: Ohne ihn
    /// sucht die Zahlungssuche nur über den Betrag.</para>
    /// </remarks>
    private static CreateFormDto InvoiceForm() => new()
    {
        Type = CreateObjectType.Invoice,
        Kicker = "Neu",
        Title = "Offenen Posten anlegen",
        SubmitLabel = "Posten anlegen",
        Hint = "Eine Rechnung, die auf ihre Zahlung wartet. Sie steht unter Vorgänge, bis die "
               + "Zahlung zugeordnet oder bestätigt ist.",
        Fields =
        [
            Text("subject", "Betreff", required: true, placeholder: "z. B. Sanitärarbeiten Bad"),
            Text("payee", "Empfänger", required: false, placeholder: "z. B. Musterelektro",
                help: "Wonach die Zahlungssuche im Verwendungszweck sucht. Fehlt er, bleibt nur der Betrag."),
            Money("amount", "Betrag", required: true),
            Date("issued", "Rechnungsdatum", required: true),
            Date("due", "Fällig am", required: true,
                help: "Steht auf der Rechnung. Ungeraten — an diesem Tag misst sich, ob der Posten überfällig ist."),
            Text("number", "Rechnungsnummer", required: false),
        ],
    };

    private async Task<CreateResultDto> CreateInvoiceAsync(
        IReadOnlyDictionary<string, string?> values, CancellationToken ct)
    {
        if (ParseMoney(Value(values, "amount")) is not { } betrag || betrag <= 0m)
        {
            return Fail("amount", "Der Betrag muss größer als null sein");
        }

        if (ParseDate(Value(values, "issued")) is not { } ausgestellt)
        {
            return Fail("issued", "Rechnungsdatum ist kein Datum");
        }

        if (ParseDate(Value(values, "due")) is not { } faellig)
        {
            return Fail("due", "Fälligkeit ist kein Datum");
        }

        // Eine Fälligkeit vor dem Rechnungsdatum ist keine Frist, sondern ein Vertipper. Sie
        // stillschweigend zu nehmen hiesse, den Posten sofort als überfällig zu zeigen.
        if (faellig < ausgestellt)
        {
            return Fail("due", "Die Fälligkeit liegt vor dem Rechnungsdatum");
        }

        var invoice = new Invoice
        {
            Subject = Value(values, "subject")!.Trim(),
            Payee = Value(values, "payee")?.Trim(),
            Number = Value(values, "number")?.Trim(),
            Amount = betrag,
            IssuedOn = ausgestellt,
            DueOn = faellig,
            Status = InvoiceStatus.Open,
        };

        db.Invoices.Add(invoice);
        await db.SaveChangesAsync(ct);

        return Ok(invoice.Id, $"/rechnungen/{invoice.Id}");
    }

    private async Task<CreateResultDto> UpdateInvoiceAsync(
        int id, IReadOnlyDictionary<string, string?> values, CancellationToken ct)
    {
        var invoice = await db.Invoices.FirstOrDefaultAsync(i => i.Id == id, ct);
        if (invoice is null)
        {
            return Fail(null, "Diesen offenen Posten gibt es nicht");
        }

        if (ParseMoney(Value(values, "amount")) is not { } betrag || betrag <= 0m)
        {
            return Fail("amount", "Der Betrag muss größer als null sein");
        }

        if (ParseDate(Value(values, "issued")) is not { } ausgestellt)
        {
            return Fail("issued", "Rechnungsdatum ist kein Datum");
        }

        if (ParseDate(Value(values, "due")) is not { } faellig)
        {
            return Fail("due", "Fälligkeit ist kein Datum");
        }

        if (faellig < ausgestellt)
        {
            return Fail("due", "Die Fälligkeit liegt vor dem Rechnungsdatum");
        }

        invoice.Subject = Value(values, "subject")!.Trim();
        invoice.Payee = Value(values, "payee")?.Trim();
        invoice.Number = Value(values, "number")?.Trim();
        invoice.Amount = betrag;
        invoice.IssuedOn = ausgestellt;
        invoice.DueOn = faellig;

        await db.SaveChangesAsync(ct);
        return Ok(invoice.Id, $"/rechnungen/{invoice.Id}");
    }

    /// <summary>
    /// Das Formular einer Anschaffung.
    /// </summary>
    /// <remarks>
    /// Fünf Felder, von denen zwei Pflicht sind. Was ein Lieferschein hergibt, steht darauf:
    /// was es ist, wann es kam, von wem, was es kostete. Die Garantiefrist wird gefragt und
    /// nicht gerechnet — zwei Jahre sind die Regel, aber Verlängerungen und Gebrauchtkäufe
    /// sind es auch, und eine gerechnete Frist sähe aus wie eine abgelesene.
    /// </remarks>
    private async Task<CreateFormDto> PurchaseFormAsync(CancellationToken ct) => new()
    {
        Type = CreateObjectType.Purchase,
        Kicker = "Neu",
        Title = "Anschaffung anlegen",
        SubmitLabel = "Anschaffung anlegen",
        Hint = "Für Gegenstände, an denen Papiere hängen: Lieferschein, Rechnung, Garantiekarte.",
        Fields =
        [
            Text("name", "Bezeichnung", required: true, placeholder: "z. B. Waschmaschine"),
            Date("purchase", "Kaufdatum", required: true),
            Text("vendor", "Händler", required: false, placeholder: "z. B. Musterelektro"),
            Money("price", "Kaufpreis", required: false),
            Date("warranty", "Garantie bis", required: false,
                help: "Steht auf dem Beleg. Ungerechnet — eine gerechnete Frist sähe aus wie eine abgelesene."),

            // Freiwillig: Ein Bodenbelag gehört an das Haus, ein Fernseher zieht mit um. Nur
            // was hier steht, zählt dort zu den Investitionen — ein Stichtag entschiede es
            // sonst für den Benutzer, und zwar falsch: Der Einbaukühlschrank wurde neun Tage
            // vor dem Kaufdatum der Immobilie gekauft, und zwar für sie.
            Reference("property", "Immobilie", required: false, await PropertyOptionsAsync(ct),
                help: "Zählt dann dort zu den Investitionen, getrennt von den laufenden Kosten."),
            Text("note", "Notiz", required: false),
        ],
    };

    private async Task<CreateResultDto> CreatePurchaseAsync(
        IReadOnlyDictionary<string, string?> values, int? ausBuchung, CancellationToken ct)
    {
        if (ParseDate(Value(values, "purchase")) is not { } gekauft)
        {
            return Fail("purchase", "Kaufdatum ist kein Datum");
        }

        var purchase = new Purchase
        {
            Name = Value(values, "name")!.Trim(),
            PurchaseDate = gekauft,
            Vendor = Value(values, "vendor")?.Trim(),
            Price = ParseMoney(Value(values, "price")),
            WarrantyUntil = ParseDate(Value(values, "warranty")),
            Note = Value(values, "note")?.Trim(),
            PropertyId = ParseInt(Value(values, "property")),

            // Nur, wenn es die Buchung wirklich gibt und sie ein Abgang ist. Eine Kennziffer
            // aus der Adresszeile zu übernehmen, ohne sie zu prüfen, hinge die Anschaffung an
            // einer Buchung, die niemand gesehen hat.
            TransactionId = ausBuchung is { } id
                            && await db.Transactions.AnyAsync(t => t.Id == id && t.Amount < 0m, ct)
                ? ausBuchung
                : null,
            CreatedAt = clock.Now,
            UpdatedAt = clock.Now,
        };

        db.Purchases.Add(purchase);
        await db.SaveChangesAsync(ct);

        return Ok(purchase.Id, $"/anschaffungen/{purchase.Id}");
    }

    private async Task<CreateResultDto> UpdatePurchaseAsync(
        int id, IReadOnlyDictionary<string, string?> values, CancellationToken ct)
    {
        var purchase = await db.Purchases.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (purchase is null)
        {
            return Fail(null, "Diese Anschaffung gibt es nicht mehr.");
        }

        if (ParseDate(Value(values, "purchase")) is not { } gekauft)
        {
            return Fail("purchase", "Kaufdatum ist kein Datum");
        }

        purchase.Name = Value(values, "name")!.Trim();
        purchase.PurchaseDate = gekauft;
        purchase.Vendor = Value(values, "vendor")?.Trim();
        purchase.Price = ParseMoney(Value(values, "price"));
        purchase.WarrantyUntil = ParseDate(Value(values, "warranty"));
        purchase.Note = Value(values, "note")?.Trim();
        purchase.PropertyId = ParseInt(Value(values, "property"));
        purchase.UpdatedAt = clock.Now;

        await db.SaveChangesAsync(ct);
        return Ok(purchase.Id, $"/anschaffungen/{purchase.Id}");
    }

    private async Task<CreateFormDto> VehicleFormAsync(CancellationToken ct)
    {
        // Nur Kfz-Verträge zur Auswahl — eine Hausratversicherung gehört nicht ans Auto.
        var policies = await db.Policies.AsNoTracking()
            .Where(p => p.Kind == PolicyKind.Vehicle)
            .OrderBy(p => p.Name)
            .Select(p => new CreateOptionDto { Value = p.Id.ToString(), Label = p.Name, Hint = p.Provider })
            .ToListAsync(ct);

        // Auch beendete Verhältnisse stehen zur Wahl: sonst verschwände beim Bearbeiten die
        // Verknüpfung eines Wagens, dessen Stelle ausgelaufen ist, still aus dem Formular.
        var employments = await db.Employments.AsNoTracking()
            .OrderByDescending(e => e.IsActive).ThenBy(e => e.Employer)
            .Select(e => new CreateOptionDto
            {
                Value = e.Id.ToString(),
                Label = e.Employer,
                Hint = e.IsActive ? e.Position : "beendet",
            })
            .ToListAsync(ct);

        return new CreateFormDto
        {
            Type = CreateObjectType.Vehicle,
            Kicker = "Neu",
            Title = "Fahrzeug anlegen",
            SubmitLabel = "Fahrzeug anlegen",
            Hint = "Die Kfz-Versicherung wird verknüpft, nicht kopiert — sie bleibt unter "
                   + "Absicherung. Beim Dienstwagen rechnet der Bruttolistenpreis den geldwerten "
                   + "Vorteil nach der 1-%-Regelung.",
            Fields =
            [
                Text("name", "Bezeichnung", required: true, placeholder: "z. B. Opel Astra Sports Tourer"),
                Text("plate", "Kennzeichen", required: true, placeholder: "HD-OA 17"),
                Choice("usage", "Typ", required: false,
                [
                    new() { Value = "Erstwagen", Label = "Erstwagen" },
                    new() { Value = "Zweitwagen", Label = "Zweitwagen" },
                    new() { Value = "Dienstwagen", Label = "Dienstwagen" },
                ]),
                Date("first", "Erstzulassung", required: false),
                Number("mileage", "Kilometerstand", required: false),
                Reference("policy", "Versicherung verknüpfen", required: false, policies),
                Money("listPrice", "Bruttolistenpreis", required: false,
                    help: "Nur beim Dienstwagen. Der Listenpreis des Herstellers samt "
                          + "Sonderausstattung und Umsatzsteuer — nicht der Kaufpreis, Rabatte "
                          + "mindern ihn nicht. Ohne ihn wird kein geldwerter Vorteil gerechnet."),
                Choice("taxShare", "Versteuerung", required: false,
                [
                    new() { Value = "100", Label = "Voll · 1 % je Monat" },
                    new() { Value = "50", Label = "Hybrid · 0,5 % je Monat" },
                    new() { Value = "25", Label = "Elektro · 0,25 % je Monat" },
                ], defaultValue: "100",
                    help: "Gemindert wird die Bemessungsgrundlage, nicht der Satz — der "
                          + "Zuschlag für den Arbeitsweg sinkt deshalb im selben Verhältnis."),
                Reference("employment", "Arbeitsverhältnis", required: false, employments),
            ],
        };
    }

    private async Task<CreateResultDto> CreateVehicleAsync(
        IReadOnlyDictionary<string, string?> values, CancellationToken ct)
    {
        var name = Value(values, "name")!.Trim();
        var plate = Value(values, "plate")!.Trim();

        if (await db.Vehicles.AnyAsync(v => v.Plate == plate, ct))
        {
            return Fail("plate", $"Ein Fahrzeug mit Kennzeichen „{plate}“ besteht bereits.");
        }

        var listenpreis = ParseMoney(Value(values, "listPrice"));

        var vehicle = new Vehicle
        {
            Name = name,
            Plate = plate,
            Usage = Value(values, "usage")?.Trim(),
            FirstRegistration = ParseDate(Value(values, "first")),
            Mileage = ParseInt(Value(values, "mileage")),
            PolicyId = ParseInt(Value(values, "policy")),
            GrossListPrice = listenpreis,
            TaxableSharePercent = Share(listenpreis, values),
            EmploymentId = ParseInt(Value(values, "employment")),
        };

        db.Vehicles.Add(vehicle);
        await db.SaveChangesAsync(ct);

        return Ok(vehicle.Id, $"/fahrzeuge/{vehicle.Id}");
    }

    // ── Arbeit & Beruf ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Das Arbeitsverhältnis. Vier Pflichtfelder, der Rest darf fehlen.
    /// </summary>
    /// <remarks>
    /// Das Nettogehalt ist ausdrücklich freiwillig: fehlt es, schätzt die Anzeige und sagt, dass
    /// sie schätzt. Es zum Pflichtfeld zu machen hieße, eine Zahl zu erzwingen, die auf dem
    /// Zettel steht, den man gerade nicht hat.
    /// </remarks>
    private static CreateFormDto EmploymentForm() => new()
    {
        Type = CreateObjectType.Employment,
        Kicker = "Neu",
        Title = "Arbeitsverhältnis anlegen",
        SubmitLabel = "Arbeitsverhältnis anlegen",
        Hint = "Die Lohnzahlung bleibt die Buchung auf dem Konto — sie wird hier nur zugeordnet, "
               + "nicht noch einmal gebucht.",
        Fields =
        [
            Text("employer", "Arbeitgeber", required: true, placeholder: "z. B. Nordlicht Systeme"),
            Text("position", "Position", required: false, placeholder: "z. B. Entwicklerin"),
            Choice("kind", "Beschäftigungsart", required: false,
            [
                new() { Value = nameof(EmploymentKind.Permanent), Label = "unbefristet" },
                new() { Value = nameof(EmploymentKind.FixedTerm), Label = "befristet" },
                new() { Value = nameof(EmploymentKind.PartTime), Label = "Teilzeit" },
                new() { Value = nameof(EmploymentKind.Freelance), Label = "Werkvertrag" },
            ], defaultValue: nameof(EmploymentKind.Permanent)),
            Date("start", "Vertragsbeginn", required: true),

            // Ohne Enddatum bliebe jedes Verhältnis für immer laufend — und eine Jahreslast,
            // die es nicht mehr gibt, stünde weiter in jeder Summe.
            Date("end", "Vertragsende", required: false, help: "Leer lassen, solange es läuft."),
            Number("hours", "Arbeitszeit pro Woche", required: false, help: "in Stunden"),
            Money("gross", "Bruttogehalt monatlich", required: true),
            Money("net", "Nettogehalt monatlich", required: false,
                help: "Ohne Angabe wird geschätzt und als Schätzung ausgewiesen."),
            Number("notice", "Kündigungsfrist", required: false, help: "in Monaten"),

            // Abschnitt 18.3: beide standen bisher nur im Modell und in den Demodaten. Wer den
            // Arbeitsweg nachtrug, kam an sie nicht heran — und die Entfernungspauschale im
            // Steuerjahr blieb ohne Grund leer.
            Number("commuteKm", "Entfernung zur Arbeit", required: false,
                help: "einfache Strecke in Kilometern"),
            Number("workDays", "Arbeitstage im Jahr", required: false,
                help: "Zusammen mit der Entfernung die Grundlage der Pauschale — "
                      + "ohne beides entsteht sie nicht."),
        ],
    };

    private async Task<CreateResultDto> CreateEmploymentAsync(
        IReadOnlyDictionary<string, string?> values, CancellationToken ct)
    {
        if (ParseMoney(Value(values, "gross")) is not { } gross || gross <= 0m)
        {
            return Fail("gross", "Das Bruttogehalt fehlt.");
        }

        if (ParseDate(Value(values, "start")) is not { } start)
        {
            return Fail("start", "Der Vertragsbeginn fehlt.");
        }

        var employment = new Employment { Employer = Value(values, "employer")!.Trim(), StartsOn = start };

        if (Apply(employment, values, gross) is { } problem)
        {
            return problem;
        }

        db.Employments.Add(employment);
        await db.SaveChangesAsync(ct);

        return Ok(employment.Id, "/arbeit");
    }

    private async Task<CreateResultDto> UpdateEmploymentAsync(
        int id, IReadOnlyDictionary<string, string?> values, CancellationToken ct)
    {
        var employment = await db.Employments.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (employment is null)
        {
            return Fail(null, "Das Arbeitsverhältnis gibt es nicht mehr.");
        }

        if (ParseMoney(Value(values, "gross")) is not { } gross || gross <= 0m)
        {
            return Fail("gross", "Das Bruttogehalt fehlt.");
        }

        if (ParseDate(Value(values, "start")) is not { } start)
        {
            return Fail("start", "Der Vertragsbeginn fehlt.");
        }

        employment.Employer = Value(values, "employer")!.Trim();
        employment.StartsOn = start;

        if (Apply(employment, values, gross) is { } problem)
        {
            return problem;
        }

        await db.SaveChangesAsync(ct);

        return Ok(employment.Id, "/arbeit");
    }

    /// <summary>
    /// Die Felder, die Anlegen und Ändern teilen — samt der beiden Prüfungen, die sonst
    /// zweimal dastünden und irgendwann auseinanderliefen.
    /// </summary>
    private static CreateResultDto? Apply(
        Employment employment, IReadOnlyDictionary<string, string?> values, decimal gross)
    {
        var ende = ParseDate(Value(values, "end"));

        if (ende is { } bis && bis < employment.StartsOn)
        {
            return Fail("end", "Das Vertragsende liegt vor dem Vertragsbeginn.");
        }

        var netto = ParseMoney(Value(values, "net"));

        if (netto is { } wert && wert > gross)
        {
            return Fail("net", "Das Nettogehalt kann nicht über dem Brutto liegen.");
        }

        employment.Position = Value(values, "position")?.Trim();
        employment.Kind = Enum.TryParse<EmploymentKind>(Value(values, "kind"), out var art)
            ? art
            : EmploymentKind.Permanent;
        employment.EndsOn = ende;
        employment.HoursPerWeek = ParseMoney(Value(values, "hours"));
        employment.GrossMonthly = gross;
        employment.NetMonthly = netto;
        employment.NoticePeriodMonths = ParseInt(Value(values, "notice")) ?? 0;

        if (Commute(employment, values) is { } luecke)
        {
            return luecke;
        }

        // „Beendet“ ist erst dann wahr, wenn das Datum vorbei ist. Wer heute ein Ende für
        // nächsten Monat einträgt, hat noch ein laufendes Verhältnis — die Auswertung fragt
        // ohnehin über IsRunning nach, und beides muss dasselbe sagen.
        employment.IsActive = true;

        return null;
    }

    /// <summary>
    /// Entfernung und Arbeitstage — die beiden Angaben, aus denen die Entfernungspauschale entsteht.
    /// </summary>
    /// <remarks>
    /// <para>Sie werden nur gemeinsam übernommen. Wer nur eine von beiden einträgt, bekäme sonst
    /// eine Maske, die die Eingabe annimmt, und ein Steuerjahr, in dem trotzdem nichts steht —
    /// ohne dass irgendwo stünde warum.</para>
    /// <para>Beide leer ist dagegen in Ordnung: dann gibt es diesen Weg eben nicht.</para>
    /// </remarks>
    private static CreateResultDto? Commute(
        Employment employment, IReadOnlyDictionary<string, string?> values)
    {
        var km = ParseMoney(Value(values, "commuteKm"));
        var tage = ParseInt(Value(values, "workDays"));

        if (km is { } strecke && strecke <= 0m)
        {
            return Fail("commuteKm", "Die Entfernung muss über null liegen.");
        }

        if (tage is { } anzahl && (anzahl <= 0 || anzahl > 366))
        {
            return Fail("workDays", "Ein Jahr hat zwischen einem und 366 Arbeitstagen.");
        }

        if (km is null != tage is null)
        {
            return km is null
                ? Fail("commuteKm", "Ohne Entfernung ergeben die Arbeitstage keine Pauschale.")
                : Fail("workDays", "Ohne Arbeitstage ergibt die Entfernung keine Pauschale.");
        }

        employment.CommuteKilometres = km;
        employment.WorkDaysPerYear = tage;
        return null;
    }

    /// <summary>
    /// Eine Zahl für ein <see cref="CreateFieldKind.Number"/>-Feld.
    /// </summary>
    /// <remarks>
    /// <b>Mit Punkt, nicht mit Komma.</b> Die Maske rendert Zahlenfelder als
    /// <c>&lt;input type="number"&gt;</c>, und ein solches Feld verwirft jeden Wert, der kein
    /// gültiger Fließkommawert nach HTML ist — „38,5“ kommt als <em>leeres</em> Feld heraus, und
    /// das nächste Speichern löscht die gepflegte Angabe. Genau diese Stelle hat schon einmal
    /// Werte verloren (Handoff 20, §19.4), damals bei den Wertbestandteilen einer Police.
    /// </remarks>
    private static string? NumberValue(decimal? value)
        => value?.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>Eine Zahl im Klartext einer Meldung: deutsch, ohne überflüssige Nullen.</summary>
    private static string GermanNumber(decimal value)
        => value.ToString("0.##", CultureInfo.InvariantCulture).Replace('.', ',');

    // ── Darlehen ───────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Das Anlegeformular eines Darlehens.
    /// </summary>
    /// <remarks>
    /// <para>Es hat lange gefehlt, und sein Fehlen war ein Kreis: Die Wahl „Darlehen“ im
    /// Konto-Formular führte auf den Darlehensbereich, der ohne erfasstes Darlehen auf die
    /// Übersicht der Arten verwies, und dort stand wieder nur „Konto“. Wer ein Darlehen anlegen
    /// wollte, lief im Ring, ohne je eine Maske zu sehen.</para>
    /// <para>Die sechs Felder sind genau die, aus denen <see cref="LoanService.BuildSchedule"/>
    /// den Tilgungsplan rechnet. Ein siebtes wäre eine Angabe, die niemand wiedersieht.</para>
    /// </remarks>
    private async Task<CreateFormDto> LoanFormAsync(CancellationToken ct)
        => new()
        {
            Type = CreateObjectType.Loan,
            Kicker = "Neu",
            Title = "Darlehen anlegen",
            SubmitLabel = "Darlehen anlegen",
            Hint = "Aus Restschuld, Zins und Rate entsteht der Tilgungsplan — er wird gerechnet, nicht erfasst.",
            Fields =
            [
                Text("name", "Bezeichnung", required: true, placeholder: "z. B. Immobiliendarlehen"),
                Text("lender", "Darlehensgeber", required: true, placeholder: "z. B. Sparkasse"),
                Money("debt", "Restschuld", required: true,
                    help: "Der Stand heute, positiv angegeben — nicht die ursprüngliche Summe."),
                Number("rate", "Sollzins in %", required: true,
                    help: "Nominalzins im Jahr, etwa 1,84."),
                Money("installment", "Monatsrate", required: true,
                    help: "Die ganze Rate. Zins und Tilgung trennt der Plan selbst."),
                Date("payment", "Nächste Zahlung", required: true,
                    defaultValue: FirstOfMonth(clock.Today.AddMonths(1))),
                Reference("account", "Bankkonto", required: false, await AccountOptionsAsync(ct)),
            ],
        };

    private async Task<CreateResultDto> CreateLoanAsync(
        IReadOnlyDictionary<string, string?> values, CancellationToken ct)
    {
        var name = Value(values, "name")!.Trim();

        if (await db.Loans.AnyAsync(l => l.Name == name, ct))
        {
            return Fail("name", $"Ein Darlehen „{name}“ besteht bereits.");
        }

        // Die beiden Namen stehen hier, weil der Datensatz ohne sie nicht zu bauen ist; geprüft
        // und gesetzt wird alles — auch sie — in ApplyLoan.
        var loan = new Loan { Name = name, Lender = Value(values, "lender")!.Trim() };

        if (ApplyLoan(loan, values) is { } problem)
        {
            return problem;
        }

        db.Loans.Add(loan);
        await db.SaveChangesAsync(ct);

        return Ok(loan.Id, $"/darlehen?id={loan.Id}");
    }

    private async Task<CreateResultDto> UpdateLoanAsync(
        int id, IReadOnlyDictionary<string, string?> values, CancellationToken ct)
    {
        var loan = await db.Loans.FirstOrDefaultAsync(l => l.Id == id, ct);
        if (loan is null)
        {
            return Fail(null, "Das Darlehen gibt es nicht mehr.");
        }

        if (ApplyLoan(loan, values) is { } problem)
        {
            return problem;
        }

        await db.SaveChangesAsync(ct);
        return Ok(id, $"/darlehen?id={id}");
    }

    /// <summary>
    /// Prüft die Werte eines Darlehens und schreibt sie erst, wenn alle tragen.
    /// </summary>
    /// <remarks>
    /// Die letzte Prüfung ist die eigentliche. Eine Rate unter dem Monatszins tilgt nichts — sie
    /// lässt die Schuld wachsen. Der Tilgungsplan rechnete das brav vor, und die Zahlen sähen aus
    /// wie eine Aussage über das Darlehen, wären aber die Folge eines Vertippers. Die Meldung
    /// nennt darum den Monatszins, gegen den die Rate antreten muss: dieselbe Zahl, die sonst in
    /// der ersten Zeile des Plans stünde.
    /// </remarks>
    private static CreateResultDto? ApplyLoan(Loan loan, IReadOnlyDictionary<string, string?> values)
    {
        if (ParseMoney(Value(values, "debt")) is not { } debt)
        {
            return Fail("debt", "Restschuld ist kein Betrag");
        }

        if (debt <= 0m)
        {
            return Fail("debt", "Ohne Restschuld gibt es nichts zu tilgen.");
        }

        if (ParseMoney(Value(values, "rate")) is not { } rate)
        {
            return Fail("rate", "Sollzins ist keine Zahl");
        }

        if (rate < 0m)
        {
            return Fail("rate", "Einen Sollzins unter null gibt es nicht.");
        }

        if (ParseMoney(Value(values, "installment")) is not { } installment)
        {
            return Fail("installment", "Monatsrate ist kein Betrag");
        }

        if (installment <= 0m)
        {
            return Fail("installment", "Eine Rate von null zahlt nichts zurück.");
        }

        if (ParseDate(Value(values, "payment")) is not { } payment)
        {
            return Fail("payment", "Nächste Zahlung ist kein Datum");
        }

        var monatszins = Math.Round(debt * rate / 100m / 12m, 2, MidpointRounding.AwayFromZero);
        if (installment < monatszins)
        {
            return Fail("installment",
                $"Allein der erste Monat kostet {GermanFormat.Euro(monatszins)} Zinsen. "
                + "Mit einer kleineren Rate wüchse die Schuld, statt zu sinken.");
        }

        loan.Name = Value(values, "name")!.Trim();
        loan.Lender = Value(values, "lender")!.Trim();
        loan.RemainingDebt = debt;
        loan.InterestRatePercent = rate;
        loan.Installment = installment;
        loan.NextPaymentDate = payment;
        loan.AccountId = ParseInt(Value(values, "account"));
        return null;
    }

    // ── Bausteine ──────────────────────────────────────────────────────────────────────────

    private async Task<List<CreateOptionDto>> AccountOptionsAsync(CancellationToken ct)
        => await db.Accounts.AsNoTracking()
            .OrderBy(a => a.Name)
            .Select(a => new CreateOptionDto { Value = a.Id.ToString(), Label = a.Name, Hint = a.BankName })
            .ToListAsync(ct);

    /// <summary>Die Immobilien zur Auswahl — für Vertrag und Anschaffung dieselbe Liste.</summary>
    private async Task<List<CreateOptionDto>> PropertyOptionsAsync(CancellationToken ct)
        => await db.Properties.AsNoTracking()
            .OrderBy(p => p.Name)
            .Select(p => new CreateOptionDto { Value = p.Id.ToString(), Label = p.Name, Hint = p.Address })
            .ToListAsync(ct);

    // Mit Hilfetext wie Money und Number. Er fehlte, und ein Feld, dessen Wirkung erklärt
    // gehört — „wonach die Zahlungssuche sucht“ —, musste ohne auskommen.
    private static CreateFieldDto Text(
        string key, string label, bool required, string? placeholder = null, string? help = null)
        => new()
        {
            Key = key, Label = label, Kind = CreateFieldKind.Text,
            Required = required, Placeholder = placeholder, Help = help,
        };

    private static CreateFieldDto Money(string key, string label, bool required, string? help = null)
        => new() { Key = key, Label = label, Kind = CreateFieldKind.Money, Required = required, Help = help, Placeholder = "0,00" };

    private static CreateFieldDto Number(string key, string label, bool required, string? help = null)
        => new() { Key = key, Label = label, Kind = CreateFieldKind.Number, Required = required, Help = help };

    private static CreateFieldDto Date(string key, string label, bool required, DateOnly? defaultValue = null)
        => new()
        {
            Key = key,
            Label = label,
            Kind = CreateFieldKind.Date,
            Required = required,
            DefaultValue = defaultValue?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        };

    private static CreateFieldDto Date(string key, string label, bool required, string? help)
        => new() { Key = key, Label = label, Kind = CreateFieldKind.Date, Required = required, Help = help };

    private static CreateFieldDto Choice(
        string key, string label, bool required, IReadOnlyList<CreateOptionDto> options,
        string? defaultValue = null, string? help = null)
        => new()
        {
            Key = key,
            Label = label,
            Kind = CreateFieldKind.Choice,
            Required = required,
            Options = options,
            DefaultValue = defaultValue,
            Help = help,
        };

    /// <summary>
    /// Die beiden Werte eines Kennzeichens. Sie stehen in der Vorbelegung und im Absenden; was der
    /// Nutzer liest, steht in den Optionen.
    /// </summary>
    private const string FlagOn = "ja";
    private const string FlagOff = "nein";

    /// <summary>
    /// Ein Kennzeichen als Auswahl aus zwei benannten Möglichkeiten.
    /// </summary>
    /// <remarks>
    /// Statt „ja/nein“ steht da, was die Wahl bedeutet: der Nutzer soll nicht überlegen müssen,
    /// worauf sich das Ja bezieht. Zwei Chips brauchen kein neues Feldwerk.
    /// </remarks>
    private static CreateFieldDto Flag(
        string key, string label, string onLabel, string offLabel, string? help, bool defaultOn)
        => new()
        {
            Key = key,
            Label = label,
            Kind = CreateFieldKind.Choice,
            Required = false,
            Help = help,
            Options =
            [
                new() { Value = FlagOn, Label = onLabel },
                new() { Value = FlagOff, Label = offLabel },
            ],
            DefaultValue = defaultOn ? FlagOn : FlagOff,
        };

    /// <summary>
    /// Wie das Kennzeichen gesetzt ist. Ohne Angabe bleibt es, wie es war.
    /// </summary>
    /// <remarks>
    /// Ein fehlender Wert darf nicht als „nein“ gelten: sonst löschte ein Formular, das das Feld
    /// nicht mitschickt, eine gepflegte Angabe.
    /// </remarks>
    private static bool Flagged(
        IReadOnlyDictionary<string, string?> values, string key, bool fallback)
        => Value(values, key) switch
        {
            FlagOn => true,
            FlagOff => false,
            _ => fallback,
        };

    // Mit Hilfetext wie Text, Choice und Money. Er fehlte als einziger, und gerade ein Verweis
    // braucht ihn: Was eine Zuordnung bewirkt, steht nicht in ihrem Namen.
    private static CreateFieldDto Reference(
        string key, string label, bool required, IReadOnlyList<CreateOptionDto> options,
        string? help = null)
        => new()
        {
            Key = key,
            Label = label,
            Kind = CreateFieldKind.Reference,
            Required = required,
            Options = options,
            Help = help,
        };

    private static DateOnly FirstOfMonth(DateOnly day) => new(day.Year, day.Month, 1);

    private static string? Value(IReadOnlyDictionary<string, string?> values, string key)
        => values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;

    /// <summary>
    /// Betrag aus deutscher Eingabe. Punkt als Tausendertrenner, Komma als Dezimaltrenner —
    /// aber ein einzelner Punkt als Dezimaltrenner wird auch angenommen, weil ihn Tastaturen
    /// mit Ziffernblock liefern.
    /// </summary>
    private static decimal? ParseMoney(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var cleaned = text.Trim().Replace("€", string.Empty).Replace(" ", string.Empty).Trim();

        if (cleaned.Contains(','))
        {
            cleaned = cleaned.Replace(".", string.Empty).Replace(',', '.');
        }

        return decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    private static DateOnly? ParseDate(string? text)
        => DateOnly.TryParse(text, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static int? ParseInt(string? text)
        => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    /// <summary>
    /// „Objektbezogen“ ohne Immobilie ist eine Angabe, die sich selbst widerspricht.
    /// </summary>
    /// <remarks>
    /// <para>Das Häkchen steht vorbelegt an, die Immobilie ist freiwillig. Wer sie übersieht,
    /// legt einen Vertrag an, dessen Kosten zu einem Objekt zählen sollen, das er nicht nennt.
    /// Der Vertrag erscheint danach bei keiner Immobilie, und deren Kosten bleiben zu
    /// niedrig — ohne dass irgendwo etwas fehlte, das jemandem auffiele.</para>
    /// <para>Genau so ist ein Abfallvertrag verschwunden: angelegt, gespeichert, und am Haus
    /// nicht zu finden. Lieber beim Anlegen fragen als später eine Zahl vermissen.</para>
    /// <para>Wer keine Immobilie erfasst hat, wird nicht gefragt: Die Auswahl wäre leer, und
    /// eine Pflicht, die sich nicht erfüllen lässt, sperrte das Formular für alle, die bloß
    /// einen Mobilfunkvertrag anlegen wollen.</para>
    /// </remarks>
    private async Task<CreateResultDto?> ObjektBrauchtObjektAsync(
        IReadOnlyDictionary<string, string?> values, bool objektbezogen, CancellationToken ct)
    {
        if (!objektbezogen || ParseInt(Value(values, "property")) is not null)
        {
            return null;
        }

        return await db.Properties.AnyAsync(ct)
            ? Fail("property",
                "„Objektbezogen“ braucht eine Immobilie — sonst zählen die Kosten zu keinem "
                + "Objekt. Gehört der Vertrag zu keinem, bitte auf „Lebenshaltung“ stellen.")
            : null;
    }

    private static CreateResultDto Fail(string? fieldKey, string message)
        => new() { Ok = false, FieldKey = fieldKey, Message = message };

    private static CreateResultDto Ok(int id, string route)
        => new() { Ok = true, Id = id, Route = route };
}
