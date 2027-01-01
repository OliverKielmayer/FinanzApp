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
}
