using FinanzApp.Api.Infrastructure;
using FinanzApp.Api.Data;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Application;

/// <summary>
/// Liest einen wartenden Beleg vorab und legt den Befund an die Eingangszeile.
/// </summary>
/// <remarks>
/// <para>Der Dienst hinter <see cref="Infrastructure.InboxReadWorker"/>, eigens damit sich
/// das Lesen ohne Zeitplan pruefen laesst.</para>
/// <para><b>Was hier steht, ist ein Vorschlag.</b> Abgelegt wird nichts, und eine Regel
/// entsteht auch nicht: Wer aus einer Vermutung eine Regel macht, befestigt den ersten
/// Irrtum. Der Beleg wartet danach genauso wie vorher — nur steht die Art schon da.</para>
/// </remarks>
public sealed class InboxReadService(
    FinanzAppDbContext db,
    DocumentReadingService lesen,
    DocumentService dokumente,
    IClock clock,
    ILogger<InboxReadService> log)
{
    /// <summary>
    /// Liest den Beleg einer Eingangszeile und merkt sich Art und Absender.
    /// </summary>
    /// <returns>Die getroffene Belegart, oder <c>null</c>.</returns>
    /// <remarks>
    /// <para><b>Der Zeitpunkt wird immer gesetzt</b>, auch wenn nichts dabei herauskommt.
    /// Sonst liefe der Leser in jeder Runde erneut ueber dieselben Belege, bei denen er
    /// nichts zu sagen hat — und jeder davon kostet eine Minute, in der ein anderer Beleg
    /// haette gelesen werden koennen.</para>
    /// <para><b>Der Absender wird nur gesetzt, wo keiner steht.</b> Die Einlieferung kann
    /// ihn schon aus den Leseregeln kennen; der steht dann auf einer Zeile des Blattes und
    /// nicht auf einer Vermutung.</para>
    /// <para><b>Und dann wird er gegen die Objektsuche gehalten.</b> Bis zum 02.01.2027 nicht:
    /// Der gelesene Absender wurde hingeschrieben und von niemandem mehr angesehen. Es gab
    /// drei Wege von einem Beleg zu seinem Objekt, und alle drei waren fuer einen Beleg ohne
    /// passende Leseregel zu — die Einlieferung braucht eine erkannte Belegart, die
    /// Ablageregeln brauchen eine gelernte Regel, und die dritte laeuft nur, wenn ein Mensch
    /// den Leseknopf drueckt. So blieben Belege liegen, deren Absender einen Namen trug, den
    /// die Suche auf Anhieb findet.</para>
    /// </remarks>
    public async Task<string?> VorablesenAsync(int eingangId, CancellationToken ct = default)
    {
        if (await db.ScanInbox.FirstOrDefaultAsync(x => x.Id == eingangId, ct)
            is not { FiledAt: null } zeile)
        {
            return null;
        }

        // Von hier an gilt der Beleg als angesehen, wie auch immer es ausgeht. Ein Fehlschlag
        // des Modells ist kein Grund, es in anderthalb Minuten noch einmal zu versuchen:
        // Derselbe Beleg und dasselbe Modell geben dieselbe Antwort.
        zeile.ReadAt = clock.Now;

        string? art = null;

        try
        {
            if (await lesen.ReadAsync(zeile.DocumentId, ct) is { } gelesen)
            {
                var arten = await db.DocumentTypes
                    .AsNoTracking()
                    .Where(t => !t.IsRetired)
                    .Select(t => t.Name)
                    .ToListAsync(ct);

                art = Filing.TypeForWord(arten, gelesen.Kind);
                zeile.ReadType = art;

                if (zeile.Sender is not { Length: > 0 }
                    && gelesen.Sender?.Trim() is { Length: > 0 } absender)
                {
                    zeile.Sender = absender;
                }

                await ZielSuchenAsync(zeile, ct);
            }
        }
        catch (Exception ex)
        {
            // Jede Art von Fehlschlag. Das Modell ist ein fremder Dienst auf einem anderen
            // Rechner; was von dort kommt, darf einen Hintergrunddienst nicht anhalten. Der
            // Zeitpunkt steht schon, der Beleg wartet weiter, und der Knopf am Schirm bleibt.
            log.LogWarning(ex, "Eingang {Eingang} liess sich nicht vorablesen.", eingangId);
        }

        await db.SaveChangesAsync(ct);

        return art;
    }

    /// <summary>
    /// Sucht das Objekt zu einem Absender nach, der schon dasteht.
    /// </summary>
    /// <returns>Ob dabei genau ein Objekt herauskam.</returns>
    /// <remarks>
    /// <para><b>Wozu das neben dem Vorablesen nötig ist.</b> Das Lesen und das Suchen kamen
    /// nicht zugleich in die Anwendung. Ein Beleg, der vorher gelesen wurde, trägt seinen
    /// Absender längst und wird nie wieder gelesen — ohne diesen Weg bliebe er ohne
    /// Vorschlag liegen, obwohl alles dasteht, was die Suche braucht.</para>
    /// <para><b>Das Modell wird dabei nicht gefragt.</b> Der Name steht schon an der Zeile;
    /// den Beleg ein zweites Mal lesen zu lassen käme teurer und brächte dasselbe.</para>
    /// </remarks>
    public async Task<bool> ZielNachtragenAsync(int eingangId, CancellationToken ct = default)
    {
        if (await db.ScanInbox.FirstOrDefaultAsync(x => x.Id == eingangId, ct)
            is not { FiledAt: null } zeile)
        {
            return false;
        }

        await ZielSuchenAsync(zeile, ct);
        await db.SaveChangesAsync(ct);

        return zeile.ReadTargetType is not null;
    }

    /// <summary>
    /// Hält den gelesenen Absender gegen die Objektsuche — und merkt sich den einen Treffer.
    /// </summary>
    /// <remarks>
    /// <para><b>Genau einer, sonst keiner.</b> Trifft der Name zwei Objekte, ist er keine
    /// Auskunft, sondern eine Frage. Hier wird ohne Menschen geschrieben, und was ohne
    /// Aufsicht schreibt, hält sich an das engere Maß — dieselbe Regel wie bei der gelesenen
    /// Belegart.</para>
    /// <para><b>Nur wo nichts steht.</b> Ein schon gemerktes Ziel wird nicht überschrieben:
    /// Das Lesen kann sich wiederholen, der Mensch dazwischen auch etwas getan haben.</para>
    /// <para><b>Gelernt wird nichts.</b> Eine <see cref="Data.Entities.FilingRule"/> entsteht
    /// nur aus einer vollständigen Zuordnung durch einen Menschen. Aus dieser Vermutung eine
    /// zu machen hieße, den ersten Irrtum fest einzubauen — und er träfe danach jeden
    /// weiteren Beleg desselben Absenders.</para>
    /// <para><b>Buchungen zählen nicht mit.</b> Ein Brief eines Anbieters gehört nicht an eine
    /// seiner Abbuchungen, sondern an den Vertrag dahinter; ihn an eine beliebige von vielen
    /// gleichnamigen Zeilen zu hängen wäre auf eine Art falsch, auf die der Vertrag es nicht
    /// ist. Dazu kommt der Grund, der schwerer wiegt: Die Zahl gleichnamiger Buchungen wächst
    /// mit jedem Monat Kontoauszug. Würden sie mitzählen, träfe bald jeder Absender mehr als
    /// ein Objekt, und die Regel würde umso seltener fassen, je länger der Haushalt die
    /// Anwendung benutzt — am echten Bestand gemessen, nicht vermutet.</para>
    /// <para><b>Es gibt den anderen Weg schon.</b> Wo ein Beleg wirklich an eine Buchung
    /// gehört, findet ihn die Bestellnummer, die auf beiden steht. Das ist ein Beweis und kein
    /// Namenstreffer. Namen finden Dinge, die bleiben; Nummern finden Buchungen.</para>
    /// </remarks>
    private async Task ZielSuchenAsync(Data.Entities.ScanInboxItem zeile, CancellationToken ct)
    {
        if (zeile.ReadTargetAt is not null
            || zeile.ReadTargetType is not null
            || zeile.Sender?.Trim() is not { Length: > 0 } absender)
        {
            return;
        }

        // Von hier an gilt der Absender als gesucht, wie auch immer es ausgeht — sonst liefe
        // der Hintergrunddienst in jeder Runde erneut über dieselben Belege.
        zeile.ReadTargetAt = clock.Now;

        var treffer = (await dokumente.SearchAsync(absender, ct)).Objects
            .Where(o => o.TargetType != LinkTargetType.Transaction)
            .ToList();

        if (treffer.Count != 1)
        {
            return;
        }

        zeile.ReadTargetType = treffer[0].TargetType;
        zeile.ReadTargetId = treffer[0].TargetId;
    }
}
