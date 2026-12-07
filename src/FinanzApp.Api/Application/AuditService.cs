using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Application;

/// <summary>
/// Das Protokoll lesen.
/// </summary>
/// <remarks>
/// <para><b>Nur lesen.</b> Geschrieben wird es beim Speichern im <see cref="FinanzAppDbContext"/>
/// und nirgends sonst — ein Dienst, der Einträge anlegen oder löschen könnte, wäre das Gegenteil
/// eines Protokolls.</para>
/// <para><b>Zweimal geschützt.</b> Der Abfragefilter zeigt die Einträge nur dem Inhaber, und der
/// Endpunkt verlangt dieselbe Rolle noch einmal. Der Filter allein genügte, aber ein Protokoll
/// ist die Stelle, an der sich doppelt halten lohnt.</para>
/// </remarks>
public sealed class AuditService(FinanzAppDbContext db)
{
    /// <summary>Wie viele Einträge höchstens, wenn der Aufrufer nichts sagt.</summary>
    public const int Standardmenge = 200;

    /// <summary>
    /// Die jüngsten Einträge, neueste zuerst.
    /// </summary>
    /// <remarks>
    /// Der Name des Handelnden wird nachgeschlagen, solange es den Zugang gibt. Ist er gelöscht,
    /// bleibt die Zeile stehen und das Feld leer — die Handlung bleibt verzeichnet, auch wenn
    /// niemand mehr dazu gehört.
    /// </remarks>
    public async Task<IReadOnlyList<AuditEntryDto>> GetAsync(
        int? menge = null, CancellationToken ct = default)
    {
        var namen = await db.Users.AsNoTracking()
            .Where(u => u.HouseholdId == db.CurrentHouseholdId)
            .ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        var zeilen = await db.AuditEntries.AsNoTracking()
            .OrderByDescending(a => a.At).ThenByDescending(a => a.Id)
            .Take(Math.Clamp(menge ?? Standardmenge, 1, 1000))
            .ToListAsync(ct);

        return [.. zeilen.Select(a => new AuditEntryDto
        {
            Id = a.Id,
            At = a.At,
            Actor = a.ActorUserId is { } wer && namen.TryGetValue(wer, out var name) ? name : null,
            Action = Benennen(a.Action),
            Subject = Benennen(a.Subject),
            SubjectId = a.SubjectId,
            Detail = a.Detail,
        })];
    }

    private static string Benennen(AuditAction aktion) => aktion switch
    {
        AuditAction.Created => "angelegt",
        AuditAction.Changed => "geändert",
        AuditAction.Removed => "gelöscht",
        _ => aktion.ToString(),
    };

    /// <summary>
    /// Der Tabellenname in Worten.
    /// </summary>
    /// <remarks>
    /// Wer ins Protokoll sieht, will nicht wissen, wie die Tabelle heißt. Ein unbekannter Name
    /// bleibt stehen, wie er ist — falsch raten wäre schlechter als roh anzeigen.
    /// </remarks>
    private static string Benennen(string subjekt) => subjekt switch
    {
        nameof(AccountShare) => "Kontofreigabe",
        nameof(PropertyShare) => "Objektfreigabe",
        nameof(ModulePermission) => "Modulrecht",
        nameof(Account) => "Konto",
        nameof(Document) => "Beleg",
        _ => subjekt,
    };
}
