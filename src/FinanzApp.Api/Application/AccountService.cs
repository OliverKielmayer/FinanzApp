using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Application;

/// <summary>Konten und ihre Salden.</summary>
/// <remarks>
/// Salden werden gerechnet, nie gespeichert: Anfangsbestand plus alle Buchungen des Kontos.
/// Damit kann ein Saldo nicht von den Buchungen abweichen, aus denen er entsteht.
/// Die Summen laufen im Speicher — Geldbeträge liegen als Cent in der Datenbank, und die
/// Datenmengen einer persönlichen Finanzverwaltung sind dafür klein genug.
/// </remarks>
public sealed class AccountService(FinanzAppDbContext db)
{
    public async Task<IReadOnlyList<AccountDto>> GetAccountsAsync(CancellationToken ct = default)
    {
        var accounts = await db.Accounts.AsNoTracking()
            .Include(a => a.Owner)
            .Include(a => a.Shares).ThenInclude(s => s.User)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);
        var balances = await GetBalancesAsync(ct);
        var uebersehen = await UncountedAsync(ct);

        return [.. accounts.Select(a => new AccountDto
        {
            Id = a.Id,
            Name = a.Name,
            ShortName = a.ShortName,
            Iban = a.Iban,
            InterestRatePercent = a.InterestRatePercent,
            InterestYearToDate = a.InterestYearToDate,
            Balance = balances[a.Id],
            BalanceAsOf = a.BalanceAsOf,
            Uncounted = uebersehen.GetValueOrDefault(a.Id),

            OwnerUserId = a.OwnerUserId,
            OwnerName = a.Owner?.Name,
            IsMine = a.OwnerUserId == db.CurrentUserId,
            HasBankAccess = a.HasBankAccess,
            Sharing = a.Sharing,
            IsJointAccount = a.IsJointAccount,
            SharedWith = [.. a.Shares
                .Where(s => s.User != null)
                .Select(s => new SharedWithDto(s.UserId, s.User!.Name, s.Level))
                .OrderBy(s => s.Name, StringComparer.CurrentCulture)],
        })];
    }

    /// <summary>
    /// Ändert die Freigabe eines Kontos.
    /// </summary>
    /// <remarks>
    /// <para>Nur der Eigentümer darf das. Ein fremdes Konto ist für andere nicht bearbeitbar —
    /// sonst könnte sich jedes Mitglied selbst Zugang verschaffen, und die Freigabe wäre eine
    /// Anzeige-Konvention statt einer Regel.</para>
    /// <para>Ein Konto ohne Eigentümer gehört niemandem und lässt sich nicht umstellen; es bleibt
    /// beim Haushalt. Wer es sich zueignen dürfte, wäre eine eigene Entscheidung.</para>
    /// <para><b>Was hier bis zum 08.12.2026 geschah und nicht mehr geschieht.</b> Die Methode
    /// löschte ausnahmslos <em>alle</em> Beteiligungszeilen und legte sie nur für
    /// <see cref="SharingMode.Named"/> wieder an — ohne Stufe, ohne Einzahlungssoll, ohne
    /// Fälligkeitstag. Zwei stille Verluste steckten darin:</para>
    /// <list type="number">
    /// <item><description>Ein Klick auf „Haushalt“ nahm dem Gemeinschaftskonto die
    /// Einzahlungssollbeträge mit. <b>Genau so sind am 14.11.2026 im Bestand zwei vereinbarte
    /// Monatsbeiträge verschwunden</b>, und es gab keinen Weg, sie wieder einzutragen.</description></item>
    /// <item><description>Wer auf <see cref="AccessLevel.Read"/> herabgestuft war, stand nach
    /// einem erneuten Speichern derselben Namensliste wieder auf der Vorbelegung
    /// <see cref="AccessLevel.Write"/> — eine Rechteerweiterung, die niemand wählte.</description></item>
    /// </list>
    /// <para>Jetzt bleibt stehen, was nicht zur Freigabe gehört. Eine Zeile, die ein
    /// Einzahlungssoll trägt, überlebt den Wechsel — sie ist dann keine Freigabe mehr, sondern
    /// eine Beitragszusage, und fällt auf <see cref="AccessLevel.Read"/>: Sehen muss er das
    /// Konto, weil er darauf einzahlt; ändern soll er es nicht mehr, nachdem ihn der
    /// Eigentümer aus der Namensliste genommen hat.</para>
    /// </remarks>
    public async Task<AccountDto> SetSharingAsync(
        int id, SharingMode sharing, IReadOnlyList<int> userIds, CancellationToken ct = default)
    {
        var account = await db.Accounts
                          .Include(a => a.Shares)
                          .FirstOrDefaultAsync(a => a.Id == id, ct)
                      ?? throw new RuleViolationException("Dieses Konto gibt es nicht.");

        if (account.OwnerUserId != db.CurrentUserId)
        {
            throw new RuleViolationException(
                account.OwnerUserId is null
                    ? "Dieses Konto hat keinen Eigentümer und bleibt beim Haushalt."
                    : "Die Freigabe verwaltet der Eigentümer des Kontos.");
        }

        account.Sharing = sharing;

        // Wer danach namentlich berechtigt sein soll. Sich selbst braucht der Eigentümer nicht
        // zu benennen — er sieht sein Konto ohnehin.
        var benannt = sharing == SharingMode.Named
            ? userIds.Distinct().Where(u => u != account.OwnerUserId).ToHashSet()
            : new HashSet<int>();

        // Über eine Abschrift, weil das Entfernen die Sammlung anfasst.
        foreach (var zeile in account.Shares.ToList())
        {
            // Wer in der Liste bleibt, behält alles: Stufe, Soll und Fälligkeitstag.
            if (benannt.Remove(zeile.UserId))
            {
                continue;
            }

            if (zeile.MonthlyTarget is null && zeile.DueDay is null)
            {
                // Eine reine Freigabezeile — sie fällt mit der Freigabe.
                db.AccountShares.Remove(zeile);
                continue;
            }

            // Sie trägt eine Beitragszusage und bleibt darum stehen. Als Freigabe gilt sie
            // nicht mehr.
            zeile.Level = AccessLevel.Read;
        }

        foreach (var userId in benannt)
        {
            db.AccountShares.Add(new AccountShare { AccountId = id, UserId = userId });
        }

        await db.SaveChangesAsync(ct);

        return (await GetAccountsAsync(ct)).Single(a => a.Id == id);
    }

    /// <summary>
    /// Die Stufe einer bestehenden Freigabe ändern.
    /// </summary>
    /// <remarks>
    /// <para><b>Getrennt vom Umstellen der Freigabestufe</b>, und das ist Absicht: Jenes legt
    /// fest, <em>wer</em> herankommt, dieses <em>wie weit</em>. Zusammengelegt müsste jeder
    /// Klick auf einen Namen auch eine Stufe mitschicken, und die erste Freigabe trüge dann
    /// eine Stufe, die niemand gewählt hat.</para>
    /// <para><see cref="AccessLevel.None"/> wird abgewiesen. Wer nichts darf, gehört aus der
    /// Liste heraus — eine Zeile, die „nichts“ sagt, sähe in jeder Aufzählung aus wie eine
    /// Freigabe.</para>
    /// </remarks>
    public async Task<AccountDto> SetShareLevelAsync(
        int id, int userId, AccessLevel level, CancellationToken ct = default)
    {
        if (level == AccessLevel.None)
        {
            throw new RuleViolationException(
                "Wer nichts darf, gehört aus der Freigabe heraus — nicht auf die Stufe „nichts“.");
        }

        var share = await db.AccountShares
                        .FirstOrDefaultAsync(s => s.AccountId == id && s.UserId == userId, ct)
                    ?? throw new RuleViolationException(
                        "Für diesen Benutzer gibt es an diesem Konto keine Freigabe.");

        share.Level = level;

        // Die Schranke steht im Speichern: Eine Freigabezeile zu ändern verlangt Manage am
        // Konto. Hier noch einmal nachzufragen hiesse, dieselbe Regel zweimal zu pflegen.
        await db.SaveChangesAsync(ct);

        return (await GetAccountsAsync(ct)).Single(a => a.Id == id);
    }

    /// <summary>
    /// Saldo je Konto-Id.
    /// </summary>
    /// <remarks>
    /// <para><b>Die eine Stelle, an der ein Kontostand entsteht.</b> Wer ihn anderswo noch
    /// einmal zusammenrechnet, bekommt irgendwann eine zweite Wahrheit — und bemerkt es an zwei
    /// Seiten, die verschiedene Zahlen zeigen.</para>
    /// <para>Ohne Kontrollpunkt gilt die alte Rechnung: Anfangsbestand plus alle Buchungen. Mit
    /// Kontrollpunkt setzt sie dort neu auf — der festgestellte Stand plus alles, was
    /// <em>danach</em> gebucht wurde. Buchungen vom Stichtag selbst stecken schon in der Zahl
    /// der Bank; sie noch einmal zu addieren, zählte sie doppelt.</para>
    /// <para>Eine Lücke vor dem Stichtag verschwindet damit aus dem heutigen Saldo, aber nicht
    /// aus der Welt: Sie steht als Differenz am Kontrollpunkt. Die Historie bleibt schief, und
    /// das ist richtig so — schief war sie vorher auch, nur unsichtbar.</para>
    /// </remarks>
    public async Task<Dictionary<int, decimal>> GetBalancesAsync(CancellationToken ct = default)
    {
        var opening = await db.Accounts.AsNoTracking()
            .Select(a => new { a.Id, a.OpeningBalance })
            .ToListAsync(ct);

        // Der jüngste Punkt je Konto. Bei zwei Punkten auf denselben Stichtag gilt der zuletzt
        // angelegte: Wer denselben Tag noch einmal einträgt, korrigiert sich.
        var anker = (await db.BalanceCheckpoints.AsNoTracking()
                .Select(k => new { k.Id, k.AccountId, k.AsOf, k.Balance })
                .ToListAsync(ct))
            .GroupBy(k => k.AccountId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(k => k.AsOf).ThenByDescending(k => k.Id).First());

        var booked = await db.Transactions.AsNoTracking()
            .Select(t => new { t.AccountId, t.Amount, t.BookingDate })
            .ToListAsync(ct);

        var sums = booked
            .GroupBy(t => t.AccountId)
            .ToDictionary(
                g => g.Key,
                g => anker.TryGetValue(g.Key, out var punkt)
                    ? g.Where(t => t.BookingDate > punkt.AsOf).Sum(t => t.Amount)
                    : g.Sum(t => t.Amount));

        return opening.ToDictionary(
            a => a.Id,
            a => (anker.TryGetValue(a.Id, out var punkt) ? punkt.Balance : a.OpeningBalance)
                 + (sums.TryGetValue(a.Id, out var s) ? s : 0m));
    }

    /// <summary>
    /// Buchungen, die der jüngste Kontrollpunkt nicht mitzählt, obwohl sie erst nach ihm
    /// eingingen — je Konto, und nur wo es welche gibt.
    /// </summary>
    /// <remarks>
    /// <para><b>Die Gegenprobe zu <see cref="GetBalancesAsync"/>.</b> Dort fällt alles heraus,
    /// was auf oder vor dem Stichtag gebucht wurde; das ist richtig, solange der festgestellte
    /// Stand diese Buchungen auch enthält. Wurde eine davon aber <em>später</em> eingelesen als
    /// der Punkt entstand, kann sie nicht darin gesteckt haben — und wird trotzdem nie
    /// gezählt.</para>
    /// <para><b>Es gilt nur der jüngste Punkt</b>, derselbe, auf dem der Saldo aufsetzt. Was
    /// ein älterer verschluckt hätte, hat der jüngere längst überschrieben.</para>
    /// <para><b>Zeitpunkt gegen Zeitpunkt.</b> Verglichen wird, wann die Buchung angelegt
    /// wurde, mit dem, wann der Punkt angelegt wurde — nicht mit seinem Stichtag. Der Stichtag
    /// ist ein Tag, die Entstehung ein Augenblick, und genau auf diesem Unterschied sitzt der
    /// Fehler.</para>
    /// <para><b>Gezählt, nicht gerechnet.</b> Der Saldo bleibt, wie er ist. Ob die Buchungen
    /// dazugehören, entscheidet der Inhaber — die Anwendung sagt nur, dass die Frage offen
    /// ist.</para>
    /// </remarks>
    public async Task<Dictionary<int, UncountedBookingsDto>> UncountedAsync(
        CancellationToken ct = default)
    {
        var anker = (await db.BalanceCheckpoints.AsNoTracking()
                .Select(k => new { k.Id, k.AccountId, k.AsOf, k.CreatedAt })
                .ToListAsync(ct))
            .GroupBy(k => k.AccountId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(k => k.AsOf).ThenByDescending(k => k.Id).First());

        if (anker.Count == 0)
        {
            return [];
        }

        var booked = await db.Transactions.AsNoTracking()
            .Select(t => new { t.AccountId, t.Amount, t.BookingDate, t.CreatedAt })
            .ToListAsync(ct);

        var gefunden = new Dictionary<int, UncountedBookingsDto>();

        foreach (var gruppe in booked.GroupBy(t => t.AccountId))
        {
            if (!anker.TryGetValue(gruppe.Key, out var punkt))
            {
                continue;
            }

            var uebersehen = gruppe
                .Where(t => t.BookingDate <= punkt.AsOf && t.CreatedAt > punkt.CreatedAt)
                .ToList();

            if (uebersehen.Count == 0)
            {
                continue;
            }

            gefunden[gruppe.Key] = new UncountedBookingsDto
            {
                Count = uebersehen.Count,
                Amount = uebersehen.Sum(t => t.Amount),
                CheckpointAsOf = punkt.AsOf,
            };
        }

        return gefunden;
    }

    /// <summary>
    /// Was die Anwendung für einen bestimmten Stichtag rechnet.
    /// </summary>
    /// <remarks>
    /// <para>Für den Abgleich: Ein Kontrollpunkt vergleicht den festgestellten Stand mit dem
    /// gerechneten <em>desselben Tages</em>. Den heutigen danebenzustellen wäre ein Vergleich
    /// zweier verschiedener Zeitpunkte — und die Differenz daraus beschriebe nichts.</para>
    /// <para>Dieselbe Regel wie in <see cref="GetBalancesAsync"/>, nur auf einen Tag begrenzt:
    /// Grundlage ist der letzte Kontrollpunkt, der nicht nach dem Stichtag liegt, sonst der
    /// Anfangsbestand.</para>
    /// </remarks>
    public async Task<decimal> GetBalanceAtAsync(
        int accountId, DateOnly asOf, CancellationToken ct = default)
    {
        var account = await db.Accounts.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == accountId, ct);

        if (account is null)
        {
            return 0m;
        }

        var punkt = await db.BalanceCheckpoints.AsNoTracking()
            .Where(k => k.AccountId == accountId && k.AsOf <= asOf)
            .OrderByDescending(k => k.AsOf)
            .ThenByDescending(k => k.Id)
            .FirstOrDefaultAsync(ct);

        var gebucht = db.Transactions.AsNoTracking()
            .Where(t => t.AccountId == accountId && t.BookingDate <= asOf);

        if (punkt is not null)
        {
            gebucht = gebucht.Where(t => t.BookingDate > punkt.AsOf);
        }

        // SumAsync auf einer leeren Menge wirft bei decimal nicht, es kommt 0 zurück — anders
        // als bei MinAsync. Deshalb genügt hier der eine Aufruf.
        var summe = await gebucht.SumAsync(t => t.Amount, ct);

        return (punkt?.Balance ?? account.OpeningBalance) + summe;
    }

    /// <summary>Bestand je Kontoart in einem Durchgang — das Dashboard braucht beide Summen.</summary>
    public async Task<Dictionary<AccountKind, decimal>> GetTotalsByKindAsync(CancellationToken ct = default)
    {
        var kinds = await db.Accounts.AsNoTracking()
            .Select(a => new { a.Id, a.Kind })
            .ToListAsync(ct);

        var balances = await GetBalancesAsync(ct);

        return Enum.GetValues<AccountKind>().ToDictionary(
            kind => kind,
            kind => kinds.Where(a => a.Kind == kind).Sum(a => balances[a.Id]));
    }
}
