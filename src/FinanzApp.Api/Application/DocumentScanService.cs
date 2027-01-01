using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using FinanzApp.Shared.Formatting;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Application;

/// <summary>
/// Liest ein PDF ein, schlägt Typ, Zielobjekt und Ablage vor und übernimmt die Werte —
/// Abschnitt 14 des v5-Handoffs.
/// </summary>
/// <remarks>
/// <para>Der Dienst kennt keinen einzigen Feldnamen. Was ein Statusreport ist und was daraus ins
/// Vermögen zählt, steht in <see cref="DocumentKindLibrary"/>; hier steht nur der Weg: lesen,
/// Typ bestimmen, Ziel finden, ablegen, vorschlagen — und erst auf ausdrückliche Bestätigung
/// speichern.</para>
/// <para>Die Trennung ist der Punkt der ganzen Übung. <b>Nichts Unbestätigtes verändert eine
/// Vermögenszahl.</b> Zwischen Analyse und Übernahme liegt ein Mensch, der die Werte mit ihrer
/// Herkunftsseite gesehen hat.</para>
/// </remarks>
public sealed class DocumentScanService(
    FinanzAppDbContext db,
    DocumentService documents,
    DocumentPathService paths,
    DepotStatementService statements,
    IPdfTextReader reader,
    IClock clock)
{
    private readonly DocumentFieldExtractor extractor = new();

    // ── Analyse ────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Liest die Datei, legt sie ab und gibt den Vorschlag zurück.
    /// </summary>
    /// <remarks>
    /// Die Ablage passiert sofort und nicht erst bei der Übernahme: eine eingescannte Seite, die
    /// erst nach einer Bestätigung entsteht, ist verloren, sobald jemand abbricht. Die Werte
    /// dagegen warten.
    /// </remarks>
    /// <param name="bereich">
    /// Die Schublade, falls der Einlieferer sie kennt — beim nachgezogenen Bestand der
    /// Ordner, in dem die Datei lag. Sie greift nur, wo keine Leseregel gefasst hat: Was die
    /// Belegart sagt, weiß mehr als ein Ordnername.
    /// </param>
    public async Task<ScanAnalysisDto> AnalyseAsync(
        Stream content, string fileName, IntakeSource via = IntakeSource.None,
        DocumentArea? bereich = null, string? titel = null,
        CancellationToken ct = default)
    {
        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);

        // Dieselbe Datei kommt nicht zweimal in die Ablage — dieselbe Schwelle wie beim
        // Ordnerdienst und aus demselben Grund. Vorher saß die Prüfung nur an der Einlieferung
        // aus dem überwachten Ordner; wer von Hand einlas, legte beim zweiten Versuch ein
        // zweites Mal ab. Im gewachsenen Bestand standen davon drei Abzüge desselben
        // Riester-Statusreports, einer davon an keinem Vertrag.
        buffer.Position = 0;
        var abdruck = await DocumentService.FingerprintAsync(buffer, ct);

        if (await documents.FindByContentAsync(abdruck, ct) is { } schonDa)
        {
            return AlreadyFiled(schonDa, fileName);
        }

        buffer.Position = 0;
        var inhalt = reader.Read(buffer);
        var art = DocumentKindLibrary.Detect(inhalt);

        if (art is null)
        {
            return await UnknownAsync(buffer, fileName, abdruck, inhalt, via, bereich, titel, ct);
        }

        var gelesen = extractor.Read(art, inhalt);
        var werte = gelesen.Values;
        var stichtag = Date(werte, art.AsOfField);
        var schreiben = Date(werte, art.DocumentDateField);
        var ziel = await TargetAsync(art, Text(werte, art.TargetNumberField), inhalt, ct);

        var (abzulegen, ablageName) = Abzulegen(buffer, fileName, inhalt);

        var ablage = await documents.UploadAsync(
            abzulegen, ablageName, art.Area,
            title: art.Label,
            documentTypeId: null,
            documentDate: schreiben,
            subFolder: Folder(art, ziel, stichtag),
            preferredName: FileName(art, stichtag),
            contentText: inhalt.PlainText,
            textSource: inhalt.Source,
            contentHash: abdruck,
            ct: ct);

        // Der Text ist eine Zeile weiter oben gelesen und die Datei liegt an ihrem Platz — also
        // wird er gleich hier aufgehoben. Ohne das zahlte erst der Prüfschritt die Erkennung ein
        // zweites Mal, und das ist der eine Weg, auf dem ein Mensch vor dem Schirm darauf wartet.
        // Die Einlieferung wartet nie: Was sie kostet, fällt niemandem auf.
        await AufhebenAsync(ablage.DocumentId, ablage.RelativePath, inhalt, ct);

        var dokument = await db.Documents.FirstAsync(d => d.Id == ablage.DocumentId, ct);
        dokument.ScanKind = art.Key;
        dokument.Source = via;

        return await DescribeAsync(art, inhalt, gelesen, dokument, fileName, ct);
    }

    /// <summary>
    /// Den Prüfschritt eines <b>bereits abgelegten</b> Belegs noch einmal aufbauen.
    /// </summary>
    /// <remarks>
    /// <para>Der Weg für alles, was der Ordnerdienst eingeliefert hat. Er legt ab, ordnet zu und
    /// hört vor der Übernahme auf — ein Dienst, dem niemand zusieht, verändert keine
    /// Vermögenszahl. Ohne diese Nachschau bliebe es dabei: der Beleg läge richtig einsortiert da,
    /// und seine Werte kämen nie im Vertrag an, weil kein Weg zur Bestätigung führte.</para>
    /// <para>Gelesen wird die <em>abgelegte Datei</em> und nicht der gespeicherte Leseabdruck. Sie
    /// liegt seit der Einlieferung und ändert sich nicht — dieselbe Grundlage wie beim ersten Mal,
    /// nur mit den Leseregeln von heute. Ein Beleg, der vor einer verbesserten Regel hereinkam,
    /// wird beim Nachsehen dadurch richtig gelesen.</para>
    /// </remarks>
    /// <param name="rowValues">
    /// Von Hand eingetragene Zeilenwerte, nach Zeilennummer ab null. Der Weg für einen Scan,
    /// dessen Textebene eine Zeile nicht hergibt: ohne ihn bliebe die Summenprobe für immer
    /// offen, und der ausgewiesene Wert für immer zweifelhaft.
    /// </param>
    /// <param name="values">
    /// Von Hand eingetragene Einzelwerte, nach Feldschlüssel. Sie ersetzen den gelesenen Wert,
    /// und die Rechenproben rechnen mit ihnen — der Schirm zeigt danach, was die Übernahme
    /// wirklich nimmt.
    /// </param>
    /// <param name="neuLesen">
    /// Die Datei noch einmal durch die Texterkennung schicken, statt den aufgehobenen Text zu
    /// nehmen. Der Weg für den Fall, dass jemand die abgelegte Datei ausgetauscht hat, ohne
    /// dass Größe und Änderungszeit es verraten — und für den Zweifel, den man nicht ausräumen
    /// kann, indem man einer Prüfung glaubt.
    /// </param>
    public async Task<ScanAnalysisDto> ReviewAsync(
        int documentId,
        IReadOnlyDictionary<int, string>? rowValues = null,
        IReadOnlyDictionary<string, string>? values = null,
        bool neuLesen = false,
        CancellationToken ct = default)
    {
        var dokument = await db.Documents.FirstOrDefaultAsync(d => d.Id == documentId, ct)
                       ?? throw new RuleViolationException("Dieses Dokument gibt es nicht.");

        if (paths.Resolve(dokument.RelativePath) is not { } absolut || !File.Exists(absolut))
        {
            throw new RuleViolationException(
                $"Die abgelegte Datei fehlt: {dokument.RelativePath}. Ohne sie lässt sich nichts prüfen.");
        }

        var inhalt = await ContentAsync(dokument, absolut, neuLesen, ct);

        // Die Art kommt aus der Datei und erst danach aus dem gespeicherten Abdruck. Der Abdruck
        // ist eine Momentaufnahme der Regeln von damals: ein Beleg, der vor einer neuen Leseregel
        // hereinkam, trägt gar keine Art — und blieb deshalb für immer unübernommen, obwohl die
        // Anwendung ihn heute lesen kann. Genau so lagen zwölf Statusreporte einer
        // fondsgebundenen Versicherung im Eingang.
        var art = DocumentKindLibrary.Detect(inhalt)
                  ?? DocumentKindLibrary.All.FirstOrDefault(a => a.Key == dokument.ScanKind)
                  ?? throw new RuleViolationException(
                      "Aus dieser Datei ist auch mit den heutigen Leseregeln keine Art zu "
                      + "erkennen — übernehmen lässt sich daraus nichts.");

        // Was frueher jemand eingetragen hat, steht wieder da. Es kommt denselben Weg herein
        // wie eine frische Eingabe aus der Maske: So gilt fuer beide dieselbe Leseregel, und
        // der Pruefschritt zeigt es als das, was es ist -- von Hand und nicht gelesen.
        var eingaben = await MitEingetragenemAsync(art, dokument.Id, values, ct);

        var gelesen = Gegengelesen(art, extractor.Read(art, inhalt, rowValues, eingaben), dokument);

        // Eine Berichtigung für eine Zeile, die es nicht gibt, ist kein Grund weiterzumachen.
        // Sie käme aus einem Schirm, der eine andere Tabelle gesehen hat als diese — und still
        // zu übergehen, was jemand eingetragen hat, wäre das Schlimmste von allem.
        //
        // Gezählt statt gesucht: FirstOrDefault liefert bei einer Zahlenfolge die Null, wenn es
        // nichts findet — und die Null ist hier die erste Zeile. So galt jede Berichtigung der
        // obersten Zeile als Eingabe für eine Zeile, die es nicht gibt.
        var daneben = rowValues?.Keys.Where(i => i < 0 || i >= gelesen.Rows.Count).ToList() ?? [];

        if (daneben.Count > 0)
        {
            throw new RuleViolationException(
                $"Zeile {daneben[0] + 1} gibt es in dieser Aufstellung nicht — sie hat "
                + $"{gelesen.Rows.Count} {(gelesen.Rows.Count == 1 ? "Zeile" : "Zeilen")}. "
                + "Bitte den Prüfschritt neu laden.");
        }

        return await DescribeAsync(art, inhalt, gelesen, dokument, dokument.FileName, ct);
    }

    /// <summary>Legt frühere Eintragungen unter die Korrekturen aus der Maske.</summary>
    /// <remarks>
    /// <para>Was die Maske diesmal schickt, gilt davor: Wer gerade tippt, berichtigt damit
    /// auch seine eigene frühere Eingabe.</para>
    /// <para>Nur Felder dieser Art. Eingetragene Paare ohne Regel gehören nicht in den
    /// Prüfschritt — sie stehen am Beleg und haben dort ihren eigenen Platz.</para>
    /// <para>Es kann nur treffen, wo nichts gelesen wurde: Die Übernahme schreibt einen
    /// Eintrag nur dann, wenn das Feld keine Lesung hat. Eine Lesung wird hier also nie
    /// verdeckt.</para>
    /// </remarks>
    private async Task<IReadOnlyDictionary<string, string>?> MitEingetragenemAsync(
        DocumentKind art,
        int documentId,
        IReadOnlyDictionary<string, string>? ausDerMaske,
        CancellationToken ct)
    {
        var frueher = await db.DocumentExtractions
            .Where(x => x.DocumentId == documentId && x.ByHand)
            .ToListAsync(ct);

        if (frueher.Count == 0)
        {
            return ausDerMaske;
        }

        Dictionary<string, string>? zusammen = null;

        foreach (var regel in art.Fields)
        {
            if (ausDerMaske?.ContainsKey(regel.Key) == true)
            {
                continue;
            }

            if (frueher.FirstOrDefault(x => x.FieldKey == regel.Key)?.Value
                is not { Length: > 0 } wert)
            {
                continue;
            }

            zusammen ??= ausDerMaske is null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : new Dictionary<string, string>(ausDerMaske, StringComparer.Ordinal);

            zusammen[regel.Key] = wert;
        }

        return zusammen ?? ausDerMaske;
    }

    /// <summary>Unsicher genug, dass die Maske die Zeile hervorhebt.</summary>
    /// <remarks>
    /// Dieselbe Schwelle wie bei der zweifelhaften Rechenprobe: Unter 0,8 gilt eine Zeile als
    /// anzusehen — siehe <c>ScanFieldDto.IsUncertain</c>. Eine eigene Zahl stünde hier nur, um
    /// anders auszusehen als die andere Unsicherheit, und es ist dieselbe.
    /// </remarks>
    private const double Zweifelhaft = 0.4;

    /// <summary>
    /// Die Beträge des Prüfschritts gegen den gespeicherten Belegtext halten.
    /// </summary>
    /// <remarks>
    /// <para><b>Es gibt zwei Texte je Beleg</b>, und bis hierher sprach niemand mit dem
    /// anderen. Der Prüfschritt liest den Zwischenspeicher — den mit den Spalten, auf die die
    /// Leseregeln angewiesen sind. Am Dokument selbst hängt daneben ein zweiter, flacher Text
    /// aus der Einlieferung. Beide stammen aus Texterkennungsläufen zu verschiedenen Zeiten,
    /// und sie gehen auseinander.</para>
    /// <para><b>Gemessen am 28.12.2026</b> an vier Gehaltsabrechnungen aus der echten Ablage:
    /// bei zweien waren sich beide einig; bei einer schwieg der Zwischenspeicher, während der
    /// Belegtext Brutto und Netto anstandslos hergab; bei einer nannten die beiden Texte
    /// verschiedene Beträge — ein Ziffernpaar war gekippt. Der Prüfschritt zeigte in allen
    /// Fällen genau eine Zahl und sagte nichts dazu. Wer übernahm, übernahm den
    /// Zwischenspeicher, ohne je erfahren zu haben, dass es eine zweite Lesung gibt.</para>
    /// <para><b>Gemeldet, nicht entschieden.</b> Der flache Text trägt keinen Fingerabdruck
    /// der Datei, aus der er stammt — anders als der Zwischenspeicher, der Größe und
    /// Änderungszeit mitführt. Welche der beiden Lesungen die richtige ist, lässt sich hier
    /// also nicht ausrechnen. Es lässt sich nur aufhören, die Frage zu verschweigen: Der Wert
    /// wird unsicher und die Zeile sagt, was die andere Lesung nennt. Ein Mensch hat den Beleg
    /// vor sich und entscheidet in einer Sekunde.</para>
    /// <para><b>Nur gelesene Werte, und nur entscheidbare.</b> Was ein Mensch eingetragen hat,
    /// gilt vor beiden Texten; ein gerechneter Wert gehört seiner Rechenprobe und nicht dieser
    /// Frage; ein freier Text lässt sich zwar vergleichen, aber nicht entscheiden. Was bleibt,
    /// steht in <see cref="Vergleichbar"/>: Zahl und Datum.</para>
    /// <para><b>Nur in der Nachschau.</b> Beim ersten Einliefern gibt es den zweiten Text noch
    /// nicht; dort ist nichts gegenzuhalten.</para>
    /// </remarks>
    private ExtractionResult Gegengelesen(
        DocumentKind art, ExtractionResult gelesen, Document dokument)
    {
        if (dokument.ContentText is not { Length: > 0 } flach)
        {
            return gelesen;
        }

        var zweit = extractor
            // Ohne vermerkte Herkunft: reiner Text. Sie entscheidet hier ohnehin nichts —
            // die Sicherheit haengt an der unsichtbaren Textebene, und die hat dieser Text nicht.
            .Read(art, AusFlachemText(flach, dokument.TextSource ?? TextSource.Text))
            .Values
            .Where(Vergleichbar)
            .ToDictionary(w => w.Rule.Key, StringComparer.Ordinal);

        if (zweit.Count == 0)
        {
            return gelesen;
        }

        var werte = gelesen.Values.Select(w => Abgeglichen(w, zweit)).ToList();

        // Was der Zwischenspeicher gar nicht hergab, der Belegtext aber schon. Ohne diese
        // Zeilen stünde das Feld als „nicht gelesen — antippen zum Eintragen“ da, und jemand
        // tippte von Hand ab, was die Anwendung längst gelesen hat.
        var schon = werte.Select(w => w.Rule.Key).ToHashSet(StringComparer.Ordinal);

        werte.AddRange(art.Fields
            .Where(regel => !schon.Contains(regel.Key) && zweit.ContainsKey(regel.Key))
            .Select(regel => zweit[regel.Key] with
            {
                // Ohne Seitenzahl: Sie käme aus dem flachen Text, der nur eine Seite kennt.
                // „Seite 1“ über einer Zahl, die von irgendwoher stammt, wäre eine
                // Herkunftsangabe, die nicht stimmt.
                Page = null,
                Confidence = Zweifelhaft,
                Warning = "nur in der zweiten Lesung",
            }));

        return gelesen with { Values = werte };
    }

    /// <summary>Ein Wert, gehalten gegen die zweite Lesung.</summary>
    private static ReadValue Abgeglichen(
        ReadValue wert, IReadOnlyDictionary<string, ReadValue> zweit)
    {
        if (!Vergleichbar(wert)
            || wert.ByHand
            || wert.Derived
            || wert.Warning is { Length: > 0 }
            || !zweit.TryGetValue(wert.Rule.Key, out var andere)
            || Einig(wert, andere))
        {
            return wert;
        }

        return wert with
        {
            Confidence = Zweifelhaft,
            Warning = $"zweite Lesung nennt {Genannt(andere)}",
        };
    }

    /// <summary>Ein Wert, über den sich zwei Lesungen überhaupt streiten können.</summary>
    /// <remarks>
    /// <para><b>Nur was sich ausrechnen lässt.</b> Ein freier Text ließe sich zwar auch
    /// vergleichen, aber nicht entscheiden: Dass die eine Lesung „Musterwerke GmbH“ und die
    /// andere „Musterwerke GrnbH“ liest, ist derselbe Absender und keine Meldung wert. Zahl
    /// und Datum sind entweder gleich oder nicht.</para>
    /// <para><b>Datum ist mitgemeint, und das war es anfangs nicht.</b> Zuerst sah nur Geld
    /// hin. Gemessen am 28.12.2026 trug der echte Bestand bei den Datumsfeldern keinen
    /// einzigen Widerspruch — bei vierzehn vergleichbaren Paaren, was wenig ist. Die Lücke
    /// blieb trotzdem eine: Es ist dieselbe gekippte Ziffer, die beim Betrag auffiel, und ein
    /// stillschweigend falsches Belegdatum räumt den Beleg in den falschen Jahrgang.</para>
    /// </remarks>
    private static bool Vergleichbar(ReadValue wert) => wert.Rule.Kind switch
    {
        DocumentValueKind.Money or DocumentValueKind.Price or DocumentValueKind.Quantity
            => wert.Number is not null,
        DocumentValueKind.Date => wert.Date is not null,
        _ => false,
    };

    /// <summary>Ob zwei Lesungen dasselbe sagen.</summary>
    private static bool Einig(ReadValue eigener, ReadValue anderer)
        => eigener.Rule.Kind == DocumentValueKind.Date
            ? eigener.Date == anderer.Date
            : eigener.Number == anderer.Number;

    /// <summary>Was die zweite Lesung gelesen hat, in der Schreibweise ihrer Art.</summary>
    /// <remarks>
    /// Ein Datum als Zahl wäre unlesbar, ein Kurs mit Eurozeichen falsch beschriftet. Die
    /// Meldung steht in der Zeile des Wertes, also in derselben Schreibweise wie der Wert.
    /// </remarks>
    private static string Genannt(ReadValue wert) => wert.Rule.Kind switch
    {
        DocumentValueKind.Money => GermanFormat.Euro(wert.Number ?? 0m),
        DocumentValueKind.Date => GermanFormat.Date(wert.Date ?? default),
        _ => GermanFormat.Quantity(wert.Number ?? 0m),
    };

    /// <summary>Der flache Belegtext in der Form, die die Leseregeln erwarten.</summary>
    /// <remarks>
    /// Eine Zeile je Zeile, eine Spalte je Zeile — dieselbe Form, in der eine reine Textdatei
    /// hereinkommt. Die Spalten des Zwischenspeichers hat dieser Text nie gehabt; eine Regel,
    /// die auf sie angewiesen ist, findet hier eben nichts, und das ist kein Widerspruch,
    /// sondern Schweigen.
    /// </remarks>
    private static PdfContent AusFlachemText(string text, TextSource quelle) => new()
    {
        PageCount = 1,
        Lines = text
            .Split('\n')
            .Select(z => TextLayout.Clean(z))
            .Where(z => z.Length > 0)
            .Select(z => new PdfLine(1, [z]))
            .ToList(),
        TextIsInvisible = false,
        ImageCount = 0,
        Source = quelle,
    };

    /// <summary>
    /// Hält den Leseabdruck nach und baut daraus den Prüfschritt.
    /// </summary>
    /// <remarks>
    /// <para>Eine Stelle für den ersten Blick und für die Nachschau. Zwei Fassungen liefen
    /// auseinander, sobald eine Regel dazukäme — und der Unterschied fiele erst auf, wenn im
    /// Vertrag eine Zahl steht, die im Prüfschritt anders aussah.</para>
    /// <para>Der gespeicherte Leseabdruck wird <em>ersetzt</em> und nicht ergänzt. Er ist die
    /// Grundlage der Übernahme; stünde dort etwas anderes als im Prüfschritt, bestätigte der
    /// Benutzer eine Zahl und übernähme eine andere.</para>
    /// </remarks>
    private async Task<ScanAnalysisDto> DescribeAsync(
        DocumentKind art,
        PdfContent inhalt,
        ExtractionResult gelesen,
        Document dokument,
        string fileName,
        CancellationToken ct)
    {
        var werte = gelesen.Values;
        var stichtag = Date(werte, art.AsOfField);
        var schreiben = Date(werte, art.DocumentDateField);
        var ziel = await TargetAsync(art, Text(werte, art.TargetNumberField), inhalt, ct);

        // Die erkannte Art gehört zum Abdruck: die Bestätigung liest sie von dort. Ohne diese
        // Zeile zeigte die Nachschau den Prüfschritt, und die Übernahme antwortete „kein Typ
        // erkannt worden“ — zwei Stellen, zwei Wahrheiten über dieselbe Datei.
        dokument.ScanKind = art.Key;

        // Felder, für die eine Eintragung vorliegt, bleiben im Abdruck unangetastet. Würden sie
        // hier entfernt und danach übersprungen, verlöre der Abdruck genau die Lesung, gegen die
        // sich die Eintragung vergleichen ließe — und beim nächsten Öffnen stünde dort nichts.
        var vonHand = werte.Where(w => w.ByHand).Select(w => w.Rule.Key).ToHashSet(StringComparer.Ordinal);

        var bisher = await db.DocumentExtractions
            .Where(x => x.DocumentId == dokument.Id)
            .ToListAsync(ct);

        // Was schon übernommen war, bleibt übernommen — solange die Nachschau <em>dieselbe</em>
        // Zahl liest. Vorher setzte jeder zweite Blick den Abdruck auf „nicht übernommen“
        // zurück: der Stand stand im Vertrag, und der Beleg behauptete daneben, seine Werte
        // habe nie jemand genommen. Liest die Nachschau etwas anderes — weil eine Leseregel
        // besser geworden ist —, gilt die alte Bestätigung nicht mehr: sie galt einer anderen
        // Zahl.
        var uebernommen = bisher
            .Where(x => x.Confirmed)
            .ToDictionary(x => x.FieldKey, x => x.Value, StringComparer.Ordinal);

        // Eingetragene Paare bleiben. Sie haben keine Regel — das ist ja der Grund, warum sie
        // jemand tippen musste — und stünden damit in keiner neuen Lesung. Ohne diese
        // Bedingung räumte sie jeder zweite Blick auf den Beleg lautlos weg.
        db.DocumentExtractions.RemoveRange(
            bisher.Where(x => !x.ByHand && !vonHand.Contains(x.FieldKey)));

        // Nur das Gelesene. Eine eingetragene Zahl im Leseabdruck stünde dort als Lesung, und
        // beim nächsten Öffnen wüsste niemand mehr, welche Zahl vom Papier kam. Mitgeschickt
        // wird sie bei der Übernahme — dort, wo ein Mensch sie verantwortet.
        foreach (var wert in werte.Where(w => !w.ByHand))
        {
            db.DocumentExtractions.Add(new DocumentExtraction
            {
                DocumentId = dokument.Id,
                FieldKey = wert.Rule.Key,
                Label = wert.Rule.Label,
                Value = wert.Raw,
                SourcePage = wert.Page,
                Confidence = wert.Confidence,
                Confirmed = uebernommen.TryGetValue(wert.Rule.Key, out var vorher)
                            && vorher == wert.Raw,
                CreatedAt = clock.Now,
            });
        }

        await db.SaveChangesAsync(ct);

        // Die zweite Stufe: ein Beleg, den die Ablage unter denselben Namen gelegt hätte. Sie
        // hält nichts auf und steht neben dem Vorschlag, wo ein Mensch sie sieht.
        var gleichnamig = await documents.FindSameFilingAsync(dokument.Id, ct);

        var zeilen = Rows(art, werte);

        return new ScanAnalysisDto
        {
            DocumentId = dokument.Id,
            FileName = fileName,
            RelativePath = dokument.RelativePath,
            PageCount = inhalt.PageCount,

            KindKey = art.Key,
            KindLabel = art.Label,
            TextNote = inhalt.Note,
            HasTextLayer = inhalt.HasTextLayer,

            TargetName = ziel?.Name,
            TargetSub = ziel?.Sub,
            TargetId = ziel?.Id,

            // Der gelesene Absender, nicht das geschlossene Ziel. Aus ihm lernt der Eingang
            // seine Ablageregeln, und eine Regel aus einem Schluss befestigte den Irrtum.
            SenderName = werte.FirstOrDefault(w => w.Rule.Key == "absender")?.Raw,
            TargetNoun = art.TargetNoun,
            TargetLink = art.TargetLink,
            TargetHref = ziel?.Href,

            DocumentDate = schreiben,
            AsOf = stichtag,

            // Der Schlüssel geht mit hinaus, nicht nur der Wert: Ohne ihn wüsste der Schirm
            // nicht, unter welchem Namen er eine Eintragung zurückschicken soll — und je Art
            // heißt das Feld anders.
            AsOfField = art.AsOfField,
            AsOfLabel = art.Fields.FirstOrDefault(f => f.Key == art.AsOfField)?.Label,
            AsOfByHand = werte.FirstOrDefault(w => w.Rule.Key == art.AsOfField)?.ByHand == true,

            Steps = Steps(art, inhalt, werte, ziel, zeilen.Count, gelesen.Proofs),
            Fields = zeilen,
            Repeat = Repeat(art, gelesen, werte),
            Proofs =
            [
                .. gelesen.Proofs.Select(p => new ScanProofDto
                {
                    Line = p.Line, Why = p.Why, Passed = p.Passed,
                }),
            ],
            Blocker = Blocker(
                art, ziel, stichtag, werte, await HouseholdNameAsync(ct),
                ziel is null ? await NearMissAsync(art, Text(werte, art.TargetNumberField), ct) : null),

            ReplacesNote = await ReplacesNoteAsync(art, ziel, stichtag, ct),

            SameFilingDocumentId = gleichnamig?.Id,
            SameFilingNote = gleichnamig is null
                ? null
                : $"„{gleichnamig.Title}“ liegt schon unter demselben Ablagenamen "
                  + $"({gleichnamig.RelativePath}) — womöglich derselbe Beleg.",
        };
    }

    /// <summary>
    /// Die Antwort auf eine Datei, die Byte für Byte schon in der Ablage liegt.
    /// </summary>
    /// <remarks>
    /// <para>Sie wird nicht ein zweites Mal abgelegt, also gibt es kein neues Dokument.
    /// <see cref="ScanAnalysisDto.DocumentId"/> nennt darum das <em>vorhandene</em> — die Antwort
    /// soll den Weg zum Beleg weisen und nicht ins Leere zeigen.</para>
    /// <para>Nichts gelesen, nichts gezählt: die Datei ist gar nicht erst geöffnet worden. Eine
    /// Seitenzahl hier wäre die des vorhandenen Belegs und stünde in einer Antwort über die
    /// eingereichte Datei.</para>
    /// </remarks>
    private static ScanAnalysisDto AlreadyFiled(Document vorhanden, string fileName)
        => new()
        {
            DocumentId = vorhanden.Id,
            DuplicateOfDocumentId = vorhanden.Id,
            FileName = vorhanden.FileName,
            RelativePath = vorhanden.RelativePath,
            KindKey = vorhanden.ScanKind,

            PageCount = 0,
            TextNote = "nicht gelesen",
            HasTextLayer = false,

            Steps = ["Abdruck gebildet", "Datei liegt bereits in der Ablage"],
            Fields = [],
            Proofs = [],
            Note = DocumentService.DuplicateNote(vorhanden, fileName),
        };

    /// <summary>
    /// Wohin ein Beleg kommt, den keine Leseregel einordnet.
    /// </summary>
    /// <remarks>
    /// <para>Für den täglichen Zulauf: „Sonstiges“. Der Vorschlag aus dem Text steht daneben
    /// und bewegt nichts — ein Vorschlag, der die Datei gleich verschiebt, wäre keiner mehr,
    /// und im Posteingang steht ein Mensch davor, der ihn annimmt oder eben nicht.</para>
    /// <para>Beim nachgezogenen Bestand steht dort niemand, denn er kommt nicht in den
    /// Posteingang. Was hier nicht entschieden wird, wird nie entschieden, und „Sonstiges“ für
    /// einen ganzen Bestand ist keine Schublade, sondern ein Haufen. Deshalb gilt dort, was
    /// das Papier selbst hergibt, und erst danach der Ordner, in dem es lag — in dieser
    /// Reihenfolge: Ein Gebührenbescheid, der im Ordner „Gesundheit“ lag, ist keiner.</para>
    /// </remarks>
    private static DocumentArea Schublade(
        IntakeSource via, FilingSuggestion? vorschlag, DocumentArea? bereich)
        => via != IntakeSource.Archive
            ? DocumentArea.Other
            : vorschlag?.Area ?? bereich ?? DocumentArea.Other;

    /// <summary>
    /// Ein Dokument, dessen Typ nicht erkannt wurde.
    /// </summary>
    /// <remarks>
    /// Es wird trotzdem abgelegt. Eine Datei, die die Analyse nicht versteht, ist kein Fehler
    /// des Nutzers und darf nicht verloren gehen. Wohin sie kommt, entscheidet
    /// <see cref="Schublade"/>.
    /// </remarks>
    private async Task<ScanAnalysisDto> UnknownAsync(
        MemoryStream buffer, string fileName, string abdruck, PdfContent inhalt, IntakeSource via,
        DocumentArea? bereich, string? titel, CancellationToken ct)
    {

        // Keine Leseregel hat gegriffen - aber der Text liegt vor, und daraus laesst sich die
        // Schublade raten. Abgelegt wird trotzdem unter "Sonstiges": Ein Vorschlag, der die
        // Datei gleich verschiebt, waere keiner mehr.
        var vorschlag = FilingSuggestions.For(inhalt.PlainText);

        var (abzulegen, ablageName) = Abzulegen(buffer, fileName, inhalt);

        var ablage = await documents.UploadAsync(
            abzulegen, ablageName, Schublade(via, vorschlag, bereich),
            // Der Titel, falls der Einliefernde einen besseren weiss als den Dateinamen.
            // Bei einer uebernommenen Mail ist das ihr Betreff; sonst steht hier null, und
            // die Ablage setzt den Dateinamen ein wie eh und je.
            title: titel, documentTypeId: null, documentDate: null,
            contentText: inhalt.PlainText, textSource: inhalt.Source,
            contentHash: abdruck, ct: ct);

        // Gerade für den nicht erkannten Zettel: Der Prüfschritt bestimmt die Art aus der Datei
        // und nicht aus dem Abdruck, also ist genau dieser hier der Beleg, den eine spätere
        // Leseregel noch einmal aufschlägt. Ihn dann lesen zu lassen hieße, für eine Datei zu
        // zahlen, die seit der Einlieferung unverändert daliegt.
        await AufhebenAsync(ablage.DocumentId, ablage.RelativePath, inhalt, ct);

        // Auch der nicht erkannte Zettel trägt seinen Weg. Gerade er: Wer im Posteingang vor
        // etwas steht, das die Erkennung nicht einordnen konnte, will als Erstes wissen,
        // woher es kam.
        var unbekannt = await db.Documents.FirstAsync(d => d.Id == ablage.DocumentId, ct);
        unbekannt.Source = via;
        await db.SaveChangesAsync(ct);

        return new ScanAnalysisDto
        {
            DocumentId = ablage.DocumentId,
            FileName = fileName,
            RelativePath = ablage.RelativePath,
            PageCount = inhalt.PageCount,
            TextNote = inhalt.Note,
            HasTextLayer = inhalt.HasTextLayer,
            SuggestedLabel = vorschlag?.Label,
            SuggestedArea = vorschlag is { } v ? DocumentPathService.FolderFor(v.Area) : null,
            SuggestedType = vorschlag?.TypeName,
            SuggestedHits = vorschlag?.Hits ?? [],
            Steps =
            [
                "Text gelesen (" + inhalt.PageCount + " Seiten)",
                vorschlag is { } gefunden
                    ? "Typ nicht erkannt, Vorschlag: " + gefunden.Label
                    : "Typ nicht erkannt",
            ],
            Fields = [],
            Proofs = [],
            Note = inhalt.HasTextLayer
                ? "Die Art des Dokuments ist nicht erkennbar. Die Datei ist abgelegt; die Werte "
                  + "bitte am Zielobjekt von Hand eintragen."
                : "Aus dieser Datei ist kein Text zu holen — vermutlich ein reiner Scan. Die Datei "
                  + "ist abgelegt; die Werte bitte von Hand eintragen.",
        };
    }

    // ── Übernahme ──────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Übernimmt die bestätigten Werte ins Zielobjekt.
    /// </summary>
    /// <remarks>
    /// Grundlage sind die bei der Analyse gespeicherten Werte, nicht ein zweites Auslesen: was
    /// der Mensch gesehen hat, ist das, was gilt. Korrekturen aus der Maske überschreiben sie
    /// einzeln.
    /// </remarks>
    public async Task<ScanResultDto> ConfirmAsync(
        ConfirmScanRequest request, CancellationToken ct = default)
    {
        var dokument = await db.Documents.FirstOrDefaultAsync(d => d.Id == request.DocumentId, ct)
                       ?? throw new RuleViolationException("Dieses Dokument gibt es nicht.");

        var art = DocumentKindLibrary.All.FirstOrDefault(a => a.Key == dokument.ScanKind)
                  ?? throw new RuleViolationException(
                      "Für dieses Dokument ist kein Typ erkannt worden — es lässt sich nicht übernehmen.");

        var rohwerte = await db.DocumentExtractions
            .Where(x => x.DocumentId == dokument.Id)
            .ToListAsync(ct);

        var werte = Values(art, rohwerte, request.Values);

        // Die Zeilen einer Wiederholgruppe stehen nicht in der Werteliste — sie sind viele
        // gleichnamige Felder. Für sie wird die abgelegte Datei noch einmal gelesen; sie liegt
        // seit der Analyse und ändert sich nicht.
        var gruppen = art.Repeat is null ? [] : await RowsAsync(art, dokument, request.RowValues, ct);

        ScanResultDto ergebnis;

        try
        {
            // Eine Art OHNE Leitwert schreibt nichts in ein Objekt — sie legt ab. Das ist
            // keine Ausnahme für ein bestimmtes Papier, sondern die Regel dahinter: Der
            // Leitwert IST das, was eine Übernahme in den Bestand trägt. Gibt es keinen, gibt
            // es nichts zu tragen, und die Wege darunter würden alle an derselben Stelle
            // scheitern — die für Arbeitsverhältnisse mit der Meldung, das Gesamt-Brutto sei
            // nicht lesbar gewesen. Was irreführend wäre: Auf einer Lohnsteuerbescheinigung
            // steht gar keins.
            ergebnis = art.Fields.All(feld => !feld.Lead)
                ? await FileOnlyAsync(art, dokument, werte, ct)
                : art.Target switch
            {
                DocumentTargetKind.Policy =>
                    await ApplyPolicyAsync(art, dokument, werte, request.Replace, ct),
                DocumentTargetKind.Depot =>
                    await ApplyDepotAsync(art, dokument, werte, gruppen, request.Replace, ct),
                DocumentTargetKind.Employment =>
                    await ApplyEmploymentAsync(art, dokument, werte, request.Replace, ct),
                DocumentTargetKind.Contract =>
                    await ApplyContractAsync(art, dokument, werte, gruppen, request.Replace, ct),
                _ => throw new RuleViolationException("Für diesen Typ gibt es kein Ziel."),
            };
        }
        catch (ReplaceRequiredException halt)
        {
            // Nichts gespeichert, und das ist keine Hoffnung, sondern die Reihenfolge: Geworfen
            // wird vor dem Verknüpfen, vor dem Verschieben der Datei und vor dem einen
            // SaveChanges unten, das damit nie erreicht wird. Was bis hierher in den
            // Zusammenhang geschrieben wurde, verfällt mit ihm.
            return new ScanResultDto
            {
                Saved = false,
                Title = "Hier steht schon etwas",
                Subtitle = halt.Message,
                Effect = [],
                Problem = halt.Message,
                Replaces = halt.Replaces,
            };
        }

        // Die Rolle an der Verknüpfung. Was dieser Beleg verdrängt hat, hat er nach Aussage des
        // Menschen korrigiert — gesetzt wird der Vermerk hier und nicht in den vier Wegen, denn
        // die Frage ist für alle dieselbe, und vier Fassungen davon liefen auseinander.
        if (request is { Replace: true, Corrects: true })
        {
            foreach (var punkt in ergebnis.Replaces)
            {
                if (punkt.DocumentId is { } verdraengt && verdraengt != dokument.Id)
                {
                    await documents.LinkAsync(
                        dokument.Id, LinkTargetType.Document, verdraengt,
                        DocumentLinkRole.Correction, ct);
                }
            }
        }

        foreach (var zeile in rohwerte)
        {
            zeile.Confirmed = true;
        }

        // Eine getippte Zahl, fuer die es keine Lesung gibt, bleibt am Beleg stehen.
        //
        // Ohne diese Schleife lebte sie nur im Zielobjekt. Der Pruefschritt sagte beim
        // naechsten Oeffnen wieder "nicht gelesen", und eine zweite Uebernahme griffe zum
        // Rueckfall -- bei einer Abrechnung auf das Netto. Daneben stuende "wird
        // uebernommen", und uebernommen wuerde etwas anderes, lautlos.
        //
        // Nur wo nichts gelesen wurde. Steht eine Lesung da, ist die Eingabe ein Widerspruch
        // zu ihr, und beide nebeneinander zu behalten ist der Sinn des Abdrucks: Sonst
        // verloere er genau die Zahl, gegen die sich die Eingabe vergleichen laesst. Die
        // Eingabe kommt dann weiter bei jeder Uebernahme aus der Maske mit, wie bisher.
        foreach (var regel in art.Fields)
        {
            if (request.Values?.ContainsKey(regel.Key) != true
                || !werte.TryGetValue(regel.Key, out var eingetragen))
            {
                continue;
            }

            var vorhanden = rohwerte.FirstOrDefault(x => x.FieldKey == regel.Key);

            // Eine Lesung bleibt unberuehrt -- der Grund steht oben.
            if (vorhanden is { ByHand: false })
            {
                continue;
            }

            // Eine zweite Eingabe ersetzt die erste. Ohne diesen Zweig stuende beim naechsten
            // Oeffnen die alte Zahl, waehrend im Ziel laengst die neue steht -- derselbe
            // Widerspruch wie vorher, nur eine Runde spaeter.
            if (vorhanden is not null)
            {
                vorhanden.Value = eingetragen.Text;
                continue;
            }

            db.DocumentExtractions.Add(new DocumentExtraction
            {
                DocumentId = dokument.Id,
                FieldKey = regel.Key,
                Label = regel.Label,

                // Dieselbe Schreibweise wie eine Lesung: Values hat sie mit derselben Regel
                // gelesen. Sonst stuende hier "4800" und dort "4.800,00".
                Value = eingetragen.Text,

                // Keine Seite: Sie stand auf keiner.
                SourcePage = null,
                Confidence = 1,
                Confirmed = true,
                ByHand = true,
                CreatedAt = clock.Now,
            });
        }

        // Übernommen ist mehr als weggeräumt: wartet der Beleg noch im Scaneingang, ist er damit
        // erledigt. Ihn dort stehen zu lassen hieße, nach der Bestätigung weiter „wartet auf
        // Zuordnung“ zu behaupten — über einen Beleg, dessen Werte schon im Vertrag stehen.
        var eingang = await db.ScanInbox
            .FirstOrDefaultAsync(x => x.DocumentId == dokument.Id && x.FiledAt == null, ct);

        if (eingang is not null)
        {
            eingang.FiledAt = clock.Now;
        }

        await db.SaveChangesAsync(ct);
        return ergebnis;
    }

    /// <summary>
    /// Trägt den erreichten Wert samt Stichtag in den Vertrag ein.
    /// </summary>
    /// <remarks>
    /// Wert <em>und</em> Stichtag, nie nur der Wert: ein Jahresstand ohne Datum sähe im Vermögen
    /// aus wie ein Tageskurs. Gemeldet wird die Veränderung gegenüber dem bisherigen Stand — die
    /// Zahl allein sagt niemandem, ob der Vertrag gewachsen ist.
    /// </remarks>
    private async Task<ScanResultDto> ApplyPolicyAsync(
        DocumentKind art, Document dokument, Dictionary<string, ScanValue> werte,
        bool ersetzen, CancellationToken ct)
    {
        var nummer = werte.GetValueOrDefault(art.TargetNumberField)?.Text;
        var vertrag = await FindPolicyAsync(nummer, ct)
                      ?? throw new RuleViolationException(
                          nummer is { Length: > 0 }
                              ? $"Zur {Label(art, art.TargetNumberField)} {nummer} gibt es keinen Vertrag."
                              : $"Das Dokument nennt keine {Label(art, art.TargetNumberField)}.");

        var leitfeld = art.Fields.First(f => f.Lead);

        // Vor dem Schreiben, nicht danach: ein Bericht auf einem Absicherungsvertrag bliebe als
        // Zeile stehen, während der erreichte Wert leer bleibt.
        if (leitfeld.Kind == DocumentValueKind.Money && !vertrag.IsCapitalForming)
        {
            throw new RuleViolationException(CarriesNoValue(vertrag));
        }

        var wert = werte.GetValueOrDefault(leitfeld.Key)?.Number
                   ?? throw new RuleViolationException(
                       $"Ohne {leitfeld.Label} lässt sich nichts übernehmen.");

        var stichtag = werte.GetValueOrDefault(art.AsOfField)?.Date
                       ?? throw new RuleViolationException(
                           "Ohne Stichtag wird der Wert nicht übernommen — ein Jahresstand ohne "
                           + "Datum sieht aus wie ein Tageskurs.");

        var vorher = vertrag.CurrentValue;
        var vorherStichtag = vertrag.ValuationDate;

        // Vor dem Schreiben gefragt. Bis hierher hat diese Übernahme den Stand zum selben
        // Stichtag stumm überschrieben: Der Bericht wurde ersetzt, die Meldung sagte „abgelegt“,
        // und was dort gestanden hatte, erfuhr niemand.
        var verdraengt = new List<ScanReplacement>();

        if (await db.PolicyReports.AsNoTracking()
                .FirstOrDefaultAsync(r => r.PolicyId == vertrag.Id && r.AsOf == stichtag, ct)
            is { } bisher)
        {
            verdraengt.Add(new ScanReplacement
            {
                Label = $"Stand zum {GermanFormat.Date(stichtag)}",
                Current = [new() { Money = bisher.Value }],
                DocumentId = bisher.DocumentId,
                DocumentTitle = await BelegtitelAsync(bisher.DocumentId, ct),
            });

            if (!ersetzen)
            {
                throw new ReplaceRequiredException(
                    $"Zum {GermanFormat.Date(stichtag)} steht bei {vertrag.Provider} schon ein "
                    + "Stand.", verdraengt);
            }
        }

        // Der Stand geht in die Berichtsreihe, und der Vertrag bekommt seinen Kopfwert von dort:
        // er ist immer der des neuesten Berichts. Die Bestandteile hängen am Bericht, nicht am
        // Vertrag — sonst zeigte er nach dem Entfernen eines Berichts weiter dessen Aufteilung.
        // Ein zweiter Bericht zum selben Stichtag aktualisiert, statt zu verdoppeln.
        await PolicyService.RecordReportAsync(
            db, clock, vertrag.Id, stichtag, wert, art.Label, ct,
            werte.GetValueOrDefault("rueckkauf")?.Number,
            werte.GetValueOrDefault("ansammlung")?.Number,
            dokument.Id);

        // Das Ablaufdatum steht im Bericht; im Vertrag fehlt es oft. Ergänzt, nie überschrieben:
        // was der Nutzer gepflegt hat, weiß er besser als ein Leseergebnis.
        if (werte.GetValueOrDefault("ablauf")?.Date is { } ablauf)
        {
            vertrag.MaturesOn ??= ablauf;
        }

        await documents.LinkAsync(dokument.Id, LinkTargetType.Policy, vertrag.Id, ct);

        // Und die Datei hinterher. Eine Einlieferung ohne erkanntes Objekt legt sie unter
        // „Unbekannt“ ab; bliebe sie dort, behauptete der Ordner nach der Übernahme etwas, das
        // nicht mehr stimmt — und wer im Dateimanager beim Vertrag sucht, fände den Beleg nicht.
        // Denselben Nachlauf hat das Zuordnen im Scaneingang; er fehlte nur auf diesem Weg.
        //
        // Der Name ist der, aus dem die Ablage den Ordner bildet. Ein anderer legte denselben
        // Beleg je nach Weg in zwei verschiedene Ordner.
        await documents.RefileAsync(dokument.Id, dokument.Area, vertrag.Provider, ct);

        return new ScanResultDto
        {
            Saved = true,
            Title = art.Label + " abgelegt",
            Subtitle = $"bei {vertrag.Provider} · {GermanFormat.Date(stichtag)}",
            LeadLabel = leitfeld.Label,
            LeadNumber = wert,
            LeadIsMoney = true,
            Effect = Effect(wert, vorher, vorherStichtag, stichtag, vertrag.ValuationDate),
            Rule = $"Absender „{vertrag.Provider}“ + „{art.Label.Split(' ')[0]}“ → künftig automatisch hierher",
            TargetLink = art.TargetLink,
            TargetHref = $"/police/{vertrag.Id}",
            Replaces = verdraengt,
        };
    }

    /// <summary>
    /// Was ein bestätigter Stromvertrag am Vertrag ändert.
    /// </summary>
    /// <remarks>
    /// <para><b>Die Zahlen gehen in die Kennzahlen, nicht in die Felder.</b> Ein Vertrag trägt
    /// Anbieter, Nummer, Abschlag und Kündigungsfrist — für Grundpreis und Arbeitspreis hat
    /// er keine Spalte, und das soll so bleiben: Beim nächsten Schreiben desselben Versorgers
    /// stehen dort andere Zahlen, und die alten müssen lesbar bleiben.</para>
    /// <para><b>Ein Stichtag für alle.</b> Er ist der Lieferbeginn, ersatzweise das Datum des
    /// Schreibens. Jede Kennzahl desselben Schreibens gilt ab demselben Tag — sie stehen auf
    /// einem Blatt.</para>
    /// <para><b>Der Arbeitspreis wird in Euro abgelegt</b>, auch wo das Papier Cent ausweist.
    /// Die Umrechnung ist ein Faktor hundert und nichts Erfundenes; sie macht aus zwei
    /// Schreibweisen derselben Größe eine, und ohne sie verglichen sich zwei Verträge still
    /// falsch. <b>Der Grundpreis dagegen bleibt, wie er dasteht</b> — ein Jahresgrundpreis
    /// durch zwölf wäre eine Zahl, die auf keinem Papier steht und sich nicht glatt teilt.
    /// Welche Einheit gilt, sagt die Kennzahl selbst.</para>
    /// <para><b>Am Vertrag selbst wird nur ergänzt, nie überschrieben.</b> Was dort steht, hat
    /// ein Mensch gepflegt; ein Leseergebnis weiß es nicht besser. Die neue Vertragsnummer
    /// nach einem Umzug trägt deshalb niemand automatisch nach — sie steht als Kennzahl da
    /// und fällt auf.</para>
    /// </remarks>
    private async Task<ScanResultDto> ApplyContractAsync(
        DocumentKind art, Document dokument, Dictionary<string, ScanValue> werte,
        IReadOnlyList<ReadRow> gruppen, bool ersetzen, CancellationToken ct)
    {
        var nummer = werte.GetValueOrDefault(art.TargetNumberField)?.Text;

        var vertrag = await FindContractAsync(nummer, dokument.ContentText, ct);

        if (vertrag is null)
        {
            throw new RuleViolationException(
                nummer is { Length: > 0 }
                    ? $"Zur Nummer {nummer} und zum Absender dieses Schreibens gibt es keinen "
                      + "eindeutigen Vertrag. Trage ihn unter „Wohnen“ ein oder setze die Nummer "
                      + "an den vorhandenen."
                    : "Dieses Schreiben lässt sich keinem Vertrag zuordnen.");
        }

        // Der Tag, ab dem alles auf diesem Blatt gilt.
        var ab = werte.GetValueOrDefault(art.AsOfField)?.Date
                 ?? dokument.DocumentDate
                 ?? DateOnly.FromDateTime(clock.Now);

        var geschrieben = 0;

        // Was an einem schon belegten Gültigkeitstag stünde. Gesammelt wird in jedem Fall — beim
        // Ersetzen, damit der Vermerk weiß, welchen Beleg dieser hier verdrängt hat.
        var verdraengt = new List<ScanReplacement>();

        // Der Wirkungssatz entsteht beim Schreiben und nicht danach: Es soll genau das
        // dastehen, was auch abgelegt wurde — nicht das, was abgelegt worden wäre.
        var wirkung = new List<ScanEffectPart>();

        async Task Kennzahl(
            string key, string label, ContractFactKind kind,
            decimal? zahl = null, string? text = null, DateOnly? datum = null, string? einheit = null)
        {
            // Hier und nicht neben der Leseregel: Welche Kennzahlen ein Schreiben trägt, steht
            // verteilt über hundertfünfzig Zeilen weiter unten. Eine zweite Liste davon liefe
            // auseinander, sobald eine Kennzahl dazukommt — diese Prüfung sieht genau den
            // Schlüssel, der gleich geschrieben wird.
            if (await db.ContractFacts.AsNoTracking().FirstOrDefaultAsync(
                    f => f.ContractId == vertrag.Id && f.Key == key && f.ValidFrom == ab, ct)
                is { } bisher)
            {
                verdraengt.Add(new ScanReplacement
                {
                    Label = label,
                    Current = Kennzahlteile(bisher),
                    DocumentId = bisher.DocumentId,
                    DocumentTitle = await BelegtitelAsync(bisher.DocumentId, ct),
                });

                if (!ersetzen)
                {
                    // Nicht schreiben und trotzdem weiterlaufen: Der Mensch soll alle besetzten
                    // Punkte auf einmal sehen und nicht einen je Durchgang.
                    return;
                }
            }

            if (!await PropertyService.RecordFactAsync(
                    db, clock, vertrag.Id, key, label, kind, ab, ct,
                    number: zahl, text: text, date: datum, unit: einheit,
                    documentId: dokument.Id))
            {
                return;
            }

            geschrieben++;

            if (wirkung.Count > 0)
            {
                wirkung.Add(new ScanEffectPart { Text = "·" });
            }

            wirkung.Add(new ScanEffectPart { Text = label });

            // Die Einheit ohne ihr Währungszeichen: Das setzt die Oberfläche an den Betrag,
            // und zweimal € in einer Zeile wäre eines zu viel.
            var dahinter = einheit?.Replace("€", string.Empty, StringComparison.Ordinal);

            switch (kind)
            {
                case ContractFactKind.Money:
                    wirkung.Add(new ScanEffectPart { Money = zahl });
                    break;

                case ContractFactKind.UnitPrice:
                    wirkung.Add(new ScanEffectPart { Price = zahl });
                    break;

                case ContractFactKind.Quantity:
                    wirkung.Add(new ScanEffectPart { Quantity = zahl });
                    break;

                default:
                    wirkung.Add(new ScanEffectPart
                    {
                        Text = text ?? (datum is { } tag ? GermanFormat.Date(tag) : null),
                    });

                    break;
            }

            if (dahinter is { Length: > 0 })
            {
                wirkung.Add(new ScanEffectPart { Text = dahinter });
            }
        }

        // Der Grundpreis in der Einheit, in der er dasteht.
        if (werte.GetValueOrDefault("grundpreis_monat")?.Number is { } jeMonat)
        {
            await Kennzahl("grundpreis", "Grundpreis", ContractFactKind.Money,
                zahl: jeMonat, einheit: "€/Monat");
        }
        else if (werte.GetValueOrDefault("grundpreis_jahr")?.Number is { } jeJahr)
        {
            await Kennzahl("grundpreis", "Grundpreis", ContractFactKind.Money,
                zahl: jeJahr, einheit: "€/Jahr");
        }

        // Der Arbeitspreis immer in Euro je Kilowattstunde.
        var arbeitspreis = werte.GetValueOrDefault("arbeitspreis_euro")?.Number
                           ?? werte.GetValueOrDefault("arbeitspreis_cent")?.Number / 100m;

        // Ein Wärmestromvertrag rechnet Tag und Nacht verschieden ab. Beide Preise gehören an
        // den Vertrag, und zwar unter <b>demselben</b> Schlüssel wie beim Eintarifvertrag —
        // sonst verglichen sich zwei Verträge nicht mehr. Was sich ändert, ist die
        // Beschriftung: „Arbeitspreis“ allein wäre neben einem Niedertarif eine Halbwahrheit.
        var niedertarif = werte.GetValueOrDefault("arbeitspreis_nt_cent")?.Number / 100m;

        if (arbeitspreis is { } preis)
        {
            await Kennzahl("arbeitspreis",
                niedertarif is null ? "Arbeitspreis" : "Arbeitspreis Hochtarif",
                ContractFactKind.UnitPrice, zahl: preis, einheit: "€/kWh");
        }

        if (niedertarif is { } nacht)
        {
            await Kennzahl("arbeitspreis_nt", "Arbeitspreis Niedertarif",
                ContractFactKind.UnitPrice, zahl: nacht, einheit: "€/kWh");
        }

        if (werte.GetValueOrDefault("abschlag")?.Number is { } abschlag)
        {
            await Kennzahl("abschlag", "Abschlag", ContractFactKind.Money,
                zahl: abschlag, einheit: "€/Monat");
        }

        if (werte.GetValueOrDefault("tarif")?.Text is { Length: > 0 } tarif)
        {
            await Kennzahl("tarif", "Tarif", ContractFactKind.Text, text: tarif);
        }

        // Bis wann der Preis zugesagt ist. Für die Frage, ob sich ein Wechsel lohnt, ist das
        // der zweite Termin neben dem Kündigungstermin — und der einzige, der sagt, ab wann
        // der Preis überhaupt steigen darf.
        if (werte.GetValueOrDefault("preisgarantie_bis")?.Date is { } garantie)
        {
            await Kennzahl("preisgarantie_bis", "Preisgarantie bis", ContractFactKind.Date,
                datum: garantie);
        }

        // Was eine Rechnung mitbringt und ein Vertragsschreiben nicht: die Menge, die in
        // diesem Zeitraum durch den Zähler ging.
        if (Consumption(werte, gruppen) is { } verbrauch)
        {
            await Kennzahl("verbrauch", "Verbrauch", ContractFactKind.Quantity,
                zahl: verbrauch, einheit: "kWh");
        }

        if (werte.GetValueOrDefault("zaehlernummer")?.Text is { Length: > 0 } zaehler)
        {
            await Kennzahl("zaehlernummer", "Zählernummer", ContractFactKind.Text, text: zaehler);
        }

        if (nummer is { Length: > 0 })
        {
            await Kennzahl("vertragskonto", "Vertragskonto", ContractFactKind.Text, text: nummer);
        }

        // Was am Vertrag leer ist, wird ergänzt — und nur das.
        //
        // Am Lieferbeginn und nicht am Stichtag der Art: Eine Rechnung trägt als Stichtag den
        // Anfang ihres Abrechnungszeitraums, und der ist nicht der Tag, an dem der Vertrag
        // begann — eine Jahresabrechnung für 2025 setzte den Beginn sonst auf den 1. Januar
        // 2025, Jahr für Jahr aufs Neue, und keine dieser Behauptungen stünde auf dem Papier.
        if (werte.GetValueOrDefault("lieferbeginn")?.Date is { } beginn)
        {
            vertrag.StartsOn ??= beginn;
        }

        if (werte.GetValueOrDefault("kuendbar_zum")?.Date is { } kuendbar)
        {
            vertrag.NoticeToDate ??= kuendbar;
        }

        if (!ersetzen && verdraengt.Count > 0)
        {
            throw new ReplaceRequiredException(
                verdraengt.Count == 1
                    ? $"Bei {vertrag.Provider} steht zum {GermanFormat.Date(ab)} schon eine "
                      + "dieser Angaben."
                    : $"Bei {vertrag.Provider} stehen zum {GermanFormat.Date(ab)} schon "
                      + $"{verdraengt.Count} dieser Angaben.",
                verdraengt);
        }

        await documents.LinkAsync(dokument.Id, LinkTargetType.Contract, vertrag.Id, ct);
        await documents.RefileAsync(dokument.Id, dokument.Area, vertrag.Provider, ct);

        return new ScanResultDto
        {
            Saved = true,
            Title = art.Label + " abgelegt",
            Subtitle = $"bei {vertrag.Provider} · ab {GermanFormat.Date(ab)}",
            LeadLabel = geschrieben == 1 ? "Kennzahl" : "Kennzahlen",
            LeadNumber = geschrieben,
            LeadIsMoney = false,
            Effect = wirkung,
            Rule = $"Absender „{vertrag.Provider}“ + „Stromvertrag“ → künftig automatisch hierher",
            TargetLink = art.TargetLink,
            TargetHref = $"/vertraege/{vertrag.Id}",
            Replaces = verdraengt,
        };
    }

    /// <summary>
    /// Der abgerechnete Verbrauch — die Summe der Mengen, aber nur wenn die Rechnung aufgeht.
    /// </summary>
    /// <remarks>
    /// <para>Eine Stromrechnung nennt ihn nirgends als eine Zahl. Sie führt ein bis vier
    /// Preiszeilen — Hoch- und Niedertarif getrennt, bei einer Preisänderung mitten im Jahr
    /// jeder Abschnitt noch einmal —, und erst deren Mengen zusammen sind der Verbrauch des
    /// Zeitraums.</para>
    /// <para><b>Die Probe ist die Bedingung und nicht die Verzierung.</b> Gegen eine fehlende
    /// Zeile hilft die Mengensumme nicht: Sie ist dann einfach zu klein, und nichts an ihr
    /// zeigt es. Die Beträge derselben Zeilen müssen aber den ausgewiesenen Abrechnungsbetrag
    /// netto ergeben — dafür hat das Papier seine eigene Zahl. Geht sie auf, sind alle Zeilen
    /// da; geht sie nicht auf, wird nichts geschrieben.</para>
    /// <para>Die Prüfung auf ungelesene Beträge davor ist kein Beiwerk: Ohne sie liefe die
    /// Summe über einen Wert, den niemand gelesen hat. Was sie <em>nicht</em> ist, zeigt die
    /// Eichung — rechnete man eine solche Zeile als null, fiele die Summe ohnehin daneben und
    /// die Probe griffe. Sie steht hier, damit die Summe gar nicht erst entsteht.</para>
    /// </remarks>
    private static decimal? Consumption(
        Dictionary<string, ScanValue> werte, IReadOnlyList<ReadRow> zeilen)
    {
        if (zeilen.Count == 0 || werte.GetValueOrDefault("betrag_netto")?.Number is not { } netto)
        {
            return null;
        }

        var betraege = zeilen.Select(z => z["betrag"]?.Number).ToList();

        if (betraege.Any(b => b is null)
            || Math.Abs(decimal.Round(betraege.Sum(b => b!.Value), 2) - netto) > 0.01m)
        {
            return null;
        }

        var mengen = zeilen.Select(z => z["menge"]?.Number).Where(m => m is not null).ToList();

        return mengen.Count == 0 ? null : mengen.Sum(m => m!.Value);
    }

    /// <summary>
    /// Was eine bestätigte Gehaltsabrechnung am Arbeitsverhältnis ändert.
    /// </summary>
    /// <remarks>
    /// <para><b>Eine Zeile in der Lohnabrechnungstabelle, nicht die Kopfwerte.</b> Die erste
    /// Fassung schrieb Brutto und Netto nach <c>Employments</c> — und lag damit doppelt
    /// daneben. Erstens führt <c>Payslips</c> längst eine Zeile je Monat, mit Brutto, Netto
    /// und Auszahlungsbetrag; genau dort sucht sie jemand, der eine Abrechnung übernommen
    /// hat. Zweitens trägt <c>GrossMonthly</c> das <em>Grundgehalt</em> aus der
    /// GEHALT-Zeile, nicht das Gesamt-Brutto mit Sachbezügen — es zu überschreiben machte aus
    /// einer gepflegten Angabe eine andere Größe mit demselben Namen.</para>
    /// <para><b>Der Monat ist der Schlüssel.</b> Zwei Belege desselben Monats sind eine
    /// Dublette, und das weist <see cref="EmploymentService.CreatePayslipAsync"/> auch ab.
    /// Ohne lesbaren Monat lässt sich keine Zeile anlegen: Sie hinge an keinem Zeitpunkt, und
    /// die Jahressumme zählte sie irgendwo mit.</para>
    /// <para><b>Nur was dasteht.</b> Netto und Auszahlungsbetrag dürfen fehlen — die
    /// Tabelle lässt das Netto leer und schätzt die Auszahlung daraus. Das Brutto ist
    /// Bedingung; ohne es gibt es nichts zu erfassen.</para>
    /// <para>Der Beleg hängt sich an die Stelle und wandert in den Gehaltsordner. Verknüpft
    /// und abgelegt wird <b>vor</b> dem Schreiben: Ein abgewiesener Vorgang darf nichts halb
    /// erledigt zurücklassen.</para>
    /// </remarks>
    private async Task<ScanResultDto> ApplyEmploymentAsync(
        DocumentKind art, Document dokument, Dictionary<string, ScanValue> werte,
        bool ersetzen, CancellationToken ct)
    {
        var stelle = await db.Employments.FirstOrDefaultAsync(e => e.IsActive, ct)
                     ?? throw new RuleViolationException(
                         "Es ist kein laufendes Arbeitsverhältnis erfasst. Die Abrechnung "
                         + "gehört zu einer Stelle, und die trägt jemand unter „Arbeit“ ein.");

        var brutto = werte.GetValueOrDefault("brutto")?.Number
                     ?? throw new RuleViolationException(
                         "Auf diesem Beleg hat die Texterkennung das Gesamt-Brutto nicht "
                         + "hergeben können — ohne das lässt sich keine Abrechnung erfassen.");

        var monat = werte.GetValueOrDefault("monat")?.Date
                    ?? throw new RuleViolationException(
                        "Der abgerechnete Monat steht auf diesem Beleg nicht lesbar da. Ohne "
                        + "ihn hinge die Abrechnung an keinem Zeitpunkt.");

        var netto = werte.GetValueOrDefault("netto")?.Number;
        var auszahlung = werte.GetValueOrDefault("auszahlung")?.Number;

        // Bis hierher endete dieser Weg an einer Ablehnung mit dem Rat, erst die vorhandene zu
        // löschen. Damit entschied die Reihenfolge: Lagen zwei Belege zu einem Monat vor — eine
        // Abrechnung und ihre Nachberechnung —, galt der, der zuerst drankam, und das Verhältnis
        // der beiden ließ sich nirgends hinschreiben.
        var verdraengt = new List<ScanReplacement>();
        int? bisherigeZahlung = null;

        var schon = await db.Payslips
            .FirstOrDefaultAsync(p => p.EmploymentId == stelle.Id && p.Month == monat, ct);

        if (schon is not null)
        {
            verdraengt.Add(new ScanReplacement
            {
                Label = $"Abrechnung für {GermanFormat.MonthYear(monat)}",
                Current = schon.Net is { } netto_bisher
                    ?
                    [
                        new() { Text = "Brutto" }, new() { Money = schon.Gross },
                        new() { Text = "· Netto" }, new() { Money = netto_bisher },
                    ]
                    : [new() { Text = "Brutto" }, new() { Money = schon.Gross }],
                DocumentId = schon.DocumentId,
                DocumentTitle = await BelegtitelAsync(schon.DocumentId, ct),
            });

            if (!ersetzen)
            {
                throw new ReplaceRequiredException(
                    $"Für {GermanFormat.MonthYear(monat)} ist bei {stelle.Employer} schon eine "
                    + "Abrechnung erfasst.", verdraengt);
            }

            // Entfernt und neu angelegt statt Feld für Feld überschrieben: So bleibt genau
            // eine Zeile je Monat, und zwar die des Belegs, der gilt.
            //
            // Die zugeordnete Zahlung wandert mit. Sie hängt an der Abrechnung und nicht
            // umgekehrt, es bleibt also nichts hängen — aber eine Nachberechnung macht die
            // Überweisung, die stattgefunden hat, nicht ungeschehen. Ohne diese Zeile stünde
            // der Monat hinterher als unbezahlt da, obwohl das Geld geflossen ist, und die
            // Zuordnung hätte jemand von Hand gesetzt.
            bisherigeZahlung = schon.TransactionId;

            db.Payslips.Remove(schon);
        }

        // Verknüpfen und ablegen zuerst, schreiben danach. In der ersten Fassung stand das
        // Speichern davor — und als die Verknüpfung scheiterte, war der Bestand trotzdem
        // geändert.
        await documents.LinkAsync(dokument.Id, LinkTargetType.Employer, stelle.Id, ct);

        // Der Bereich des Belegs kommt aus der ERKANNTEN Art, nicht aus dem, was beim
        // Einliefern gespeichert wurde: Ein Beleg, der vor dieser Leseregel hereinkam, liegt
        // unter „Sonstiges“, und die Nachschau soll ihn mitnehmen. Mit dem gespeicherten
        // Bereich bewegte sich nichts — genau so blieb die erste übernommene Abrechnung
        // liegen, wo sie lag.
        dokument.Area = art.Area;
        await documents.RefileAsync(dokument.Id, art.Area, stelle.Employer, ct);

        var zeile = new Payslip
        {
            EmploymentId = stelle.Id,
            DocumentId = dokument.Id,
            Month = monat,
            Gross = brutto,
            Net = netto,

            // Dieselbe Regel wie beim Erfassen von Hand: Fehlt die Auszahlung, gilt das Netto,
            // und fehlt auch das, wird aus dem Brutto geschätzt. Erfunden wird dabei nichts —
            // die Schätzung ist als solche gekennzeichnet.
            Payout = auszahlung ?? netto ?? EmploymentService.Estimate(brutto),

            // Beim Ersetzen die Zuordnung der verdrängten Abrechnung. Steht sie, rührt die
            // Automatik unten nichts an — was zugeordnet war, bleibt zugeordnet.
            TransactionId = bisherigeZahlung,
        };

        db.Payslips.Add(zeile);
        await db.SaveChangesAsync(ct);

        // Und gleich die Gutschrift dazu, wo sie eindeutig ist: Betrag auf den Cent, Name des
        // Arbeitgebers in der Buchung, und genau eine solche. Dieselbe Regel wie am Knopf
        // „Zahlung zuordnen“ — nicht eine zweite Fassung davon, denn zwei Regeln für
        // dieselbe Frage laufen auseinander. Was nicht eindeutig ist, bleibt offen und wartet
        // auf den Kandidatenschirm.
        var bezahlt = await new EmploymentService(db, clock).AutoAssignPaymentAsync(zeile.Id, ct);

        return new ScanResultDto
        {
            Saved = true,
            Title = art.Label + " erfasst",
            Subtitle = $"{GermanFormat.MonthYear(monat)} · {stelle.Employer}",
            LeadLabel = "Gesamt-Brutto im Monat",
            LeadNumber = brutto,
            LeadIsMoney = true,
            Effect = Wirkung(brutto, netto, auszahlung,
                werte.GetValueOrDefault("sonderzahlung")?.Number, bezahlt),
            Rule = $"Absender „{stelle.Employer}“ + „Gehaltsabrechnung“ → künftig automatisch hierher",
            TargetLink = art.TargetLink,
            TargetHref = "/arbeit",
            Replaces = verdraengt,
        };
    }

    /// <summary>
    /// Ablegen und verknüpfen — ohne etwas in den Bestand zu schreiben.
    /// </summary>
    /// <remarks>
    /// <para><b>Was dieser Weg leistet.</b> Er setzt die Art, den Bereich, den Ablageordner
    /// und den Dateinamen und hängt den Beleg an das Objekt, von dem er kommt. Was er nicht
    /// tut: eine Zahl in eine Tabelle schreiben, denn es gibt keine. Genau deshalb ist er ein
    /// eigener Weg und kein Sonderfall im Weg der Gehaltsabrechnung — der verlangt ein
    /// Gesamt-Brutto und sähe auf diesem Papier keines.</para>
    /// <para><b>Und er verspricht nicht mehr, als er tut.</b> Die Meldung hinterher heißt
    /// „abgelegt“ und nicht „erfasst“, und sie nennt keinen Leitwert. Ein Knopf, der
    /// „übernommen“ meldet, während im Bestand nichts steht, wäre genau der Knopf, den
    /// diese Anwendung an anderer Stelle schon einmal abgeschafft hat.</para>
    /// </remarks>
    private async Task<ScanResultDto> FileOnlyAsync(
        DocumentKind art, Document dokument, Dictionary<string, ScanValue> werte,
        CancellationToken ct)
    {
        if (art.Target != DocumentTargetKind.Employment)
        {
            // Erreichbar erst, wenn jemand eine zweite Art ohne Leitwert anlegt — und dann
            // soll sie hier scheitern und nicht still nichts tun.
            throw new RuleViolationException(
                $"Für {art.Label} ist kein Ablageweg gebaut.");
        }

        var stelle = await db.Employments.FirstOrDefaultAsync(e => e.IsActive, ct)
                     ?? throw new RuleViolationException(
                         "Es ist kein laufendes Arbeitsverhältnis erfasst. Die Bescheinigung "
                         + "gehört zu einer Stelle, und die trägt jemand unter „Arbeit“ ein.");

        // Verknüpfen und ablegen in derselben Reihenfolge wie überall hier: erst die
        // Verknüpfung, dann die Datei.
        await documents.LinkAsync(dokument.Id, LinkTargetType.Employer, stelle.Id, ct);

        // Der Bereich kommt aus der ERKANNTEN Art und nicht aus dem, was beim Einliefern
        // gespeichert wurde: Die Bescheinigungen, die vor dieser Leseregel hereinkamen,
        // liegen unter ihrem damaligen Bereich, und die Nachschau soll sie mitnehmen.
        dokument.Area = art.Area;
        await documents.RefileAsync(dokument.Id, art.Area, stelle.Employer, ct);
        await db.SaveChangesAsync(ct);

        var jahr = werte.GetValueOrDefault(art.AsOfField)?.Date;

        return new ScanResultDto
        {
            Saved = true,
            Title = art.Label + " abgelegt",
            Subtitle = jahr is { } j
                ? $"{j.Year} · {stelle.Employer}"
                : stelle.Employer,

            // Was geschehen ist, und nichts darüber hinaus. Kein Betrag, weil keiner gelesen
            // wurde, und kein Leitwert, weil die Art keinen führt.
            Effect =
            [
                new() { Text = "Bei den Steuerunterlagen abgelegt und mit der Stelle verknüpft" },
            ],
            TargetLink = art.TargetLink,
            TargetHref = "/arbeit",
        };
    }

    /// <summary>
    /// Was die Abrechnung in die Tabelle trägt.
    /// </summary>
    /// <remarks>
    /// <para>In Teilen und nicht als fertiger Satz: Die Beträge gehen einzeln hinaus, damit
    /// „Beträge verbergen“ sie auch hier verdeckt.</para>
    /// <para><b>Der sonstige Bezug steht dabei, wo es einen gibt.</b> Er erklärt, warum ein
    /// Monatsbrutto gegenüber den übrigen Monaten springt — und er steht als solcher im
    /// Papier, gekennzeichnet mit „S“ statt „L“. Ohne diesen Hinweis sähe eine Sonderzahlung aus
    /// wie eine Gehaltserhöhung.</para>
    /// </remarks>
    private static List<ScanEffectPart> Wirkung(
        decimal brutto, decimal? netto, decimal? auszahlung, decimal? sonderzahlung,
        bool bezahlt)
    {
        List<ScanEffectPart> satz = [new() { Text = "Brutto" }, new() { Money = brutto }];

        if (netto is { } n)
        {
            satz.Add(new() { Text = "· Netto" });
            satz.Add(new() { Money = n });
        }

        if (auszahlung is { } a)
        {
            satz.Add(new() { Text = "· Auszahlung" });
            satz.Add(new() { Money = a });
        }

        if (sonderzahlung is { } s)
        {
            satz.Add(new() { Text = "· darin ein sonstiger Bezug von" });
            satz.Add(new() { Money = s });
        }

        // Nur die gute Nachricht. „Zahlung nicht gefunden“ stünde unter jeder Abrechnung,
        // die vor ihrer Gutschrift hereinkommt — und das ist der Normalfall, kein Mangel.
        if (bezahlt)
        {
            satz.Add(new() { Text = "· Gutschrift zugeordnet" });
        }

        return satz;
    }

    /// <summary>
    /// Die Wiederholgruppe für den Prüfschritt.
    /// </summary>
    /// <remarks>
    /// Die Summe kommt aus den Zeilen und nicht aus dem Kopf: sie ist die Aussage, die geprüft
    /// wird. Ob sie zum ausgewiesenen Gesamtwert passt, steht daneben.
    /// </remarks>
    private static ScanRepeatDto? Repeat(
        DocumentKind art, ExtractionResult gelesen, IReadOnlyList<ReadValue> werte)
    {
        if (art.Repeat is not { } gruppe || gelesen.Rows.Count == 0)
        {
            return null;
        }

        var zeilen = gelesen.Rows
            .Select(z => new ScanRowDto
            {
                Name = z[gruppe.NameField]?.Raw ?? z["isin"]?.Raw ?? "Position",
                Meta = RowMeta(z),
                Value = z[gruppe.ValueField]?.Number,
                ByHand = z[gruppe.ValueField]?.ByHand == true,
            })
            .ToList();

        var summe = decimal.Round(zeilen.Sum(z => z.Value ?? 0m), 2);

        var ausgewiesen = gruppe.TotalField is { } schluessel
            ? werte.FirstOrDefault(w => w.Rule.Key == schluessel)?.Number
            : null;

        // Dieselbe Toleranz wie die Rechenprobe. Vorher stand hier ein fester Cent: bei sechs
        // Fonds gehen zwei Cent Rundung des Absenders auf das Papier, und dann sagte die Liste
        // „weicht ab“, während die Probe darunter „entspricht“ meldete — zwei Sätze über
        // dieselbe Summe, und einer davon falsch.
        var passt = ausgewiesen is not { } gesamt
                    || Math.Abs(gesamt - summe) <= gruppe.TotalTolerance;

        return new ScanRepeatDto
        {
            Title = gruppe.Title,
            Rows = zeilen,
            Total = summe,
            Matches = passt,
            Note = ausgewiesen is null
                ? "Das Dokument weist keinen Gesamtwert aus — geprüft ist jede Zeile für sich."
                : passt
                    ? "Die Summe entspricht dem ausgewiesenen Gesamtwert."
                    : "Die Summe weicht vom ausgewiesenen Gesamtwert ab — bitte prüfen.",
        };
    }

    /// <summary>Eine Zeile in Worten.</summary>
    private static string RowMeta(ReadRow zeile)
    {
        var teile = new List<string>();

        if (zeile["nominale"]?.Number is { } menge)
        {
            teile.Add($"{GermanFormat.Quantity(menge)} Stück");
        }

        if (zeile["kurs"]?.Number is { } kurs)
        {
            teile.Add("zu " + GermanFormat.Price(kurs));
        }

        if (zeile["isin"]?.Raw is { Length: > 0 } isin)
        {
            teile.Add(isin);
        }

        return string.Join(" · ", teile);
    }

    /// <summary>
    /// Der Text der abgelegten Datei — gelesen, wenn es sein muss, sonst aufgehoben.
    /// </summary>
    /// <remarks>
    /// <para>Die Texterkennung startet je Seite ein eigenes Programm. Gemessen an einer
    /// Vertragszusammenfassung aus der echten Ablage: achtzehn Seiten, rund vier Minuten — und
    /// das bei <em>jedem</em> Öffnen des Prüfschritts, bei jeder Berichtigung einer Zeile und
    /// bei jeder Übernahme mit Aufstellung. Wer in dieser Zeit neu lädt, wirft den fertigen
    /// Lauf weg und fängt von vorn an; auf dem Schirm standen vier Minuten lang graue
    /// Platzhalter und kein Wort dazu.</para>
    /// <para><b>Gelesen wird hier im Regelfall gar nicht mehr.</b> Die Einlieferung liest die
    /// Datei ohnehin, um die Art zu bestimmen, und hebt den Text im selben Zug auf — auch der
    /// <em>erste</em> Prüfschritt findet ihn also vor. Was bleibt, ist dieser Weg für alles, was
    /// vor dem Zwischenspeicher abgelegt wurde, für die ausgetauschte Datei und für den
    /// ausdrücklichen Wunsch, noch einmal einzulesen.</para>
    /// <para><b>Aufgehoben wird der Text, nicht das Gelesene.</b> Die Leseregeln laufen auch
    /// beim zweiten Mal vollständig darüber — eine verbesserte Regel wirkt also sofort, ohne
    /// dass jemand etwas leeren muss. Das ist der Grund, warum hier nicht das Ergebnis steht:
    /// zwei Wahrheiten über denselben Beleg wären genau das, was der Prüfschritt seit jeher
    /// vermeidet.</para>
    /// <para><b>Veraltet an der Datei</b>, nicht an der Zeit: Größe und Änderungszeit stehen
    /// daneben und sind ohne Öffnen zu haben. Eine Prüfung, die selbst die Datei läse, wäre so
    /// teuer wie das, was sie erspart.</para>
    /// <para><b>Ein Fehlschlag kostet nichts als Zeit.</b> Ist der aufgehobene Text in einer
    /// Form, die diese Fassung nicht mehr kennt, wird gelesen wie beim ersten Mal. Der Benutzer
    /// merkt davon nur, dass es wieder dauert — und nicht, dass etwas fehlschlug.</para>
    /// </remarks>
    private async Task<PdfContent> ContentAsync(
        Document dokument, string absolut, bool neuLesen, CancellationToken ct)
    {
        var datei = new FileInfo(absolut);

        var aufgehoben = await db.DocumentTextCaches
            .FirstOrDefaultAsync(t => t.DocumentId == dokument.Id, ct);

        if (!neuLesen
            && aufgehoben is not null
            && aufgehoben.FileSize == datei.Length
            && aufgehoben.FileWrittenAt == datei.LastWriteTimeUtc
            && ScanTextStore.Read(aufgehoben.Content) is { } schon)
        {
            return schon;
        }

        using var puffer = new MemoryStream();

        await using (var strom = File.OpenRead(absolut))
        {
            await strom.CopyToAsync(puffer, ct);
        }

        puffer.Position = 0;
        var inhalt = reader.Read(puffer);

        await AufhebenAsync(dokument.Id, dokument.RelativePath, inhalt, ct);
        await db.SaveChangesAsync(ct);

        return inhalt;
    }

    /// <summary>Hebt den gelesenen Text eines Belegs auf. <b>Speichert selbst nicht.</b></summary>
    /// <remarks>
    /// <para><b>Die einzige Stelle, die den Zwischenspeicher schreibt.</b> Drei Wege führen
    /// hierher: die Einlieferung mit erkannter Art, die ohne — und der Prüfschritt, wenn er
    /// nichts Brauchbares vorfand. Stünde das Schreiben an jedem dieser Wege einzeln, hielten
    /// sie beim ersten Zusatzfeld nicht mehr Schritt, und auffallen würde es nur dort, wo
    /// gerade keine Prüfung hinsieht.</para>
    /// <para><b>Ohne eigenes Speichern</b>, damit der Aufrufer entscheidet, was in einem Zug
    /// geschrieben wird. Bei der Einlieferung fällt der aufgehobene Text so in denselben
    /// Schreibvorgang wie Belegart und Herkunft: Entweder steht danach beides da oder keines.
    /// Ein eigener Speicherlauf an dieser Stelle hieße, einen abgebrochenen Einlieferungsweg
    /// mit einem Zwischenspeicher für einen Beleg zu hinterlassen, den es nicht gibt.</para>
    /// <para><b>Fehlt die Datei, wird nichts aufgehoben</b> — weder Größe noch Änderungszeit
    /// wären zu haben, und ein Eintrag ohne sie gälte für immer als gültig.</para>
    /// </remarks>
    private async Task AufhebenAsync(
        int belegId, string relativerWeg, PdfContent inhalt, CancellationToken ct)
    {
        if (paths.Resolve(relativerWeg) is not { } absolut || !File.Exists(absolut))
        {
            return;
        }

        var datei = new FileInfo(absolut);
        var text = ScanTextStore.Write(inhalt);

        var aufgehoben = await db.DocumentTextCaches
            .FirstOrDefaultAsync(t => t.DocumentId == belegId, ct);

        if (aufgehoben is null)
        {
            aufgehoben = new DocumentTextCache { DocumentId = belegId, Content = text };
            db.DocumentTextCaches.Add(aufgehoben);
        }
        else
        {
            aufgehoben.Content = text;
        }

        aufgehoben.FileSize = datei.Length;
        aufgehoben.FileWrittenAt = datei.LastWriteTimeUtc;
        aufgehoben.CreatedAt = clock.Now;
    }

    /// <summary>Liest die Zeilen der Wiederholgruppe erneut aus der abgelegten Datei.</summary>
    /// <remarks>
    /// Kein zweiter Vorschlag: nur die Zeilen. Sie unverändert wiederzufinden ist der Sinn der
    /// sofortigen Ablage — die Datei ist seit der Analyse dieselbe.
    /// </remarks>
    private async Task<IReadOnlyList<ReadRow>> RowsAsync(
        DocumentKind art, Document dokument, IReadOnlyDictionary<int, string>? rowValues,
        CancellationToken ct)
    {
        var absolut = paths.Resolve(dokument.RelativePath);

        if (absolut is null || !File.Exists(absolut))
        {
            return [];
        }

        var inhalt = await ContentAsync(dokument, absolut, neuLesen: false, ct);
        return extractor.Read(art, inhalt, rowValues).Rows;
    }

    /// <summary>
    /// Die Positionen einer Aufstellung.
    /// </summary>
    /// <remarks>
    /// Aus der Wiederholgruppe, wenn der Typ eine hat. Zeilen ohne Nominale, Kurs oder ISIN
    /// fallen heraus statt mit Null anzukommen — eine Position ohne Stückzahl ist keine.
    /// </remarks>
    private static List<CreateDepotStatementPosition> Positions(
        DocumentKind art,
        Dictionary<string, ScanValue> werte,
        IReadOnlyList<ReadRow> zeilen)
    {
        if (art.Repeat is not null)
        {
            return
            [
                .. zeilen
                    .Select(z => Position(
                        z["isin"]?.Raw,
                        z["papier"]?.Raw,
                        z["wkn"]?.Raw,
                        z["nominale"]?.Number,
                        z["kurs"]?.Number,
                        z["kurswert"]?.Number,
                        z["verwahrart"]?.Raw,
                        z["lagerland"]?.Raw,
                        z["lagerstelle"]?.Raw))
                    .OfType<CreateDepotStatementPosition>(),
            ];
        }

        var einzeln = Position(
            werte.GetValueOrDefault("isin")?.Text,
            werte.GetValueOrDefault("papier")?.Text,
            werte.GetValueOrDefault("wkn")?.Text,
            werte.GetValueOrDefault("nominale")?.Number,
            werte.GetValueOrDefault("kurs")?.Number,
            werte.GetValueOrDefault("kurswert")?.Number,
            werte.GetValueOrDefault("verwahrart")?.Text,
            werte.GetValueOrDefault("lagerland")?.Text,
            werte.GetValueOrDefault("lagerstelle")?.Text);

        return einzeln is null ? [] : [einzeln];
    }

    private static CreateDepotStatementPosition? Position(
        string? isin, string? name, string? wkn,
        decimal? menge, decimal? kurs, decimal? wert,
        string? verwahrart, string? land, string? stelle)
        => isin is { Length: > 0 } kennung && menge is { } stueck && kurs is { } preis
            ? new CreateDepotStatementPosition
            {
                SecurityName = name is { Length: > 0 } ? name : kennung,
                Isin = kennung,
                Wkn = wkn,
                Quantity = stueck,
                Price = preis,
                Value = wert,
                SafeCustody = verwahrart,
                Country = land,
                Depository = stelle,
            }
            : null;

    /// <summary>
    /// Legt die Aufstellung als Bestandsnachweis zum Stichtag an.
    /// </summary>
    /// <remarks>
    /// Sie <em>belegt</em> den Depotwert und ersetzt ihn nicht: gerechnet wird weiter aus den
    /// importierten Ausführungen. Was hier entsteht, ist die Gegenseite des Bestandsabgleichs
    /// aus Abschnitt 11.3.
    /// </remarks>
    /// <param name="ersetzen">
    /// Der Wunsch vom Schirm, eine vorhandene Aufstellung zum selben Stichtag weichen zu
    /// lassen. Er kommt von dort und nicht von hier, weil nur dort jemand gesehen hat, was
    /// weicht — <see cref="ReplacesNoteAsync"/> schreibt es neben den Knopf.
    /// </param>
    private async Task<ScanResultDto> ApplyDepotAsync(
        DocumentKind art,
        Document dokument,
        Dictionary<string, ScanValue> werte,
        IReadOnlyList<ReadRow> gruppen,
        bool ersetzen,
        CancellationToken ct)
    {
        var nummer = werte.GetValueOrDefault(art.TargetNumberField)?.Text;
        var depot = await FindDepotAsync(nummer, ct)
                    ?? throw new RuleViolationException(
                        nummer is { Length: > 0 }
                            ? $"Zur {Label(art, art.TargetNumberField)} {nummer} gibt es kein Depot."
                            : $"Das Dokument nennt keine {Label(art, art.TargetNumberField)}.");

        var stichtag = werte.GetValueOrDefault(art.AsOfField)?.Date
                       ?? throw new RuleViolationException("Ohne Stichtag belegt die Aufstellung nichts.");

        // Eine Aufstellung mit N Positionen, nicht N Aufstellungen — Abschnitt 17.2. Die
        // Zuordnung zum Depot geht über die Depotnummer, die der Zeilen über die ISIN.
        var positionen = Positions(art, werte, gruppen);

        if (positionen.Count == 0)
        {
            throw new RuleViolationException(
                "Nominale, Kurs und ISIN müssen stehen — sonst ist es kein Bestandsnachweis.");
        }

        // Vorher gefragt, nicht hinterher geraten: Nach dem Schreiben steht dort in jedem Fall
        // eine, und die Meldung soll sagen, was wirklich geschehen ist.
        var verdraengt = new List<ScanReplacement>();

        if (await db.DepotStatements.AsNoTracking().Include(s => s.Positions)
                .FirstOrDefaultAsync(s => s.DepotId == depot.Id && s.AsOf == stichtag, ct)
            is { } bisher)
        {
            verdraengt.Add(new ScanReplacement
            {
                Label = $"Aufstellung zum {GermanFormat.Date(stichtag)}",
                Current =
                [
                    new()
                    {
                        Text = bisher.Positions.Count == 1
                            ? "eine Position,"
                            : $"{bisher.Positions.Count} Positionen,",
                    },
                    new() { Money = bisher.Positions.Sum(x => x.Value) },
                ],
                DocumentId = bisher.DocumentId,
                DocumentTitle = await BelegtitelAsync(bisher.DocumentId, ct),
            });

            // Dieselbe Schranke wie in den anderen drei Wegen. Sie stand bisher erst in
            // CreateAsync und meldete nur, dass es etwas gibt — nicht, was.
            if (!ersetzen)
            {
                throw new ReplaceRequiredException(
                    $"Zum {GermanFormat.Date(stichtag)} steht bei {depot.Name} schon eine "
                    + "Aufstellung.", verdraengt);
            }
        }

        var ersetzt = verdraengt.Count > 0;

        var aufstellung = await statements.CreateAsync(depot.Id, new CreateDepotStatementRequest
        {
            AsOf = stichtag,
            Replace = ersetzen,
            IssuedOn = werte.GetValueOrDefault(art.DocumentDateField)?.Date,
            DepotNumber = nummer,
            Reference = werte.GetValueOrDefault("referenz")?.Text,
            Custodian = werte.GetValueOrDefault("absender")?.Text,
            DocumentId = dokument.Id,
            Positions = positionen,
        }, ct);

        await documents.LinkAsync(dokument.Id, LinkTargetType.Portfolio, depot.Id, ct);

        // Und die Datei hinterher, aus demselben Grund wie beim Vertrag: ein Ordner „Unbekannt“
        // über einem zugeordneten Beleg behauptet etwas, das nicht mehr stimmt. Der Name ist
        // der, aus dem die Ablage den Ordner bildet — ein anderer legte denselben Beleg je nach
        // Weg in zwei verschiedene Ordner.
        await documents.RefileAsync(dokument.Id, dokument.Area, depot.Name, ct);

        var wert = decimal.Round(positionen.Sum(p => p.Value ?? p.Quantity * p.Price), 2);

        return new ScanResultDto
        {
            Saved = true,
            Title = art.Label + (ersetzt ? " ersetzt" : " abgelegt"),
            Subtitle = $"bei {depot.Name} · {GermanFormat.Date(stichtag)}",
            LeadLabel = "Depotwert zum Stichtag",
            LeadNumber = wert,
            LeadIsMoney = true,
            Effect = positionen.Count == 1
                ?
                [
                    new() { Quantity = positionen[0].Quantity },
                    new() { Text = "Stück zu" },
                    new() { Price = positionen[0].Price },
                    new() { Text = "· Kurswert" },
                    new() { Money = wert },
                    new() { Text = "zum " + GermanFormat.Date(aufstellung.AsOf) },
                ]
                :
                [
                    new() { Text = $"{positionen.Count} Positionen · Depotwert" },
                    new() { Money = wert },
                    new() { Text = "zum " + GermanFormat.Date(aufstellung.AsOf) },
                ],
            Rule = $"Absender „{depot.Broker ?? depot.Name}“ + „Quartalsaufstellung“ → künftig automatisch hierher",
            TargetLink = art.TargetLink,
            TargetHref = "/depot",
        };
    }

    // ── Zielobjekt ─────────────────────────────────────────────────────────────────────────

    /// <param name="Problem">
    /// Warum dieses Ziel den Wert nicht tragen kann — oder <c>null</c>, wenn es ihn trägt.
    /// </param>
    private sealed record Target(int Id, string Name, string? Sub, string Href, string? Problem = null);

    /// <summary>
    /// Warum ein Absicherungsvertrag keinen gemeldeten Wert übernehmen kann.
    /// </summary>
    /// <remarks>
    /// <para><b>Ein Satz, zwei Stellen.</b> Der Prüfschritt zeigt ihn vor dem Knopf, die
    /// Übernahme weist damit ab — sonst hinge die Auskunft daran, welchen Weg der Nutzer
    /// nimmt.</para>
    /// <para>Der Fall ist nicht erfunden: bis heute ließ sich ein zweiter Vorsorgevertrag beim
    /// selben Anbieter nicht anlegen, und der Vertrag landete unter Absicherung. Die Übernahme
    /// meldete dann „übernommen“, schrieb den Bericht — und der erreichte Wert blieb leer, weil
    /// eine Absicherung <em>nie</em> einen Vermögenswert trägt. Der Betrag verschwand
    /// zwischen zwei richtigen Regeln.</para>
    /// </remarks>
    private static string CarriesNoValue(Policy vertrag)
        => $"„{vertrag.Name}“ steht unter Absicherung und trägt keinen Vermögenswert. Dieses "
           + "Dokument meldet einen erreichten Wert, und der zählt nur bei einem Vorsorgevertrag. "
           + "Die Datei bleibt abgelegt; für die Übernahme muss der Vertrag unter „Vorsorge & "
           + "Kapital“ stehen.";

    /// <summary>
    /// Sucht das Objekt, zu dem das Dokument gehört — über seine Nummer.
    /// </summary>
    /// <remarks>
    /// Die Nummer und nicht der Name: Absenderbezeichnungen wechseln („finanzen.net zero GmbH“
    /// steht auf dem Papier, „finanzen.net ZERO“ im Depot), eine Vertragsnummer nicht.
    /// </remarks>
    private async Task<Target?> TargetAsync(
        DocumentKind art, string? nummer, PdfContent inhalt, CancellationToken ct)
    {
        if (art.Target == DocumentTargetKind.Policy)
        {
            var vertrag = await FindPolicyAsync(nummer, ct);

            // Nur Dokumente mit einem Geldbetrag als Leitwert brauchen einen Vertrag, der
            // Vermögen tragen kann. Eine Beitragsrechnung meldet keinen erreichten Wert und
            // gehört sehr wohl zu einer Absicherung.
            var meldetWert = art.Fields.Any(f => f.Lead && f.Kind == DocumentValueKind.Money);

            return vertrag is null
                ? null
                : new Target(vertrag.Id, vertrag.Provider,
                    Join(vertrag.Name, vertrag.PolicyNumber is { Length: > 0 } n ? "Nr. " + n : null),
                    $"/police/{vertrag.Id}",
                    meldetWert && !vertrag.IsCapitalForming ? CarriesNoValue(vertrag) : null);
        }

        if (art.Target == DocumentTargetKind.Employment)
        {
            var stelle = await FindEmploymentAsync(ct);

            return stelle is null
                ? null
                : new Target(stelle.Id, stelle.Employer, stelle.Position, "/arbeit");
        }

        if (art.Target == DocumentTargetKind.Contract)
        {
            var vertrag = await FindContractAsync(
                nummer, inhalt.PlainText, ct);

            return vertrag is null
                ? null
                : new Target(vertrag.Id, vertrag.Provider,
                    Join(vertrag.Name,
                        vertrag.ContractNumber is { Length: > 0 } v ? "Nr. " + v : null),
                    $"/vertraege/{vertrag.Id}");
        }

        var depot = await FindDepotAsync(nummer, ct);
        return depot is null
            ? null
            : new Target(depot.Id, depot.Name,
                Join(depot.Number is { Length: > 0 } d ? "Depot " + d : null, depot.Broker),
                "/depot");
    }

    /// <summary>
    /// Das laufende Arbeitsverhältnis — <c>null</c>, wenn es keines oder mehrere gibt.
    /// </summary>
    /// <remarks>
    /// <para>Die Abrechnung nennt eine Personalnummer, der Bestand kennt sie nicht; es gibt
    /// also nichts zu vergleichen. Bei genau einem laufenden Verhältnis ist die Zuordnung
    /// trotzdem eindeutig, und die abzulehnen hieße, den Beleg wegen einer Angabe
    /// zurückzuweisen, die an keiner Stelle gepflegt wird.</para>
    /// <para><b>Bei mehreren keines.</b> Welche Stelle eine Abrechnung meint, weiß dann nur
    /// der Inhaber — und das zu raten hieße, ein fremdes Gehalt in die falsche Stelle zu
    /// schreiben. Der Beleg wird abgelegt, die Zuordnung trägt jemand nach.</para>
    /// </remarks>
    private async Task<Employment?> FindEmploymentAsync(CancellationToken ct)
    {
        var laufend = await db.Employments.AsNoTracking()
            .Where(e => e.IsActive)
            .Take(2)
            .ToListAsync(ct);

        return laufend.Count == 1 ? laufend[0] : null;
    }

    /// <summary>
    /// Ein Objekt, dessen Nummer dieselben Ziffern trägt — nur anders geschrieben.
    /// </summary>
    /// <remarks>
    /// <para>Verglichen wird auf die Ziffern herunter: Bindestriche, Leerzeichen und Buchstaben
    /// fallen weg. „R-10020030-04“ und „10020030-04“ treffen sich dabei, und genau daran hing
    /// ein Riester-Statusreport, dessen Werte alle gelesen waren.</para>
    /// <para>Es wird <b>genannt und nicht zugeordnet</b>. Das R steht bei diesem Absender für
    /// die geförderte Tranche desselben Stammvertrags; es kann beide geben, und ein Beleg am
    /// falschen Vertrag ist von allen möglichen Fehlern der teuerste. Vier Ziffern sind die
    /// Untergrenze — darunter träfe jede Nummer jede.</para>
    /// </remarks>
    private async Task<string?> NearMissAsync(DocumentKind art, string? nummer, CancellationToken ct)
    {
        if (Digits(nummer) is not { Length: >= 4 } ziffern)
        {
            return null;
        }

        if (art.Target == DocumentTargetKind.Policy)
        {
            var vertraege = await db.Policies.AsNoTracking()
                .Where(p => p.PolicyNumber != null && p.PolicyNumber != string.Empty)
                .Select(p => new { p.Name, p.PolicyNumber })
                .ToListAsync(ct);

            return vertraege.FirstOrDefault(p => Digits(p.PolicyNumber) == ziffern) is { } treffer
                ? $"„{treffer.Name}“ mit der Nummer {treffer.PolicyNumber}"
                : null;
        }

        var depots = await db.Depots.AsNoTracking()
            .Where(d => d.Number != null && d.Number != string.Empty)
            .Select(d => new { d.Name, d.Number })
            .ToListAsync(ct);

        return depots.FirstOrDefault(d => Digits(d.Number) == ziffern) is { } depot
            ? $"„{depot.Name}“ mit der Nummer {depot.Number}"
            : null;
    }

    /// <summary>Nur die Ziffern einer Nummer.</summary>
    private static string? Digits(string? text)
        => text is not { Length: > 0 } ? null : new string([.. text.Where(char.IsAsciiDigit)]);

    /// <summary>Wie der Haushalt heißt, in dem diese Anfrage sucht.</summary>
    /// <remarks>
    /// Über die Haushaltsgrenze sieht kein Dienst hinweg, und das ist richtig so. Sagen, auf
    /// welcher Seite er gestanden hat, kann er trotzdem — das ist keine Auskunft über den
    /// anderen Haushalt, sondern über die eigene Suche.
    /// </remarks>
    private async Task<string?> HouseholdNameAsync(CancellationToken ct)
        => await db.Households.AsNoTracking()
            .Where(h => h.Id == db.CurrentHouseholdId)
            .Select(h => h.Name)
            .FirstOrDefaultAsync(ct);

    private async Task<Policy?> FindPolicyAsync(string? nummer, CancellationToken ct)
        => nummer is not { Length: > 0 }
            ? null
            : await db.Policies.FirstOrDefaultAsync(p => p.PolicyNumber == nummer, ct);

    /// <summary>
    /// Der Vertrag, zu dem ein Versorgungsschreiben gehört.
    /// </summary>
    /// <remarks>
    /// <para><b>Erst die Nummer, dann der Anbieter</b> — und der zweite Weg ist hier erlaubt,
    /// wo er bei einer Police falsch wäre. Der Grund steht im Bestand: Ein Versorger hat ein
    /// Dauerschuldverhältnis je Lieferstelle, ein Versicherer dagegen fünf Policen beim selben
    /// Haus. Deshalb die Schranke <b>genau einer</b>: Wo zwei Verträge denselben Anbieter
    /// tragen — Internet und Fernsehen beim selben Haus —, wird nichts zugeordnet.</para>
    /// <para><b>Warum die Nummer allein nicht reicht</b>, zeigt der gemessene Fall: Nach einem
    /// Umzug vergibt der Versorger ein neues Vertragskonto, und der Bestand trägt noch das
    /// alte. Beide Nummern sind richtig, keine passt zur anderen — und ohne den zweiten Weg
    /// fände das Schreiben seinen Vertrag nie, obwohl er einen Meter daneben steht.</para>
    /// <para>Vier Zeichen ist die Untergrenze für den Anbieternamen. Darunter träfe er
    /// Silben: „BMA“ steht auch in einem Wort mitten im Fließtext.</para>
    /// </remarks>
    private async Task<Contract?> FindContractAsync(
        string? nummer, string? text, CancellationToken ct)
    {
        var vertraege = await db.Contracts.ToListAsync(ct);

        if (Digits(nummer) is { Length: >= 4 } ziffern
            && vertraege.FirstOrDefault(c => Digits(c.ContractNumber) == ziffern) is { } genau)
        {
            return genau;
        }

        if (text is not { Length: > 0 })
        {
            return null;
        }

        var genannt = vertraege
            .Where(c => c.Provider.Trim() is { Length: >= 4 } anbieter
                        && text.Contains(anbieter, StringComparison.OrdinalIgnoreCase))
            .ToList();

        return genannt.Count == 1 ? genannt[0] : null;
    }

    private async Task<Depot?> FindDepotAsync(string? nummer, CancellationToken ct)
        => nummer is not { Length: > 0 }
            ? null
            : await db.Depots.FirstOrDefaultAsync(d => d.Number == nummer, ct);

    // ── Zusammenbauen ──────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Die Ablageschublade: Bereich, Objekt, Jahr.
    /// </summary>
    /// <remarks>
    /// Kein Zielobjekt gefunden? Dann steht dort der Absender, und wenn auch der fehlt,
    /// „Unbekannt“. Ein Dokument in einem Ordner namens „Unbekannt“ ist auffindbar; eins ohne
    /// Ordner ist es nicht.
    /// </remarks>
    private static string Folder(DocumentKind art, Target? ziel, DateOnly? stichtag)
        => art.FolderTemplate
            .Replace("{ziel}", ziel?.Name ?? DocumentKind.UnknownTarget, StringComparison.Ordinal)
            .Replace("{jahr}", (stichtag?.Year)?.ToString() ?? "Ohne Jahr", StringComparison.Ordinal);

    /// <summary>
    /// Was wirklich abgelegt wird — und unter welchem Namen.
    /// </summary>
    /// <remarks>
    /// <para>Aus einem Handyfoto hat der Bildleser beim Lesen ein durchsuchbares PDF gemacht.
    /// Abgelegt wird dann dieses, und das Foto ist als Foto fort. So ist es gewollt: Ein Bild
    /// in der Ablage ist eine Sackgasse — nicht durchsuchbar, nicht mit anderen Unterlagen in
    /// einem Zug zu drucken. Das PDF trägt dasselbe Bild und den erkannten Text dazu.</para>
    /// <para>Die Endung wird am Namen gewechselt und nicht am Wunschnamen: Die Ablage setzt den
    /// Wunschnamen ein und hängt die Endung des übergebenen Namens an.</para>
    /// <para>Entstand keines — bei jedem PDF, jeder Textdatei, und bei jedem Bildformat außer
    /// JPEG und PNG —, bleibt die eingelieferte Datei, wie sie ist.</para>
    /// </remarks>
    private static (Stream Inhalt, string Name) Abzulegen(
        MemoryStream buffer, string fileName, PdfContent inhalt)
    {
        buffer.Position = 0;

        return inhalt.SearchableCopy is { Length: > 0 } pdf
            ? (new MemoryStream(pdf), Path.ChangeExtension(fileName, ".pdf"))
            : (buffer, fileName);
    }

    /// <summary>
    /// Der Dateiname aus der Vorlage der Art.
    /// </summary>
    /// <remarks>
    /// Zwei Platzhalter, und welcher paßt, entscheidet die Art. Der Stichtag für alles, was
    /// mehrmals im Jahr kommt — sonst lieferten zwölf Gehaltsabrechnungen zwölfmal denselben
    /// Namen. Das bloße Jahr für das, was einmal im Jahr kommt: Eine Datei namens
    /// „Lohnsteuerbescheinigung_2026-12-31“ nennt einen Tag, an dem nichts geschehen ist.
    /// </remarks>
    private static string FileName(DocumentKind art, DateOnly? stichtag)
        => art.FileTemplate
            .Replace(
                "{stichtag}",
                stichtag?.ToString("yyyy-MM-dd") ?? "ohne-Stichtag",
                StringComparison.Ordinal)
            .Replace(
                "{jahr}",
                (stichtag?.Year)?.ToString() ?? "ohne-Jahr",
                StringComparison.Ordinal);

    /// <summary>Die Analyseschritte mit dem, was tatsächlich gefunden wurde.</summary>
    private static List<string> Steps(
        DocumentKind art,
        PdfContent inhalt,
        IReadOnlyList<ReadValue> werte,
        Target? ziel,
        int gezeigt,
        IReadOnlyList<ProofResult> proben)
    {
        var absender = werte.FirstOrDefault(w => w.Rule.Key == "absender")?.Raw;

        // Die Kette endet mit der Probe: sie ist der letzte Schritt, der über die Werte
        // entscheidet, und ohne sie sähe die Analyse fertiger aus, als sie ist.
        var abschluss = proben.Count == 0
            ? []
            : proben.All(p => p.Passed)
                ? new[] { "Rechenprobe bestanden" }
                : ["Rechenprobe nicht aufgegangen — Werte prüfen"];

        return
        [
            .. art.Steps.Select(s => s
                .Replace("{seiten}", inhalt.PageCount.ToString(), StringComparison.Ordinal)
                .Replace("{absender}", absender ?? "nicht erkannt", StringComparison.Ordinal)
                .Replace("{werte}", gezeigt.ToString(), StringComparison.Ordinal)
                .Replace("{ziel}",
                    ziel is null
                        ? $"kein {art.TargetNoun} zugeordnet"
                        : $"{art.TargetNoun} {ziel.Name} zugeordnet",
                    StringComparison.Ordinal)),
            .. abschluss,
        ];
    }

    /// <summary>
    /// Die Werteliste, wie sie der Mensch sieht.
    /// </summary>
    /// <remarks>
    /// Kopfdaten — Stichtag, Absender, Vertragsnummer — stehen nicht darin: sie tragen den
    /// Vorschlag darüber und stünden hier ein zweites Mal. Gepaarte Felder werden zu einer Zeile
    /// zusammengezogen.
    /// </remarks>
    private static List<ScanFieldDto> Rows(DocumentKind art, IReadOnlyList<ReadValue> werte)
    {
        var kopf = Head(art);
        var paare = art.Fields.Where(f => f.PairedWith is not null)
            .Select(f => f.PairedWith!)
            .ToHashSet(StringComparer.Ordinal);

        var zeilen = new List<ScanFieldDto>();

        foreach (var wert in werte)
        {
            // Ein eingetragener Stichtag bleibt stehen, wo er eingetragen wurde.
            //
            // Kopfwerte sind sonst keine Zeile, weil sie oben im Vorschlag stehen. Für einen
            // getippten gilt das nicht: Wer ihn hier eingibt, sah die Zeile im selben Moment
            // verschwinden und den Wert nirgends wieder — nicht zu prüfen und nicht zu
            // berichtigen, denn der Vorschlag ist von hier aus gar nicht zu erreichen. Ein
            // Feld, das seinen eigenen Inhalt verschluckt, ist schlimmer als eines, das fehlt:
            // Beim fehlenden weiß der Nutzer wenigstens, woran er ist.
            var eingetragenerStichtag = wert.ByHand
                && string.Equals(wert.Rule.Key, art.AsOfField, StringComparison.Ordinal);

            if ((kopf.Contains(wert.Rule.Key) && !eingetragenerStichtag)
                || paare.Contains(wert.Rule.Key))
            {
                continue;
            }

            var anzeige = wert.Raw;
            if (wert.Rule.PairedWith is { } zweit
                && werte.FirstOrDefault(w => w.Rule.Key == zweit) is { } dazu)
            {
                anzeige += " · " + dazu.Raw;
            }

            var geld = wert.Rule.Kind == DocumentValueKind.Money;

            zeilen.Add(new ScanFieldDto
            {
                Key = wert.Rule.Key,
                Label = wert.Rule.Label,

                // Beträge gehen als Zahl hinaus, alles andere als Text: nur so greift die Maske.
                Display = geld ? string.Empty : anzeige,
                Number = wert.Number,
                IsMoney = geld,
                SourcePage = wert.Page,
                Confidence = wert.Confidence,
                Lead = wert.Rule.Lead,
                Soft = wert.Rule.Soft,
                ByHand = wert.ByHand,
                Warning = wert.Warning,
            });
        }

        // Und danach die Leitwerte, die keine Regel hergab. Sie standen bisher nirgends —
        // wer den Beleg vor sich hatte, sah nicht, dass eine Zahl fehlt, und hatte keine
        // Stelle, sie hinzuschreiben. Der Dienst nimmt eine Eintragung für jedes Feld der Art
        // längst entgegen (siehe die Schleife über kind.Fields in DocumentFieldExtractor);
        // es fehlte allein die Zeile, in die man tippt.
        //
        // Warum nur Leitwerte: Ein fehlendes Nebenfeld ist meist keines, das fehlt, sondern
        // eines, das dieser Beleg nicht hat. Eine Zeile „Sonderzahlung — nicht gelesen" in
        // jedem gewöhnlichen Monat lüde dazu ein, eine zu erfinden. Ein fehlender Leitwert
        // dagegen kostet immer etwas: Er wird geschätzt oder er hält die Übernahme auf.
        var gefunden = werte.Select(w => w.Rule.Key).ToHashSet(StringComparer.Ordinal);

        foreach (var regel in art.Fields)
        {
            // Der Stichtag ist die Ausnahme von zwei Regeln auf einmal.
            //
            // Kopffelder stehen sonst nicht in der Liste, weil sie den Vorschlag tragen — ein
            // Stichtag, den keine Regel hergab, trägt dort aber nichts. Und wer einen schon
            // abgelegten Beleg öffnet, steigt gleich im Werteschritt ein und bekommt den
            // Vorschlag überhaupt nicht zu sehen: Für ihn war ausgerechnet das Feld, das die
            // Übernahme sperrt, unsichtbar und zugleich unerreichbar. Der Blocker nannte es,
            // die Liste führte es nicht, und der Vorgang blieb offen.
            //
            // Die zweite Regel ist die unauffälligere: Hier stehen nur Leitwerte, und ein
            // Stichtag ist an der Hälfte der Arten keiner — an einem Liefervertrag schon, an
            // einem Statusreport nicht. Danach zu gehen hieße, die Hilfe ausgerechnet dort
            // auszulassen, wo sie beliebig danebenliegt. Was die Übernahme sperrt, gehört in
            // die Liste, ob Leitwert oder nicht.
            var stichtagsfeld = string.Equals(regel.Key, art.AsOfField, StringComparison.Ordinal);

            if ((!regel.Lead && !stichtagsfeld)
                || gefunden.Contains(regel.Key)
                || (kopf.Contains(regel.Key) && !stichtagsfeld)
                || paare.Contains(regel.Key))
            {
                continue;
            }

            zeilen.Add(new ScanFieldDto
            {
                Key = regel.Key,
                Label = regel.Label,
                Display = string.Empty,
                IsMoney = regel.Kind == DocumentValueKind.Money,
                Lead = true,
                Soft = regel.Soft,
                Missing = true,
            });
        }

        return zeilen;
    }

    /// <summary>Felder, die den Vorschlag tragen und deshalb nicht in der Liste stehen.</summary>
    private static HashSet<string> Head(DocumentKind art)
        => [art.AsOfField, art.DocumentDateField, art.TargetNumberField, "absender"];

    /// <summary>
    /// Was die Übernahme verhindert.
    /// </summary>
    /// <remarks>
    /// Vorher gesagt statt hinterher: ein Vorschlag mit „Übernehmen“-Knopf, der beim Drücken
    /// scheitert, hat den Nutzer zweimal Zeit gekostet.
    /// </remarks>
    /// <param name="haushalt">
    /// Der Haushalt, in dem gesucht wurde. Er gehört in die Meldung, weil die Suche nie darüber
    /// hinausgeht — und weil das der wahrscheinlichste Grund ist, aus dem eine gelesene Nummer
    /// nichts findet. Wer zwei Haushalte führt, liest den Beleg sonst im falschen ein und sucht
    /// den Fehler in der Leseregel.
    /// </param>
    /// <param name="beinahe">
    /// Ein Objekt, dessen Nummer <em>dieselben Ziffern</em> trägt. Es gehört in die Meldung und
    /// wird nicht zugeordnet: „R-10020030-04“ auf dem Papier und „10020030-04“ im Vertrag sind
    /// meist derselbe Vertrag — aber das R steht bei diesem Absender für die geförderte Tranche,
    /// und es kann beide geben. Nennen hilft, raten hängte einen Beleg an einen fremden Vertrag.
    /// </param>
    /// <summary>
    /// Was eine Übernahme ersetzen würde — <c>null</c>, wenn nichts dasteht.
    /// </summary>
    /// <remarks>
    /// <para><b>Nur die Aufstellung kennt diesen Fall.</b> Zu einem Depot und einem Stichtag
    /// gibt es genau eine; der eindeutige Index sagt das, und er sagt es aus gutem Grund —
    /// zwei Bestandsnachweise zum selben Tag wären zwei Wahrheiten über denselben Bestand.
    /// Ein Vertragswert dagegen darf sich wiederholen, der ist Historie.</para>
    /// <para><b>Es ist kein Blocker.</b> Der Normalfall dahinter ist eine Aufstellung aus
    /// einer älteren und schlechteren Lesung — im echten Bestand stand eine mit einer Zahl als
    /// Verwahrernamen, ohne Referenz und mit Stückzahl null, während der Beleg selbst heute
    /// alles richtig liest. Sie zu ersetzen ist genau das Richtige. Verschwiegen werden darf
    /// es trotzdem nicht: Was weicht, gehört vor den Knopf und nicht dahinter.</para>
    /// <para>Gelesen wird gegen das Ziel, das die Analyse schon gefunden hat. Steht keins
    /// fest, hält ohnehin der Blocker auf, und eine Auskunft über ein Depot, das niemand
    /// kennt, wäre keine.</para>
    /// </remarks>
    private async Task<string?> ReplacesNoteAsync(
        DocumentKind art, Target? ziel, DateOnly? stichtag, CancellationToken ct)
    {
        if (art.Target != DocumentTargetKind.Depot || ziel is null || stichtag is not { } tag)
        {
            return null;
        }

        var vorhanden = await db.DepotStatements.AsNoTracking()
            .Include(s => s.Positions)
            .FirstOrDefaultAsync(s => s.DepotId == ziel.Id && s.AsOf == tag, ct);

        if (vorhanden is null)
        {
            return null;
        }

        // Im Arbeitsspeicher summiert und nicht in der Abfrage: Geld steht als Ganzzahl in
        // Cent in der Spalte, und was eine Summe daraus in der Datenbank ergäbe, hinge daran,
        // ob der Umrechner vorher oder nachher greift.
        var wert = vorhanden.Positions.Sum(x => x.Value);

        var verwahrer = vorhanden.Custodian is { Length: > 0 } v ? v + ", " : string.Empty;
        var posten = vorhanden.Positions.Count == 1
            ? "eine Position"
            : $"{vorhanden.Positions.Count} Positionen";

        return $"Zum {GermanFormat.Date(tag)} steht bei {ziel.Name} schon eine Aufstellung: "
               + $"{verwahrer}{posten}, {GermanFormat.Euro(wert)}. "
               + "Das Übernehmen ersetzt sie samt ihren Positionen.";
    }

    /// <summary>
    /// Wie der Beleg heißt, aus dem ein verdrängter Wert stammt.
    /// </summary>
    /// <remarks>
    /// Der <em>Titel</em> und nicht der Dateiname: Eingescannte Belege heißen auf der Platte
    /// „Scannen0002“, und das sagt niemandem, welcher Beleg gemeint ist. Fehlt der Beleg oder
    /// war nie einer vermerkt, bleibt es leer — der Punkt ist trotzdem besetzt.
    /// </remarks>
    private async Task<string?> BelegtitelAsync(int? documentId, CancellationToken ct)
        => documentId is not { } id
            ? null
            : await db.Documents.AsNoTracking().Where(d => d.Id == id)
                .Select(d => d.Title).FirstOrDefaultAsync(ct);

    /// <summary>
    /// Was in einer Kennzahl steht, in Bausteinen.
    /// </summary>
    /// <remarks>
    /// <para>Für den Schirm, der fragt, ob sie weichen darf. Eine nackte Zahl beantwortet das
    /// nicht — die Einheit gehört dazu, sonst steht eine Zahl gegen eine Zahl.</para>
    /// <para>Bausteine und kein fertiger Satz, damit die Beträge darin durch die Maske
    /// „Beträge verbergen“ laufen. Das Währungszeichen der Einheit fällt weg: Die Oberfläche
    /// setzt es an den Betrag, und zweimal € in einer Zeile wäre eines zu viel.</para>
    /// </remarks>
    private static IReadOnlyList<ScanEffectPart> Kennzahlteile(ContractFact fakt)
    {
        if (fakt.Text is { Length: > 0 } wort)
        {
            return [new ScanEffectPart { Text = wort }];
        }

        if (fakt.Date is { } tag)
        {
            return [new ScanEffectPart { Text = GermanFormat.Date(tag) }];
        }

        if (fakt.Number is not { } zahl)
        {
            return [new ScanEffectPart { Text = "—" }];
        }

        ScanEffectPart wert = fakt.Kind switch
        {
            ContractFactKind.Money => new() { Money = zahl },
            ContractFactKind.UnitPrice => new() { Price = zahl },
            ContractFactKind.Quantity => new() { Quantity = zahl },
            _ => new() { Text = GermanFormat.Decimal2(zahl) },
        };

        var einheit = fakt.Unit?.Replace("€", string.Empty, StringComparison.Ordinal).Trim();

        return einheit is { Length: > 0 }
            ? [wert, new ScanEffectPart { Text = einheit }]
            : [wert];
    }

    private static string? Blocker(
        DocumentKind art, Target? ziel, DateOnly? stichtag, IReadOnlyList<ReadValue> werte,
        string? haushalt, string? beinahe)
    {
        if (ziel is null)
        {
            // Die gesuchte Nummer gehört in die Meldung: mit ihr weiß der Nutzer, was er am
            // Objekt nachtragen muss. Ohne sie bleibt nur „geht nicht“.
            var nummer = Text(werte, art.TargetNumberField);

            // Wo gesucht wurde, steht nur dabei, wenn es etwas zu suchen gab. Ohne Nummer wäre
            // der Haushalt eine Auskunft über eine Suche, die nie stattgefunden hat.
            var wo = haushalt is { Length: > 0 } && nummer is { Length: > 0 }
                ? $" im Haushalt „{haushalt}“"
                : string.Empty;

            var gesucht = nummer is { Length: > 0 }
                ? $" Gesucht wurde nach {Label(art, art.TargetNumberField)} {nummer}{wo}."
                : $" Das Dokument nennt auch keine {Label(art, art.TargetNumberField)}.";

            // Der Beinahe-Treffer: dieselben Ziffern, andere Schreibweise. Ohne ihn liest sich
            // die Meldung wie „diesen Vertrag gibt es nicht“, während er einen Strich entfernt
            // dasteht.
            var fast = beinahe is { Length: > 0 }
                ? $" Ein {art.TargetNoun} mit denselben Ziffern besteht: {beinahe}. Ist es "
                  + $"derselbe, trage seine {Label(art, art.TargetNumberField)} so ein, wie der "
                  + "Beleg sie nennt — zugeordnet wird über die Nummer, Zeichen für Zeichen."
                : string.Empty;

            return $"Kein {art.TargetNoun} gefunden, zu dem das Dokument passt.{gesucht}{fast} "
                   + "Die Datei ist abgelegt; übernehmen lässt sich erst, wenn das Ziel dasteht.";
        }

        // Das Ziel steht, kann den Wert aber nicht tragen. Vorher gesagt: ein Knopf, der
        // „übernommen“ meldet und nichts bewegt, ist schlimmer als kein Knopf.
        if (ziel.Problem is { Length: > 0 } grund)
        {
            return grund;
        }

        if (stichtag is null)
        {
            return "Ohne Stichtag wird nichts übernommen — ein Stand ohne Datum ist keiner.";
        }

        // „Da“ genügt nicht — der Leitwert muss eine Zahl sein. Vorher ging eine Eingabe, aus
        // der keine wurde, an dieser Stelle vorbei und scheiterte erst beim Drücken: der Knopf
        // stand bereit und die Übernahme sagte hinterher „ohne Anteilsguthaben geht nichts“.
        // Nur die Pflichtfelder. Ein Leitwert, der fehlen darf, blockiert die Übernahme
        // nicht — sonst wiese die Prüfung eine Gehaltsabrechnung ab, weil die Erkennung
        // eine von drei Zahlen verschluckt hat, während die tragende dasteht.
        var leit = art.Fields.Where(f => f.Lead && !f.Optional).ToList();

        var fehlt = leit
            .Where(f => werte.FirstOrDefault(w => w.Rule.Key == f.Key) is not { } wert
                        || (f.Kind != DocumentValueKind.Text && wert.Number is null))
            .Select(f => f.Label)
            .ToList();

        return fehlt.Count == 0 ? null : "Es fehlt: " + string.Join(", ", fehlt);
    }

    /// <summary>
    /// Die Wirkung: was übernommen wurde und was sich dadurch ändert.
    /// </summary>
    /// <remarks>
    /// Die Veränderung gehört dazu, weil der Betrag allein nichts sagt. Ob ein Vertrag mit
    /// 18.300,50 € gut dasteht, weiß nur, wer den Vorjahresstand daneben sieht.
    /// </remarks>
    private static List<ScanEffectPart> Effect(
        decimal wert, decimal? vorher, DateOnly? vorherStichtag,
        DateOnly stichtag, DateOnly? fuehrend)
    {
        List<ScanEffectPart> satz = [new() { Money = wert }, new() { Text = "übernommen ·" }];

        // Ein nachgetragener alter Bericht ergänzt die Reihe und lässt den erreichten Wert
        // stehen. Ihn hier gegen den aktuellen Stand zu rechnen behauptete eine Veränderung,
        // die es nicht gab — der Vertrag steht danach genau da, wo er vorher stand.
        if (fuehrend is { } tagFuehrend && tagFuehrend != stichtag)
        {
            satz.Add(new()
            {
                Text = "in die Reihe eingeordnet · der erreichte Wert bleibt der vom "
                       + GermanFormat.Date(tagFuehrend),
            });

            return satz;
        }

        if (vorher is not { } alt)
        {
            satz.Add(new() { Text = "erster erfasster Stand" });
            return satz;
        }

        var vergleich = vorherStichtag is { } tag
            ? "gegenüber dem Stand vom " + GermanFormat.Date(tag)
            : "gegenüber dem bisherigen Stand";

        var differenz = wert - alt;
        if (differenz == 0m)
        {
            satz.Add(new() { Text = "unverändert " + vergleich });
            return satz;
        }

        satz.Add(new() { Money = differenz, Signed = true });
        satz.Add(new() { Text = vergleich });
        return satz;
    }

    // ── Gespeicherte Werte zurücklesen ─────────────────────────────────────────────────────

    private sealed record ScanValue(string Text, decimal? Number, DateOnly? Date);

    /// <summary>
    /// Bringt gespeicherte Werte und Korrekturen aus der Maske zusammen.
    /// </summary>
    /// <remarks>
    /// Beide werden mit derselben Regel gelesen wie beim ersten Mal. Eine von Hand eingetippte
    /// „13.240,55 EUR“ muss dieselbe Zahl ergeben wie die gelesene — sonst hinge der
    /// Vermögenswert daran, wer ihn eingetragen hat.
    /// </remarks>
    private static Dictionary<string, ScanValue> Values(
        DocumentKind art,
        List<DocumentExtraction> gespeichert,
        IReadOnlyDictionary<string, string>? korrekturen)
    {
        var werte = new Dictionary<string, ScanValue>(StringComparer.Ordinal);

        foreach (var regel in art.Fields)
        {
            var roh = korrekturen?.GetValueOrDefault(regel.Key)
                      ?? gespeichert.FirstOrDefault(g => g.FieldKey == regel.Key)?.Value;

            if (roh is not { Length: > 0 })
            {
                continue;
            }

            var gelesen = DocumentFieldExtractor.Read(regel, roh);
            werte[regel.Key] = new ScanValue(gelesen?.Raw ?? roh.Trim(), gelesen?.Number, gelesen?.Date);
        }

        return werte;
    }

    /// <summary>Wie der Typ ein Feld nennt.</summary>
    private static string Label(DocumentKind art, string key)
        => art.Fields.FirstOrDefault(f => f.Key == key)?.Label ?? key;

    private static string? Join(string? a, string? b)
    {
        var teile = new[] { a, b }.Where(t => t is { Length: > 0 });
        var text = string.Join(" · ", teile);
        return text.Length == 0 ? null : text;
    }

    private static DateOnly? Date(IReadOnlyList<ReadValue> werte, string key)
        => werte.FirstOrDefault(w => w.Rule.Key == key)?.Date;

    private static string? Text(IReadOnlyList<ReadValue> werte, string key)
        => werte.FirstOrDefault(w => w.Rule.Key == key)?.Raw;
}
