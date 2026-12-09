using FinanzApp.Api.Data;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Application;

/// <summary>
/// Sieht Schreiben daraufhin durch, ob sie etwas verlangen.
/// </summary>
/// <remarks>
/// <para>Die zweite Schicht hinter den Leseregeln. Jene erkennen eine Forderung an einem Wort
/// — „fällig“, „zahlbar bis“ — und finden damit Bescheide und Rechnungen. Was frei formuliert
/// ist, finden sie nicht: „Bitte stellen Sie Ihren Lastschrifteinzug auf das neue Konto um“
/// enthält keines ihrer Wörter und verlangt trotzdem etwas.</para>
/// <para><b>Das Modell findet, es entscheidet nicht.</b> Es gibt eine Zeile zurück, nie einen
/// Wert. Ob die Zeile echt ist, prüft <see cref="ActionEvidence"/> am gespeicherten Text; was
/// dort nicht vorkommt, wird verworfen, ohne dass jemand abwägen müsste, wie glaubwürdig es
/// klingt. Das Datum aus der Zeile liest derselbe Leser wie überall sonst.</para>
/// <para>Gefundenes wird als <see cref="Data.Entities.Document.ActionFromModel"/> gekennzeichnet.
/// Die Zeile ist so geprüft wie jede andere — schwächer ist nur der Grund, sie für eine
/// Forderung zu halten, und wer den Vorgang liest, soll das wissen.</para>
/// </remarks>
public sealed class DocumentActionService(
    FinanzAppDbContext db,
    IDocumentActionFinder finder,
    IClock clock,
    ILogger<DocumentActionService> log)
{
    /// <summary>
    /// Belegarten, die von sich aus nichts verlangen.
    /// </summary>
    /// <remarks>
    /// Aus den Arten selbst zusammengesetzt und nicht hier aufgezählt: Wer eine neue Art
    /// anlegt, entscheidet dort, ob sie berichtet oder verlangt, und muss diese Stelle nicht
    /// kennen. Der Kontoauszug kommt dazu, weil seine Kennung nicht aus der Artenliste stammt,
    /// sondern aus dem Import.
    /// </remarks>
    private static readonly HashSet<string> Mitteilungen =
    [
        .. DocumentKindLibrary.All.Where(art => art.IsNotice).Select(art => art.Key),
        StatementKind.Key,
    ];

    /// <summary>
    /// Sieht einen einzelnen Beleg durch. <c>true</c>, wenn er etwas verlangt.
    /// </summary>
    /// <remarks>
    /// Auch ein Beleg, der nichts verlangt, wird vermerkt — mit einer leeren Zeile. Sonst ginge
    /// er bei jedem Durchlauf erneut durch das Modell, und die Zahl der offenen Belege stünde
    /// für immer still.
    /// </remarks>
    public async Task<bool> ExamineAsync(int documentId, CancellationToken ct = default)
    {
        if (!finder.Available)
        {
            return false;
        }

        var dokument = await db.Documents.FirstOrDefaultAsync(d => d.Id == documentId, ct);

        if (dokument is null
            || dokument.ActionLine is not null
            || dokument.ContentText is not { Length: > 0 } text)
        {
            return false;
        }

        // Eine erkannte Mitteilung geht gar nicht erst durch das Modell. Ein Statusreport
        // berichtet einen Stand, ein Kontoauszug eine Reihe von Buchungen — sie verlangen
        // nichts, und das ist bekannt, weil die Art erkannt wurde.
        //
        // Das spart nicht nur Zeit. Gerade an solchen Belegen irrt ein Modell am ehesten: Sie
        // sind voll von Daten und Beträgen in Sätzen, die wie Forderungen klingen und keine
        // sind.
        if (dokument.ScanKind is { Length: > 0 } art && Mitteilungen.Contains(art))
        {
            // Ohne Modellnamen: Hier hat keines geantwortet, die Art allein hat entschieden.
            // Stünde dort trotzdem einer, behauptete der Vermerk eine Durchsicht, die nie
            // stattfand — und nach einem Modellwechsel bliebe der Beleg zu Unrecht liegen.
            await VermerkeAsync(dokument, string.Empty, due: null, vomModell: false, ct);
            return false;
        }

        var befund = await finder.FindActionLineAsync(text, ct);

        // **Der Fehllauf vermerkt nichts.** Bis zum 09.12.2026 sahen „nichts gefunden" und
        // „nicht erreichbar" hier gleich aus: Beide schrieben den Vermerk „nachgesehen, nichts
        // dabei", und der Beleg ging nie wieder durch das Modell. In der echten Ablage trugen
        // 112 von 194 Belegen diesen Vermerk, und niemand konnte sagen, wie viele davon ein
        // Modell je gesehen hatte.
        //
        // Jetzt bleibt der Beleg ungesehen und kommt beim nächsten Durchlauf wieder dran. Der
        // Preis ist, dass ein dauerhaft totes Modell jeden Lauf von vorn beginnen lässt — und
        // genau das ist richtig: Ein Bestand, der ungeprüft ist, soll auch ungeprüft aussehen.
        if (!befund.Reached)
        {
            return false;
        }

        if (befund.Line is not { Length: > 0 })
        {
            await VermerkeAsync(dokument, string.Empty, due: null, vomModell: true, ct);
            return false;
        }

        var behauptet = befund.Line;

        // Mit dem Datum des Belegs, damit „innerhalb von 14 Tagen“ einen Tag ergibt. Fehlt es,
        // bleibt der Satz ohne Termin — gerechnet wird nur ab einem Anfang, der dasteht.
        if (ActionEvidence.Verify(text, behauptet, clock.Today, dokument.DocumentDate)
            is not { } gefunden)
        {
            log.LogInformation(
                "Beleg {Id}: Das Modell nannte einen Satz, der so nicht im Beleg steht. "
                    + "Verworfen: {Satz}",
                documentId, ActionEvidence.ForLog(behauptet));

            await VermerkeAsync(dokument, string.Empty, due: null, vomModell: true, ct);
            return false;
        }

        log.LogInformation(
            "Beleg {Id} verlangt etwas ({Termin}): {Satz}",
            documentId, ActionEvidence.Format(gefunden.Due), ActionEvidence.ForLog(gefunden.Line));

        await VermerkeAsync(dokument, gefunden.Line, gefunden.Due, vomModell: true, ct);
        return true;
    }

    /// <summary>
    /// Sieht den Bestand durch, in Schüben.
    /// </summary>
    /// <remarks>
    /// <para>Mit Obergrenze, wie das Nachholen des Textes: Jeder Beleg kostet das Modell ein
    /// bis zwei Sekunden, und eine Anfrage, die Minuten braucht, bricht unterwegs ab.</para>
    /// <para>Die neuesten zuerst. Ein Schreiben von gestern kann noch eine Frist haben; eines
    /// von 2019 hat seine längst hinter sich, und wer abbricht, hat dann wenigstens das
    /// Wichtige gesehen.</para>
    /// </remarks>
    public async Task<ActionScanResultDto> ScanAsync(int limit = 20, CancellationToken ct = default)
    {
        if (!finder.Available)
        {
            return new ActionScanResultDto
            {
                Verfuegbar = false,
                Durchgesehen = 0,
                Gefunden = 0,
                Offen = await OpenCountAsync(ct),
            };
        }

        var offen = await db.Documents.AsNoTracking()
            .Where(d => d.ActionLine == null && d.ContentText != null && d.ContentText != "")
            .OrderByDescending(d => d.DocumentDate)
            .ThenByDescending(d => d.Id)
            .Select(d => d.Id)
            .Take(limit)
            .ToListAsync(ct);

        var gefunden = 0;

        foreach (var id in offen)
        {
            if (await ExamineAsync(id, ct))
            {
                gefunden++;
            }
        }

        // Durchgesehen ist, was danach einen Vermerk trägt — nicht, was vorgelegt wurde. Die
        // Differenz sind die Belege, bei denen das Modell nicht antwortete; sie stehen noch
        // offen, und wer den Lauf angestoßen hat, soll das sehen und nicht raten müssen,
        // warum die offene Zahl nicht sinkt.
        var durchgesehen = await db.Documents.AsNoTracking()
            .CountAsync(d => offen.Contains(d.Id) && d.ActionLine != null, ct);

        return new ActionScanResultDto
        {
            Verfuegbar = true,
            Durchgesehen = durchgesehen,
            Gefunden = gefunden,
            Gescheitert = offen.Count - durchgesehen,
            Modell = finder.ModelName,
            Offen = await OpenCountAsync(ct),
        };
    }

    /// <summary>Wie viele Belege noch niemand durchgesehen hat.</summary>
    public Task<int> OpenCountAsync(CancellationToken ct = default)
        => db.Documents.AsNoTracking()
            .CountAsync(d => d.ActionLine == null && d.ContentText != null && d.ContentText != "", ct);

    /// <summary>
    /// Den Befund am Beleg festhalten.
    /// </summary>
    /// <param name="vomModell">
    /// Ob ein Modell diesen Beleg wirklich gesehen hat. Falsch für eine erkannte Mitteilung,
    /// die an ihrer Art abgehakt wird, ohne dass eine Frage gestellt wurde.
    /// </param>
    private async Task VermerkeAsync(
        Data.Entities.Document dokument,
        string zeile,
        DateOnly? due,
        bool vomModell,
        CancellationToken ct)
    {
        dokument.ActionLine = zeile;
        dokument.DueDate = due;
        dokument.ActionFromModel = zeile.Length > 0;

        // Die Herkunft an jedem Vermerk, den ein Modell verantwortet — auch am leeren:
        // „verlangt nichts" ist eine Aussage, und wer sie getroffen hat, gehört dazu.
        dokument.ActionModel = vomModell && finder.ModelName is { Length: > 0 } name
            ? name
            : null;

        dokument.ActionCheckedAt = vomModell ? clock.Now : null;
        dokument.UpdatedAt = clock.Now;

        await db.SaveChangesAsync(ct);
    }
}
