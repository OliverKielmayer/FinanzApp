using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Application;

/// <summary>
/// Der Scaneingang — ein Posteingang für Belege, die noch niemand eingeordnet hat.
/// </summary>
/// <remarks>
/// <para>Der Unterschied zum Einzelbeleg ist der Punkt: gescannt wird stapelweise, eingeordnet
/// wird später. Ein Beleg bleibt hier stehen, bis <b>Typ und Objekt</b> bestätigt sind. Ohne
/// diese Schwelle verschwände er in der Ablage, ohne dass jemand entschieden hätte, wozu er
/// gehört — und genau solche Dokumente findet später niemand wieder.</para>
/// <para>Die Datei liegt bereits im Dokumentordner; was fehlt, ist ihre Bedeutung.</para>
/// </remarks>
public sealed class ScanInboxService(FinanzAppDbContext db, DocumentService documents, IClock clock)
{
    public async Task<ScanInboxDto> GetAsync(CancellationToken ct = default)
    {
        var rows = await db.ScanInbox.AsNoTracking()
            .Include(x => x.Document)
            .Where(x => x.FiledAt == null)
            .OrderBy(x => x.CreatedAt)
            .ToListAsync(ct);

        // Wie viele gelesene Werte je Beleg noch niemand bestätigt hat — in einem Zug für
        // alle. „Wegräumen“ fragt danach, statt sie stillschweigend liegen zu lassen.
        var belege = rows.Select(x => x.DocumentId).Distinct().ToList();

        var offen = await db.DocumentExtractions
            .Where(x => belege.Contains(x.DocumentId) && !x.Confirmed)
            .GroupBy(x => x.DocumentId)
            .Select(g => new { g.Key, Anzahl = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Anzahl, ct);

        // Die Namen der vorhandenen Belege in einem Zug. Ein Verweis auf eine Nummer wäre für
        // den Leser nichts wert — er will wissen, welches Schreiben er schon hat.
        var verdächtig = rows.Select(x => x.DuplicateOfDocumentId).OfType<int>().Distinct().ToList();

        var namen = verdächtig.Count == 0
            ? new Dictionary<int, string>()
            : await db.Documents.AsNoTracking()
                .Where(d => verdächtig.Contains(d.Id))
                .ToDictionaryAsync(d => d.Id, d => d.Title, ct);

        // Die gepflegten Typen, Name auf Kennung. Einmal geladen statt je Zeile gefragt.
        //
        // Die Kennung steht bewusst daneben: Ohne sie könnte die Zeile den Vorschlag nur
        // benennen, nicht eintragen — und genau das war der Grund, warum der Benutzer für eine
        // Auskunft, die hier vorliegt, erst auf einen anderen Schirm musste.
        //
        // „Der erste gewinnt“ ist kein Behelf: Der eindeutige Index steht auf
        // (Haushalt, Name) und unterscheidet Groß- und Kleinschreibung, dieser Vergleich nicht.
        // Zwei Typen, die sich nur darin unterscheiden, sind also möglich; sie galten auch
        // vorher schon als derselbe.
        var typen = new Dictionary<string, (int Id, DocumentArea? Area)>(
            StringComparer.OrdinalIgnoreCase);

        foreach (var art in await db.DocumentTypes.AsNoTracking()
                     .Where(t => !t.IsRetired)
                     .Select(t => new { t.Name, t.Id, t.Area })
                     .ToListAsync(ct))
        {
            typen.TryAdd(art.Name, (art.Id, art.Area));
        }

        // Woran die Belege schon hängen. Einmal gefragt und zweimal gebraucht: Der Schirm zeigt
        // es an, und der Vorschlag aus einer gelernten Regel schweigt, wo es schon eine Tatsache
        // gibt. Zwei Abfragen derselben Frage liefen auseinander, sobald eine von beiden
        // nachzieht und die andere nicht.
        var bestehend = await BestehendeZieleAsync(rows, ct);
        var ziele = await AbgeleiteteZieleAsync(rows, bestehend, ct);

        return new ScanInboxDto
        {
            WaitingCount = rows.Count,
            Items =
            [
                .. rows.Select(x =>
                {
                    // Einmal fragen, dreimal verwenden. Vorher stand der Aufruf dreifach in der
                    // Zuweisung — und er liest den ganzen Belegtext, bei einem Versicherungsschein
                    // zweihundertdreißigtausend Zeichen.
                    var geraten = Vorschlag(x.Document);

                    // Wer den Namen sagt: die Leseregel oder das Sprachmodell.
                    //
                    // Die Reihenfolge ist gemessen und nicht geraten. Eine eigene Leseregel
                    // steht vorn: Jede ist an echten Blättern geeicht, und ihre Wörter stehen
                    // auf dem Blatt. Die Auffangregel steht hinten, denn sie greift per Bauart
                    // genau dann, wenn nichts Genaueres passte — sie sagt nicht „das ist eine
                    // Rechnung“, sondern „ich weiß es nicht“.
                    //
                    // Dazwischen das Modell. Die Regeln kennen eine Handvoll Arten; der
                    // Haushalt führt ein Vielfaches, und die deutliche Mehrheit der schon
                    // abgelegten Belege trägt eine Art, die keine Regel je nennen könnte.
                    var artname = geraten is { IsFallback: false } eigen
                        ? eigen.TypeName
                        : x.ReadType ?? geraten?.TypeName;

                    // Der gepflegte Typ, falls der Haushalt ihn führt. Er entscheidet beides:
                    // ob sich der Vorschlag eintragen lässt, und wohin der Beleg dabei wandert.
                    var gepflegt = artname is { } g && typen.TryGetValue(g, out var art)
                        ? art
                        : default((int Id, DocumentArea? Area)?);

                    return new ScanInboxItemDto
                    {
                        Id = x.Id,
                        DocumentId = x.DocumentId,
                        FileName = x.Document?.FileName ?? "Beleg",
                        Title = x.Document?.Title ?? x.Document?.FileName ?? "Beleg",
                        Sender = x.Sender,
                        TargetName = x.TargetName,
                        PageCount = x.PageCount,
                        Source = x.Document?.Source ?? IntakeSource.None,
                        Recognised = x.Recognised,
                        CanTakeValues = x.Document != null && x.Document.ScanKind != null,
                        ValuesHref = ValuesHref(x.Document),
                        ValuesLabel = ScanReview.Label(x.Document?.ScanKind),
                        UnconfirmedValues = offen.GetValueOrDefault(x.DocumentId),
                        DuplicateOfDocumentId = x.DuplicateOfDocumentId,
                        DuplicateOfTitle = x.DuplicateOfDocumentId is { } vorhanden
                                           && namen.TryGetValue(vorhanden, out var name)
                            ? name
                            : null,

                        // Nur für das Unerkannte. Wo eine Leseregel gegriffen hat, steht der Typ
                        // schon fest, und ein zweiter Vorschlag daneben wäre ein Widerspruch.
                        SuggestedType = artname,

                        // Die Herkunft des Namens, der gewonnen hat — nicht, ob eine Lesung
                        // vorliegt. Wo eine eigene Regel sprach, steht ihr Name da, auch wenn
                        // das Modell danebenstand und etwas anderes sagte.
                        SuggestedByReading =
                            geraten is not { IsFallback: false } && x.ReadType is { Length: > 0 },

                        // Der Bereich des gepflegten Typs, nicht der der Regel. „Ablage unter
                        // Wohnen“ ist eine Zusage darüber, wo der Beleg gleich liegt — und
                        // gelegt wird er nach dem Typ. Beim Stromvertrag gingen die beiden
                        // auseinander: Die Regel sagt Wohnen, der Haushalt führt „Vertrag“
                        // unter Sonstiges, und dort landete der Beleg auch.
                        //
                        // Ohne gepflegten Typ bleibt der Bereich der Regel stehen. Dann ist er
                        // keine Zusage mehr, sondern der Vorschlag für den Typ, den es erst
                        // anzulegen gilt.
                        // Der Bereich folgt dem Namen, der gewonnen hat. Würde er an der
                        // Regel hängen, sagte die Zeile „Ablage unter Sonstiges“, während der
                        // Beleg nach der gelesenen Art unter Wohnen landet.
                        //
                        // Und seit dem 02.01.2027 kann der gepflegte Typ gar keinen Bereich
                        // nennen. Dann steht hier nichts, und die Zeile sagt nur die Art —
                        // eine Ablage unter „Sonstiges“ zu versprechen, wäre eine Zusage über
                        // einen Ort, den niemand gewählt hat.
                        SuggestedArea = gepflegt is { } gf
                            ? gf.Area is { } gb ? DocumentPathService.FolderFor(gb) : null
                            : geraten is { } v ? DocumentPathService.FolderFor(v.Area) : null,

                        // Ob es den Typ gibt, sagt die Kennung selbst — „vorhanden“ und
                        // „eintragbar“ sind sonst zwei Wahrheiten über dasselbe, und die eine
                        // könnte der anderen davonlaufen.
                        SuggestedTypeId = gepflegt?.Id,
                        SuggestedTarget = ziele.GetValueOrDefault(x.Id),
                        LinkedTargets = bestehend.GetValueOrDefault(x.DocumentId) ?? [],
                        ArrivedOn = DateOnly.FromDateTime(x.CreatedAt),
                    };
                }),
            ],
        };
    }

    /// <summary>
    /// Ob Post von diesem Absender nachweislich an mehr als ein Objekt gegangen ist.
    /// </summary>
    /// <remarks>
    /// <para>Gefragt wird mit <em>derselben</em> Regel, mit der der Vorschlag später greifen
    /// würde: Wen das Muster trifft, der zählt. Eine engere Frage ließe Regeln entstehen, die
    /// breiter wirken, als sie geprüft wurden.</para>
    /// <para>Ein einziger abweichender Beleg genügt. Das ist streng, und es soll streng sein:
    /// Der Schaden einer falschen Ablage ist nicht die falsche Zeile, sondern dass niemand sie
    /// sucht. Wer eine alte Fehlablage berichtigt, macht den Absender damit wieder eindeutig,
    /// und die Regel entsteht beim nächsten Beleg von selbst.</para>
    /// </remarks>
    private async Task<bool> UneinigAsync(
        string muster, LinkTargetType art, int ziel, CancellationToken ct)
    {
        var absender = await db.ScanInbox.AsNoTracking()
            .Where(x => x.Sender != null)
            .Select(x => new { x.DocumentId, x.Sender })
            .ToListAsync(ct);

        var belege = absender
            .Where(x => Filing.Matches(x.Sender!, muster))
            .Select(x => x.DocumentId)
            .Distinct()
            .ToList();

        if (belege.Count == 0)
        {
            return false;
        }

        return await db.DocumentLinks.AsNoTracking()
            .AnyAsync(l => belege.Contains(l.DocumentId)
                           && (l.TargetType != art || l.TargetId != ziel), ct);
    }

    /// <summary>
    /// Für welche Eingänge eine gelernte Regel ein Objekt vorschlägt.
    /// </summary>
    /// <remarks>
    /// <para>Vorgeschlagen wird nur, wo noch nichts hängt. Ein Beleg, den eine Leseregel bereits
    /// verknüpft hat, braucht keinen zweiten Vorschlag — der wäre ein Widerspruch neben einer
    /// Tatsache.</para>
    /// <para>Das Objekt wird aufgelöst, bevor der Vorschlag entsteht. Zeigt eine Regel auf
    /// etwas Gelöschtes, entfällt sie still: Ein Vorschlag mit dem Namen „Nicht mehr vorhanden“
    /// wäre schlechter als keiner.</para>
    /// <para>Die Regeln kommen in einem Zug, der Vergleich läuft im Speicher. Ein Präfix an der
    /// Wortgrenze lässt sich in SQL nicht ausdrücken, ohne die Normalisierung zu verdoppeln —
    /// und zwei Fassungen derselben Regel wären eine zu viel.</para>
    /// </remarks>
    /// <summary>
    /// Woran die wartenden Belege schon hängen, Beleg für Beleg.
    /// </summary>
    /// <remarks>
    /// <para>Der Schlüssel ist die Kennung des <em>Dokuments</em> und nicht die des
    /// Eingangs: Verknüpft wird das Dokument, und derselbe Beleg kann den Eingang
    /// mehrfach durchlaufen.</para>
    /// <para>Objekte, deren Name sich nicht mehr auflösen lässt, fallen weg statt namenlos
    /// dazustehen. Ein Punkt ohne Beschriftung sagt dem Leser nichts, das er nicht schon
    /// wüsste, und eine Kennung ist kein Name.</para>
    /// <para>Die Namen werden je Objekt einmal geholt, nicht je Beleg. Hängen zwölf
    /// Rechnungen am selben Vertrag, ist das eine Abfrage und nicht zwölf.</para>
    /// </remarks>
    private async Task<Dictionary<int, List<LinkedTargetDto>>> BestehendeZieleAsync(
        List<ScanInboxItem> rows, CancellationToken ct)
    {
        var belege = rows.Select(x => x.DocumentId).Distinct().ToList();
        if (belege.Count == 0)
        {
            return [];
        }

        var kanten = await db.DocumentLinks.AsNoTracking()
            .Where(l => belege.Contains(l.DocumentId))
            .Select(l => new { l.DocumentId, l.TargetType, l.TargetId })
            .ToListAsync(ct);

        if (kanten.Count == 0)
        {
            return [];
        }

        var namen = new Dictionary<(LinkTargetType, int), string?>();
        var ergebnis = new Dictionary<int, List<LinkedTargetDto>>();

        foreach (var kante in kanten)
        {
            var schluessel = (kante.TargetType, kante.TargetId);
            if (!namen.TryGetValue(schluessel, out var name))
            {
                name = await documents.TargetLabelAsync(kante.TargetType, kante.TargetId, ct);
                namen[schluessel] = name;
            }

            if (name is not { Length: > 0 })
            {
                continue;
            }

            if (!ergebnis.TryGetValue(kante.DocumentId, out var liste))
            {
                liste = [];
                ergebnis[kante.DocumentId] = liste;
            }

            liste.Add(new LinkedTargetDto
            {
                TargetType = kante.TargetType,
                TargetId = kante.TargetId,
                Label = name,
                TargetLabel = ObjectLabelService.TargetLabel(kante.TargetType),
            });
        }

        return ergebnis;
    }

    private async Task<Dictionary<int, SuggestedTargetDto>> AbgeleiteteZieleAsync(
        List<ScanInboxItem> rows,
        Dictionary<int, List<LinkedTargetDto>> bestehend,
        CancellationToken ct)
    {
        // Wo schon etwas hängt, steht eine Tatsache. Daneben gehört keine Vermutung —
        // und der Schirm zeigt die Tatsache ohnehin an.
        var offen = rows.Where(x => !bestehend.ContainsKey(x.DocumentId)).ToList();
        if (offen.Count == 0)
        {
            return [];
        }

        var namen = new Dictionary<(LinkTargetType, int), string?>();
        var ergebnis = new Dictionary<int, SuggestedTargetDto>();

        // Erst der Beweis, dann die Vermutung. Eine Bestellnummer, die auf dem Beleg und im
        // Verwendungszweck steht, sagt mehr als eine gelernte Absenderregel — und wo sie
        // greift, soll keine Regel sie überschreiben.
        await AusBestellnummernAsync(offen, ergebnis, ct);

        var nachRegel = offen.Where(x => x.Sender is { Length: > 0 }
                                      && !ergebnis.ContainsKey(x.Id)).ToList();
        if (nachRegel.Count == 0)
        {
            return ergebnis;
        }

        var regeln = await db.FilingRules.AsNoTracking().ToListAsync(ct);

        foreach (var eingang in nachRegel)
        {
            var regel = regeln.FirstOrDefault(r => Filing.Matches(eingang.Sender!, r.SenderPattern));
            if (regel is null)
            {
                continue;
            }

            var schluessel = (regel.TargetType, regel.TargetId);
            if (!namen.TryGetValue(schluessel, out var name))
            {
                name = await documents.TargetLabelAsync(regel.TargetType, regel.TargetId, ct);
                namen[schluessel] = name;
            }

            if (name is not { Length: > 0 })
            {
                continue;
            }

            ergebnis[eingang.Id] = new SuggestedTargetDto
            {
                TargetType = regel.TargetType,
                TargetId = regel.TargetId,
                Label = name,
                TargetLabel = ObjectLabelService.TargetLabel(regel.TargetType),
                LearnedOn = DateOnly.FromDateTime(regel.LearnedAt),
            };
        }

        await AusGelesenemAbsenderAsync(nachRegel, ergebnis, namen, ct);

        return ergebnis;
    }

    /// <summary>
    /// Vorschläge aus dem gelesenen Absender, wo sonst nichts dasteht.
    /// </summary>
    /// <remarks>
    /// <para><b>Die schwächste der drei Herkünfte, darum zuletzt.</b> Eine Bestellnummer, die
    /// auf Beleg und Buchung steht, ist ein Beweis. Eine gelernte Regel ist eine Entscheidung,
    /// die ein Mensch schon einmal getroffen hat. Dieser hier beruht nur darauf, dass ein Name
    /// vom Blatt in der Ablage genau ein Objekt trifft — und wo eine der beiden stärkeren
    /// Herkünfte etwas sagt, hat er zu schweigen.</para>
    /// <para><b>Gesucht wird hier nichts.</b> Der Treffer steht schon an der Zeile; der
    /// Hintergrundleser hat ihn beim Lesen ermittelt. Die Suche je Zeile und Aufruf zu
    /// wiederholen machte den Posteingang mit jedem wartenden Beleg langsamer, und das
    /// Ergebnis wäre dasselbe.</para>
    /// <para><b>Ohne Namen kein Vorschlag.</b> Ein Objekt kann inzwischen gelöscht sein. Dann
    /// steht die Kennung noch an der Zeile und zeigt auf nichts — eine Zeile, die ein Objekt
    /// nennt, das es nicht gibt, ist schlimmer als eine ohne Vorschlag.</para>
    /// </remarks>
    private async Task AusGelesenemAbsenderAsync(
        List<ScanInboxItem> offen,
        Dictionary<int, SuggestedTargetDto> ergebnis,
        Dictionary<(LinkTargetType, int), string?> namen,
        CancellationToken ct)
    {
        foreach (var eingang in offen)
        {
            if (ergebnis.ContainsKey(eingang.Id)
                || eingang.ReadTargetType is not { } art
                || eingang.ReadTargetId is not { } kennung)
            {
                continue;
            }

            var schluessel = (art, kennung);
            if (!namen.TryGetValue(schluessel, out var name))
            {
                name = await documents.TargetLabelAsync(art, kennung, ct);
                namen[schluessel] = name;
            }

            if (name is not { Length: > 0 })
            {
                continue;
            }

            ergebnis[eingang.Id] = new SuggestedTargetDto
            {
                TargetType = art,
                TargetId = kennung,
                Label = name,
                TargetLabel = ObjectLabelService.TargetLabel(art),
                ReadSender = eingang.Sender,
            };
        }
    }

    /// <summary>
    /// Vorschläge aus einer Bestellnummer, die Beleg und Buchung gemeinsam nennen.
    /// </summary>
    /// <remarks>
    /// <para><b>Ein Beweis, keine Vermutung.</b> Ein Versandhändler schreibt dieselbe Nummer
    /// auf die Rechnung und in den Verwendungszweck der Lastschrift. Bisher fand die Anwendung
    /// das nicht: Im echten Bestand stehen Dutzende solcher Buchungen und dazu Rechnungen —
    /// und <em>keine einzige</em> war verknüpft, obwohl die Nummer in beidem steht.</para>
    /// <para><b>Genau eine Buchung, sonst keine.</b> Tragen mehrere Buchungen dieselbe Nummer,
    /// entscheidet ein Mensch. Das ist kein Übervorsicht: Zu einer Bestellung gehören oft eine
    /// Belastung und eine Gutschrift, und die falsche von beiden vorzuschlagen wäre schlimmer
    /// als gar nichts vorzuschlagen — ein bestätigter Vorschlag sieht aus wie eine geprüfte
    /// Zuordnung.</para>
    /// <para><b>Warum alle Buchungen geladen werden.</b> Die Nummer steht mitten im
    /// Verwendungszweck, und eine Suche danach über mehrere Nummern lässt sich nicht in eine
    /// Abfrage übersetzen. Geladen wird nur, wenn ein Beleg überhaupt eine Bestellnummer trägt
    /// — im Regelfall gar nicht —, und nur vier Spalten.</para>
    /// </remarks>
    private async Task AusBestellnummernAsync(
        List<ScanInboxItem> offen,
        Dictionary<int, SuggestedTargetDto> ergebnis,
        CancellationToken ct)
    {
        var jeBeleg = new Dictionary<int, IReadOnlySet<string>>();
        foreach (var eingang in offen)
        {
            var nummern = OrderNumberMatching.In(eingang.Document?.ContentText);
            if (nummern.Count > 0)
            {
                jeBeleg[eingang.Id] = nummern;
            }
        }

        if (jeBeleg.Count == 0)
        {
            return;
        }

        var buchungen = await db.Transactions.AsNoTracking()
            .Where(t => t.Purpose != null && t.Purpose != "")
            .Select(t => new { t.Id, t.Purpose, t.Payee, t.BookingDate })
            .ToListAsync(ct);

        // Nummer -> Buchungen. Einmal gebaut und für jeden Beleg benutzt: Zwölf Rechnungen
        // derselben Bestellung sind so ein Durchgang und nicht zwölf.
        var nachNummer = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        foreach (var buchung in buchungen)
        {
            foreach (var nummer in OrderNumberMatching.In(buchung.Purpose))
            {
                if (!nachNummer.TryGetValue(nummer, out var liste))
                {
                    liste = [];
                    nachNummer[nummer] = liste;
                }

                liste.Add(buchung.Id);
            }
        }

        if (nachNummer.Count == 0)
        {
            return;
        }

        foreach (var (eingangId, nummern) in jeBeleg)
        {
            foreach (var nummer in nummern)
            {
                if (!nachNummer.TryGetValue(nummer, out var treffer) || treffer.Count != 1)
                {
                    continue;
                }

                var name = await documents.TargetLabelAsync(
                    LinkTargetType.Transaction, treffer[0], ct);
                if (name is not { Length: > 0 })
                {
                    continue;
                }

                ergebnis[eingangId] = new SuggestedTargetDto
                {
                    TargetType = LinkTargetType.Transaction,
                    TargetId = treffer[0],
                    Label = name,
                    TargetLabel = ObjectLabelService.TargetLabel(LinkTargetType.Transaction),
                    OrderNumber = nummer,
                };
                break;
            }
        }
    }

    /// <summary>Der Prüfschritt, der zu diesem Dokument passt.</summary>
    /// <remarks>
    /// Welcher es ist, entscheidet <see cref="ScanReview"/> — dieselbe Weiche wie am Beleg
    /// selbst. Auch ohne Leseabdruck führt ein Weg dorthin: die Nachschau liest die Datei mit den
    /// Regeln von heute und erkennt die Art dabei neu. Sonst bliebe ein Beleg, der vor einer
    /// neuen Leseregel hereinkam, für immer stumm.
    /// </remarks>
    private static string? ValuesHref(Document? document)
        => document is null ? null : ScanReview.Href(document.ScanKind, document.Id);

    /// <summary>Nimmt einen bereits abgelegten Beleg in den Eingang auf.</summary>
    /// <param name="duplicateOf">
    /// Das Dokument, das denselben Beleg schon trägt — die Ablage hätte beiden denselben Namen
    /// gegeben. Der Eintrag entsteht trotzdem: es kann eine berichtigte Fassung sein, und was
    /// davon gilt, entscheidet kein Dienst.
    /// </param>
    public async Task<int> AddAsync(
        int documentId, string? sender, string? targetName, int? pageCount, bool recognised,
        int? duplicateOf = null, CancellationToken ct = default)
    {
        var item = new ScanInboxItem
        {
            DocumentId = documentId,
            Sender = sender,
            TargetName = targetName,
            PageCount = pageCount,
            Recognised = recognised,
            DuplicateOfDocumentId = duplicateOf,
            CreatedAt = clock.Now,
        };

        db.ScanInbox.Add(item);
        await db.SaveChangesAsync(ct);
        return item.Id;
    }

    /// <summary>
    /// Was der Text vermuten lässt — nur, wenn keine Leseregel gegriffen hat.
    /// </summary>
    /// <remarks>
    /// Gerechnet statt gespeichert. Der Text steht ohnehin am Dokument; eine zweite Spalte für
    /// die Vermutung liefe den Regeln davon, sobald jemand eine ändert.
    /// </remarks>
    private static FilingSuggestion? Vorschlag(Document? dokument)
        => dokument is { ScanKind: null }
            ? FilingSuggestions.For(dokument.ContentText)
            : null;

    /// <summary>
    /// Trägt Typ und Objekt nach und räumt den Beleg damit weg.
    /// </summary>
    /// <remarks>
    /// <para>Der Weg für alles, was die Erkennung nicht selbst hinbekommen hat — ein Scan ohne
    /// Textebene, eine Rechnung, für die es keine Leseregel gibt, ein Beleg zu einem Vertrag,
    /// den es in der Anwendung noch nicht gibt. Er endet dort, wo der erkannte Beleg auch
    /// endet: eingeordnet und aus dem Eingang verschwunden.</para>
    /// <para>Der <see cref="Document.Area">Bereich</see> wird gewählt; ohne Wahl gilt der
    /// Vorschlag der Art (<see cref="AssignScanInboxRequest.Area"/>). Die Datei
    /// zieht mit: eine Einlieferung ohne erkanntes Objekt liegt unter „Unbekannt“, und bliebe sie
    /// dort, behauptete der Ordner nach dem Zuordnen etwas, das nicht mehr stimmt. Dass sich ein
    /// Pfad damit ändert, ist der Preis — wer im Dateimanager sucht, fände den Beleg sonst nicht
    /// bei seinem Vertrag.</para>
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// Der Dokumenttyp oder das Zielobjekt gibt es im eigenen Haushalt nicht.
    /// </exception>
    public async Task<bool> AssignAsync(
        int id, AssignScanInboxRequest request, CancellationToken ct = default)
    {
        var item = await db.ScanInbox.FirstOrDefaultAsync(x => x.Id == id && x.FiledAt == null, ct);
        if (item is null)
        {
            return false;
        }

        // Art und Kennung gehören zusammen. Die halbe Angabe wäre ein Ziel, das es nicht gibt,
        // und sie fiele erst beim Verknüpfen auf — da stünde der Typ schon.
        if (request.TargetType is null != request.TargetId is null)
        {
            throw new ArgumentException("Ein Objekt braucht Art und Kennung — oder keines von beidem.");
        }

        var typ = await db.DocumentTypes.FirstOrDefaultAsync(
                      t => t.Id == request.DocumentTypeId && !t.IsRetired, ct)
                  ?? throw new ArgumentException("Diesen Dokumenttyp gibt es nicht.");

        var dokument = await db.Documents.FirstOrDefaultAsync(d => d.Id == item.DocumentId, ct);
        if (dokument is null)
        {
            return false;
        }

        // Der Bereich, in den der Beleg wirklich geht. Gewaehlt schlaegt vorgeschlagen:
        // Die Art sagt, was das Blatt ist, nicht wo es liegt. Wo nichts gewaehlt wurde,
        // gilt weiter ihr Vorschlag -- so legt der Einklick im Posteingang genau das ab,
        // was er in seiner Zeile vorher nennt.
        //
        // Und wenn beide schweigen, wird nicht abgelegt. Eine Art ohne Bereich ist seit dem
        // 02.01.2027 erlaubt -- eine Kuendigung gehoert ueberallhin. Sie dann nach
        // „Sonstiges“ zu legen, waere genau die stille Entscheidung, gegen die die Wahl
        // gebaut ist: Der Beleg laege irgendwo, und niemand haette es gesagt.
        if ((request.Area ?? typ.Area) is not { } bereich)
        {
            throw new RuleViolationException(
                "Diese Art nennt keinen Bereich. Wähle einen.");
        }

        // Das Fach muss im gewaehlten Bereich haengen. Sonst laege der Beleg in einem
        // Fach, das sein eigener Bereichsfilter nie zeigt -- unerreichbar ausser ueber die
        // Suche. Still zu verwerfen waere schlimmer: Wer ein Fach waehlt und keines bekommt,
        // erfuehre es nie.
        if (request.FolderId is { } fach)
        {
            var passt = await db.DocumentFolders
                .AnyAsync(f => f.Id == fach && f.Area == bereich, ct);

            if (!passt)
            {
                throw new RuleViolationException(
                    "Dieses Fach gehört nicht zu dem gewählten Bereich.");
            }
        }

        // Von hier an wird geschrieben, und vorher war nichts davon geschrieben.
        //
        // Das Verknuepfen stand bis zum 02.01.2027 vor diesen beiden Pruefungen, mit dem
        // Grund: Die Verknuepfung ist selbst die Pruefung, ob es das Ziel ueberhaupt gibt,
        // und andersherum stuende nach einem falschen Ziel ein geaenderter Typ da. Der
        // Grund stimmt -- aber er ordnet Schreibvorgaenge untereinander und sagt nichts
        // darueber, wo die Pruefungen stehen. Sie standen dahinter.
        //
        // Was das kostete, zeigte sich am selben Tag an einem echten Beleg: Die Ablage
        // scheiterte an der Bereichspruefung, die Verknuepfung aber war schon geschrieben.
        // Danach hing der Beleg an seinem Vertrag, lag aber noch im Eingang, ohne Art, ohne
        // Bereich, ohne Fach -- und weil an ihm nun etwas hing, nahm der Pruefschirm seinen
        // Vorschlag zurueck. Ein gescheiterter Versuch hatte den naechsten schwerer gemacht.
        //
        // Die Regel dahinter gilt ueberall: Was werfen kann, wirft, bevor irgendetwas
        // geschrieben ist. Ein Fehlschlag darf nichts hinterlassen.
        var verknuepfung = request.TargetType is { } art && request.TargetId is { } ziel
            ? await documents.LinkAsync(item.DocumentId, art, ziel, ct)
            : null;

        dokument.DocumentTypeId = typ.Id;
        dokument.Area = bereich;
        dokument.FolderId = request.FolderId;
        dokument.UpdatedAt = clock.Now;
        await db.SaveChangesAsync(ct);

        // Und die Datei hinterher: eine Einlieferung ohne erkanntes Objekt legt sie unter
        // „Unbekannt“ ab, und die Art kann aus einem anderen Bereich kommen als die Erkennung
        // geraten hatte. Bliebe die Datei liegen, behauptete der Ordner etwas, das nicht mehr
        // stimmt — und wer im Dateimanager sucht, fände den Beleg nicht bei seinem Vertrag.
        //
        // Ohne Objekt bleibt „Unbekannt“ stehen und nur der Bereich wandert. Das ist keine
        // halbe Ablage: Der Beleg liegt dann sichtbar dort, wo noch etwas offen ist.
        var objekt = verknuepfung is { Label.Length: > 0 } gefunden ? gefunden.Label : null;

        await documents.RefileAsync(item.DocumentId, bereich, objekt, ct);

        // Und der Name hinterher. Ein Scanner nennt jede Seite „Scannen0007“; nach dem Umlegen
        // liegt sie zwar am richtigen Ort, heißt aber weiter so — und im Dateimanager
        // unterscheidet nichts die eine von der nächsten. Ohne Objekt trägt der Name immerhin
        // Art und Datum. Ein gepflegter Name bleibt unangetastet, dieselbe Regel wie beim
        // Umlegen.
        await documents.RenameIfScannedAsync(
            item.DocumentId, typ.Name, objekt ?? string.Empty, dokument.DocumentDate, ct);

        // Und hier lernt die App: Wohin Post von diesem Absender gehört, weiß sie erst, wenn es
        // ihr jemand einmal gezeigt hat. Genau das ist gerade passiert.
        await LerneAblageAsync(item.Sender, request.TargetType, request.TargetId, ct);

        // Über dieselbe Schwelle wie jeder andere Beleg. Die Regel steht einmal, und sie gilt
        // auch für den Weg, der sie gerade erfüllt hat.
        return await FileAsync(id, ct);
    }

    /// <summary>
    /// Merkt sich, wohin Post von diesem Absender gehört.
    /// </summary>
    /// <remarks>
    /// <para>Gelernt wird nur aus einer <b>vollständigen</b> Zuordnung: Wer kein Objekt gewählt
    /// hat, hat nichts über das Objekt gesagt, und „keines“ ist keine Regel — beim nächsten Mal
    /// soll wieder gefragt werden.</para>
    /// <para>Die zweite Zuordnung desselben Absenders an dasselbe Objekt bestätigt die Regel und
    /// frischt ihr Lerndatum auf. An ein <em>anderes</em> Objekt hebt sie die Regel auf, statt
    /// sie zu berichtigen — siehe <see cref="UneinigAsync"/>.</para>
    /// <para>Ohne Absender wird nichts gelernt. Ein Muster aus einer leeren Zeile träfe jeden
    /// Beleg, der ebenfalls keinen Absender trägt — und das sind die unsichersten von allen.</para>
    /// <para><b>Und nichts, wo der Absender uneins ist.</b> Ein Versicherer schickt die
    /// Statusreports für sieben Verträge unter demselben Briefkopf; unterschieden werden sie an
    /// der Vertragsnummer im Text, nicht am Absender. Eine Regel daraus wäre siebenmal von acht
    /// falsch — und zwar still, mit einem vorgewählten Objekt, das plausibel aussieht. Also
    /// vorher nachsehen, wohin Post von diesem Absender sonst noch ging.</para>
    /// </remarks>
    private async Task LerneAblageAsync(
        string? sender, LinkTargetType? targetType, int? targetId, CancellationToken ct)
    {
        if (sender is not { Length: > 0 } absender
            || targetType is not { } art || targetId is not { } ziel)
        {
            return;
        }

        var muster = Filing.RulePatternFor(absender);
        if (muster.Length == 0)
        {
            return;
        }

        if (await UneinigAsync(muster, art, ziel, ct))
        {
            // Eine vorhandene Regel ist damit widerlegt. Sie stehen zu lassen hieße, einen
            // Vorschlag weiterzugeben, von dem die Ablage bereits weiß, dass er nicht trägt.
            var ueberholt = await db.FilingRules.FirstOrDefaultAsync(r => r.SenderPattern == muster, ct);
            if (ueberholt is not null)
            {
                db.FilingRules.Remove(ueberholt);
                await db.SaveChangesAsync(ct);
            }

            return;
        }

        var regel = await db.FilingRules.FirstOrDefaultAsync(r => r.SenderPattern == muster, ct);
        if (regel is null)
        {
            db.FilingRules.Add(new FilingRule
            {
                SenderPattern = muster,
                TargetType = art,
                TargetId = ziel,
                LearnedAt = clock.Now,
            });
        }
        else
        {
            regel.TargetType = art;
            regel.TargetId = ziel;
            regel.LearnedAt = clock.Now;
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Nimmt einen Beleg aus dem Eingang — erst wenn er eine Art trägt.
    /// </summary>
    /// <remarks>
    /// <para>Die Prüfung liegt hier und nicht in der Oberfläche: ein Beleg ohne Art ist nicht
    /// abgelegt, sondern nur weggeklickt, egal über welchen Weg jemand ihn wegräumen will.</para>
    /// <para><b>Ein Objekt wird nicht verlangt.</b> Früher schon — und damit blieb jede Post
    /// liegen, deren Objekt es noch nicht gab oder nie geben wird. Was sie braucht, ist ein
    /// Ablageort und ein Name; woran sie hängt, kann nachgetragen werden und ist in der
    /// Dokumentliste als offener Punkt zu sehen.</para>
    /// </remarks>
    public async Task<bool> FileAsync(int id, CancellationToken ct = default)
    {
        var item = await db.ScanInbox.FirstOrDefaultAsync(x => x.Id == id && x.FiledAt == null, ct);
        if (item is null)
        {
            return false;
        }

        var hasType = await db.Documents.AnyAsync(
            d => d.Id == item.DocumentId && d.DocumentTypeId != null, ct);

        if (!hasType)
        {
            return false;
        }

        item.FiledAt = clock.Now;
        await db.SaveChangesAsync(ct);
        return true;
    }
}
