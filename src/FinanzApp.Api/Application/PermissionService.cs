using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Application;

/// <summary>
/// Die Rechtetafel eines Zugangs lesen und ändern.
/// </summary>
/// <remarks>
/// <para><b>Modulrechte lagen seit Stufe 3 im Modell und waren bis heute nicht erreichbar.</b>
/// Der Wächter liest sie beim Speichern, das Protokoll schreibt jede Änderung mit, und nur der
/// Inhaber darf sie setzen — es fehlte allein der Weg, einen Eintrag anzulegen. Der Knopf
/// „Rechte" auf dem Benutzerscreen zeigte dafür einen Hinweis an.</para>
/// <para><b>Die Schranke steht nicht hier.</b> Dass nur der Inhaber Modulrechte ändert, prüft
/// <c>FinanzAppDbContext.ZugriffPruefen</c> im Speichern — dort kommt kein Dienst vorbei. Was
/// hier steht, ist das Vorzimmer: eine verständliche Absage, bevor es überhaupt so weit kommt.
/// Ginge diese Prüfung verloren, bliebe die im Speichern.</para>
/// <para><b>Benutzer tragen keinen Abfragefilter</b> — sie werden vor der Anmeldung gebraucht.
/// Jede Abfrage hier führt die Haushaltsbedingung deshalb ausdrücklich mit, wie im
/// <see cref="HouseholdService"/>.</para>
/// </remarks>
public sealed class PermissionService(FinanzAppDbContext db, CurrentUser current, TimeProvider time)
{
    /// <summary>
    /// Die Tafel eines Zugangs — alle Module, auch die ohne Eintrag.
    /// </summary>
    /// <returns><c>null</c>, wenn es den Zugang im eigenen Haushalt nicht gibt.</returns>
    public async Task<MemberRightsDto?> GetAsync(int userId, CancellationToken ct = default)
    {
        if (current.HouseholdId is not { } householdId)
        {
            return null;
        }

        var member = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId && u.HouseholdId == householdId)
            .Select(u => new { u.Id, u.Name, u.Role })
            .FirstOrDefaultAsync(ct);

        if (member is null)
        {
            return null;
        }

        var eingetragen = await db.ModulePermissions.AsNoTracking()
            .Where(m => m.UserId == userId)
            .ToDictionaryAsync(m => m.Module, m => m.Level, ct);

        return new MemberRightsDto
        {
            UserId = member.Id,
            Name = member.Name,
            Role = member.Role,
            RoleLevel = Zugriff.AusDerRolle(member.Role),
            Rights =
            [
                .. Berechtigungsnamen.Module.Select(modul => new ModuleRightDto
                {
                    Module = modul,
                    Level = eingetragen.TryGetValue(modul, out var stufe) ? stufe : null,
                    InUse = Zugriffswaechter.BelegteModule.Contains(modul),
                }),
            ],
        };
    }

    /// <summary>
    /// Ein Modulrecht setzen — oder mit <c>null</c> herausnehmen, sodass wieder die Rolle gilt.
    /// </summary>
    /// <remarks>
    /// Der Haushalt wird ausdrücklich gesetzt und nicht dem Stempel überlassen: Ein Recht für
    /// einen Zugang eines fremden Haushalts wäre sonst anlegbar und bliebe für immer
    /// unsichtbar.
    /// </remarks>
    public async Task<MemberRightsDto> SetAsync(
        int userId, AppModule modul, AccessLevel? stufe, CancellationToken ct = default)
    {
        if (current.HouseholdId is not { } householdId)
        {
            throw new RuleViolationException("Ohne Anmeldung lassen sich keine Rechte vergeben.");
        }

        var gibtEs = await db.Users
            .AnyAsync(u => u.Id == userId && u.HouseholdId == householdId, ct);

        if (!gibtEs)
        {
            throw new RuleViolationException("Diesen Zugang gibt es in Ihrem Haushalt nicht.");
        }

        var vorhanden = await db.ModulePermissions
            .FirstOrDefaultAsync(m => m.UserId == userId && m.Module == modul, ct);

        if (stufe is not { } neue)
        {
            if (vorhanden is not null)
            {
                db.ModulePermissions.Remove(vorhanden);
            }
        }
        else if (vorhanden is null)
        {
            db.ModulePermissions.Add(new ModulePermission
            {
                HouseholdId = householdId,
                UserId = userId,
                Module = modul,
                Level = neue,
                GrantedAt = time.GetLocalNow().DateTime,
                GrantedByUserId = current.UserId,
            });
        }
        else
        {
            vorhanden.Level = neue;
            vorhanden.GrantedAt = time.GetLocalNow().DateTime;
            vorhanden.GrantedByUserId = current.UserId;
        }

        await db.SaveChangesAsync(ct);

        return await GetAsync(userId, ct)
               ?? throw new RuleViolationException("Diesen Zugang gibt es in Ihrem Haushalt nicht.");
    }
}
