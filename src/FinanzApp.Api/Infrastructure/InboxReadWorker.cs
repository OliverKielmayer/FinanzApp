using FinanzApp.Api.Application;
using FinanzApp.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Infrastructure;

/// <summary>
/// Liest wartende Belege im Posteingang vorab mit dem Sprachmodell.
/// </summary>
/// <remarks>
/// <para><b>Warum vorab und nicht auf Knopfdruck.</b> Wer vor dem Beleg steht, soll die Art
/// schon dastehen sehen und sie nur bestaetigen. Ein Knopf, der danach eine Minute laeuft,
/// macht aus einem Klick vier Schritte und eine Wartezeit — und bis dahin steht ein Vorschlag
/// da, der aus den Leseregeln stammt und meistens daneben liegt.</para>
/// <para><b>Warum ueberhaupt das Modell.</b> Die Leseregeln sind von Hand geschrieben und
/// kennen eine Handvoll Arten. Der Haushalt fuehrt ein Vielfaches davon, und die grosse
/// Mehrheit der abgelegten Belege traegt eine Art, die keine Regel je vorschlagen koennte.
/// Nachziehen hilft nicht: Fuer jede Art eine Regel zu schreiben ist dieselbe Arbeit wie
/// das Einordnen selbst, nur einmal mehr.</para>
/// <para><b>Was hier geschrieben wird, und was nicht.</b> Nur der Vorschlag, den ohnehin ein
/// Mensch bestaetigt. Abgelegt wird nichts, gelernt wird nichts — wer aus einer Vermutung
/// eine Regel macht, befestigt den ersten Irrtum. Dieselbe Schranke wie beim unbeaufsichtigten
/// Datumslauf: Was ohne Aufsicht schreibt, haelt sich an das engere Mass.</para>
/// <para><b>Einer nach dem anderen.</b> Das oertliche Modell hat eine Karte und beantwortet
/// eine Frage zur Zeit; parallele Fragen machen beide langsamer und keine frueher fertig.
/// Dazwischen eine Pause, damit ein Haushalt, der dreissig Blatt auf einmal einwirft, nicht
/// den Rechner belegt, den der Nutzer gerade benutzt.</para>
/// </remarks>
public sealed class InboxReadWorker(
    IServiceScopeFactory scopes,
    IClock clock,
    ILogger<InboxReadWorker> log) : BackgroundService
{
    /// <summary>Wie oft nachgesehen wird, ob etwas Ungelesenes wartet.</summary>
    private static readonly TimeSpan Runde = TimeSpan.FromSeconds(90);

    /// <summary>Die Pause zwischen zwei Belegen derselben Runde.</summary>
    private static readonly TimeSpan Atempause = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Wie viele Belege eine Runde hoechstens liest.
    /// </summary>
    /// <remarks>
    /// Nicht als Sparmassnahme, sondern damit ein grosser Stapel den Dienst nicht fuer eine
    /// Stunde in einer einzigen Runde festhaelt: Was liegen bleibt, ist in anderthalb Minuten
    /// wieder dran, und der erste Beleg steht schon bereit, waehrend der letzte noch wartet.
    /// </remarks>
    private const int ProRunde = 5;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        log.LogInformation("Vorablesen im Posteingang alle {Sekunden} s.", Runde.TotalSeconds);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(Runde, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            await RunAsync(stoppingToken);
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<FinanzAppDbContext>();

            // Ohne gesetzten Haushalt saehe der Mandantenfilter nichts. Einer nach dem
            // anderen, jeder mit eigenem Kontext — dasselbe Muster wie beim Kursabruf.
            var haushalte = await db.Households.IgnoreQueryFilters()
                .Select(h => h.Id)
                .ToListAsync(ct);

            foreach (var haushalt in haushalte)
            {
                await HaushaltAsync(haushalt, ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Beim Herunterfahren ist das kein Fehler.
        }
        catch (Exception ex)
        {
            // Eine gescheiterte Runde darf den Dienst nicht beenden. Der Beleg bleibt
            // ungelesen liegen und ist in der naechsten Runde wieder dran.
            log.LogWarning(ex, "Das Vorablesen im Posteingang ist gescheitert.");
        }
    }

    private async Task HaushaltAsync(int haushalt, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinanzAppDbContext>();
        db.CurrentHouseholdId = haushalt;

        var wartend = await db.ScanInbox
            .Where(x => x.FiledAt == null && x.ReadAt == null)
            .OrderBy(x => x.Id)
            .Take(ProRunde)
            .Select(x => x.Id)
            .ToListAsync(ct);

        if (wartend.Count == 0)
        {
            return;
        }

        var dienst = scope.ServiceProvider.GetRequiredService<InboxReadService>();

        foreach (var id in wartend)
        {
            if (ct.IsCancellationRequested)
            {
                return;
            }

            var gelesen = await dienst.VorablesenAsync(id, ct);

            log.LogInformation(
                "Vorablesen Haushalt {Haushalt}, Eingang {Eingang}: {Befund}",
                haushalt, id, gelesen ?? "keine gefuehrte Art");

            try
            {
                await Task.Delay(Atempause, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
