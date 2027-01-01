using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Application;

/// <summary>
/// Nimmt eine Datei entgegen, die ein überwachter Ordner hereinreicht, und ordnet sie so weit
/// ein, wie es ohne Rückfrage geht.
/// </summary>
/// <remarks>
/// <para>Der unbeaufsichtigte Weg neben dem beaufsichtigten. Beide benutzen dieselbe Analyse —
/// hier steht nur, was ein Dienst darf, wenn niemand zusieht: <b>ablegen und zuordnen, aber
/// nichts übernehmen.</b> Bereich, Ablageordner, Dokumenttyp und die Verknüpfung zum Objekt
/// sind Einordnung; sie lassen sich ansehen und mit einem Griff ändern. Ein erreichter Wert im
/// Vertrag ist das nicht — er wäre danach eine Vermögenszahl, die nie jemand gesehen hat.
/// Deshalb endet dieser Weg im Scaneingang und nicht in
/// <see cref="DocumentScanService.ConfirmAsync"/>.</para>
/// <para>Jede Einlieferung landet im Eingang, auch die vollständig zugeordnete. Sonst käme ein
/// Beleg an, ohne dass irgendwo stünde, dass er angekommen ist — und ein Ordnerdienst, dessen
/// Ergebnis man nicht sieht, ist einer, dem man nicht trauen kann.</para>
/// </remarks>
public sealed class ScanIntakeService(
    FinanzAppDbContext db,
    DocumentScanService scans,
    DocumentService documents,
    ScanInboxService inbox,
    AssetSheetParser sheets,
    IStatementParser statements,
    DocumentActionService actions,
    IClock clock)
{
    /// <summary>Höchstlänge der mitgelieferten Herkunft. Sie steht am Dokument, nicht im Protokoll.</summary>
    private const int MaxSourceLength = 200;

    /// <summary>
    /// Liest die Datei, legt sie im passenden Bereich ab, verknüpft sie mit ihrem Objekt und
    /// stellt sie in den Scaneingang.
    /// </summary>
    /// <param name="source">
    /// Woher die Datei kam, im Klartext — <b>ganz, nicht nur der Pfad</b>. Steht danach als
    /// Beschreibung am Dokument, damit sich ein Beleg bis zu seiner Quelle zurückverfolgen
    /// lässt.
    /// </param>
    /// <remarks>
    /// <para><b>Den Satz formuliert der Aufrufer</b>, und das ist der Punkt: Nur er weiß,
    /// woher die Bytes kommen. Hier stand einmal ein fester Vorspann — „Aus dem überwachten
    /// Ordner übernommen: …“ — und von drei Aufrufern stimmte er bei einem. Das Postfach
    /// lieferte „Aus dem überwachten Ordner übernommen: Postfach: ‚Betreff‘ von …“, die
    /// Oberfläche „… übernommen: Erfassen“. Beide kommen aus keinem Ordner.</para>
    /// <para>Gekürzt wird jetzt der ganze Satz und nicht nur sein Ende. Zweihundert Zeichen
    /// reichen für jeden Pfad und jeden Betreff, den ein Mensch noch lesen will.</para>
    /// </remarks>
    /// <param name="bereich">
    /// Die Schublade, falls der Einlieferer sie kennt — beim nachgezogenen Bestand der Ordner,
    /// in dem die Datei lag. Sie greift nur, wo keine Leseregel gefasst hat.
    /// </param>
    /// <summary>
    /// Liefert eine Datei ein — und haengt ihr den Umschlag an, mit dem sie kam.
    /// </summary>
    /// <param name="post">
    /// Die Mail, falls die Datei aus einem Postfach kam. Sonst nichts: Ein Blatt aus dem
    /// Scanner-Ordner hat keinen Umschlag, und auch keines vom Handy.
    /// </param>
    public async Task<ScanIntakeResultDto> TakeInAsync(
        Stream content, string fileName, string? source,
        IntakeSource via = IntakeSource.None, DocumentArea? bereich = null,
        string? titel = null, MailOriginRequest? post = null,
        CancellationToken ct = default)
    {
        var ergebnis = await EinliefernAsync(content, fileName, source, via, bereich, titel, ct);

        if (post is not null)
        {
            await UmschlagAsync(ergebnis.DocumentId, post, ct);
        }

        return ergebnis;
    }

    /// <summary>
    /// Haengt die Mail an den Beleg, mit dem sie kam.
    /// </summary>
    /// <remarks>
    /// <para>In einem eigenen Zug und nicht in der Einlieferung: Die endet auf vier Wegen —
    /// Beleg, Kontoauszug, Vermoegensuebersicht, Dublette. Vier Stellen waeren vier
    /// Gelegenheiten, den Umschlag zu vergessen, und auffallen wuerde es nur bei dem Weg, den
    /// gerade jemand ansieht.</para>
    /// <para><b>Eine Dublette traegt ihren schon.</b> Dieselbe Datei ein zweites Mal aus
    /// derselben Mail zu holen braucht keinen zweiten Umschlag — und der eindeutige Index
    /// liesse ihn auch nicht zu.</para>
    /// </remarks>
    private async Task UmschlagAsync(int belegId, MailOriginRequest post, CancellationToken ct)
    {
        if (await db.DocumentMails.AnyAsync(m => m.DocumentId == belegId, ct))
        {
            return;
        }

        db.DocumentMails.Add(MailOrigins.FuerBeleg(belegId, post, clock.Now));
        await db.SaveChangesAsync(ct);
    }

    private async Task<ScanIntakeResultDto> EinliefernAsync(
        Stream content, string fileName, string? source,
        IntakeSource via, DocumentArea? bereich, string? titel, CancellationToken ct)
    {
        // Nicht jede eingelieferte Datei ist ein Beleg. Die Vermögensübersicht des Maklers ist
        // eine Tabelle mit einer Zeile je Vertrag; sie durch die Belegerkennung zu schicken
        // hieße, ein PDF in ihr zu suchen. Entschieden wird an der Kopfzeile und nicht am
        // Dateinamen — der sagt über den Inhalt nichts.
        using var puffer = new MemoryStream();
        await content.CopyToAsync(puffer, ct);
        puffer.Position = 0;

        // Vor allem anderen: liegt genau diese Datei schon da? Geprüft wird, bevor irgendetwas
        // geschrieben ist — danach wäre die zweite Kopie schon abgelegt, und sie wieder
        // wegzuräumen hieße, einen Fehler zu beheben, den man nicht hätte machen müssen.
        var abdruck = await DocumentService.FingerprintAsync(puffer, ct);
        puffer.Position = 0;

        if (await documents.FindByContentAsync(abdruck, ct) is { } schonDa)
        {
            return Duplicate(schonDa, fileName);
        }

        if (AssetSheetParser.CanRead(fileName) && AssetSheetParser.LooksLikeSheet(puffer))
        {
            return await TakeInSheetAsync(puffer, fileName, source, via, ct);
        }

        // Ein Kontoauszug geht denselben Weg wie ein Beleg: ablegen ja, buchen nein. Vorher
        // saß er hier nicht, lief in den PDF-Leser, fand keine Textebene und landete als
        // unbekannter Zettel in „Sonstiges“ — wo einer zwei Monate lag.
        if ((statements.CanRead(fileName) || ZipStatementReader.IsArchive(fileName))
            && await ReadStatementAsync(puffer, fileName, ct) is { } auszug)
        {
            return await TakeInStatementAsync(puffer, fileName, auszug, source, via, ct);
        }

        var analyse = await scans.AnalyseAsync(puffer, fileName, via, bereich, titel, ct);
        var art = DocumentKindLibrary.All.FirstOrDefault(a => a.Key == analyse.KindKey);

        var typ = art is null ? null : await MatchTypeAsync(art, ct);
        var verknuepft = art is not null
                         && analyse.TargetId is { } zielId
                         && await LinkAsync(analyse.DocumentId, art.Target, zielId, ct);

        await StampAsync(analyse.DocumentId, typ?.Id, typ?.Name, source, via, ct);

        // Erkannt heißt: die Analyse weiß, was das Dokument ist *und* wozu es gehört. Nur der
        // Typ ohne Ziel wäre im Eingang die Zusage „erkannt“ für einen Beleg, den danach doch
        // niemand wegräumen kann.
        var erkannt = art is not null && verknuepft;

        var eingang = await EingangAsync(
            via, analyse.DocumentId, analyse.SenderName, analyse.TargetName, analyse.PageCount,
            erkannt, analyse.SameFilingDocumentId, ct);

        var fehlt = Missing(art, verknuepft, typ is not null, analyse);

        return new ScanIntakeResultDto
        {
            DocumentId = analyse.DocumentId,
            InboxId = eingang,
            FileName = analyse.FileName,
            RelativePath = analyse.RelativePath,
            Area = art?.Area ?? DocumentArea.Other,
            Outcome = fehlt is null ? ScanIntakeOutcome.Assigned : ScanIntakeOutcome.Waiting,
            PageCount = analyse.PageCount,
            KindKey = analyse.KindKey,
            KindLabel = analyse.KindLabel,
            TypeName = typ?.Name,
            TargetName = verknuepft ? analyse.TargetName : null,
            TargetNoun = verknuepft ? analyse.TargetNoun : null,
            Missing = fehlt,
            DuplicateOfDocumentId = analyse.SameFilingDocumentId,
            Summary = Summarise(analyse, art, typ?.Name, verknuepft, fehlt)
                      + (analyse.SameFilingNote is { Length: > 0 } verdacht
                          ? " · Achtung: " + verdacht
                          : string.Empty),
        };
    }

    /// <summary>
    /// Die Antwort auf eine Datei, die schon in der Ablage liegt.
    /// </summary>
    /// <remarks>
    /// Sie ist nicht abgelegt worden, also gibt es kein neues Dokument und keinen Eintrag im
    /// Eingang. <see cref="ScanIntakeResultDto.DocumentId"/> nennt darum das <em>vorhandene</em>
    /// — die Antwort soll den Weg zum Beleg weisen und nicht ins Leere zeigen.
    /// </remarks>
    private static ScanIntakeResultDto Duplicate(Document vorhanden, string fileName)
        => new()
        {
            DocumentId = vorhanden.Id,
            InboxId = null,
            FileName = vorhanden.FileName,
            RelativePath = vorhanden.RelativePath,
            Area = vorhanden.Area,
            Outcome = ScanIntakeOutcome.Duplicate,

            // Nichts gelesen, nichts gezählt. Eine Seitenzahl hier wäre die des vorhandenen
            // Belegs und stünde in einer Antwort über die eingereichte Datei.
            PageCount = 0,

            KindKey = vorhanden.ScanKind,
            DuplicateOfDocumentId = vorhanden.Id,

            // Ohne Datum: „DocumentDate“ trägt bei einem Beleg, dessen Schreibdatum nicht
            // gelesen wurde, den Ablagetag — es stünde hier als Datum des Schreibens und wäre
            // das Datum von gestern. Der Pfad sagt ohnehin mehr; in ihm steht der Stichtag.
            Summary = DocumentService.DuplicateNote(vorhanden, fileName),
        };

    /// <summary>
    /// Die Datei lesen, oder <c>null</c>, wenn sie doch keiner ist.
    /// </summary>
    /// <remarks>
    /// Die Endung entscheidet nicht. „.xml“ tragen auch ein Export aus dem Steuerprogramm und
    /// eine Rechnung im ZUGFeRD-Format; als Kontoauszug abgelegt stünden sie unter Finanzen und
    /// böten einen Import an, der nichts findet. Wer die Datei liest, weiß es sicher — und was
    /// sich nicht lesen lässt, fällt an die gewöhnliche Analyse zurück und wird abgelegt.
    /// </remarks>
    private async Task<ParsedStatement?> ReadStatementAsync(
        MemoryStream content, string fileName, CancellationToken ct)
    {
        content.Position = 0;

        try
        {
            // Dieselbe Weiche wie im Import: die Banken liefern Tagesauszüge als Archiv, und
            // acht Dateien einzeln durch den Eingang zu schicken wäre Arbeit ohne Gewinn.
            return ZipStatementReader.IsArchive(fileName)
                ? await new ZipStatementReader(statements).ReadAsync(content, fileName, ct)
                : await statements.ParseAsync(content, fileName, ct);
        }
        catch (StatementFormatException)
        {
            return null;
        }
        catch (InvalidDataException)
        {
            // Eine Datei, die sich „.zip“ nennt und keines ist. Sie wird abgelegt wie jede
            // andere unbekannte — verloren gehen soll nichts.
            return null;
        }
    }

    /// <summary>
    /// Ein Kontoauszug: ablegen, in den Eingang stellen — und nichts buchen.
    /// </summary>
    /// <remarks>
    /// <para>Dieselbe Schwelle wie beim Beleg. Aus den Sätzen werden Buchungen, und daran hängen
    /// Kategorie, Zielkonto und die Frage, ob ein Satz schon im Bestand steht — drei
    /// Entscheidungen, die ein Dienst nicht treffen kann. Sie fallen in der Vorschau unter
    /// <c>/import/{id}</c>.</para>
    /// <para>Gelesen wird dort die <em>abgelegte Datei</em> neu. Die Vorschau dieses Augenblicks
    /// aufzuheben ginge nicht: sie liegt im Arbeitsspeicher und läuft ab, und ein Entwurf, der
    /// auf den Nutzer wartet, überlebte die Nacht nicht.</para>
    /// </remarks>
    private async Task<ScanIntakeResultDto> TakeInStatementAsync(
        MemoryStream content, string fileName, ParsedStatement auszug, string? source,
        IntakeSource via, CancellationToken ct)
    {
        // Der Zeitraum der Sätze benennt die Datei, nicht der Tag der Einlieferung: ein
        // nachgereichter Auszug vom Juli käme sonst unter dem Namen des Augusts an.
        var tage = auszug.Records.Select(r => r.BookingDate).OfType<DateOnly>().ToList();
        var von = tage.Count == 0 ? null : (DateOnly?)tage.Min();
        var bis = tage.Count == 0 ? null : (DateOnly?)tage.Max();

        content.Position = 0;

        var ablage = await documents.UploadAsync(
            content, fileName, DocumentArea.Finance,
            title: StatementKind.Label,
            documentTypeId: null,
            documentDate: bis,
            subFolder: $"Kontoauszüge/{(bis ?? DateOnly.FromDateTime(clock.Now)):yyyy}",
            preferredName: StatementName(auszug, von, bis),
            ct: ct);

        var dokument = await db.Documents.FirstAsync(d => d.Id == ablage.DocumentId, ct);
        dokument.ScanKind = StatementKind.Key;

        dokument.Source = via;

        if (Clean(source) is { Length: > 0 } herkunft)
        {
            dokument.Description = herkunft;
        }

        await db.SaveChangesAsync(ct);

        var buchbar = auszug.Records.Count(r => r.Problem is null);
        var doppelt = await documents.FindSameFilingAsync(ablage.DocumentId, ct);

        // „prüfen“ und nicht „erkannt“: erkannt hieße im Eingang, dass nur noch das Ja fehlt.
        // Hier fehlt mehr — Kategorie, Konto und die Dublettenprüfung gegen den Bestand.
        var eingang = await EingangAsync(
            via, ablage.DocumentId, sender: auszug.BankName, targetName: auszug.BankName,
            pageCount: null, recognised: false, duplicateOf: doppelt?.Id, ct: ct);

        return new ScanIntakeResultDto
        {
            DocumentId = ablage.DocumentId,
            InboxId = eingang,
            FileName = dokument.FileName,
            RelativePath = ablage.RelativePath,
            Area = DocumentArea.Finance,
            Outcome = ScanIntakeOutcome.Waiting,

            // Eine Auszugsdatei hat keine Seiten; die Zahl der Sätze steht in der Zusammenfassung.
            PageCount = 1,
            KindKey = StatementKind.Key,
            KindLabel = StatementKind.Label,
            DuplicateOfDocumentId = doppelt?.Id,
            Missing = "Es fehlt: die Zuordnung der Sätze zu Kategorien und die Übernahme in das Konto.",
            Summary = $"{StatementKind.Label} {auszug.Format}"
                      + (von is { } a && bis is { } b ? $" · {a:dd.MM.yyyy} bis {b:dd.MM.yyyy}" : string.Empty)
                      + $" · {auszug.Records.Count} {(auszug.Records.Count == 1 ? "Satz" : "Sätze")}"
                      + $", davon {buchbar} buchbar · abgelegt unter {ablage.RelativePath}"
                      + " · wartet im Scaneingang auf die Prüfung der Buchungen",
        };
    }

    /// <summary>
    /// Der Ablagename eines Auszugs: Konto und Zeitraum.
    /// </summary>
    /// <remarks>
    /// Vom Konto stehen nur die letzten vier Stellen darin. Sie unterscheiden die Konten eines
    /// Haushalts voneinander, und das ist alles, was ein Dateiname dafür braucht — die ganze
    /// IBAN stünde ungefragt in jedem Ordnerlisting und jeder Dateiauswahl.
    /// </remarks>
    private static string StatementName(ParsedStatement auszug, DateOnly? von, DateOnly? bis)
    {
        var konto = auszug.Iban is { Length: >= 4 } iban
            ? "_" + iban[^4..]
            : string.Empty;

        var zeitraum = (von, bis) switch
        {
            ({ } a, { } b) when a == b => $"_{a:yyyy-MM-dd}",
            ({ } a, { } b) => $"_{a:yyyy-MM-dd}_{b:yyyy-MM-dd}",
            _ => string.Empty,
        };

        return $"Kontoauszug{konto}{zeitraum}";
    }

    /// <summary>
    /// Eine Vermögensübersicht: ablegen, in den Eingang stellen — und nichts übernehmen.
    /// </summary>
    /// <remarks>
    /// <para>Dieselbe Schwelle wie beim Beleg, aus demselben Grund. Diese Datei kommt monatlich
    /// und trägt für jeden Vertrag eine Zahl; ließe der Dienst sie durch, stünden acht
    /// Vermögenswerte in der Anwendung, die nie jemand gesehen hat. Was daraus wird, entscheidet
    /// der Prüfschritt unter <c>/vorsorge/werte/{id}</c>.</para>
    /// <para>Zugeordnet wird hier nichts, und das ist keine Lücke: die Datei gehört zu <em>allen</em>
    /// Verträgen darin, nicht zu einem. Welcher Vertrag welche Zeile bekommt, steht in der
    /// Vorschau — dort wird die Nummer gegen den Bestand gehalten, und dort fällt auch auf,
    /// wenn einer fehlt.</para>
    /// </remarks>
    private async Task<ScanIntakeResultDto> TakeInSheetAsync(
        MemoryStream content, string fileName, string? source, IntakeSource via,
        CancellationToken ct)
    {
        var zeilen = await sheets.ParseAsync(content, fileName, ct);

        // Der jüngste Stichtag der Datei benennt sie. Der Tag der Einlieferung täte es nicht:
        // die Übersicht vom Juli kommt im August, und eine nachgereichte käme unter dem Namen
        // der neueren an.
        var stichtag = zeilen.Select(z => z.AsOf).Where(d => d is not null).Max()
                       ?? DateOnly.FromDateTime(clock.Now);

        content.Position = 0;

        var ablage = await documents.UploadAsync(
            content, fileName, DocumentArea.Insurance,
            title: AssetSheetKind.Label,
            documentTypeId: null,
            documentDate: stichtag,
            subFolder: $"Vermögensübersicht/{stichtag:yyyy}",
            preferredName: $"Vermoegensuebersicht_{stichtag:yyyy-MM-dd}",
            ct: ct);

        // Das Kennzeichen, an dem der Eingang später den Prüfschritt findet. Ohne es wäre die
        // Datei ein abgelegtes Dokument wie jedes andere, und die gelesenen Stände kämen nie an
        // ihren Verträgen an.
        var dokument = await db.Documents.FirstAsync(d => d.Id == ablage.DocumentId, ct);
        dokument.ScanKind = AssetSheetKind.Key;

        dokument.Source = via;

        if (Clean(source) is { Length: > 0 } herkunft)
        {
            dokument.Description = herkunft;
        }

        await db.SaveChangesAsync(ct);

        // Wie viele Zeilen überhaupt lesbar sind — nicht, wie viele davon Verträge werden. Das
        // hängt am Bestand, und der Dienst schlägt hier nichts nach: die Datei führt auch Konten
        // und Depots, und eine Zahl, die sie als Verträge ausgäbe, stünde falsch im Protokoll.
        var lesbar = zeilen.Count(z => z.Problem is null);

        // „prüfen“ und nicht „erkannt“: erkannt hieße im Eingang, dass nur noch das Ja fehlt.
        // Hier fehlt mehr — welche Nummer zu welchem Vertrag gehört, sagt erst die Vorschau.
        // Auch hier: zwei Übersichten zum selben Stichtag bekämen denselben Ablagenamen.
        var doppelt = await documents.FindSameFilingAsync(ablage.DocumentId, ct);

        var eingang = await EingangAsync(
            // Kein Absender: Die Beschriftung sagt, was fuer ein Blatt es ist, nicht wer es
            // geschickt hat. Als Absender gelernt traefe sie jedes Blatt derselben Art.
            via, ablage.DocumentId, sender: null, targetName: AssetSheetKind.Label,
            pageCount: null, recognised: false, duplicateOf: doppelt?.Id, ct: ct);

        return new ScanIntakeResultDto
        {
            DocumentId = ablage.DocumentId,
            InboxId = eingang,
            FileName = dokument.FileName,
            RelativePath = ablage.RelativePath,
            Area = DocumentArea.Insurance,
            Outcome = ScanIntakeOutcome.Waiting,

            // Eine Tabelle hat keine Seiten. Eine Null hier wäre eine Behauptung über eine
            // Größe, die es an dieser Datei nicht gibt; die Zeilen stehen im Protokollsatz.
            PageCount = 1,
            KindKey = AssetSheetKind.Key,
            KindLabel = AssetSheetKind.Label,
            DuplicateOfDocumentId = doppelt?.Id,
            Missing = "Es fehlt: die Zuordnung der Zeilen zu Verträgen und die Bestätigung "
                      + "ihrer Werte.",
            Summary = $"{AssetSheetKind.Label} zum {stichtag:dd.MM.yyyy} · {zeilen.Count} Zeilen, davon "
                      + $"{lesbar} mit Vertragsnummer, Wert und Stichtag · abgelegt unter "
                      + $"{ablage.RelativePath} · wartet im Scaneingang auf die Prüfung der Werte",
        };
    }

    /// <summary>
    /// Der Dokumenttyp des Haushalts, der zur erkannten Art passt — über den Namen.
    /// </summary>
    /// <remarks>
    /// <para>Welche Typen es gibt, entscheidet der Haushalt und nicht der Quelltext; die
    /// Einlieferung legt deshalb keinen an. Sie nimmt den passenden, wenn es ihn gibt, und lässt
    /// das Feld sonst leer — dann trägt ihn der Nutzer im Eingang nach.</para>
    /// <para><b>Zwei Namen, in dieser Reihenfolge:</b> zuerst der Typ, den die Art nennt
    /// (<see cref="DocumentKind.TypeName"/>) — er ist die Schublade und darf für mehrere Arten
    /// dieselbe sein. Dann die Bezeichnung der Art selbst: wer seine Ablage früher danach benannt
    /// hat, behält sie. Ohne diesen zweiten Blick hieße die Neuerung für einen gewachsenen
    /// Bestand, dass er seine Typen umbenennen muss.</para>
    /// <para>Stillgelegte Typen bleiben außen vor: sie stehen in keiner Auswahlliste mehr, und
    /// ein Dienst soll nicht vergeben, was ein Mensch nicht mehr vergeben kann.</para>
    /// </remarks>
    private async Task<DocumentType?> MatchTypeAsync(DocumentKind art, CancellationToken ct)
    {
        var offen = db.DocumentTypes.AsNoTracking().Where(t => !t.IsRetired);

        return await offen.FirstOrDefaultAsync(t => t.Name == art.TypeName, ct)
               ?? await offen.FirstOrDefaultAsync(t => t.Name == art.Label, ct);
    }

    /// <summary>Hängt das Dokument an das Objekt, zu dem es gehört.</summary>
    /// <remarks>
    /// Über <see cref="DocumentService.LinkAsync"/> und nicht über einen eigenen Einfügebefehl:
    /// dort wird geprüft, ob das Ziel im eigenen Haushalt überhaupt existiert, und eine zweite
    /// Einlieferung desselben Belegs verdoppelt die Verknüpfung nicht.
    /// </remarks>
    private async Task<bool> LinkAsync(
        int documentId, DocumentTargetKind target, int targetId, CancellationToken ct)
    {
        try
        {
            var link = await documents.LinkAsync(documentId, LinkTypeFor(target), targetId, ct);
            return link is not null;
        }
        catch (ArgumentException)
        {
            // Das Ziel gibt es nicht (mehr). Kein Grund, die Einlieferung scheitern zu lassen —
            // die Datei ist abgelegt, und der Eingang fragt nach dem Objekt.
            return false;
        }
    }

    /// <summary>Der Weg von Hand: lesen und in den Posteingang legen, sonst nichts.</summary>
    /// <remarks>
    /// <para><b>Warum ein Eintrag, wo doch ein Mensch gerade auf den Prüfschritt sieht:</b> Er
    /// sieht ihn nur, solange er hinsieht. Am Telefon wird man unterbrochen, wechselt die App,
    /// legt sie weg — und danach existiert der Beleg, ohne dass irgendetwas auf ihn zeigt.
    /// Nicht im Posteingang, nicht an einer Art, und auf dem Belegschirm steht „Noch einmal
    /// einlesen“ nur, wenn eine Leseregel greift. Für den nicht erkannten Zettel gab es
    /// damit gar keinen Weg zurück.</para>
    /// <para>Im gewöhnlichen Fall sieht den Eintrag trotzdem niemand: Geht der Prüfschritt
    /// zu Ende, hakt die Übernahme ihn im selben Atemzug ab.</para>
    /// <para><b>Nur lesen und eintragen.</b> Der Weg aus dem überwachten Ordner ordnet daneben
    /// Typ und Ziel zu, weil dort niemand steht. Hier tut das gleich ein Mensch, auf dem
    /// Schirm, der schon offen ist.</para>
    /// </remarks>
    public async Task<ScanAnalysisDto> ByHandAsync(
        Stream content, string fileName, CancellationToken ct = default)
    {
        var analyse = await scans.AnalyseAsync(content, fileName, IntakeSource.Camera, ct: ct);

        // Eine Dublette liegt schon in der Ablage und womoeglich laengst an ihrem Platz. Sie ein
        // zweites Mal in die Arbeitsliste zu legen hiesse, Arbeit zu erfinden.
        if (analyse.DuplicateOfDocumentId is null)
        {
            await EingangAsync(
                IntakeSource.Camera, analyse.DocumentId, analyse.SenderName, analyse.TargetName,
                analyse.PageCount,

                // Keine Aussage ueber die Leseregeln, sondern ueber die Arbeit: Der Eingang
                // schreibt daneben "erkannt" oder "pruefen", und zu pruefen ist hier noch
                // alles -- zugeordnet hat dieser Weg nichts.
                recognised: false,
                analyse.SameFilingDocumentId, ct);
        }

        return analyse;
    }

    /// <summary>
    /// Der Eintrag im Posteingang — für den nachgezogenen Bestand keiner.
    /// </summary>
    /// <remarks>
    /// <para>Der Posteingang ist eine Arbeitsliste für das, was gerade hereinkam. Zieht jemand
    /// eine gewachsene Ablage nach, sind das Hunderte Belege auf einmal, und fast keiner davon
    /// wird von einer Leseregel erkannt — die Regeln sind für den täglichen Zulauf geschrieben,
    /// nicht für ein Archiv. Sie alle in die Arbeitsliste zu legen hieße, die wenigen darin zu
    /// begraben, die wirklich auf eine Entscheidung warten.</para>
    /// <para>Verloren ist deshalb nichts: Der Bestand liegt in der Ablage, trägt seinen Text,
    /// seinen Dateinamen und seinen Bereich und ist über die Suche zu finden. Er wartet nur
    /// nicht auf jemanden.</para>
    /// <para>Eine Stelle für alle drei Wege durch diesen Dienst. Drei eigene Abfragen wären
    /// drei Gelegenheiten, die Regel beim nächsten Mal an einer davon zu vergessen.</para>
    /// </remarks>
    private async Task<int?> EingangAsync(
        IntakeSource via, int documentId, string? sender, string? targetName, int? pageCount,
        bool recognised, int? duplicateOf, CancellationToken ct)
        => via == IntakeSource.Archive
            ? null
            : await inbox.AddAsync(
                documentId, sender, targetName, pageCount, recognised, duplicateOf, ct);

    /// <summary>Setzt Dokumenttyp und Herkunft am frisch abgelegten Dokument.</summary>
    /// <remarks>
    /// Die Herkunft steht als Beschreibung dort, wo sie hingehört: am Dokument. Wer im Eingang
    /// eine Datei findet, die er nicht erwartet hat, sieht damit, aus welchem Ordner sie kam.
    /// </remarks>
    private async Task StampAsync(
        int documentId, int? typeId, string? typeName, string? source, IntakeSource via,
        CancellationToken ct)
    {
        var dokument = await db.Documents.FirstOrDefaultAsync(d => d.Id == documentId, ct);
        if (dokument is null)
        {
            return;
        }

        if (typeId is { } id)
        {
            dokument.DocumentTypeId = id;
        }

        // Den Weg setzt bereits AnalyseAsync, durch das jeder Beleg dieses Zweigs läuft.
        // Ihn hier noch einmal zu schreiben sähe gründlich aus und wäre das Gegenteil: Zwei
        // Stellen, die dasselbe tun, decken einander zu — fällt eine aus, merkt es niemand.
        if (Clean(source) is { Length: > 0 } herkunft)
        {
            dokument.Description = herkunft;
        }

        PaperFacts.Apply(dokument, clock.Today, dateMarker: clock.Today);

        await db.SaveChangesAsync(ct);

        // Und der Name hinterher, mit dem, was jetzt bekannt ist: vermutete Art und Datum.
        // Das Objekt fehlt noch — es kommt beim Zuordnen dazu und schärft den Namen dann.
        if (Namensvorschlag(typeName, dokument) is { Length: > 0 } art)
        {
            await documents.RenameIfScannedAsync(
                documentId, art, targetName: string.Empty, dokument.DocumentDate, ct);
        }

        // Zuletzt die Frage, die keine Leseregel beantwortet: Verlangt dieses Schreiben etwas?
        // Sie geht an ein Sprachmodell, wenn eines eingerichtet ist, und kostet ein bis zwei
        // Sekunden. Ist keines da, geschieht hier nichts — und der Beleg bleibt unvermerkt,
        // damit ein später eingerichtetes Modell ihn noch zu sehen bekommt.
        await actions.ExamineAsync(documentId, ct);
    }

    /// <summary>
    /// Wie der Beleg heißen soll, solange sein Objekt noch unbekannt ist.
    /// </summary>
    /// <remarks>
    /// Erst die erkannte Art — die steht fest, weil eine Leseregel gegriffen hat. Sonst die
    /// vermutete aus den Schlagwörtern: Sie ist ein Vorschlag, aber „Gebührenbescheid“ ist
    /// auch als Vermutung mehr wert als „Scannen0007“. Gibt der Text nichts her, bleibt der
    /// Gerätename stehen — ein erfundener Name wäre schlechter als ein nichtssagender.
    /// </remarks>
    private static string? Namensvorschlag(string? typeName, Document dokument)
        => typeName
           ?? (dokument.ContentText is { Length: > 0 } text
               ? FilingSuggestions.For(text)?.TypeName
               : null);

    /// <summary>Was zur vollständigen Zuordnung fehlt — <c>null</c>, wenn nichts fehlt.</summary>
    /// <remarks>
    /// In der Reihenfolge, in der es einen Menschen interessiert: was das Dokument ist, wozu es
    /// gehört, unter welchem Typ es abgelegt wird. Ein Satz, der die Arbeit benennt, ist im
    /// Protokoll eines Dienstes mehr wert als ein Zustandswort.
    /// </remarks>
    private static string? Missing(
        DocumentKind? art, bool verknuepft, bool hatTyp, ScanAnalysisDto analyse)
    {
        if (art is null)
        {
            return analyse.HasTextLayer
                ? "Die Art des Dokuments ist nicht erkennbar — Typ und Objekt fehlen."
                : "Aus der Datei ist kein Text zu holen — Typ und Objekt fehlen.";
        }

        List<string> fehlt = [];

        if (!verknuepft)
        {
            fehlt.Add(analyse.TargetName is { Length: > 0 }
                ? $"das Objekt ({art.TargetNoun})"
                : $"ein {art.TargetNoun}, zu dem das Dokument passt");
        }

        if (!hatTyp)
        {
            // Der kurze Name: er ist der, den anzulegen hilft, und er passt gleich für mehrere
            // Arten. Die lange Bezeichnung stünde hier als Aufforderung, das Falsche zu tun.
            fehlt.Add($"ein Dokumenttyp namens „{art.TypeName}“");
        }

        return fehlt.Count == 0 ? null : "Es fehlt: " + string.Join(" und ", fehlt) + ".";
    }

    /// <summary>Die Zeile, die im Protokoll des einliefernden Dienstes steht.</summary>
    private static string Summarise(
        ScanAnalysisDto analyse, DocumentKind? art, string? typ, bool verknuepft, string? fehlt)
    {
        List<string> teile = [art?.Label ?? "Unbekannte Art"];

        if (verknuepft && analyse.TargetName is { Length: > 0 } ziel)
        {
            teile.Add($"{art?.TargetNoun ?? "Objekt"} {ziel}");
        }

        if (typ is { Length: > 0 })
        {
            teile.Add("Typ " + typ);
        }

        teile.Add("abgelegt unter " + analyse.RelativePath);
        teile.Add(fehlt is null
            ? "wartet im Scaneingang auf Bestätigung"
            : "wartet im Scaneingang · " + fehlt);

        return string.Join(" · ", teile);
    }

    /// <summary>Worauf ein Dokumenttyp zeigt, in der Sprache der Verknüpfungen.</summary>
    private static LinkTargetType LinkTypeFor(DocumentTargetKind target) => target switch
    {
        DocumentTargetKind.Depot => LinkTargetType.Portfolio,
        DocumentTargetKind.Employment => LinkTargetType.Employer,
        DocumentTargetKind.Contract => LinkTargetType.Contract,
        _ => LinkTargetType.Policy,
    };

    /// <summary>
    /// Die Herkunft, gekürzt und ohne Zeilenumbrüche.
    /// </summary>
    /// <remarks>
    /// Sie kommt von außen und wird angezeigt. Umbrüche darin zerrissen die Beschreibung, und
    /// ein ganzer Pfadbaum darin machte sie unlesbar.
    /// </remarks>
    private static string? Clean(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return null;
        }

        var line = string.Concat(source.Where(c => !char.IsControl(c))).Trim();
        return line.Length <= MaxSourceLength ? line : line[..MaxSourceLength] + "…";
    }
}
