using System.Globalization;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using FinanzApp.Shared.Formatting;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Application;

public sealed class DocumentService(
    FinanzAppDbContext db,
    DocumentPathService paths,
    ObjectLabelService labels,
    IClock clock,
    IPdfTextReader reader,
    ILogger<DocumentService> log)
{
    /// <summary>
    /// Wie viele Zeichen Text je Dokument aufgehoben werden.
    /// </summary>
    /// <remarks>
    /// Eine Million Zeichen sind rund vierhundert eng beschriebene Seiten — mehr Post bekommt
    /// niemand in einem Umschlag. Die Grenze steht nicht gegen den Platzbedarf, sondern gegen
    /// den Einzelfall, der die Datenbank aufbläht: ein fehlgeschlagener Scan, der statt Text
    /// Zeichensalat liefert.
    /// </remarks>
    private const int MaxTextLength = 1_000_000;
    /// <summary>
    /// Die Typen, die sich vergeben lassen.
    /// </summary>
    /// <remarks>
    /// Ohne die stillgelegten: sie stehen nur noch an den Dokumenten, die sie schon tragen. In
    /// einer Auswahlliste wären sie eine Falle — anbieten und beim Speichern ablehnen ist
    /// schlechter, als sie gar nicht erst zu zeigen. Wer sie <em>mit</em> ihrer Verwendung sehen
    /// will, nimmt die Typenverwaltung.
    /// </remarks>
    public async Task<IReadOnlyList<DocumentTypeDto>> GetTypesAsync(CancellationToken ct = default)
        => await db.DocumentTypes.AsNoTracking()
            .Where(t => !t.IsRetired)
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
            .Select(t => new DocumentTypeDto { Id = t.Id, Name = t.Name, Area = t.Area })
            .ToListAsync(ct);

    /// <param name="withoutLink">
    /// Nur Dokumente, die an keinem Objekt hängen. Der Filter für alles, was abgelegt wurde,
    /// bevor sein Objekt existierte.
    /// </param>
    /// <param name="withoutType">
    /// Nur Dokumente ohne Art. Die Gegenstueck-Sicht zu <paramref name="withoutLink"/> — und
    /// die, nach der man beim Nacharbeiten des Bestandes sucht: Ohne Art kennt die Ablage
    /// weder den Bereich noch die Leseregeln, die an der Art haengen.
    /// </param>
    /// <param name="folderView">
    /// Ob die Ablage als Ordner gezeigt wird. Ist sie an, kommen nur die Belege der offenen
    /// Ebene — mit <paramref name="folderId"/> leer sind das die, die unmittelbar im Bereich
    /// liegen. Ist sie aus, spielt der Ordner keine Rolle: So sieht die Suche aus, die über
    /// alle Faecher gehen soll, und so sah die Liste aus, bevor es Ordner gab.
    /// </param>
    public async Task<DocumentPageDto> GetPageAsync(
        DocumentArea? area = null, string? search = null, bool withoutLink = false,
        int? propertyId = null, int? folderId = null, bool folderView = false,
        bool withoutType = false, CancellationToken ct = default)
    {
        var documents = await LoadAsync(ct);
        var teile = await ZerlegenAsync(search, ct);

        // Dieselbe Quelle wie am Objekt: GetForTargetAsync liest dieselben Verknuepfungen.
        // Zwei Abfragen, die beide „die Belege dieses Hauses" meinen, muessten sonst
        // getrennt richtig bleiben -- und auffallen wuerde es an der selteneren.
        HashSet<int>? amObjekt = null;
        string? objektName = null;

        if (propertyId is { } objekt)
        {
            amObjekt = [.. (await GetForTargetAsync(LinkTargetType.Property, objekt, ct)).Select(d => d.Id)];
            objektName = await db.Properties.AsNoTracking()
                .Where(x => x.Id == objekt).Select(x => x.Name).FirstOrDefaultAsync(ct);
        }

        var filtered = documents
            .Where(d => area is null || d.Area == area)
            .Where(d => !withoutLink || d.LinkedLabel is null)
            .Where(d => !withoutType || d.TypeName is null)
            .Where(d => teile.Count == 0 || Matches(d, teile))
            .Where(d => amObjekt is null || amObjekt.Contains(d.Id))
            .Where(d => !folderView || d.FolderId == folderId)
            .ToList();

        var (faecher, weg) = await EbeneAsync(area, folderId, folderView, ct);

        return new DocumentPageDto
        {
            PropertyName = objektName,
            Items = filtered,
            Folders = faecher,
            FolderPath = weg,
            FilteredCount = filtered.Count,
            TotalCount = documents.Count,
            MissingFileCount = documents.Count(d => !d.FileExists),
            // Leer zählt mit. Für eine Suche ist „gelesen, nichts gefunden“ dasselbe wie
            // „nie gelesen“: Der Beleg ist nicht zu finden. Solange hier nur die eine Hälfte
            // stand, meldete der Schirm eine Handvoll — und Dutzende lagen stumm daneben,
            // ohne dass der Knopf sie je angefasst hätte.
            WithoutTextCount = await db.Documents.CountAsync(
                d => d.ContentText == null || d.ContentText == "", ct),
            WithoutLinkCount = documents.Count(d => d.LinkedLabel is null),
            WithoutTypeCount = documents.Count(d => d.TypeName is null),
        };
    }

    /// <summary>
    /// Sucht über Dokumente <em>und</em> Fachobjekte. Wer „hausrat“ eintippt, meint meistens den
    /// Vertrag und nicht den Dateinamen — eine Suche, die nur Dateien fände, ginge am Zweck vorbei.
    /// </summary>
    public async Task<DocumentSearchResultDto> SearchAsync(string term, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(term))
        {
            return new DocumentSearchResultDto { Documents = [], Objects = [] };
        }

        var teile = await ZerlegenAsync(term, ct);

        if (teile.Count == 0)
        {
            return new DocumentSearchResultDto { Documents = [], Objects = [] };
        }

        var documents = (await LoadAsync(ct))
            .Where(d => Matches(d, teile))
            .OrderBy(d => Rang(d, term))

            // Ausdruecklich, obwohl es heute nichts aendert: Die Quelle liefert schon nach
            // Datum absteigend, und OrderBy ist stabil. Steht es hier, haengt die Reihenfolge
            // der Suche nicht mehr daran, in welcher Ordnung ein anderer Weg sie geladen hat.
            // Eine Eichung hat das gezeigt -- Wegnehmen aenderte am Ergebnis nichts.
            .ThenByDescending(d => d.DocumentDate)
            .ToList();
        var objects = new List<ObjectHitDto>();

        void Add(LinkTargetType type, int id, string label, string subtitle)
        {
            // Jedes Wort muss passen, aber nicht alle im selben Feld: Ein Wort darf den
            // Namen treffen und das naechste den Untertitel derselben Police.
            if (teile.All(t => label.Contains(t.Wort, StringComparison.OrdinalIgnoreCase)
                               || subtitle.Contains(t.Wort, StringComparison.OrdinalIgnoreCase)))
            {
                objects.Add(new ObjectHitDto
                {
                    TargetType = type,
                    TargetId = id,
                    Label = label,
                    Subtitle = subtitle,
                    TargetLabel = ObjectLabelService.TargetLabel(type),
                });
            }
        }

        // Ganze Datensätze statt einer Projektion auf zwei Felder: der gemeinsame Builder
        // baut den Untertitel aus allen Rohfeldern, und die Suche findet damit auch, was nur
        // dort steht — eine Vertragsnummer etwa.
        foreach (var row in await db.Policies.AsNoTracking().ToListAsync(ct))
        {
            Add(LinkTargetType.Policy, row.Id, row.Name, HoldingMeta.ForPolicy(row));
        }

        foreach (var row in await db.Contracts.AsNoTracking().ToListAsync(ct))
        {
            Add(LinkTargetType.Contract, row.Id, row.Name, HoldingMeta.ForContract(row));
        }

        foreach (var row in await db.Properties.AsNoTracking().ToListAsync(ct))
        {
            Add(LinkTargetType.Property, row.Id, row.Name, HoldingMeta.ForProperty(row));
        }

        // Konten.
        //
        // Verknüpfen und Beschriften konnte die Anwendung sie längst — nur gefunden wurden sie
        // nicht, und damit war ein Bankschreiben im Scaneingang nicht zuzuordnen: Der Brief
        // zur Freischaltung eines Verfahrens gehört an das Konto und an nichts sonst.
        //
        // Die Mandanten- und Freigabefilter gelten auch hier: Ein privates Konto des anderen
        // Haushaltsmitglieds ist gar nicht erst in der Abfrage, also auch nicht im Vorschlag.
        foreach (var row in await db.Accounts.AsNoTracking().ToListAsync(ct))
        {
            Add(LinkTargetType.Account, row.Id, row.Name, HoldingMeta.ForAccount(row));
        }

        // Anschaffungen: Wer einen Lieferschein in der Hand hält, sucht nach dem Gerät, nicht
        // nach einer Vertragsnummer.
        foreach (var row in await db.Purchases.AsNoTracking().ToListAsync(ct))
        {
            Add(LinkTargetType.Purchase, row.Id, row.Name, HoldingMeta.ForPurchase(row));
        }

        // Fahrzeuge.
        //
        // Dieselbe Lücke wie bei den Konten, und sie fiel länger nicht auf, weil die Suchzeile
        // das Fahrzeug ausdrücklich nennt: „Vertrag, Immobilie, Fahrzeug …“. Gesucht wurde es
        // nie. Eine Werkstattrechnung blieb damit im Eingang liegen, obwohl das Fahrzeug mit
        // Kennzeichen danebenstand.
        //
        // Das Kennzeichen gehört in die Beschriftung, nicht nur in den Untertitel: Auf der
        // Rechnung steht es, und danach sucht, wer sie in der Hand hält. Die Fahrzeugliste
        // schreibt denselben Titel.
        //
        // Mit der Police geladen, weil <see cref="HoldingMeta.ForVehicle"/> sie nennt — ohne
        // sie fehlte der Hinweis an jedem Fahrzeug, auch an den versicherten.
        foreach (var row in await db.Vehicles.AsNoTracking().Include(v => v.Policy).ToListAsync(ct))
        {
            Add(LinkTargetType.Vehicle, row.Id, $"{row.Name} · {row.Plate}", HoldingMeta.ForVehicle(row));
        }

        // Arbeitsverhältnisse.
        //
        // Dieselbe Lücke wie bei Konto und Fahrzeug, und sie hielt länger: Ein Gehaltszettel
        // ließ sich im Eingang an gar nichts hängen. Die Suche nach dem Arbeitgeber bot nur
        // Buchungen an, weil sein Name auch auf jeder Überweisung steht — ein Treffer, der
        // aussieht wie eine Antwort und keine ist.
        //
        // Die Verknüpfung selbst kann die Anwendung längst, nur schrieb sie genau eine Stelle:
        // die Übernahme einer Abrechnung. Wer den Zettel nur ablegen wollte, bekam keine. In
        // der echten Ablage hing deshalb über ein Drittel aller Gehaltszettel an nichts.
        //
        // Der Untertitel kommt aus demselben Bauer wie überall sonst; es fehlte wirklich nur
        // diese Schleife.
        foreach (var row in await db.Employments.AsNoTracking().ToListAsync(ct))
        {
            Add(LinkTargetType.Employer, row.Id, row.Employer, HoldingMeta.ForEmployment(row));
        }

        // Depot, Darlehen, offener Posten.
        //
        // Beim Nachsehen, warum das Fahrzeug fehlte, kam heraus, dass es nicht allein war:
        // <see cref="ObjectLabelService.ResolveAsync"/> löst elf Zielarten auf, gesucht wurden
        // acht. Verknüpfen, beschriften und wiederfinden gehören aber zusammen — eine Zielart,
        // die nur zwei davon kann, ist für den Prüfplatz nicht vorhanden.
        //
        // Vereinbarungen zum Arbeitsverhältnis und Anlagen im Haus.
        //
        // Beide Tabellen waren leer, als das hier entstand — die Lücke hätte also niemand
        // bemerkt. Genau so war es beim Arbeitsverhältnis auch, bis der erste Gehaltszettel
        // kam und sich an nichts hängen ließ.
        //
        // Mitgeladen wird je das Elternteil, weil der Untertitel sonst die Hälfte verschweigt:
        // eine Gehaltsänderung ohne Arbeitgeber und eine Heizung ohne Haus sind in einer
        // Trefferliste nicht auseinanderzuhalten.
        foreach (var row in await db.WorkAgreements
            .AsNoTracking().Include(x => x.Employment).ToListAsync(ct))
        {
            Add(LinkTargetType.EmploymentContract, row.Id, row.Name,
                HoldingMeta.ForWorkAgreement(row));
        }

        foreach (var row in await db.BuildingComponents
            .AsNoTracking().Include(x => x.Property).ToListAsync(ct))
        {
            Add(LinkTargetType.BuildingComponent, row.Id, row.Name,
                HoldingMeta.ForBuildingComponent(row));
        }

        // Dieser Satz stand hier und war zu früh geschrieben: „Damit deckt die Suche alles
        // ab, was sich überhaupt auflösen lässt.“ Er stimmte nicht. Das Arbeitsverhältnis
        // fehlte weiter — es steht jetzt oben — und drei Arten fehlen noch immer: der
        // Arbeitsvertrag und die Anlage, für die es keinen Untertitel gibt, und die
        // Lohnabrechnung, an die kein Beleg gehört. Was nachprüfbar stimmt: Kommt eine
        // Zielart dazu, gehört sie an beide Stellen.
        var positionen = await db.PortfolioPositions.AsNoTracking()
            .GroupBy(p => p.DepotId)
            .Select(g => new { DepotId = g.Key, Anzahl = g.Count() })
            .ToDictionaryAsync(x => x.DepotId, x => x.Anzahl, ct);

        foreach (var row in await db.Depots.AsNoTracking().ToListAsync(ct))
        {
            Add(LinkTargetType.Portfolio, row.Id, row.Name,
                HoldingMeta.ForDepot(row, positionen.GetValueOrDefault(row.Id)));
        }

        foreach (var row in await db.Loans.AsNoTracking().ToListAsync(ct))
        {
            Add(LinkTargetType.Loan, row.Id, row.Name, HoldingMeta.ForLoan(row));
        }

        foreach (var row in await db.Invoices.AsNoTracking().ToListAsync(ct))
        {
            Add(LinkTargetType.Invoice, row.Id, row.Subject, HoldingMeta.ForInvoice(row));
        }

        foreach (var row in await db.MedicalBills.AsNoTracking()
                     .Select(x => new { x.Id, x.Provider, x.BillNumber }).ToListAsync(ct))
        {
            Add(LinkTargetType.MedicalBill, row.Id, row.Provider, row.BillNumber ?? string.Empty);
        }

        foreach (var row in await db.Transactions.AsNoTracking()
                     .OrderByDescending(x => x.BookingDate).Take(300)
                     .Select(x => new { x.Id, x.Payee, x.BookingDate }).ToListAsync(ct))
        {
            Add(LinkTargetType.Transaction, row.Id, row.Payee, GermanDate(row.BookingDate));
        }

        return new DocumentSearchResultDto { Documents = documents, Objects = objects };
    }

    /// <summary>Wie nah ein Treffer am Gesuchten ist — kleiner ist näher.</summary>
    /// <remarks>
    /// <para>Bisher gab es keine Rangfolge: Ein Treffer war ein Treffer, sortiert wurde nach
    /// Belegdatum. Wer „Beitragsrechnung“ tippte, bekam den Beleg, der genau so heißt, hinter
    /// zwei neueren, die das Wort nur im Text führen. Zum Lesen einer Liste geht das; zum
    /// Herausgreifen eines bestimmten Belegs nicht.</para>
    /// <para>Der Griff in den gelesenen Text bleibt — ein Scan heißt „Scannen0002“ und ist
    /// nur über seinen Inhalt zu finden. Er steht jetzt nur nicht mehr vor dem Titel.</para>
    /// <para>Nach dem ganzen Suchwort und nicht nach seinen Teilen: Wer zwei Wörter tippt,
    /// meint sie meist zusammen, und „SFR Übertragung“ soll den Beleg finden, der so heißt,
    /// und nicht jeden, in dem irgendwo „Übertragung“ steht.</para>
    /// </remarks>
    private static int Rang(DocumentListItemDto document, string term)
    {
        var ganz = term.Trim();

        if (document.Title.Contains(ganz, StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        if (document.FileName.Contains(ganz, StringComparison.OrdinalIgnoreCase))
        {
            return 1;
        }

        // Jedes Wort irgendwo in Titel oder Dateiname — „Rechnung Maler“ findet
        // „Maler_Rechnung_26-159“, auch wenn die Reihenfolge eine andere ist.
        var woerter = ganz.Split(
            [' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (woerter.Length > 1
            && woerter.All(w =>
                document.Title.Contains(w, StringComparison.OrdinalIgnoreCase)
                || document.FileName.Contains(w, StringComparison.OrdinalIgnoreCase)))
        {
            return 2;
        }

        return 3;
    }

    /// <summary>
    /// Der Weg, die abgelegte Datei mit den Leseregeln von heute zu lesen — oder keiner.
    /// </summary>
    /// <remarks>
    /// <para><b>Nichts offen</b> ist die Vorbedingung: Steht noch etwas offen, führt derselbe
    /// Weg schon weiter oben als „Werte übernehmen“ dorthin, und zwei Schalter für dieselbe
    /// Fläche sind einer zu viel.</para>
    /// <para><b>Ein Beleg mit Art</b> wurde gelesen und übernommen. Wer ihn noch einmal
    /// aufschlägt, will die Datei wirklich neu gelesen haben — sonst stünde am Ende wieder,
    /// was ohnehin schon dasteht. Welche Arten das zulassen, entscheidet ScanReview.</para>
    /// <para><b>Ein Beleg ohne Art hatte bisher gar keinen Weg</b>, und das war eine
    /// Sackgasse mit zwei Wänden: <c>ValuesHref</c> verlangt offene Werte, die es ohne Art nie
    /// gibt, und <c>CanReread</c> weist die leere Art ab. Dabei kann die Nachschau genau das
    /// — sie bestimmt die Art aus der Datei und erst danach aus dem Abdruck. Im gewachsenen
    /// Bestand lagen so Hunderte Belege, die vor ihrer Leseregel hereingekommen waren.</para>
    /// <para><b>Angeboten wird er nur, wo er auch hält</b>: wenn der abgelegte Text die
    /// Kennzeichen einer Leseregel trägt. Ein Schalter an jedem Zettel führte sonst meist in
    /// die Meldung, dass sich keine Art erkennen lässt — gemessen am Bestand trifft die Frage
    /// eine Handvoll Belege und nicht Hunderte. Gelesen wird dabei eine Spalte und keine
    /// Datei.</para>
    /// <para><b>Und ohne <c>neu</c></b>: Hier ist nichts zu erneuern. Der Text ist, was er
    /// ist; neu sind die <em>Regeln</em>, und die laufen über den aufgehobenen Text genauso.
    /// Ein erzwungenes Lesen kostete bei einem vielseitigen Scan Minuten und ergäbe dasselbe.</para>
    /// </remarks>
    private static string? Nachlesen(Document document, int offen)
    {
        if (offen > 0)
        {
            return null;
        }

        if (ScanReview.CanReread(document.ScanKind))
        {
            return ScanReview.Href(document.ScanKind, document.Id, neu: true);
        }

        return string.IsNullOrEmpty(document.ScanKind)
               && document.ContentText is { Length: > 0 } text
               && DocumentKindLibrary.Detect(text) is not null
            ? ScanReview.Href(document.ScanKind, document.Id)
            : null;
    }

    public async Task<DocumentDetailDto?> GetAsync(int id, CancellationToken ct = default)
    {
        var document = await db.Documents.AsNoTracking()
            .Include(d => d.DocumentType)
            .Include(d => d.Links)
            .FirstOrDefaultAsync(d => d.Id == id, ct);

        if (document is null)
        {
            return null;
        }

        // Gelesene Werte, die noch niemand bestätigt hat. Sie sind der Unterschied zwischen
        // „abgelegt“ und „übernommen“ — und der war bisher nirgends zu sehen.
        var offen = await db.DocumentExtractions
            .CountAsync(x => x.DocumentId == document.Id && !x.Confirmed, ct);

        var links = new List<DocumentLinkDto>();
        foreach (var link in document.Links)
        {
            links.Add(new DocumentLinkDto
            {
                Id = link.Id,
                TargetType = link.TargetType,
                TargetId = link.TargetId,

                // Die zweite Stelle, an der eine Verknüpfung nach außen gereicht wird. Die
                // erste ist LinkAsync. Wer dort ein Feld ergänzt und hier nicht, baut es
                // genau für die Anzeige nicht ein, für die es gedacht war.
                Role = link.Role,
                Label = await labels.ResolveAsync(link.TargetType, link.TargetId, ct) ?? "Nicht mehr vorhanden",
                TargetLabel = ObjectLabelService.TargetLabel(link.TargetType),
            });
        }

        return new DocumentDetailDto
        {
            Id = document.Id,
            Title = document.Title,
            FileName = document.FileName,
            RelativePath = document.RelativePath,
            RefileTarget = KindFolderTarget(document.ScanKind, document.RelativePath),
            FolderId = document.FolderId,
            FolderPath = await FachwegAsync(document.FolderId, ct),
            Extension = document.Extension,
            DocumentTypeId = document.DocumentTypeId,
            TypeName = document.DocumentType?.Name,
            Area = document.Area,
            Description = document.Description,
            DocumentDate = document.DocumentDate,
            ValidFrom = document.ValidFrom,
            ValidUntil = document.ValidUntil,
            Status = document.Status,
            Tags = SplitTags(document.Tags),
            Sharing = document.Sharing,
            FileExists = paths.Exists(document.RelativePath),
            Links = links,

            // Vorschlag statt Suche: Wer vom Beleg kommt, auf dem die Nummer steht, soll das
            // Objekt nicht erst eintippen müssen. Das Suchfeld daneben bleibt — gefunden wird
            // damit auch, was keine Nummer nennt.
            LinkSuggestions = await VorschlaegeAsync(document, ct),
            UnconfirmedValues = offen,

            // Nur wo etwas offen ist. Ein Weg zum Prüfschritt an einem Beleg ohne gelesene Werte
            // führte in eine Meldung statt in eine Fläche — angeboten wird, was auch hält.
            ValuesHref = offen == 0 ? null : ScanReview.Href(document.ScanKind, document.Id),

            // Und der Weg zurück, wenn nichts mehr offen ist. Genau dort landet ein besser
            // gewordenes Lesemuster sonst nie: Was einmal gelesen wurde, steht gespeichert da
            // und wird davon nicht neu.
            RereadHref = Nachlesen(document, offen),

            // Was das Schreiben verlangt. Es stand bisher nur im Vorgang; wer von dort zum
            // Beleg kam, sah das Papier und nicht mehr den Satz, um den es ging.
            ActionLine = document.ActionLine,
            ActionDueDate = document.DueDate,

            // Aus der Zeile hergeleitet und nicht gespeichert: Steht kein Datum darin, kann
            // die Frist nur aus einer Spanne gerechnet sein.
            ActionDueComputed = document.DueDate is not null
                && !ActionEvidence.StatesDate(document.ActionLine),
            ActionFromModel = document.ActionFromModel,
            ActionModel = document.ActionModel,
            ActionCheckedAt = document.ActionCheckedAt,
        };
    }

    /// <summary>
    /// Ein Objekt, dessen Nummer sich im Belegtext suchen lässt — samt fertigem Suchmuster.
    /// </summary>
    /// <remarks>
    /// Das Muster steckt im Datensatz, weil die Liste es gegen hunderte Belege hält: einmal
    /// übersetzt statt einmal je Beleg. Bei einem einzelnen Beleg ist das gleichgültig, bei
    /// der Liste nicht mehr.
    /// </remarks>
    private sealed record Nummernziel(
        LinkTargetType Art, int Id, string Name, string Nummer, Regex Muster);

    /// <summary>
    /// Die Objekte, deren Nummer lang genug ist, um danach zu suchen.
    /// </summary>
    /// <remarks>
    /// <para>Police, Vertrag, Depot — die drei Arten, deren Nummer im eigenen Bestand auf
    /// Belegen auftaucht. Kennzeichen und Rechnungsnummern stehen auf keinem, deshalb fehlen
    /// sie; sie nachzutragen ist eine Zeile. Konten fehlen aus einem anderen Grund, und der
    /// steht an <see cref="ObjectNumberSearch"/>.</para>
    /// <para>Einmal geladen für beide Leser — das Belegblatt und die Liste. Zwei Fassungen
    /// derselben Auswahl wären zwei Orte, an denen die Kontofalle wieder hereinkommt.</para>
    /// </remarks>
    private async Task<List<Nummernziel>> NummernzieleAsync(CancellationToken ct)
    {
        var ziele = new List<Nummernziel>();

        void Nimm(LinkTargetType art, int id, string? nummer, string name)
        {
            if (!ObjectNumberSearch.Suchbar(nummer))
            {
                return;
            }

            ziele.Add(new Nummernziel(art, id, name, nummer!.Trim(),
                ObjectNumberSearch.Muster(ObjectNumberSearch.Kern(nummer))));
        }

        foreach (var row in await db.Policies.AsNoTracking().ToListAsync(ct))
        {
            Nimm(LinkTargetType.Policy, row.Id, row.PolicyNumber, row.Name);
        }

        foreach (var row in await db.Contracts.AsNoTracking().ToListAsync(ct))
        {
            Nimm(LinkTargetType.Contract, row.Id, row.ContractNumber, row.Name);
        }

        foreach (var row in await db.Depots.AsNoTracking().ToListAsync(ct))
        {
            Nimm(LinkTargetType.Portfolio, row.Id, row.Number, row.Name);
        }

        return ziele;
    }

    /// <summary>
    /// Welche dieser Objekte nennt der Text, ohne die, die schon dranhängen?
    /// </summary>
    /// <remarks>
    /// <para>Die eine Stelle, an der entschieden wird, was ein Vorschlag ist. Belegblatt und
    /// Liste rufen beide hierher — eine zweite Fassung wäre eine zweite Regel, und die beiden
    /// gingen beim ersten Nachbessern auseinander.</para>
    /// <para>Ohne Text gar nichts, und das ist kein Randfall: Ein Foto ohne Erkennung und ein
    /// bildhaftes PDF tragen keinen.</para>
    /// </remarks>
    private static List<LinkSuggestionDto> Vorschlaege(
        string? text, HashSet<(LinkTargetType, int)> schonDa, List<Nummernziel> ziele)
    {
        if (text is not { Length: > 0 })
        {
            return [];
        }

        var gefunden = new List<LinkSuggestionDto>();

        foreach (var ziel in ziele)
        {
            if (schonDa.Contains((ziel.Art, ziel.Id)) || !ziel.Muster.IsMatch(text))
            {
                continue;
            }

            gefunden.Add(new LinkSuggestionDto
            {
                TargetType = ziel.Art,
                TargetId = ziel.Id,
                Label = ziel.Name,
                TargetLabel = ObjectLabelService.TargetLabel(ziel.Art),
                MatchedNumber = ziel.Nummer,
            });
        }

        return gefunden;
    }

    /// <summary>
    /// Alle abgelegten Belege, die ein Objekt bei seiner Nummer nennen und an keinem hängen.
    /// </summary>
    /// <remarks>
    /// <para>Der Weg für die Nacharbeit: Wer hunderte Belege nachträglich zuordnen will,
    /// soll nicht hundertmal einen Beleg öffnen müssen. Der Vorschlag am Belegblatt bleibt —
    /// er ist der Weg für den einzelnen Beleg, den jemand ohnehin vor sich hat.</para>
    /// <para><b>Kein Sammelknopf.</b> Die Eichung am eigenen Bestand lag bei knapp zwei von
    /// hundert daneben. Bei hunderten Belegen auf einmal wären das mehrere falsche
    /// Zuordnungen, die danach niemand mehr findet — gedrückt wird deshalb Zeile für Zeile.</para>
    /// <para>Belege mit mehreren Treffern stehen mit darin, nicht nur die eindeutigen: Eine
    /// Vermögensübersicht nennt jede Police, und sie stillschweigend wegzulassen hieße, sie
    /// aus der Nacharbeit verschwinden zu lassen.</para>
    /// </remarks>
    public async Task<IReadOnlyList<DocumentSuggestionDto>> LinkSuggestionsAsync(
        CancellationToken ct = default)
    {
        var ziele = await NummernzieleAsync(ct);

        if (ziele.Count == 0)
        {
            return [];
        }

        var verknuepft = await db.DocumentLinks.AsNoTracking()
            .Select(l => l.DocumentId)
            .Distinct()
            .ToListAsync(ct);

        var offen = verknuepft.ToHashSet();

        // Nur die vier Felder, nicht der ganze Datensatz: Der Text allein wiegt bei einem
        // gewachsenen Bestand mehrere Megabyte, und alles andere daneben wäre umsonst geladen.
        var belege = await db.Documents.AsNoTracking()
            .Where(d => d.ContentText != null && d.ContentText != "")
            .Select(d => new { d.Id, d.Title, d.DocumentDate, d.ContentText })
            .ToListAsync(ct);

        var leer = new HashSet<(LinkTargetType, int)>();
        var ergebnis = new List<DocumentSuggestionDto>();

        foreach (var beleg in belege)
        {
            if (offen.Contains(beleg.Id) || LedgerDocuments.IstKontobuch(beleg.Title))
            {
                continue;
            }

            if (Vorschlaege(beleg.ContentText, leer, ziele) is not { Count: > 0 } treffer)
            {
                continue;
            }

            ergebnis.Add(new DocumentSuggestionDto
            {
                DocumentId = beleg.Id,
                Title = beleg.Title,
                DocumentDate = beleg.DocumentDate,
                Suggestions = treffer,
            });
        }

        // Nach Ziel, nicht nach Datum — und das ist der Unterschied zwischen einer Liste und
        // einer Nacharbeit. Der Bestand hängt an wenigen Objekten: Wer sie abarbeitet, hängt
        // zwanzig Belege an dieselbe Police. Nach Datum sortiert stehen die verstreut, und
        // jede Zeile ist eine eigene Entscheidung. Beieinander liest sich eine Serie als Serie,
        // und ein Fremdkörper darin fällt auf — das ist die Nachkontrolle, die bei verstreuten
        // Zeilen niemand leistet.
        //
        // Ein Beleg mit mehreren Zielen hat keine Gruppe und steht am Ende, als eigener Block.
        // Er fällt damit nicht aus der Liste — er kommt zuletzt, wenn die stumpfe Arbeit getan
        // ist. Das ist die Reihenfolge der Arbeit, nicht eine Rangfolge der Belege.
        //
        // Innerhalb einer Gruppe weiter wie in der Ablage: der jüngste zuerst, ohne Datum ans
        // Ende.
        //
        // Ordinal verglichen, nicht nach Kultur: Die Anwendung läuft im Behälter, und dessen
        // Kultur ist eine andere als die der Prüfung. Eine Reihenfolge, die am eigenen Rechner
        // anders ausfällt als beim Nutzer, ist keine.
        return ergebnis
            .OrderBy(x => x.Suggestions.Count > 1)
            .ThenBy(
                x => x.Suggestions.Count == 1 ? x.Suggestions[0].Label : string.Empty,
                StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(x => x.DocumentDate ?? DateOnly.MinValue)
            .ThenBy(x => x.Title)
            .ToList();
    }

    /// <summary>
    /// Objekte, deren Nummer im Text dieses Belegs steht und die noch nicht daran hängen.
    /// </summary>
    /// <remarks>
    /// <para>Ohne Text gar nichts — und das ist kein Randfall: Ein Foto ohne Erkennung und ein
    /// bildhaftes PDF tragen keinen. Der frühe Ausstieg spart dann auch die drei Abfragen.</para>
    /// </remarks>
    private async Task<List<LinkSuggestionDto>> VorschlaegeAsync(
        Document document, CancellationToken ct)
    {
        if (document.ContentText is not { Length: > 0 }
            || LedgerDocuments.IstKontobuch(document.Title))
        {
            return [];
        }

        return Vorschlaege(
            document.ContentText,
            document.Links.Select(l => (l.TargetType, l.TargetId)).ToHashSet(),
            await NummernzieleAsync(ct));
    }

    /// <summary>Dokumente, die an einem bestimmten Objekt hängen.</summary>
    public async Task<IReadOnlyList<DocumentListItemDto>> GetForTargetAsync(
        LinkTargetType type, int targetId, CancellationToken ct = default)
    {
        var ids = await db.DocumentLinks.AsNoTracking()
            .Where(l => l.TargetType == type && l.TargetId == targetId)
            .Select(l => l.DocumentId)
            .ToListAsync(ct);

        return (await LoadAsync(ct)).Where(d => ids.Contains(d.Id)).ToList();
    }

    /// <summary>
    /// Legt eine hochgeladene Datei ab und verbucht sie als Dokument. Schlägt das Speichern des
    /// Datensatzes fehl, wird die Datei wieder entfernt — sonst bliebe eine Waise im Ordner.
    /// </summary>
    /// <param name="subFolder">
    /// Vorgeschlagene Ablageschublade unterhalb des Bereichs, etwa
    /// <c>Lebensversicherung/Musterleben/2025</c>. Ohne Angabe direkt in den Bereich.
    /// </param>
    /// <param name="preferredName">
    /// Vorgeschlagener Dateiname ohne Erweiterung. Ohne Angabe bleibt der hochgeladene.
    /// </param>
    public async Task<DocumentUploadResultDto> UploadAsync(
        Stream content,
        string fileName,
        DocumentArea area,
        string? title,
        int? documentTypeId,
        DateOnly? documentDate,
        string? subFolder = null,
        string? preferredName = null,
        string? contentText = null,
        TextSource? textSource = null,
        string? contentHash = null,
        CancellationToken ct = default)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        if (!paths.IsAllowedExtension(extension))
        {
            throw new ArgumentException($"Dateityp nicht zugelassen. Erlaubt: {paths.AllowedExtensionList}.");
        }

        var relativePath = await paths.StoreAsync(content, area, fileName, subFolder, preferredName, ct);

        try
        {
            var now = clock.Now;
            var document = new Document
            {
                Title = string.IsNullOrWhiteSpace(title) ? Path.GetFileNameWithoutExtension(fileName) : title.Trim(),
                DocumentTypeId = documentTypeId,
                Area = area,
                RelativePath = relativePath,
                FileName = Path.GetFileName(relativePath),
                Extension = extension,

                // Aus der abgelegten Datei und nicht aus dem übergebenen Strom: der ist an
                // dieser Stelle gelesen, und ob er sich zurückspulen lässt, weiß hier niemand.
                // Was zählt, ist ohnehin, was auf der Platte liegt.
                //
                // Es sei denn, der Aufrufer bringt einen mit. Das tut die Einlieferung, wenn sie
                // statt des Fotos ein daraus gemachtes PDF ablegt: Die Dublettenprüfung fragt
                // mit dem Abdruck der <em>eingelieferten</em> Datei, und fände den der abgelegten
                // nie wieder. Dasselbe Foto käme beim zweiten Mal als neuer Beleg herein.
                ContentHash = contentHash ?? await FingerprintAsync(relativePath, ct),

                // Der Text, falls der Aufrufer ihn ohnehin gelesen hat — die Einlieferung und
                // der Prüfschritt tun das. Wer ihn nicht mitbringt, bekommt ihn später über
                // EnsureTextAsync; zweimal durch die Erkennung zu laufen kostet Sekunden und
                // bringt dasselbe Ergebnis.
                ContentText = Shorten(contentText),
                TextSource = textSource,

                // Der Dateiname steht zwischen dem gelesenen Datum und dem heutigen Tag. Er
                // ist hergeleitet und nicht abgelesen, also schlaegt ihn jedes gelesene Datum.
                // Aber er schlaegt "heute": Ein Beleg ohne Datum sah bisher aus wie einer von
                // heute, und das ist keine Luecke, sondern eine falsche Angabe.
                DocumentDate = documentDate ?? BelegName.DatumAus(fileName) ?? clock.Today,
                Status = DocumentStatus.Active,
                CreatedAt = now,
                UpdatedAt = now,
            };

            db.Documents.Add(document);
            await db.SaveChangesAsync(ct);

            return new DocumentUploadResultDto { DocumentId = document.Id, RelativePath = relativePath };
        }
        catch
        {
            if (paths.Resolve(relativePath) is { } absolute && File.Exists(absolute))
            {
                File.Delete(absolute);
            }

            throw;
        }
    }

    /// <summary>
    /// Das Dokument, dessen Datei Byte für Byte dieselbe ist — oder <c>null</c>.
    /// </summary>
    /// <remarks>
    /// <para>Der zweite Durchgang trägt Abdrücke nach. Alles, was vor dieser Spalte abgelegt
    /// wurde, hat keinen; ohne das Nachtragen sähe die Einlieferung den gewachsenen Bestand
    /// nicht und meldete ausgerechnet für die Belege keine Dublette, um die es geht. Es kostet
    /// einmal den ganzen Bestand und danach nichts mehr.</para>
    /// <para>Eine fehlende Datei bleibt ohne Abdruck und wird beim nächsten Mal wieder versucht.
    /// Sie kann zurückkommen — ein Merkmal „nachgesehen und nicht da“ wäre eine zweite Wahrheit
    /// über denselben Zustand, und die stimmte nach dem ersten Umzug nicht mehr.</para>
    /// </remarks>
    public async Task<Document?> FindByContentAsync(string hash, CancellationToken ct = default)
    {
        if (await db.Documents.FirstOrDefaultAsync(d => d.ContentHash == hash, ct) is { } bekannt)
        {
            return bekannt;
        }

        var ohneAbdruck = await db.Documents.Where(d => d.ContentHash == null).ToListAsync(ct);
        Document? gefunden = null;

        foreach (var dokument in ohneAbdruck)
        {
            if (await FingerprintAsync(dokument.RelativePath, ct) is not { } abdruck)
            {
                continue;
            }

            dokument.ContentHash = abdruck;

            if (gefunden is null && abdruck == hash)
            {
                gefunden = dokument;
            }
        }

        if (ohneAbdruck.Count > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        return gefunden;
    }

    /// <summary>Die Auskunft über eine Datei, die schon abgelegt ist.</summary>
    /// <remarks>
    /// An einer Stelle, weil zwei Wege sie geben: die Einlieferung aus dem überwachten Ordner
    /// und das Einlesen von Hand. Zwei Fassungen desselben Satzes wären zwei Auskünfte über
    /// denselben Sachverhalt.
    /// </remarks>
    public static string DuplicateNote(Document vorhanden, string eingereicht)
        => $"„{eingereicht}“ ist Byte für Byte dieselbe Datei wie „{vorhanden.Title}“, "
           + $"abgelegt unter {vorhanden.RelativePath} — nicht ein zweites Mal abgelegt.";

    /// <summary>
    /// Ein anderer Beleg, den die Ablage unter denselben Namen gelegt hätte.
    /// </summary>
    /// <remarks>
    /// <para>Die zweite Stufe, für den Fall, den der Abdruck nicht trifft: dasselbe Schreiben ein
    /// zweites Mal eingescannt ergibt eine andere Datei — anderes Bild, andere Bytes —, und
    /// derselbe Beleg ist es trotzdem.</para>
    /// <para><b>Gemessen wird am Ablagenamen</b>, denn den bildet die Analyse aus genau den
    /// Merkmalen, die einen Beleg ausmachen: Art, Objekt und Stichtag stehen in Ordner und
    /// Dateiname. Am <see cref="Document.DocumentDate"/> hinge der Vergleich schief — es trägt
    /// den Ablagetag, wo kein Schreibdatum gelesen wurde, und dann wären zwei Berichte aus
    /// verschiedenen Jahren, am selben Tag abgelegt, plötzlich derselbe Beleg.</para>
    /// <para>Aufgehalten wird nichts: eine berichtigte Fassung desselben Schreibens bekäme
    /// denselben Namen. Der Verdacht steht dort, wo ein Mensch ihn sieht — im Eingang und im
    /// Prüfschritt.</para>
    /// </remarks>
    public async Task<Document?> FindSameFilingAsync(int documentId, CancellationToken ct = default)
    {
        var abgelegt = await db.Documents.AsNoTracking().FirstAsync(d => d.Id == documentId, ct);

        // Nur bei erkannter Art. Sonst ist der Ablagename der eingereichte Dateiname, und der
        // sagt über den Inhalt nichts: ein Scanner, der jedes Blatt „scan_0001.pdf“ nennt, ließe
        // den Verdacht bei jedem zweiten Zettel aufleuchten — und ein Hinweis, der immer
        // dasteht, wird nicht mehr gelesen.
        if (abgelegt.ScanKind is not { Length: > 0 } art)
        {
            return null;
        }

        var stamm = FilingStem(abgelegt.RelativePath);
        var ordner = FilingFolder(abgelegt.RelativePath);

        // Vorgesiebt über Art und Ordner: beides kann die Datenbank. Den Namen selbst vergleicht
        // der Dienst — die Ausweichziffer abzuschneiden ist keine Abfrage, die SQLite kennt.
        var kandidaten = await db.Documents.AsNoTracking()
            .Where(d => d.Id != documentId && d.ScanKind == art && d.RelativePath.StartsWith(ordner))
            .OrderBy(d => d.Id)
            .ToListAsync(ct);

        return kandidaten.FirstOrDefault(d => FilingStem(d.RelativePath) == stamm);
    }

    /// <summary>Der Ordner eines Ablagepfads, mit Schrägstrich am Ende.</summary>
    private static string FilingFolder(string relativePath)
    {
        var strich = relativePath.LastIndexOf('/');
        return strich < 0 ? string.Empty : relativePath[..(strich + 1)];
    }

    /// <summary>
    /// Der Ablagepfad ohne die Ziffer, mit der die Ablage einem besetzten Namen ausweicht.
    /// </summary>
    /// <remarks>
    /// <c>Statusreport_2016-07-31_1.pdf</c> und <c>Statusreport_2016-07-31.pdf</c> sind derselbe
    /// Name. Abgeschnitten wird nur eine <em>kurze</em> Zahl: Ausweichziffern zählen bei eins los
    /// und bleiben klein, während <c>_2016</c> zum Namen gehört. Vier Stellen sind eine
    /// Jahreszahl und bleiben stehen.
    /// </remarks>
    private static string FilingStem(string relativePath)
    {
        var ohneEndung = relativePath[..^Path.GetExtension(relativePath).Length];
        var strich = ohneEndung.LastIndexOf('_');

        if (strich <= 0)
        {
            return ohneEndung;
        }

        var hinten = ohneEndung[(strich + 1)..];

        return hinten is { Length: > 0 and < 4 } && hinten.All(char.IsAsciiDigit)
            ? ohneEndung[..strich]
            : ohneEndung;
    }

    /// <summary>Der Abdruck eines Stroms — SHA-256, klein geschrieben.</summary>
    /// <remarks>
    /// Der Strom wird dabei bis zum Ende gelesen. Wer ihn danach noch braucht, spult ihn zurück.
    /// </remarks>
    public static async Task<string> FingerprintAsync(Stream content, CancellationToken ct = default)
        => Convert.ToHexStringLower(await SHA256.HashDataAsync(content, ct));

    /// <summary>Der Abdruck einer abgelegten Datei — <c>null</c>, wenn sie nicht (mehr) da ist.</summary>
    private async Task<string?> FingerprintAsync(string relativePath, CancellationToken ct)
    {
        if (paths.Resolve(relativePath) is not { } absolut || !File.Exists(absolut))
        {
            return null;
        }

        await using var datei = File.OpenRead(absolut);
        return await FingerprintAsync(datei, ct);
    }

    public async Task<DocumentDetailDto?> UpdateAsync(
        int id, UpdateDocumentRequest request, CancellationToken ct = default)
    {
        var document = await db.Documents.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (document is null)
        {
            return null;
        }

        // Ein Fach gehoert zu genau einem Bereich. Wechselt der Bereich, faellt es -- sonst
        // stuende am Beleg ein Fach, das sein eigener Bereichsfilter nie zeigt, und niemand
        // kaeme mehr hin ausser ueber die Suche.
        //
        // Der Hinweg war bewacht: SetDocumentFolderAsync weist ein Fach aus einem fremden
        // Bereich ab. Der Rueckweg war es nicht -- und seit der Bereich hier gewaehlt wird
        // statt der Art zu folgen, laesst er sich absichtlich gehen.
        if (request.Area != document.Area)
        {
            document.FolderId = null;
        }

        document.Title = request.Title.Trim();
        document.DocumentTypeId = request.DocumentTypeId;
        document.Area = request.Area;
        document.Description = request.Description;
        document.DocumentDate = request.DocumentDate;
        document.ValidFrom = request.ValidFrom;
        document.ValidUntil = request.ValidUntil;
        document.Tags = request.Tags is { Count: > 0 } ? string.Join(',', request.Tags) : null;
        document.UpdatedAt = clock.Now;

        await db.SaveChangesAsync(ct);

        // Und die Datei hinterher, wenn der Bereich ein anderer geworden ist. Ohne das sagte
        // der Eintrag „Wohnen“ und der Ordner weiter „Sonstiges“ — und wer im Dateimanager
        // sucht, sucht am falschen Platz.
        //
        // <see cref="RefileAsync"/> fasst nur an, was noch unter „Unbekannt“ liegt. Ein Beleg,
        // der schon bei seinem Objekt steht, bleibt also liegen: Dort hat eine Zuordnung ihn
        // hingelegt, und eine geänderte Art ist kein Grund, eine eingerichtete Ablage
        // umzubauen.
        await RefileAsync(id, request.Area, null, ct);

        return await GetAsync(id, ct);
    }

    /// <summary>
    /// Setzt den Pfad eines Dokuments neu, dessen Datei verschoben wurde. Der Eintrag bleibt
    /// derselbe — Verknüpfungen, Tags und Metadaten gehen dabei nicht verloren.
    /// </summary>
    public async Task<DocumentDetailDto?> FixPathAsync(
        int id, string relativePath, CancellationToken ct = default)
    {
        var document = await db.Documents.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (document is null)
        {
            return null;
        }

        var normalized = relativePath.Replace('\\', '/').Trim().TrimStart('/');
        if (paths.Resolve(normalized) is not { } absolute)
        {
            throw new ArgumentException("Der Pfad führt aus dem Dokumentordner heraus.");
        }

        if (!File.Exists(absolute))
        {
            throw new ArgumentException("Unter diesem Pfad liegt keine Datei.");
        }

        document.RelativePath = normalized;
        document.FileName = Path.GetFileName(normalized);
        document.Extension = Path.GetExtension(normalized).ToLowerInvariant();
        document.UpdatedAt = clock.Now;

        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>
    /// Die Namen, die ein Gerät vergibt, wenn niemand einen nennt.
    /// </summary>
    /// <remarks>
    /// <para>Sie sind nicht falsch, sie sagen nur nichts: Ein Scanner zählt durch, ein Telefon
    /// nimmt das Datum der Aufnahme. Wer im Dateimanager sucht, unterscheidet daran keine zwei
    /// Belege. Alles andere gilt als <em>gepflegt</em> und bleibt stehen — die Grenze muss
    /// eng sein, denn ein überschriebener Name ist nicht zurückzuholen.</para>
    /// <para>Dasselbe Muster entscheidet an zwei Stellen: hier, ob ein Dateiname überschrieben
    /// werden darf, und in <see cref="BelegName"/>, ob ein Titel etwas aussagt. Zwei Fassungen
    /// liefen auseinander, sobald eine um eine Scannerform erweitert würde — deshalb steht es
    /// dort und wird hier nur geholt.</para>
    /// </remarks>
    private static System.Text.RegularExpressions.Regex GeraeteName => BelegName.Geraetename;

    /// <summary>
    /// Benennt einen Beleg um, der noch den Namen seines Geräts trägt.
    /// </summary>
    /// <remarks>
    /// <para>Nach dem Zuordnen im Eingang liegt der Beleg beim richtigen Vertrag und heißt
    /// weiter „Scannen0007“. Der Ordner stimmt dann, der Name nicht — und im Dateimanager
    /// unterscheidet nichts die eine Seite von der nächsten.</para>
    /// <para>Angefasst wird <b>nur</b>, was nach einem Gerätenamen aussieht. Was ein Mensch
    /// benannt hat, bleibt: Ein überschriebener Name ist nicht zurückzuholen, und die Anwendung
    /// weiß nicht besser als er, wie sein Beleg heißen soll.</para>
    /// <para>Gibt den neuen Pfad zurück oder <c>null</c>, wenn nichts zu tun war.</para>
    /// </remarks>
    public async Task<string?> RenameIfScannedAsync(
        int documentId, string typeName, string targetName, DateOnly? documentDate,
        CancellationToken ct = default)
    {
        var document = await db.Documents.FirstOrDefaultAsync(d => d.Id == documentId, ct);
        if (document is null)
        {
            return null;
        }

        // Angefasst wird, was nach einem Gerätenamen aussieht — oder was die Anwendung selbst
        // vergeben hat. Letzteres ist der Fall nach dem Einliefern: Dort hieß der Beleg schon
        // „Gebührenbescheid_2026-10-05“, und erst beim Zuordnen kommt das Objekt dazu. Ohne
        // das Kennzeichen bliebe der Name auf halber Strecke stehen.
        var stamm = Path.GetFileNameWithoutExtension(document.FileName);
        if (!GeraeteName.IsMatch(stamm) && !document.HasGeneratedName)
        {
            return null;
        }

        var teile = new List<string> { typeName, targetName };
        if (documentDate is { } tag)
        {
            teile.Add(tag.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        }

        var neu = DocumentPathService.Sanitize(
            string.Join("_", teile.Where(s => !string.IsNullOrWhiteSpace(s)))
            + Path.GetExtension(document.FileName));

        if (string.Equals(neu, document.FileName, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var ordner = FilingFolder(document.RelativePath);
        var ziel = paths.Move(document.RelativePath, ordner + neu);

        if (ziel is null)
        {
            return null;
        }

        document.RelativePath = ziel;
        document.FileName = Path.GetFileName(ziel);

        // Der Name stammt jetzt von der Anwendung. Beim nächsten Schritt — etwa wenn das Objekt
        // dazukommt — darf sie ihn deshalb schärfen, ohne an einem Muster zu raten.
        document.HasGeneratedName = true;
        document.UpdatedAt = clock.Now;
        await db.SaveChangesAsync(ct);

        return ziel;
    }

    /// <summary>
    /// Wohin die Vorlage dieser Belegart den Beleg legen würde — oder <c>null</c>.
    /// </summary>
    /// <remarks>
    /// <para>Getrennt vom Verschieben, damit der Schirm den Zielpfad nennen kann, bevor
    /// jemand drückt. Ein Knopf, der eine Datei bewegt, ohne vorher zu sagen wohin, ist
    /// eine Zusage ins Blaue.</para>
    /// <para><b>Nur Vorlagen ohne Platzhalter.</b> <c>Lebensversicherung/{ziel}/{jahr}</c>
    /// bräuchte das Zielobjekt und den Stichtag; beide stehen hier nicht zur Verfügung, und
    /// einen davon zu raten hieße, einen Ordner zu erfinden. Diese Belege bleiben, wo sie
    /// sind — lieber kein Knopf als einer, der daneben legt.</para>
    /// <para><c>null</c> heißt: keine Art, Platzhalter in der Vorlage, der Pfad stammt
    /// nicht aus dieser Ablage, oder der Beleg liegt schon richtig.</para>
    /// </remarks>
    public static string? KindFolderTarget(string? scanKind, string relativePath)
    {
        if (scanKind is not { Length: > 0 } schluessel
            || DocumentKindLibrary.All.FirstOrDefault(a => a.Key == schluessel) is not { } art
            || art.FolderTemplate.Contains('{', StringComparison.Ordinal)
            || !DocumentPathService.IsFiledHere(relativePath))
        {
            return null;
        }

        var ziel = string.Join('/',
        [
            DocumentPathService.FolderFor(art.Area),
            .. art.FolderTemplate.Split('/', StringSplitOptions.RemoveEmptyEntries),
            Path.GetFileName(relativePath),
        ]);

        return ziel == relativePath ? null : ziel;
    }

    /// <summary>
    /// Legt einen Beleg dorthin, wo die Vorlage seiner Belegart ihn haben will.
    /// </summary>
    /// <remarks>
    /// <para><b>Wofür das gebraucht wird.</b> Die Vorlage gilt beim Einliefern. Ändert sie
    /// sich danach — weil sie falsch war —, bleiben die schon abgelegten Belege liegen, und
    /// dieselbe Sache liegt an zwei Stellen. Genau das war am 18.12.2026 der Fall: Drei
    /// Stromvorlagen stellten ihren eigenen Bereich voran und legten eine Ebene zu tief ab.
    /// Ohne diesen Weg hätte man jede Datei im Dateimanager anfassen und den Eintrag
    /// hinterher von Hand korrigieren müssen.</para>
    /// <para><b>Der Eintrag bleibt derselbe.</b> Nur Pfad und Dateiname wandern mit;
    /// Verknüpfungen, Tags, gelesener Text und Vorgänge hängen an der Nummer und nicht am
    /// Pfad.</para>
    /// <para>Gibt den neuen Pfad zurück, oder <c>null</c>, wenn nichts zu tun war.</para>
    /// </remarks>
    public async Task<string?> RefileToKindAsync(int documentId, CancellationToken ct = default)
    {
        var document = await db.Documents.FirstOrDefaultAsync(d => d.Id == documentId, ct);

        if (document is null
            || KindFolderTarget(document.ScanKind, document.RelativePath) is not { } ziel
            || paths.Move(document.RelativePath, ziel) is not { } neu)
        {
            return null;
        }

        document.RelativePath = neu;
        document.FileName = Path.GetFileName(neu);
        document.UpdatedAt = clock.Now;

        await db.SaveChangesAsync(ct);

        return neu;
    }

    /// <summary>
    /// Legt einen Beleg dorthin, wo Bereich und Objekt ihn haben wollen.
    /// </summary>
    /// <remarks>
    /// <para><b>Der Bereich wandert mit.</b> Wer am Prüfplatz eine Art aus einem anderen Bereich
    /// wählt, verschiebt den Beleg auch fachlich. Bliebe die Datei im alten Bereichsordner,
    /// widersprächen sich Ablage und Eintrag — und der Dateimanager zeigte eine Wohnungssache
    /// unter Sonstiges.</para>
    /// <para><b>Das erste Segment ist der Bereich, und nur das wird ersetzt.</b> Was darunter
    /// steht, hat die Einlieferung sich überlegt — <c>Kontoauszuege/2026</c>,
    /// <c>Lebensversicherung/Musterkasse/2026</c> — und das bleibt. Ein Beleg, den die Erkennung
    /// nicht einordnen konnte, liegt flach im Bereichsordner und zieht als Ganzes um.</para>
    /// <para><b>Nur die eigene Ablage.</b> Steht vorn kein Bereichsordner, stammt der Pfad nicht
    /// von hier — dann fasst ihn niemand an. Wer von Hand einsortiert hat, behält seine
    /// Ordnung.</para>
    /// <para><b><c>Unbekannt</c> weicht dem Objektnamen.</b> Die Leseregeln legen einen erkannten
    /// Beleg ohne gefundenes Ziel unter diesem Namen ab; wird das Ziel nachgetragen, heißt der
    /// Ordner danach so wie das Objekt. Ohne Objektnamen bleibt er stehen: Ein Beleg ohne Objekt
    /// ist abgelegt und nicht zugeordnet, und der Ordner sagt dann genau das.</para>
    /// <para>Gibt den neuen Pfad zurück oder <c>null</c>, wenn nichts zu tun war.</para>
    /// </remarks>
    public async Task<string?> RefileAsync(
        int documentId, DocumentArea area, string? targetName, CancellationToken ct = default)
    {
        var document = await db.Documents.FirstOrDefaultAsync(d => d.Id == documentId, ct);
        if (document is null)
        {
            return null;
        }

        // Die Einlieferung legt einen unerkannten Beleg flach in den Bereichsordner ab —
        // „Sonstiges/Scannen0042.pdf“, ohne Objektsegment. Genau dieser Fall kommt am Prüfplatz
        // an, und an ihm hängt, ob der Bereichswechsel überhaupt etwas bewegt.
        if (!DocumentPathService.IsFiledHere(document.RelativePath))
        {
            return null;
        }

        var segmente = document.RelativePath.Split('/');

        // Der Objektordner, falls die Erkennung einen offengelassen hat. Nicht genau einmal
        // vorhanden heißt: Es gibt keinen eindeutigen, und dann wird auch keiner geraten. Vor
        // dem Bereichsordner kann keiner stehen, deshalb zählt nur eine Stelle hinter der null.
        var stelle = segmente.Count(s => s == DocumentKind.UnknownTarget) == 1
            ? Array.IndexOf(segmente, DocumentKind.UnknownTarget)
            : -1;

        // Die Entschärfung macht aus einem leeren Namen „Dokument“, und der Beleg läge danach in
        // einem Ordner, den niemand so genannt hat.
        if (stelle > 0
            && !string.IsNullOrWhiteSpace(targetName)
            && DocumentPathService.Sanitize(targetName) is { Length: > 0 } ordner)
        {
            segmente[stelle] = ordner;
        }

        segmente[0] = DocumentPathService.FolderFor(area);

        var ziel = string.Join('/', segmente);
        if (ziel == document.RelativePath)
        {
            return null;
        }

        if (paths.Move(document.RelativePath, ziel) is not { } neu)
        {
            return null;
        }

        document.RelativePath = neu;
        document.FileName = Path.GetFileName(neu);
        document.UpdatedAt = clock.Now;

        await db.SaveChangesAsync(ct);
        return neu;
    }

    /// <summary>
    /// Der Name eines Verknüpfungsziels — <c>null</c>, wenn es das Objekt nicht (mehr) gibt.
    /// </summary>
    /// <remarks>
    /// Durchgereicht, damit nicht jeder Dienst, der einen Objektnamen braucht, den
    /// Etikettendienst zusätzlich entgegennehmen muss. Die Auflösung ist polymorph und gehört
    /// an eine Stelle; wer sie hier erfragt, bekommt dieselbe Antwort wie die Dokumentzeile.
    /// </remarks>
    public Task<string?> TargetLabelAsync(
        LinkTargetType type, int targetId, CancellationToken ct = default)
        => labels.ResolveAsync(type, targetId, ct);

    /// <summary>Hängt ein Dokument an ein Fachobjekt. Prüft, dass das Ziel im Haushalt existiert.</summary>
    public Task<DocumentLinkDto?> LinkAsync(
        int documentId, LinkTargetType type, int targetId, CancellationToken ct = default)
        => LinkAsync(documentId, type, targetId, DocumentLinkRole.Plain, ct);

    /// <summary>
    /// Verknüpft einen Beleg mit einem Ziel und sagt dabei, was die Verknüpfung bedeutet.
    /// </summary>
    /// <remarks>
    /// <para>Eine Rolle wird <b>gesetzt, nie gelöscht</b>: Besteht die Verknüpfung schon und
    /// kommt eine Rolle dazu, bekommt sie die Rolle. Kommt später ein Aufruf ohne, bleibt sie.
    /// Sonst nähme ein beiläufiges Verknüpfen den Vermerk wieder weg, den ein Mensch gesetzt
    /// hat — und zwar lautlos.</para>
    /// <para>Der eindeutige Index über Beleg, Zielart und Ziel sorgt dafür, dass es je Paar bei
    /// einer Zeile bleibt. Zwei Rollen zwischen denselben zwei Belegen gäbe es damit nicht.</para>
    /// </remarks>
    public async Task<DocumentLinkDto?> LinkAsync(
        int documentId, LinkTargetType type, int targetId, DocumentLinkRole role,
        CancellationToken ct = default)
    {
        if (!await db.Documents.AnyAsync(d => d.Id == documentId, ct))
        {
            return null;
        }

        var label = await labels.ResolveAsync(type, targetId, ct);
        if (label is null)
        {
            throw new ArgumentException("Das Ziel der Verknüpfung gibt es nicht.");
        }

        var existing = await db.DocumentLinks.FirstOrDefaultAsync(
            l => l.DocumentId == documentId && l.TargetType == type && l.TargetId == targetId, ct);

        if (existing is null)
        {
            existing = new DocumentLink
            {
                DocumentId = documentId,
                TargetType = type,
                TargetId = targetId,
                Role = role,
                CreatedAt = clock.Now,
            };

            db.DocumentLinks.Add(existing);
            await db.SaveChangesAsync(ct);
        }
        else if (role != DocumentLinkRole.Plain && existing.Role != role)
        {
            existing.Role = role;
            await db.SaveChangesAsync(ct);
        }

        return new DocumentLinkDto
        {
            Id = existing.Id,
            TargetType = type,
            TargetId = targetId,
            Role = existing.Role,
            Label = label,
            TargetLabel = ObjectLabelService.TargetLabel(type),
        };
    }

    /// <summary>Hängt mehrere Belege an dasselbe Objekt.</summary>
    /// <remarks>
    /// <para>Das Ziel wird <b>einmal</b> nachgeschlagen und nicht je Beleg: Es ist für alle
    /// dasselbe, und ein Ziel, das es nicht gibt, soll den Lauf beenden, bevor die erste Zeile
    /// geschrieben ist. Sonst hinge die Hälfte und die andere nicht.</para>
    /// <para>Was schon an diesem Objekt hängt, bleibt liegen — und zählt als übergangen, nicht
    /// als erledigt. Dasselbe Objekt zweimal am selben Beleg wäre keine Verknüpfung mehr,
    /// sondern ein Doppeleintrag, den später niemand erklären kann.</para>
    /// <para>Ein Durchgang, ein Speichern. Ein halb gelungener Lauf über hundert Belege ist
    /// schlimmer als ein gescheiterter: Beim gescheiterten weiß man, wo man steht.</para>
    /// </remarks>
    public async Task<BatchDocumentResultDto> LinkBatchAsync(
        BatchLinkDocumentsRequest request, CancellationToken ct = default)
    {
        var label = await labels.ResolveAsync(request.TargetType, request.TargetId, ct)
            ?? throw new ArgumentException("Das Ziel der Verknüpfung gibt es nicht.");

        var ids = request.DocumentIds.Distinct().ToList();

        // Der Mandantenfilter des Kontextes steht an beiden Abfragen. Eine Nummer aus einem
        // fremden Haushalt faellt hier heraus und zaehlt als nicht gefunden.
        var vorhanden = await db.Documents
            .Where(d => ids.Contains(d.Id))
            .Select(d => d.Id)
            .ToListAsync(ct);

        var schonDa = await db.DocumentLinks
            .Where(l => ids.Contains(l.DocumentId)
                && l.TargetType == request.TargetType
                && l.TargetId == request.TargetId)
            .Select(l => l.DocumentId)
            .ToListAsync(ct);

        var offen = vorhanden.Except(schonDa).ToList();

        foreach (var id in offen)
        {
            db.DocumentLinks.Add(new DocumentLink
            {
                DocumentId = id,
                TargetType = request.TargetType,
                TargetId = request.TargetId,
                Role = DocumentLinkRole.Plain,
                CreatedAt = clock.Now,
            });
        }

        if (offen.Count > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        var fehlt = ids.Count - vorhanden.Count;
        var teile = new List<string> { $"{offen.Count} × {label}" };

        if (schonDa.Count > 0)
        {
            teile.Add($"{schonDa.Count} {(schonDa.Count == 1 ? "hing" : "hingen")} schon daran");
        }

        if (fehlt > 0)
        {
            teile.Add($"{fehlt} nicht gefunden");
        }

        return new BatchDocumentResultDto
        {
            Changed = offen.Count,
            Skipped = ids.Count - offen.Count,
            Message = string.Join(" · ", teile),
        };
    }

    /// <summary>
    /// Gibt mehreren Belegen auf einmal dieselbe Art — und schiebt die Dateien mit.
    /// </summary>
    /// <remarks>
    /// <para><b>Warum der Bereich mitgeht.</b> Die Art bestimmt, wo ein Beleg liegt. Bliebe
    /// der Bereich stehen, säße der Eintrag unter „Wohnen" und die Datei weiter unter
    /// „Sonstiges" — wer im Dateimanager sucht, süchte am falschen Platz.</para>
    /// <para><b>Was liegenbleibt.</b> <see cref="RefileAsync"/> fasst nur an, was noch unter
    /// „Unbekannt" liegt. Ein Beleg, den eine Zuordnung schon zu seinem Objekt gelegt hat,
    /// bleibt dort: Eine geänderte Art ist kein Grund, eine eingerichtete Ablage umzubauen.
    /// Das ist dieselbe Regel wie am einzelnen Beleg, und sie steht hier, damit beide Wege
    /// nicht auseinanderlaufen.</para>
    /// <para><b>Gesetzt, nicht nachgetragen.</b> Anders als beim Datum aus dem Dateinamen,
    /// das nur füllt, was leer ist. Wer Belege ankreuzt und eine Art wählt, meint sie für
    /// alle — die Auswahl ist die Entscheidung. Wie viele vorher eine andere Art trugen,
    /// nennt die Meldung hinterher.</para>
    /// </remarks>
    /// <exception cref="ArgumentException">Die Art gibt es im eigenen Haushalt nicht.</exception>
    public async Task<BatchDocumentResultDto> SetTypeBatchAsync(
        BatchTypeDocumentsRequest request, CancellationToken ct = default)
    {
        var typ = await db.DocumentTypes.AsNoTracking()
            .Where(t => t.Id == request.DocumentTypeId)
            .Select(t => new { t.Id, t.Name, t.Area })
            .FirstOrDefaultAsync(ct)
            ?? throw new ArgumentException("Diese Belegart gibt es nicht.");

        var ids = request.DocumentIds.Distinct().ToList();

        // Der Mandantenfilter steht an der Abfrage. Eine Nummer aus einem fremden Haushalt
        // fällt heraus und zählt als nicht gefunden.
        var belege = await db.Documents.Where(d => ids.Contains(d.Id)).ToListAsync(ct);

        var vorherAndere = belege.Count(d => d.DocumentTypeId is { } alt && alt != typ.Id);

        // Nennt die Art keinen Bereich, ist auch keiner zu ändern: Der Beleg bekommt die Art
        // und bleibt liegen, wo er liegt. Vor dem 02.01.2027 konnte das nicht vorkommen — da
        // trug jede Art einen Bereich, und eine Art zu setzen hieß, den Beleg zu verschieben.
        var geaendert = belege
            .Where(d => d.DocumentTypeId != typ.Id || (typ.Area is { } b && d.Area != b))
            .ToList();

        foreach (var beleg in geaendert)
        {
            beleg.DocumentTypeId = typ.Id;

            if (typ.Area is { } bereich)
            {
                beleg.Area = bereich;
            }

            beleg.UpdatedAt = clock.Now;
        }

        if (geaendert.Count > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        // Erst speichern, dann schieben. Scheitert ein Umzug, steht die Art trotzdem — und
        // der Beleg ist auffindbar. Andersherum wäre die Datei fort und der Eintrag wiese
        // weiter auf den alten Platz.
        foreach (var beleg in geaendert)
        {
            // Der Bereich des Belegs, nicht der der Art: Oben wurde er gesetzt, wo die Art
            // einen nennt, und sonst stehen gelassen. Hier wieder an der Art zu fragen hiesse,
            // einer Art ohne Bereich die Datei nach nirgendwo zu schieben.
            await RefileAsync(beleg.Id, beleg.Area, null, ct);
        }

        var fehlt = ids.Count - belege.Count;
        var teile = new List<string> { $"{geaendert.Count} × {typ.Name}" };

        if (vorherAndere > 0)
        {
            teile.Add($"{vorherAndere} {(vorherAndere == 1 ? "trug" : "trugen")} vorher eine andere Art");
        }

        if (fehlt > 0)
        {
            teile.Add($"{fehlt} nicht gefunden");
        }

        return new BatchDocumentResultDto
        {
            Changed = geaendert.Count,
            Skipped = ids.Count - geaendert.Count,
            Message = string.Join(" · ", teile),
        };
    }

    public async Task<bool> UnlinkAsync(int linkId, CancellationToken ct = default)
    {
        var link = await db.DocumentLinks.FirstOrDefaultAsync(l => l.Id == linkId, ct);
        if (link is null)
        {
            return false;
        }

        db.DocumentLinks.Remove(link);
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Löscht den Eintrag. Die Datei bleibt liegen — sie kann anderswo gebraucht werden, und ein
    /// versehentliches Löschen im Dateisystem lässt sich nicht rückgängig machen.
    /// </summary>
    public async Task<bool> DeleteAsync(int id, CancellationToken ct = default)
    {
        var document = await db.Documents.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (document is null)
        {
            return false;
        }

        db.Documents.Remove(document);
        await db.SaveChangesAsync(ct);
        log.LogInformation("Dokumenteintrag {Id} gelöscht. Die Datei {Pfad} bleibt bestehen.",
            id, document.RelativePath);

        return true;
    }

    /// <summary>
    /// Wirft mehrere Belegeinträge auf einmal weg. Die Dateien bleiben liegen.
    /// </summary>
    /// <remarks>
    /// <para>Dasselbe wie <see cref="DeleteAsync"/>, nur für viele: Es verschwindet der
    /// Eintrag, nicht das Blatt. Die Verknüpfungen fallen mit ihm — das Objekt selbst bleibt
    /// unberührt.</para>
    /// <para><b>Warum die Meldung beide Zahlen nennt.</b> Wer einen Stapel wegwirft und
    /// hinterher an einem Vertrag Belege vermisst, soll nicht raten müssen, wo sie geblieben
    /// sind. Die Verknüpfung ist das, was der Löschvorgang <em>außerhalb</em> der Belegliste
    /// anfasst, und nur sie kann später jemanden überraschen.</para>
    /// <para>Ein Durchgang, ein Speichern — aus demselben Grund wie bei
    /// <see cref="LinkBatchAsync"/>: Ein halb gelungener Lauf hinterlässt einen Zustand, den
    /// niemand mehr auseinandersortiert.</para>
    /// </remarks>
    public async Task<BatchDocumentResultDto> DeleteBatchAsync(
        BatchDeleteDocumentsRequest request, CancellationToken ct = default)
    {
        var ids = request.DocumentIds.Distinct().ToList();

        // Der Mandantenfilter des Kontextes steht an beiden Abfragen. Eine Nummer aus einem
        // fremden Haushalt faellt hier heraus und zaehlt als nicht gefunden.
        var treffer = await db.Documents.Where(d => ids.Contains(d.Id)).ToListAsync(ct);
        var gefunden = treffer.Select(d => d.Id).ToList();

        // Vorher zaehlen: Nach dem Loeschen gibt es die Zeilen nicht mehr, und der
        // Fremdschluessel raeumt sie weg, ohne zu sagen wie viele.
        var verknuepfungen = await db.DocumentLinks
            .CountAsync(l => gefunden.Contains(l.DocumentId), ct);

        if (treffer.Count > 0)
        {
            db.Documents.RemoveRange(treffer);
            await db.SaveChangesAsync(ct);
        }

        foreach (var beleg in treffer)
        {
            log.LogInformation("Dokumenteintrag {Id} gelöscht. Die Datei {Pfad} bleibt bestehen.",
                beleg.Id, beleg.RelativePath);
        }

        var teile = new List<string>
        {
            $"{treffer.Count} {(treffer.Count == 1 ? "Beleg" : "Belege")} gelöscht",
        };

        if (verknuepfungen > 0)
        {
            teile.Add($"mit {verknuepfungen} "
                + (verknuepfungen == 1 ? "Verknüpfung" : "Verknüpfungen"));
        }

        var fehlt = ids.Count - treffer.Count;

        if (fehlt > 0)
        {
            teile.Add($"{fehlt} nicht gefunden");
        }

        return new BatchDocumentResultDto
        {
            Changed = treffer.Count,
            Skipped = fehlt,
            Message = string.Join(" · ", teile),
        };
    }

    /// <summary>
    /// Trägt das Datum aus dem Dateinamen nach, wo der Beleg noch auf dem Einlesetag steht.
    /// </summary>
    /// <remarks>
    /// <para><b>Warum es das gibt.</b> Jeder Beleg ohne lesbares Datum bekam den Tag seiner
    /// Einlieferung. Beim Nachziehen einer gewachsenen Ablage heißt das: Hunderte Schreiben aus
    /// vielen Jahren stehen alle an einem Tag. Die Liste sortiert nach Dokumentdatum, also
    /// steht die Ablage da wie an einem einzigen Nachmittag entstanden. Seit
    /// <see cref="BelegName.DatumAus"/> springt der Dateiname beim Einliefern ein — aber nur
    /// für das, was danach kommt. Dieser Weg holt nach, was schon liegt.</para>
    /// <para><b>Die Schranke.</b> Angefasst wird nur, was noch auf dem Tag seiner Einlieferung
    /// steht. Ein gelesenes oder von Hand gesetztes Datum ist mehr wert als ein hergeleitetes
    /// und bleibt deshalb stehen, auch wenn der Dateiname etwas anderes sagt. Ohne diese
    /// Schranke wäre ein Fehlgriff in der Liste nicht zurückzunehmen.</para>
    /// <para><b>Die Schranke abnehmen.</b> <see cref="BatchDateFromFileNameRequest.Overwrite"/>
    /// setzt sie aus. Das ist kein Schalter für den Zweifelsfall: Er schreibt eine Herleitung
    /// über eine Ablesung. Vertretbar ist er dort, wo <em>gemessen</em> wurde, dass beide
    /// dasselbe sagen — bei den Statusberichten etwa nennen Dateiname und gelesener Stichtag
    /// in jedem Fall denselben Tag, und das gesetzte Datum ist nicht der Stichtag, sondern das
    /// Briefdatum. Dann bringt er zwei Bedeutungen in einem Feld auf eine.</para>
    /// <para><b>Was dabei verloren gehen kann.</b> Nichts, was gelesen wurde. Wohl aber ein
    /// Einlesetag, der zufällig stimmte — bei einem Beleg, der wirklich am Tag seiner
    /// Einlieferung ausgestellt wurde und dessen Dateiname einen anderen Tag nennt. Dann
    /// gewinnt der Name. Das ist der Preis dafür, dass der Einlesetag selbst keine Angabe ist.</para>
    /// </remarks>
    public async Task<BatchDocumentResultDto> SetDateFromFileNameBatchAsync(
        BatchDateFromFileNameRequest request, CancellationToken ct = default)
    {
        var ids = request.DocumentIds.Distinct().ToList();

        // Der Mandantenfilter des Kontextes steht an der Abfrage. Eine Nummer aus einem
        // fremden Haushalt faellt hier heraus und zaehlt als nicht gefunden.
        var treffer = await db.Documents.Where(d => ids.Contains(d.Id)).ToListAsync(ct);

        var geaendert = 0;
        var ohneDatumImNamen = 0;
        var schonDatiert = 0;

        foreach (var beleg in treffer)
        {
            // Der Einlesetag ist der Tag, an dem der Eintrag entstand. Steht das Dokumentdatum
            // woanders, hat es jemand gesetzt oder ein Leser gefunden — beides bleibt stehen,
            // solange der Aufrufer nicht ausdruecklich das Gegenteil verlangt.
            if (!request.Overwrite
                && beleg.DocumentDate != DateOnly.FromDateTime(beleg.CreatedAt.Date))
            {
                schonDatiert++;
                continue;
            }

            if (BelegName.DatumAus(beleg.FileName) is not { } ausDemNamen)
            {
                ohneDatumImNamen++;
                continue;
            }

            if (ausDemNamen == beleg.DocumentDate)
            {
                // Der Name nennt denselben Tag. Nichts zu tun, und kein Fehler.
                schonDatiert++;
                continue;
            }

            beleg.DocumentDate = ausDemNamen;
            beleg.UpdatedAt = clock.Now;
            geaendert++;
        }

        if (geaendert > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        var teile = new List<string>
        {
            $"{geaendert} {(geaendert == 1 ? "Beleg" : "Belege")} datiert",
        };

        if (ohneDatumImNamen > 0)
        {
            teile.Add($"{ohneDatumImNamen} ohne Datum im Dateinamen");
        }

        if (schonDatiert > 0)
        {
            teile.Add($"{schonDatiert} hatten schon eins");
        }

        var fehlt = ids.Count - treffer.Count;

        if (fehlt > 0)
        {
            teile.Add($"{fehlt} nicht gefunden");
        }

        return new BatchDocumentResultDto
        {
            Changed = geaendert,
            Skipped = treffer.Count - geaendert + fehlt,
            Message = string.Join(" · ", teile),
        };
    }

    /// <summary>Öffnet die Datei zum Ausliefern, oder <c>null</c>, wenn sie fehlt.</summary>
    /// <param name="forDisplay">
    /// Für die Vorschau im Rahmen statt zum Herunterladen. Ändert nur die Typangabe, nie die
    /// Bytes — siehe <see cref="AnzeigeTyp"/>.
    /// </param>
    public async Task<(Stream Content, string FileName, string ContentType)?> OpenAsync(
        int id, bool forDisplay = false, CancellationToken ct = default)
    {
        var document = await db.Documents.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, ct);
        if (document is null || paths.Resolve(document.RelativePath) is not { } absolute
            || !File.Exists(absolute))
        {
            return null;
        }

        // Die Erweiterung ist nicht immer gepflegt — Belege aus dem Scaneingang kamen ohne.
        // Ohne den Rückfall auf den Dateinamen ginge ein sichtbares PDF als
        // „application/octet-stream“ hinaus, und der Browser lüde es herunter statt es zu zeigen.
        var extension = document.Extension is { Length: > 0 } gepflegt
            ? gepflegt
            : Path.GetExtension(document.FileName);

        var typ = forDisplay
            ? AnzeigeTyp(extension, absolute)
            : ContentTypeFor(extension);

        return (File.OpenRead(absolute), document.FileName, typ);
    }

    /// <summary>
    /// Der Typ, unter dem eine Datei im Rahmen <em>angezeigt</em> wird.
    /// </summary>
    /// <remarks>
    /// <para><b>Warum überhaupt ein anderer:</b> Eine CSV geht als <c>text/csv</c> hinaus, und
    /// darauf öffnet der Browser einen Speichern-Dialog, statt sie zu zeigen — die Vorschau im
    /// Scaneingang blieb leer und ein Fenster ging auf, das niemand gerufen hatte. Als
    /// <c>text/plain</c> stellt er dieselben Bytes dar. Der Download behält <c>text/csv</c>:
    /// Dort ist die Tabellenkalkulation das Ziel, und die will den richtigen Typ.</para>
    /// <para><b>Und warum die Zeichensatzangabe nicht geraten wird:</b> Die
    /// Vermögensübersicht einer Bank kam in Windows-1252 — ohne Angabe las der Browser sie als
    /// UTF-8, und aus „Vermögen in €“ wurde eine Reihe von Fragezeichen. Geprüft wird deshalb
    /// am Anfang der Datei, ob die Bytes als UTF-8 aufgehen; tun sie es nicht, ist es im
    /// deutschen Umfeld praktisch immer Windows-1252.</para>
    /// <para>Dass hier gelesen wird, kostet nichts Sichtbares: 64 KB vom Anfang genügen, und
    /// eine abgeschnittene Mehrbyte-Folge am Ende dieses Stücks darf nicht als Fehler zählen —
    /// sonst entschiede die zufällige Stelle des Schnitts über den Zeichensatz.</para>
    /// </remarks>
    private static string AnzeigeTyp(string? extension, string absolute)
    {
        if (!string.Equals(extension, ".csv", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(extension, ".txt", StringComparison.OrdinalIgnoreCase))
        {
            return ContentTypeFor(extension);
        }

        return $"text/plain; charset={(IstUtf8(absolute) ? "utf-8" : "windows-1252")}";
    }

    /// <summary>Ob der Anfang der Datei als UTF-8 aufgeht.</summary>
    /// <remarks>
    /// Dieselbe Frage stellt der Leser, wenn er eine Textdatei vor sich hat — beantwortet wird
    /// sie deshalb an einer Stelle. Zwei Fassungen liefen auseinander, und die Vorschau zeigte
    /// dann einen anderen Zeichensatz als der gespeicherte Text.
    /// </remarks>
    private static bool IstUtf8(string absolute)
    {
        try
        {
            using var strom = File.OpenRead(absolute);
            var puffer = new byte[64 * 1024];
            var gelesen = strom.Read(puffer, 0, puffer.Length);

            return PlainTextReading.IsUtf8(
                puffer.AsSpan(0, gelesen), complete: strom.Position >= strom.Length);
        }
        catch (IOException)
        {
            // Lässt sich die Datei nicht lesen, entscheidet gleich das Ausliefern darüber.
            // Hier eine Kodierung zu behaupten wäre geraten.
            return true;
        }
    }

    /// <summary>
    /// Die Verknüpfung, die den Beleg benennt: sein nächstes Objekt.
    /// </summary>
    /// <remarks>
    /// <para>Ein Beleg hängt oft an mehrerem — eine Arztrechnung am Vorgang, an der Police, unter
    /// der sie eingereicht wird, <em>und</em> an der Buchung, mit der sie bezahlt wurde. Benennen
    /// soll ihn das nächste davon.</para>
    /// <para><b>Vorher stand hier <c>FirstOrDefault()</c> ohne jede Ordnung</b>, und was
    /// „zuerst“ heißt, entschied ein Index: <c>IX_DocumentLinks_DocumentId_TargetType_TargetId</c>
    /// liefert nach TargetType aufsteigend, und <see cref="LinkTargetType.Transaction"/> ist 1.
    /// So gewann die Buchung jedes Mal. Aus einem Schreiben am Haus wurde beim Nachziehen
    /// „Information_&lt;Name des Verkäufers&gt;“, weil eine Kaufbuchung dazugekommen war —
    /// entschieden hatte das niemand.</para>
    /// <para><b>Danach gewann unter mehreren Objekten das zuerst verknüpfte</b>, und auch das war
    /// eine Reihenfolge und keine Entscheidung: Eine Arztrechnung hieß
    /// „Arztrechnung_&lt;Name des Versicherers&gt;“, weil die Police vor dem Vorgang verknüpft
    /// worden war. Der Versicherer steht an jedem dieser Blätter und unterscheidet keine zwei.</para>
    /// <para>Gleich nahe Ziele trennt weiter die Reihenfolge des Verknüpfens: Die erste
    /// Zuordnung ist die, mit der der Beleg abgelegt wurde; eine später nachgetragene ergänzt
    /// sie, sie ersetzt sie nicht.</para>
    /// </remarks>
    private static DocumentLink? BenennendeVerknuepfung(IEnumerable<DocumentLink> links)
        => links
            .OrderBy(l => Naehe(l.TargetType))
            .ThenBy(l => l.Id)
            .FirstOrDefault();

    /// <summary>
    /// Wie nah eine Zielart am Blatt steht — kleiner ist näher.
    /// </summary>
    /// <remarks>
    /// <para>Drei Stufen, und dahinter steht jedes Mal dieselbe Frage: Wovon gibt es genau eines
    /// zu diesem Blatt?</para>
    /// <para><b>Der Vorgang</b> ist die Sache selbst — diese Arztrechnung, diese Rechnung, diese
    /// Abrechnung, diese Anschaffung. <b>Das dauernde Objekt</b> trägt viele Blätter: Unter einer
    /// Police liegen zwanzig Belege, und ihr Name unterscheidet keinen davon. <b>Die Zahlung</b>
    /// zuletzt — sie sagt, womit beglichen wurde, und nicht, worum es geht.</para>
    /// <para>Eine eigene Stufe und nicht der Zahlenwert des Enums: <see cref="LinkTargetType"/>
    /// zählt in der Reihenfolge, in der die Zielarten entstanden sind, und das ist keine
    /// Rangfolge. Genau daran hing die Benennung schon einmal — unabsichtlich, über den
    /// Index.</para>
    /// </remarks>
    private static int Naehe(LinkTargetType type) => type switch
    {
        LinkTargetType.MedicalBill or LinkTargetType.Invoice
            or LinkTargetType.Payslip or LinkTargetType.Purchase => 0,

        LinkTargetType.Transaction or LinkTargetType.Account => 2,

        // Police, Vertrag, Darlehen, Immobilie, Fahrzeug, Depot, Arbeitgeber, Arbeitsvertrag.
        // Und alles Neue: Eine Zielart, die noch niemand eingeordnet hat, gilt als dauerndes
        // Objekt. Das ist die Mitte und damit die Stufe, auf der ein Versehen am wenigsten
        // anrichtet — sie drängt sich weder vor den Vorgang noch hinter die Zahlung.
        _ => 1,
    };

    /// <summary>Die Faecher der offenen Ebene und der Weg dorthin.</summary>
    /// <remarks>
    /// Ohne Bereich gibt es keine Ordner: Die Faecher stehen in einem Bereich, und eine
    /// Ansicht ueber alle Bereiche zeigte Ordner, die unter verschiedenen Schildern haengen
    /// und zufaellig gleich heissen.
    /// </remarks>
    /// <summary>Der Weg zu einem Fach, von außen nach innen — ohne den Bereich.</summary>
    /// <remarks>
    /// Dieselbe Schranke gegen den Ring wie in <see cref="EbeneAsync"/>: Gäbe es doch einmal
    /// einen, liefe die Schleife endlos — und eine Anwendung, die hängt, sagt nicht, warum.
    /// </remarks>
    private async Task<IReadOnlyList<string>> FachwegAsync(int? folderId, CancellationToken ct)
    {
        if (folderId is not { } offen) { return []; }

        var alle = await db.DocumentFolders.AsNoTracking()
            .Select(f => new { f.Id, f.ParentId, f.Name })
            .ToDictionaryAsync(f => f.Id, ct);

        var weg = new List<string>();
        var lauf = alle.GetValueOrDefault(offen);

        while (lauf is not null && weg.Count <= DocumentFolderService.MaximaleTiefe)
        {
            weg.Add(lauf.Name);
            lauf = lauf.ParentId is { } oben ? alle.GetValueOrDefault(oben) : null;
        }

        weg.Reverse();
        return weg;
    }

    private async Task<(IReadOnlyList<DocumentFolderDto> Ebene, IReadOnlyList<DocumentFolderDto> Weg)>
        EbeneAsync(DocumentArea? area, int? folderId, bool folderView, CancellationToken ct)
    {
        if (!folderView || area is not { } bereich) { return ([], []); }

        var alle = await db.DocumentFolders.AsNoTracking()
            .Where(f => f.Area == bereich)
            .OrderBy(f => f.Name)
            .ToListAsync(ct);

        if (alle.Count == 0) { return ([], []); }

        var ids = alle.Select(f => f.Id).ToList();

        var belege = await db.Documents.AsNoTracking()
            .Where(d => d.FolderId != null && ids.Contains(d.FolderId.Value))
            .GroupBy(d => d.FolderId!.Value)
            .Select(g => new { Id = g.Key, Anzahl = g.Count() })
            .ToDictionaryAsync(x => x.Id, x => x.Anzahl, ct);

        var eltern = alle.Where(f => f.ParentId is not null)
            .Select(f => f.ParentId!.Value).ToHashSet();

        DocumentFolderDto Zeile(DocumentFolder f) => new()
        {
            Id = f.Id,
            Area = f.Area,
            ParentId = f.ParentId,
            Name = f.Name,
            DocumentCount = belege.GetValueOrDefault(f.Id),
            HasChildren = eltern.Contains(f.Id),
        };

        var ebene = alle.Where(f => f.ParentId == folderId).Select(Zeile).ToList();

        // Der Weg zurueck, vom offenen Ordner nach oben und dann umgedreht. Die Schranke
        // gegen den Ring ist dieselbe wie im Ordnerdienst: Gaebe es doch einmal einen,
        // liefe die Schleife endlos -- und eine Anwendung, die haengt, sagt nicht, warum.
        var weg = new List<DocumentFolderDto>();
        var lauf = folderId is { } offen ? alle.FirstOrDefault(f => f.Id == offen) : null;

        while (lauf is not null && weg.Count <= DocumentFolderService.MaximaleTiefe)
        {
            weg.Add(Zeile(lauf));
            lauf = lauf.ParentId is { } oben ? alle.FirstOrDefault(f => f.Id == oben) : null;
        }

        weg.Reverse();
        return (ebene, weg);
    }

    private async Task<List<DocumentListItemDto>> LoadAsync(CancellationToken ct)
    {
        var rows = await db.Documents.AsNoTracking()
            .Include(d => d.DocumentType)
            .Include(d => d.Links)
            .OrderByDescending(d => d.DocumentDate)
            .ThenByDescending(d => d.Id)
            .ToListAsync(ct);

        // Einmal lesen statt einmal je Beleg. Siehe DocumentPathService.Vorhandene: Hier
        // stand ein Zugriff auf die Platte je Beleg, und sie lagen vor jeder Belegliste und
        // vor jedem Tastendruck in der Suche.
        var vorhandene = paths.Vorhandene();

        var items = new List<DocumentListItemDto>(rows.Count);
        foreach (var row in rows)
        {
            var firstLink = BenennendeVerknuepfung(row.Links);
            var linkedLabel = firstLink is null
                ? null
                : await labels.ResolveAsync(firstLink.TargetType, firstLink.TargetId, ct);

            items.Add(new DocumentListItemDto
            {
                Id = row.Id,

                // Nicht der gespeicherte Titel, sondern der Name, unter dem ein Beleg einem
                // Menschen vorgestellt wird. Ein Scanner nennt jede Seite „Scannen0002“, und
                // genau das stand dann in der Dokumentliste an der Krankenversicherung —
                // während der Dateiname längst „Arztrechnung_Krankenversicherung_2026-04-24“
                // hiess. Die Vorgangsliste leitete schon ab, diese Liste nicht.
                //
                // Abgeleitet und nicht geschrieben: Der gespeicherte Titel bleibt, wie der
                // Scanner ihn vergab. Wer ihn selbst pflegt, behaelt ihn — BelegName.Fuer
                // fasst nur Geraetenamen an.
                Title = BelegName.Fuer(
                    row.Title, row.FileName, row.HasGeneratedName, row.DocumentDate),
                FileName = row.FileName,
                TypeName = row.DocumentType?.Name,
                Area = row.Area,
                DocumentDate = row.DocumentDate,
                LinkedLabel = linkedLabel,
                Tags = SplitTags(row.Tags),
                FolderId = row.FolderId,
                Sharing = row.Sharing,
                FileExists = paths.Exists(row.RelativePath, vorhandene),
            });
        }

        return items;
    }

    /// <summary>
    /// Ob ein Dokument zum Suchbegriff passt.
    /// </summary>
    /// <remarks>
    /// <para>Die ersten vier Felder sind gepflegt: Titel, Dateiname, Typ, verknüpftes Objekt.
    /// Wer danach suchte, fand nur, was vorher jemand von Hand benannt hatte — und genau das ist
    /// bei einem Stapel eingescannter Post niemand.</para>
    /// <para>Schlagworte und <b>Text</b> kommen dazu. Der Text ist der eigentliche Gewinn: Er
    /// wird beim Einlesen ohnehin gewonnen, und eine Rechnungsnummer oder ein Absender steht
    /// darin, ohne dass ihn jemand abgeschrieben hat.</para>
    /// </remarks>
    /// <summary>
    /// Ein Dokument passt, wenn <em>jedes</em> Wort der Eingabe passt.
    /// </summary>
    /// <remarks>
    /// <para>Nicht jedes Wort im selben Feld: Ein Name darf im Text stehen und die
    /// Jahreszahl im Datum. Genau das ist der Zweck. Wer regelmaessig Post von derselben
    /// Stelle bekommt, hat deren Namen in vielen Belegen; erst die Jahreszahl daneben
    /// macht aus der Liste eine Antwort.</para>
    /// <para>Vorher wurde die ganze Eingabe als ein Stueck gesucht. Ein Mensch tippt aber,
    /// woran er sich erinnert, in der Reihenfolge, in der es ihm einfaellt, und diese
    /// Zeichenfolge steht so in keinem Feld. Zwei Woerter fanden damit nichts — nicht zu
    /// wenig, sondern gar nichts, und das sieht aus wie „gibt es nicht“.</para>
    /// </remarks>
    private static bool Matches(DocumentListItemDto document, IReadOnlyList<Suchteil> teile)
        => teile.All(t => Trifft(document, t));

    /// <summary>Ein einzelnes Wort gegen ein Dokument.</summary>
    private static bool Trifft(DocumentListItemDto document, Suchteil teil)
    {
        var term = teil.Wort;

        return document.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
           || document.FileName.Contains(term, StringComparison.OrdinalIgnoreCase)
           || (document.TypeName?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
           || (document.LinkedLabel?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false)
           || document.Tags.Any(t => t.Contains(term, StringComparison.OrdinalIgnoreCase))
           || Datumsformen(document.DocumentDate).Contains(term, StringComparison.OrdinalIgnoreCase)
           || teil.ImText.Contains(document.Id);
    }

    /// <summary>Ein Wort der Eingabe samt den Dokumenten, in deren Text es steht.</summary>
    private readonly record struct Suchteil(string Wort, IReadOnlySet<int> ImText);

    /// <summary>
    /// Zerlegt die Eingabe an den Leerzeichen und holt fuer jedes Wort die Volltexttreffer.
    /// </summary>
    /// <remarks>
    /// Eine Abfrage je Wort. Das ist mehr als eine, aber jede ist dieselbe wie bisher, und
    /// die Zahl der Woerter ist die Zahl der Woerter, die jemand tippt — nicht die Zahl der
    /// Dokumente. Bei einem einzigen Wort ist das Verhalten unveraendert.
    /// </remarks>
    private async Task<IReadOnlyList<Suchteil>> ZerlegenAsync(string? search, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return [];
        }

        var worte = search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries
                                                | StringSplitOptions.TrimEntries);
        var teile = new List<Suchteil>(worte.Length);

        foreach (var wort in worte)
        {
            teile.Add(new Suchteil(wort, await TextHitsAsync(wort, ct)));
        }

        return teile;
    }

    /// <summary>
    /// Das Dokumentdatum in allen Schreibweisen, nach denen jemand suchen würde.
    /// </summary>
    /// <remarks>
    /// <para>„Oktober 2026“, „10/2026“, „2026-10“, „15.10.2026“ — es gibt keinen Grund
    /// anzunehmen, dass ein Mensch die Form trifft, in der die Datenbank das Datum führt. Eine
    /// Suche, die nur eine davon kennt, ist für die anderen kaputt, ohne es zu sagen.</para>
    /// <para>Das bloße Jahr steht mit dabei und trifft damit jeden Beleg dieses Jahres. Das ist
    /// gewollt: „2024“ ist eine Jahresabfrage und keine zufällige Zeichenfolge.</para>
    /// <para>Gerechnet statt gespeichert, wie der Ablagevorschlag. Eine zweite Spalte dafür
    /// liefe dem Datum davon, sobald jemand es berichtigt.</para>
    /// </remarks>
    private static string Datumsformen(DateOnly? wert)
        => wert is not { } datum
            ? string.Empty
            : string.Join(
                ' ',
                datum.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                datum.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture),
                datum.ToString("MM/yyyy", CultureInfo.InvariantCulture),
                datum.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                GermanFormat.MonthName(datum.Month) + " "
                    + datum.Year.ToString(CultureInfo.InvariantCulture));

    /// <summary>
    /// Welche Dokumente den Suchbegriff <em>im Text</em> tragen.
    /// </summary>
    /// <remarks>
    /// <para>Die Frage geht an die Datenbank und nicht an die geladene Liste: Der Text bleibt
    /// damit, wo er hingehört. Ihn in die Listenzeile zu hängen hieße, ihn bei jedem Aufruf
    /// über die Leitung zu schicken — für hundertdreißig Belege mehrere Megabyte, damit die
    /// Suche zwei Zeilen findet.</para>
    /// <para><c>LIKE</c> in SQLite vergleicht Groß- und Kleinschreibung nur bei ASCII-Zeichen
    /// ohne Unterschied. „rechnung“ findet „Rechnung“, „über“ findet „Über“ nicht. Das ist eine
    /// Einschränkung und keine Absicht.</para>
    /// </remarks>
    private async Task<IReadOnlySet<int>> TextHitsAsync(string? search, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return new HashSet<int>();
        }

        // Die Platzhalter von LIKE entschärfen: Wer nach „50 %“ sucht, meint das Zeichen und
        // nicht „irgendetwas“. Ohne das fände ein einzelnes Prozentzeichen jedes Dokument.
        var muster = "%" + search.Trim().Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%";

        var treffer = await db.Documents.AsNoTracking()
            .Where(d => d.ContentText != null && EF.Functions.Like(d.ContentText, muster, @"\"))
            .Select(d => d.Id)
            .ToListAsync(ct);

        return treffer.ToHashSet();
    }

    /// <summary>Kappt den Text auf das, was aufgehoben wird — <c>null</c> bleibt <c>null</c>.</summary>
    private static string? Shorten(string? text)
        => text is null ? null
            : text.Length <= MaxTextLength ? text
            : text[..MaxTextLength];

    /// <summary>
    /// Liest den Text eines abgelegten Dokuments nach, falls er fehlt.
    /// </summary>
    /// <remarks>
    /// <para>Für alles, was vor dieser Spalte abgelegt wurde, und für die Wege, die den Text
    /// nicht ohnehin schon in der Hand haben. Gelesen wird die <em>abgelegte</em> Datei; liegt
    /// dort keine, bleibt der Text leer und der Versuch wird nicht wiederholt.</para>
    /// <para>Der Unterschied zwischen <c>null</c> und der leeren Zeichenkette trägt hier: null
    /// heißt „noch nie gelesen“, leer heißt „gelesen, nichts gefunden“. Ohne ihn liefe ein
    /// bildhaftes PDF bei jedem Aufruf erneut durch die Erkennung.</para>
    /// <para>Gibt zurück, ob etwas geschrieben wurde.</para>
    /// </remarks>
    /// <param name="retryEmpty">
    /// Auch an einen Beleg herangehen, bei dem schon einmal nichts herauskam. Voreingestellt
    /// nein, damit dieselbe aussichtslose Datei nicht bei jedem Aufruf wieder durch die
    /// Erkennung läuft. Der Nachlauf setzt es, weil er genau dafür da ist: Ein Leser, den es
    /// beim ersten Versuch noch nicht gab, erreicht den Bestand sonst nie.
    /// </param>
    public async Task<bool> EnsureTextAsync(
        int documentId, bool retryEmpty = false, CancellationToken ct = default)
    {
        var document = await db.Documents.FirstOrDefaultAsync(d => d.Id == documentId, ct);

        if (document is null)
        {
            return false;
        }

        // Steht Text da, bleibt er stehen. Ihn durch einen zweiten Lauf zu ersetzen hieße
        // Sicheres gegen Wahrscheinliches tauschen.
        if (document.ContentText is { Length: > 0 })
        {
            return false;
        }

        // Und leer bleibt leer, solange niemand ausdrücklich das Gegenteil verlangt.
        if (document.ContentText is not null && !retryEmpty)
        {
            return false;
        }

        if (paths.Resolve(document.RelativePath) is not { } absolute || !File.Exists(absolute))
        {
            // Keine Datei, kein Text — und kein Eintrag, der das Gegenteil behauptet.
            return false;
        }

        try
        {
            await using var strom = File.OpenRead(absolute);
            var inhalt = reader.Read(strom);

            document.ContentText = Shorten(inhalt.PlainText);
            document.TextSource = inhalt.Source;
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "Text von Dokument {Id} ließ sich nicht lesen.", documentId);
            return false;
        }
    }

    /// <summary>
    /// Liest die abgelegte Datei noch einmal durch die Texterkennung — auch wenn schon Text da ist.
    /// </summary>
    /// <remarks>
    /// <para>Die Ausnahme zu der Regel über <see cref="EnsureTextAsync"/>, und sie steht
    /// absichtlich daneben statt als dritter Schalter darin: Dort gilt „steht Text da, bleibt
    /// er stehen“, weil ein zweiter Lauf Sicheres gegen Wahrscheinliches tauscht. Hier verlangt
    /// jemand genau das — weil der vorhandene Text falsch ist und er es sieht.</para>
    /// <para><b>Wofür es das braucht:</b> Ein Blatt, das auf dem Kopf im Scanner lag, bekam
    /// Kauderwelsch als Text. Das ist kein leerer Beleg, also fasst der Nachlauf hinter
    /// <c>volltext</c> ihn nicht an — der nimmt nur, wo gar nichts steht. Ohne diesen Weg
    /// bliebe so ein Beleg für immer bei seinem falschen Text, auch wenn die Erkennung
    /// inzwischen gelernt hat, ihn zu drehen.</para>
    /// <para><b>Leer ersetzt nichts.</b> Bringt der Lauf nichts mit, bleibt der alte Text
    /// stehen. Sonst machte ein Fehlschlag — Datei gesperrt, Erkennung nicht eingerichtet,
    /// Bild ohne lesbare Stelle — aus einem Beleg mit falschem Text einen ohne jeden.</para>
    /// <para>Gibt <c>null</c> zurück, wenn es den Beleg nicht gibt oder keine Datei zu ihm.</para>
    /// </remarks>
    public async Task<TextRereadResultDto?> RereadTextAsync(
        int documentId, CancellationToken ct = default)
    {
        var document = await db.Documents.FirstOrDefaultAsync(d => d.Id == documentId, ct);

        if (document is null)
        {
            return null;
        }

        if (paths.Resolve(document.RelativePath) is not { } absolute || !File.Exists(absolute))
        {
            return null;
        }

        var vorher = document.ContentText?.Length ?? 0;

        try
        {
            await using var strom = File.OpenRead(absolute);
            var inhalt = reader.Read(strom);
            var frisch = Shorten(inhalt.PlainText);

            if (string.IsNullOrWhiteSpace(frisch))
            {
                return new TextRereadResultDto
                {
                    Uebernommen = false,
                    ZeichenVorher = vorher,
                    ZeichenNachher = vorher,
                    Quelle = document.TextSource,
                };
            }

            document.ContentText = frisch;
            document.TextSource = inhalt.Source;

            // Hier ja, in EnsureTextAsync nein — und das ist kein Versehen. Dort wird eine
            // Lücke gefüllt: Der Beleg trug keinen Text und trägt jetzt einen; an ihm selbst
            // hat sich nichts geändert. Hier wird ersetzt. Was vorher dastand, ist weg, und
            // wer später fragt, seit wann der Beleg so aussieht, bekommt sonst den Tag seiner
            // Ablage genannt.
            document.UpdatedAt = clock.Now;

            // Der aufgehobene Spaltentext muss weg, sonst wirkt dieser Knopf nur halb.
            //
            // Es gibt zwei Texte je Beleg: diesen flachen und den Spaltentext, den der
            // Prüfschirm liest. Der hängt an Größe und Änderungszeit der Datei — und die
            // ändert sich hier nicht. Er galte also weiter, obwohl er aus genau der Lesung
            // stammt, die jemand gerade verworfen hat.
            //
            // Was das anrichtet, ist an einer fotografierten Gehaltsabrechnung gemessen: Im
            // alten Spaltentext standen die Beschriftungen losgerissen von ihren Beträgen,
            // die Leseregeln fanden nichts, und die Werte kamen nur über die zweite Lesung
            // herein — mit „nur in der zweiten Lesung" gestempelt und auf unsicher gesetzt.
            // Richtig gelesen waren sie längst. Siehe <see cref="DocumentScanService"/>.
            //
            // Nur gelöscht und nicht neu geschrieben: Den Spaltentext schreibt eine einzige
            // Stelle, und die liegt im Prüfschritt. Von hier aus ist sie nicht erreichbar,
            // und eine zweite Schreibstelle wäre der schlechtere Tausch — sie hielte beim
            // ersten Zusatzfeld nicht mehr Schritt. Die nächste Nachschau liest neu.
            var aufgehoben = await db.DocumentTextCaches
                .Where(t => t.DocumentId == document.Id)
                .ToListAsync(ct);

            db.DocumentTextCaches.RemoveRange(aufgehoben);

            await db.SaveChangesAsync(ct);

            return new TextRereadResultDto
            {
                Uebernommen = true,
                ZeichenVorher = vorher,
                ZeichenNachher = frisch.Length,
                Quelle = inhalt.Source,
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning(ex, "Dokument {Id} ließ sich nicht neu erkennen.", documentId);

            return new TextRereadResultDto
            {
                Uebernommen = false,
                ZeichenVorher = vorher,
                ZeichenNachher = vorher,
                Quelle = document.TextSource,
            };
        }
    }

    /// <summary>
    /// Der gelesene Text eines Belegs.
    /// </summary>
    /// <remarks>
    /// Drei Antworten und nicht zwei: <c>null</c> heißt „diesen Beleg gibt es nicht“ — die
    /// Mandantenfilter gelten, fremde Haushalte sind schlicht nicht da. Die leere Zeichenkette
    /// heißt „es gibt ihn, aber er trägt keinen Text“. Beides als <c>null</c> zu melden hieße,
    /// einen stummen Scan für einen fehlenden Beleg auszugeben.
    /// </remarks>
    public async Task<string?> TextOfAsync(int documentId, CancellationToken ct = default)
    {
        var treffer = await db.Documents.AsNoTracking()
            .Where(d => d.Id == documentId)
            .Select(d => new { d.ContentText })
            .FirstOrDefaultAsync(ct);

        return treffer is null ? null : treffer.ContentText ?? string.Empty;
    }

    /// <summary>
    /// Stellt ein Dokument auf "nur ich" oder zurück auf den Haushalt.
    /// </summary>
    /// <remarks>
    /// <para>Wer es privat stellt, wird im selben Zug sein Eigentümer. Ohne Eigentümer sähe ein
    /// privates Dokument niemand mehr — auch der nicht, der es abgelegt hat.</para>
    /// <para>Zurück auf "Haushalt" verliert es den Eigentümer wieder: Ein Eigentümer ohne
    /// Wirkung ist eine Angabe, die beim nächsten Umstellen stillschweigend mitspielte.</para>
    /// </remarks>
    public async Task<bool> SetSharingAsync(
        int id, DocumentSharing sharing, CancellationToken ct = default)
    {
        var document = await db.Documents.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (document is null)
        {
            return false;
        }

        document.Sharing = sharing;
        document.OwnerUserId = sharing == DocumentSharing.Private ? db.CurrentUserId : null;
        document.UpdatedAt = clock.Now;

        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Ein Beleg ohne Art, zu dem sein eigener Text eine benennt.
    /// </summary>
    /// <param name="Current">Der Bereich, in dem der Beleg heute liegt.</param>
    /// <param name="Ziel">
    /// Der Bereich, in den der Beleg gehörte. Er ist zugleich der des Vorschlags und der der
    /// eingetragenen Art — gesucht wird nach beidem zusammen, damit das gar nicht
    /// auseinanderfallen kann.
    /// </param>
    private sealed record Typtreffer(
        int DocumentId,
        string Title,
        DateOnly? DocumentDate,
        DocumentArea Current,
        DocumentArea Ziel,
        int TypeId,
        string TypeName,
        IReadOnlyList<string> Hits);

    /// <summary>
    /// Die Belege ohne Art, zu denen ihr Text eine benennt.
    /// </summary>
    /// <remarks>
    /// <para><b>Nur echte Vorschläge.</b> Der Rückfall auf die allgemeine Rechnung fällt heraus,
    /// und „Sonstiges“ als Ziel ebenso. Beide sagen dasselbe — mehr war nicht zu erkennen —,
    /// und das ist zu wenig für einen Eintrag, den danach niemand nachprüft. Am eigenen
    /// Bestand gemessen hätte der Rückfall Dutzende richtig abgelegter Versicherungsbelege
    /// nach „Sonstiges“ geräumt; das wäre kein Aufräumen gewesen, sondern Schaden.</para>
    /// <para>Die beiden Bedingungen fallen heute zusammen: Die allgemeine Rechnung ist die
    /// einzige Regel, die nach „Sonstiges“ zeigt. Die zweite steht also für die nächste Regel
    /// und nicht für diese — ein Eichlauf bekommt sie allein nicht rot, und das ist hier
    /// vermerkt, damit der nächste sie nicht für geprüft hält.</para>
    /// <para><b>Kontoauszüge nicht.</b> Dieselbe Ausnahme wie bei den Objektvorschlägen: Sie
    /// werden hier nicht verwaltet, und ein Vorschlag an ihnen ist Arbeit, die niemand
    /// bestellt hat.</para>
    /// <para><b>Ausgemusterte nicht.</b> Der eindeutige Index über Haushalt und Name ist
    /// gefiltert — er gilt nur für die lebenden. Derselbe Name darf also zweimal dastehen,
    /// solange einer davon ausgemustert ist, und in der Artenliste des Nutzers war genau das
    /// der Fall: „Versicherungspolice“ einmal ausgemustert unter „Sonstiges“, einmal lebend
    /// unter „Versicherung“. Wer den Filter vergisst und den erstbesten Namenstreffer nimmt,
    /// trägt eine Art ein, die niemand mehr anbietet, und räumt die Belege nebenbei in den
    /// Haufen. Keine Prüfung am Schreibtisch zeigt das; dafür braucht es die echte
    /// Artenliste.</para>
    /// <para><b>Name <em>und</em> Bereich.</b> Gesucht wird nach beidem zusammen, nicht nach
    /// dem Namen allein. Dann kann der Bereich der eingetragenen Art gar nicht von dem
    /// abweichen, den der Vorschlag nennt.</para>
    /// <para>Findet sich die Art im vorgeschlagenen Bereich nicht, geschieht nichts. Eine
    /// gleichnamige aus einem anderen Bereich einzusetzen hieße, den Beleg dorthin zu ziehen —
    /// und das ist eine Entscheidung und kein Fund.</para>
    /// <para>Kostet einen Durchgang über den Text des ganzen Bestands — mehrere Megabyte.
    /// Deshalb trägt kein Schirm diese Zahl nebenbei, sondern nur der, der dafür da ist.</para>
    /// </remarks>
    private async Task<List<Typtreffer>> TyptrefferAsync(CancellationToken ct)
    {
        var typen = await db.DocumentTypes.AsNoTracking()
            .Where(t => !t.IsRetired)
            .Select(t => new { t.Id, t.Name, t.Area })
            .ToListAsync(ct);

        var nachNameUndBereich = new Dictionary<(string Name, DocumentArea? Area), int>();

        foreach (var typ in typen)
        {
            var schluessel = (typ.Name.ToLowerInvariant(), typ.Area);

            if (!nachNameUndBereich.ContainsKey(schluessel))
            {
                nachNameUndBereich[schluessel] = typ.Id;
            }
        }

        // Nur die fünf Felder: Der Text allein wiegt bei einem gewachsenen Bestand mehrere
        // Megabyte, und alles andere daneben wäre umsonst geladen.
        var belege = await db.Documents.AsNoTracking()
            .Where(d => d.DocumentTypeId == null && d.ContentText != null && d.ContentText != "")
            .Select(d => new { d.Id, d.Title, d.DocumentDate, d.Area, d.ContentText })
            .ToListAsync(ct);

        var treffer = new List<Typtreffer>();

        foreach (var beleg in belege)
        {
            if (LedgerDocuments.IstKontobuch(beleg.Title))
            {
                continue;
            }

            if (FilingSuggestions.For(beleg.ContentText) is not { } vorschlag
                || vorschlag.IsFallback
                || vorschlag.Area == DocumentArea.Other
                || !nachNameUndBereich.TryGetValue(
                    (vorschlag.TypeName.ToLowerInvariant(), vorschlag.Area), out var typId))
            {
                continue;
            }

            treffer.Add(new Typtreffer(
                beleg.Id, beleg.Title, beleg.DocumentDate, beleg.Area, vorschlag.Area, typId,
                vorschlag.TypeName, [.. vorschlag.Hits.Take(3)]));
        }

        return treffer;
    }

    /// <summary>
    /// Ob dieser Treffer ohne Rückfrage eingetragen werden darf.
    /// </summary>
    /// <remarks>
    /// Zwei Fälle, und keiner nimmt etwas weg: Der Bereich stimmt bereits, dann kommt nur die
    /// fehlende Art dazu. Oder der Beleg liegt unter „Sonstiges“ — aus dem Haufen heraus ist
    /// jeder Bereich ein Gewinn. Alles andere hieße, eine getroffene Einordnung durch eine
    /// geratene zu ersetzen, und das entscheidet ein Mensch.
    ///
    /// <para>Eine Stelle für beide Seiten: Was der Schirm vorher zählt und was der Knopf
    /// danach schreibt, muss dieselbe Bedingung sein — sonst steht eine Zahl über einer
    /// Handlung, die etwas anderes tut.</para>
    /// </remarks>
    private static bool OhneRueckfrage(Typtreffer treffer)
        => treffer.Current == treffer.Ziel || treffer.Current == DocumentArea.Other;

    /// <summary>
    /// Die Nacharbeit an der Art: was ohne Rückfrage ginge, und was nicht.
    /// </summary>
    public async Task<TypeSuggestionsDto> TypeSuggestionsAsync(CancellationToken ct = default)
    {
        var treffer = await TyptrefferAsync(ct);
        var ohne = treffer.Where(OhneRueckfrage).ToList();

        return new TypeSuggestionsDto
        {
            Ready = ohne.Count,
            Moves = ohne.Count(t => t.Current != t.Ziel),
            Tally =
            [
                .. ohne.GroupBy(t => t.TypeName)
                    .Select(g => new TypeTallyDto { TypeName = g.Key, Count = g.Count() })
                    .OrderByDescending(t => t.Count)
                    .ThenBy(t => t.TypeName, StringComparer.CurrentCulture),
            ],
            Conflicts =
            [
                .. treffer.Where(t => !OhneRueckfrage(t))
                    .OrderBy(t => t.Title, StringComparer.CurrentCulture)
                    .Select(t => new AreaConflictDto
                    {
                        DocumentId = t.DocumentId,
                        Title = t.Title,
                        DocumentDate = t.DocumentDate,
                        CurrentArea = t.Current,
                        SuggestedArea = t.Ziel,
                        TypeName = t.TypeName,
                        Hits = t.Hits,
                    }),
            ],
        };
    }

    /// <summary>
    /// Trägt die fehlende Art überall dort ein, wo sie ohne Rückfrage feststeht.
    /// </summary>
    /// <remarks>
    /// <para>Einmalig gedacht, wie der Textnachlauf, und aus demselben Grund: Dieser Bestand
    /// ist entstanden, bevor es einen Vorschlag gab. Was täglich hereinkommt, geht durch den
    /// Posteingang, und dort steht ein Mensch davor.</para>
    /// <para><b>Ohne Obergrenze.</b> Gelesen wird der gespeicherte Text, nicht die Datei —
    /// kein Blatt geht durch eine Erkennung, und der ganze Durchgang kostet Sekundenbruchteile
    /// je hundert Belege.</para>
    /// </remarks>
    public async Task<int> ApplyTypeSuggestionsAsync(CancellationToken ct = default)
        => await EintragenAsync([.. (await TyptrefferAsync(ct)).Where(OhneRueckfrage)], ct);

    /// <summary>
    /// Trägt die vorgeschlagene Art an einem einzelnen Beleg ein — auch gegen seinen Bereich.
    /// </summary>
    /// <remarks>
    /// Der Weg für die Streitfälle. Hier hat ein Mensch die Zeile gelesen und gedrückt, und
    /// damit fällt der Grund weg, der sie aus dem Sammellauf heraushält. Gibt es für den Beleg
    /// keinen Vorschlag (mehr), antwortet die Stelle mit <c>false</c>, statt zu raten.
    /// </remarks>
    public async Task<bool> ApplyTypeSuggestionAsync(
        int documentId, CancellationToken ct = default)
    {
        var treffer = (await TyptrefferAsync(ct))
            .Where(t => t.DocumentId == documentId)
            .ToList();

        return treffer.Count == 1 && await EintragenAsync(treffer, ct) == 1;
    }

    /// <summary>Schreibt, was die Auswahl hergegeben hat — und schiebt die Dateien hinterher.</summary>
    /// <remarks>
    /// <b>Die Datei zieht mit, wo der Bereich wechselt.</b> Sonst sagte der Eintrag
    /// „Versicherung“ und der Ordner weiter „Sonstiges“, und wer im Dateimanager sucht, sucht
    /// am falschen Platz. Das besorgt <see cref="RefileAsync"/>, und es fasst nur an, was in
    /// der eigenen Ablage liegt — wer von Hand einsortiert hat, behält seine Ordnung.
    /// </remarks>
    private async Task<int> EintragenAsync(List<Typtreffer> treffer, CancellationToken ct)
    {
        if (treffer.Count == 0)
        {
            return 0;
        }

        var ids = treffer.Select(t => t.DocumentId).ToHashSet();

        var belege = await db.Documents
            .Where(d => ids.Contains(d.Id))
            .ToDictionaryAsync(d => d.Id, ct);

        var umzuege = new List<(int Id, DocumentArea Ziel)>();

        foreach (var eins in treffer)
        {
            if (!belege.TryGetValue(eins.DocumentId, out var beleg))
            {
                continue;
            }

            beleg.DocumentTypeId = eins.TypeId;
            beleg.UpdatedAt = clock.Now;

            if (beleg.Area != eins.Ziel)
            {
                beleg.Area = eins.Ziel;
                umzuege.Add((eins.DocumentId, eins.Ziel));
            }
        }

        await db.SaveChangesAsync(ct);

        // Erst nach dem Speichern. Zieht eine Datei nicht um, steht der Eintrag trotzdem
        // richtig da; andersherum läge die Datei im neuen Ordner und der Eintrag im alten.
        foreach (var (id, ziel) in umzuege)
        {
            await RefileAsync(id, ziel, null, ct);
        }

        return treffer.Count;
    }

    /// <summary>
    /// Holt den Text für alle Dokumente nach, die noch keinen haben.
    /// </summary>
    /// <remarks>
    /// <para>Einmalig gedacht, für den Bestand, der vor der Suche nach Text entstanden ist.
    /// Die Obergrenze steht da, damit ein Aufruf endet: Hundert Belege durch eine
    /// Texterkennung sind Minuten, und eine Anfrage, die Minuten braucht, bricht unterwegs
    /// ab.</para>
    /// <para><b>Auch die stummen.</b> Ein Beleg, aus dem beim Einliefern nichts herauskam,
    /// trägt den leeren Text als Antwort — und war damit für immer erledigt, obwohl der
    /// Grund oft am Leser lag und nicht am Blatt. Dies ist die Stelle, an der ein besserer
    /// Leser den Bestand einholt, und sie ist ein Knopf und kein Nebenweg: Wer ihn drückt,
    /// will, dass es Sekunden kostet.</para>
    /// </remarks>
    public async Task<int> BackfillTextAsync(int limit = 50, CancellationToken ct = default)
    {
        var offen = await db.Documents.AsNoTracking()
            .Where(d => d.ContentText == null || d.ContentText == "")
            .OrderBy(d => d.Id)
            .Select(d => d.Id)
            .Take(limit)
            .ToListAsync(ct);

        var gelesen = 0;
        foreach (var id in offen)
        {
            if (await EnsureTextAsync(id, retryEmpty: true, ct))
            {
                gelesen++;
            }
        }

        return gelesen;
    }

    /// <summary>
    /// Zieht Datum und Namen am Bestand nach.
    /// </summary>
    /// <remarks>
    /// <para>Einmalig gedacht, wie das Nachholen des Textes. Seit dem Einliefern datiert ein
    /// Beleg nach dem Blatt und heißt nach seiner Art — was vorher abgelegt wurde, trägt den
    /// Tag seiner Ablage und den Namen, den das Gerät vergeben hat.</para>
    /// <para>Drei Schritte je Beleg, in dieser Reihenfolge, weil jeder auf dem vorigen steht:
    /// erst das Kennzeichen, dann das Datum, dann der Name — der beides braucht.</para>
    /// <para>Ohne Obergrenze, anders als beim Text: Hier wird nur gelesen, was längst in der
    /// Datenbank steht. Keine Texterkennung, keine Minuten.</para>
    /// </remarks>
    public async Task<BackfillDatesAndNamesResultDto> BackfillDatesAndNamesAsync(
        CancellationToken ct = default)
    {
        var ids = await db.Documents.AsNoTracking()
            .OrderBy(d => d.Id)
            .Select(d => d.Id)
            .ToListAsync(ct);

        int gekennzeichnet = 0, datiert = 0, umbenannt = 0, gefordert = 0;

        foreach (var id in ids)
        {
            var document = await db.Documents
                .Include(d => d.DocumentType)
                .Include(d => d.Links)
                .FirstOrDefaultAsync(d => d.Id == id, ct);

            if (document is null)
            {
                continue;
            }

            var art = document.DocumentType?.Name
                      ?? (document.ContentText is { Length: > 0 } text
                          ? FilingSuggestions.For(text)?.TypeName
                          : null);

            var ziel = BenennendeVerknuepfung(document.Links) is { } verknuepfung
                ? await labels.ResolveAsync(verknuepfung.TargetType, verknuepfung.TargetId, ct)
                : null;

            var geaendert = false;

            if (!document.HasGeneratedName && StammtVonDerApp(document, art, ziel))
            {
                document.HasGeneratedName = true;
                gekennzeichnet++;
                geaendert = true;
            }

            var vomBlatt = PaperFacts.Apply(
                document, clock.Today, dateMarker: DateOnly.FromDateTime(document.CreatedAt));

            if (vomBlatt.Dated)
            {
                datiert++;
            }

            if (vomBlatt.Demanded)
            {
                gefordert++;
            }

            geaendert |= !vomBlatt.Nothing;

            if (geaendert)
            {
                document.UpdatedAt = clock.Now;
                await db.SaveChangesAsync(ct);
            }

            if (!string.IsNullOrWhiteSpace(art)
                && await RenameIfScannedAsync(
                       id, art, ziel ?? string.Empty, document.DocumentDate, ct) is not null)
            {
                umbenannt++;
            }
        }

        return new BackfillDatesAndNamesResultDto
        {
            Gekennzeichnet = gekennzeichnet,
            Datiert = datiert,
            Umbenannt = umbenannt,
            Gefordert = gefordert,
        };
    }

    /// <summary>
    /// Ob der Dateiname aufs Zeichen der ist, den die Anwendung selbst vergeben würde.
    /// </summary>
    /// <remarks>
    /// <para>Die nachträgliche Antwort auf eine Frage, die bis zur Einführung von
    /// <see cref="Document.HasGeneratedName"/> niemand aufschrieb: Stammt dieser Name von der
    /// Anwendung? Geraten wird dabei nicht an einem Muster. Gefragt wird, was sie mit den
    /// heutigen Angaben des Belegs erzeugen würde — stimmt das aufs Zeichen überein, stammt der
    /// Name von ihr oder ist davon nicht zu unterscheiden, was auf dasselbe hinausläuft.</para>
    /// <para>Ein Mensch, der zufällig genau <c>Art_Objekt_2026-01-15</c> tippt, verlöre damit
    /// sein Recht am Namen. Das ist der Preis, und er ist mit Absicht so herum gewählt: Die
    /// Gegenrechnung wäre ein Bestand, dessen Dateinamen ein anderes Datum nennen als die
    /// Liste daneben.</para>
    /// </remarks>
    private static bool StammtVonDerApp(Document document, string? art, string? ziel)
    {
        if (string.IsNullOrWhiteSpace(art))
        {
            return false;
        }

        var teile = new List<string> { art, ziel ?? string.Empty };
        if (document.DocumentDate is { } tag)
        {
            teile.Add(tag.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        }

        var erwartet = DocumentPathService.Sanitize(
            string.Join("_", teile.Where(s => !string.IsNullOrWhiteSpace(s))));
        var vorhanden = Path.GetFileNameWithoutExtension(document.FileName);

        if (vorhanden.Equals(erwartet, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Beim Ablegen weicht ein besetzter Name mit _1, _2 aus. Auch das ist ihr Name.
        var rest = vorhanden.StartsWith(erwartet + "_", StringComparison.OrdinalIgnoreCase)
            ? vorhanden[(erwartet.Length + 1)..]
            : string.Empty;

        return rest.Length > 0 && rest.All(char.IsAsciiDigit);
    }

    private static IReadOnlyList<string> SplitTags(string? tags)
        => string.IsNullOrWhiteSpace(tags)
            ? []
            : [.. tags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    private static string GermanDate(DateOnly date)
        => date.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture);

    private static string ContentTypeFor(string? extension) => extension?.ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".heic" => "image/heic",
        ".txt" => "text/plain",
        ".xml" => "application/xml",
        ".csv" => "text/csv",
        _ => "application/octet-stream",
    };

    // ── Werte am Beleg ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Alles, was zu diesem Beleg an Werten dasteht — gelesen wie eingetragen.
    /// </summary>
    /// <remarks>
    /// Eine Liste und nicht zwei. Wer vor einem Beleg sitzt, will wissen, was über ihn bekannt
    /// ist; woher jede Zeile kommt, steht an ihr dran.
    /// </remarks>
    public async Task<IReadOnlyList<DocumentFieldDto>> FieldsAsync(
        int documentId, CancellationToken ct = default)
        => await db.DocumentExtractions.AsNoTracking()
            .Where(x => x.DocumentId == documentId)
            .OrderByDescending(x => x.ByHand)
            .ThenBy(x => x.Label)
            .Select(x => new DocumentFieldDto
            {
                Key = x.FieldKey,
                Label = x.Label,
                Value = x.Value,
                ByHand = x.ByHand,
                Page = x.SourcePage,
            })
            .ToListAsync(ct);

    /// <summary>
    /// Schreibt ein Paar zum Beleg dazu — oder berichtigt eins, das schon dasteht.
    /// </summary>
    /// <returns>
    /// Das Paar, oder <c>null</c>, wenn Name oder Wert nichts hergeben oder es den Beleg nicht
    /// gibt.
    /// </returns>
    /// <remarks>
    /// <para><b>Bestätigt von Anfang an.</b> Ein gelesener Wert wartet auf einen Menschen, der
    /// ihn verantwortet; hier hat der Mensch ihn geschrieben. Stünde er als unbestätigt da,
    /// zählte der Eingang ihn als offene Arbeit, die niemand je erledigen kann.</para>
    /// <para><b>Volle Sicherheit, und das ist keine Schmeichelei.</b> Die Zahl sagt, wie sicher
    /// eine Leseregel war; wer tippt, liest nicht. Eine Null stünde für „kaum zu trauen“ und
    /// wäre das Gegenteil der Wahrheit.</para>
    /// </remarks>
    public async Task<DocumentFieldDto?> AddFieldAsync(
        int documentId, AddDocumentFieldRequest request, CancellationToken ct = default)
    {
        if (FreeField.Name(request.Name) is not { } name
            || FreeField.Value(request.Value) is not { } wert
            || FreeField.Key(name) is not { } schluessel)
        {
            return null;
        }

        if (!await db.Documents.AnyAsync(d => d.Id == documentId, ct))
        {
            return null;
        }

        var zeile = await db.DocumentExtractions
            .FirstOrDefaultAsync(x => x.DocumentId == documentId && x.FieldKey == schluessel, ct);

        if (zeile is null)
        {
            zeile = new DocumentExtraction
            {
                DocumentId = documentId,
                FieldKey = schluessel,
                Label = name,
                Value = wert,
                CreatedAt = clock.Now,
            };

            db.DocumentExtractions.Add(zeile);
        }

        // Der Name wird mitgeschrieben: Derselbe Schlüssel entsteht auch aus einer anderen
        // Schreibweise desselben Namens, und dann soll die neuere dastehen.
        zeile.Label = name;
        zeile.Value = wert;
        zeile.ByHand = true;
        zeile.Confirmed = true;
        zeile.Confidence = 1;
        zeile.SourcePage = null;

        await db.SaveChangesAsync(ct);

        return new DocumentFieldDto
        {
            Key = zeile.FieldKey,
            Label = zeile.Label,
            Value = zeile.Value,
            ByHand = true,
        };
    }

    /// <summary>
    /// Nimmt ein eingetragenes Paar wieder weg.
    /// </summary>
    /// <remarks>
    /// Nur eingetragene. Ein gelesener Wert gehört zum Leseabdruck; ihn hier zu löschen hieße,
    /// den Abdruck zu verändern, ohne die Datei anzufassen — und beim nächsten Blick stünde er
    /// wieder da. Das sähe aus, als hätte das Löschen nicht funktioniert.
    /// </remarks>
    public async Task<bool> RemoveFieldAsync(
        int documentId, string key, CancellationToken ct = default)
    {
        if (!FreeField.Ist(key))
        {
            return false;
        }

        var zeile = await db.DocumentExtractions
            .FirstOrDefaultAsync(
                x => x.DocumentId == documentId && x.FieldKey == key && x.ByHand, ct);

        if (zeile is null)
        {
            return false;
        }

        db.DocumentExtractions.Remove(zeile);
        await db.SaveChangesAsync(ct);

        return true;
    }
}
