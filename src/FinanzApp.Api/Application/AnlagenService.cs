using FinanzApp.Api.Data;
using FinanzApp.Api.Data.Entities;
using FinanzApp.Api.Infrastructure;
using FinanzApp.Shared.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FinanzApp.Api.Application;

/// <summary>
/// Die Anlagen in den Gebäuden und ihr Lebenslauf.
/// </summary>
/// <remarks>
/// <para>Heizung, Pelletanlage, Photovoltaik, Zisterne ließen sich bis zum 09.12.2026 nur als
/// Belege und Rechnungen am Objekt führen. Die Frage, die keine Ablage beantwortet: <em>Wann
/// war die letzte Wartung, und wann ist die nächste fällig?</em></para>
/// <para><b>Die Rechte stehen nicht hier.</b> Der Lesefilter verbirgt Anlage und Wartung, und
/// das Speichern prüft, ob die Stufe am Träger reicht. Dieser Dienst verlässt sich darauf —
/// und zwar absichtlich: Eine zweite Prüfung an dieser Stelle wäre eine zweite Wahrheit.</para>
/// </remarks>
public sealed class AnlagenService(FinanzAppDbContext db, IClock clock, ObjectLabelService labels)
{
    /// <summary>Die Anlagen eines Gebäudes, mit dem Stand ihres Lebenslaufs.</summary>
    public async Task<IReadOnlyList<BuildingComponentDto>> GetListAsync(
        int propertyId, CancellationToken ct = default)
    {
        var anlagen = await db.BuildingComponents.AsNoTracking()
            .Where(a => a.PropertyId == propertyId)
            .OrderBy(a => a.Kind)
            .ThenBy(a => a.Name)
            .ToListAsync(ct);

        if (anlagen.Count == 0)
        {
            return [];
        }

        // Eine Abfrage für alle, nicht eine je Anlage. Die Wartungen tragen ihren eigenen
        // Lesefilter; was hier ankommt, darf der Angemeldete schon sehen.
        var kennungen = anlagen.Select(a => a.Id).ToList();

        var wartungen = await db.MaintenanceRecords.AsNoTracking()
            .Where(w => w.TargetType == LinkTargetType.BuildingComponent
                        && kennungen.Contains(w.TargetId))
            .Select(w => new { w.TargetId, w.PerformedOn, w.NextDueOn })
            .ToListAsync(ct);

        var jeAnlage = wartungen.GroupBy(w => w.TargetId)
            .ToDictionary(g => g.Key, g => g.ToList());

        return [.. anlagen.Select(a =>
        {
            var ihre = jeAnlage.GetValueOrDefault(a.Id, []);

            return new BuildingComponentDto
            {
                Id = a.Id,
                PropertyId = a.PropertyId,
                Name = a.Name,
                Kind = a.Kind,
                Manufacturer = a.Manufacturer,
                Model = a.Model,
                SerialNumber = a.SerialNumber,
                Location = a.Location,
                YearBuilt = a.YearBuilt,
                InstalledOn = a.InstalledOn,
                WarrantyUntil = a.WarrantyUntil,
                Note = a.Note,
                MaintenanceCount = ihre.Count,
                LastMaintenanceOn = ihre.Count == 0 ? null : ihre.Max(w => w.PerformedOn),

                // Aus dem jüngsten Eintrag, der überhaupt einen nennt — und nicht aus dem
                // frühesten aller Termine. Wer im März eine Wartung mit Frist auf nächsten
                // März einträgt und im April eine Reparatur ohne Frist, hat den März-Termin
                // nicht widerrufen.
                NextDueOn = ihre.Where(w => w.NextDueOn is not null)
                    .OrderByDescending(w => w.PerformedOn)
                    .Select(w => w.NextDueOn)
                    .FirstOrDefault(),
            };
        })];
    }

    /// <summary>Legt eine Anlage in einem Gebäude an.</summary>
    public async Task<BuildingComponentDto?> CreateAsync(
        int propertyId, SaveBuildingComponentRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            throw new ArgumentException("Die Anlage braucht einen Namen.");
        }

        // Durch den Lesefilter: Wer das Haus nicht sieht, baut auch nichts hinein. Ohne diese
        // Zeile legte die Anlage ihre Kennung offen — sie wäre danach unsichtbar, aber der
        // Versuch hätte verraten, dass es das Objekt gibt.
        if (!await db.Properties.AnyAsync(o => o.Id == propertyId, ct))
        {
            return null;
        }

        var anlage = new BuildingComponent
        {
            PropertyId = propertyId,
            Name = request.Name.Trim(),
            Kind = request.Kind,
            CreatedAt = clock.Now,
            UpdatedAt = clock.Now,
        };

        Uebernehmen(anlage, request);

        db.BuildingComponents.Add(anlage);
        await db.SaveChangesAsync(ct);

        return (await GetListAsync(propertyId, ct)).FirstOrDefault(a => a.Id == anlage.Id);
    }

    /// <summary>Ändert eine Anlage.</summary>
    public async Task<BuildingComponentDto?> UpdateAsync(
        int id, SaveBuildingComponentRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            throw new ArgumentException("Die Anlage braucht einen Namen.");
        }

        var anlage = await db.BuildingComponents.FirstOrDefaultAsync(a => a.Id == id, ct);

        if (anlage is null)
        {
            return null;
        }

        anlage.Name = request.Name.Trim();
        anlage.Kind = request.Kind;
        anlage.UpdatedAt = clock.Now;

        Uebernehmen(anlage, request);

        await db.SaveChangesAsync(ct);

        return (await GetListAsync(anlage.PropertyId, ct)).FirstOrDefault(a => a.Id == id);
    }

    /// <summary>
    /// Nimmt eine Anlage samt ihrem Lebenslauf weg.
    /// </summary>
    /// <remarks>
    /// Die Wartungen gehen mit, und das besorgt dieser Dienst: Die Zeile zeigt über Artgrenzen,
    /// und dafür kennt keine Datenbank einen Verweis, der sie beim Löschen mitnähme. Blieben
    /// sie stehen, zeigten sie ins Leere — unsichtbar durch den Filter, aber als Zeilen da, und
    /// irgendwann bekäme eine neue Anlage dieselbe Nummer.
    /// </remarks>
    public async Task<bool> DeleteAsync(int id, CancellationToken ct = default)
    {
        var anlage = await db.BuildingComponents.FirstOrDefaultAsync(a => a.Id == id, ct);

        if (anlage is null)
        {
            return false;
        }

        var ihre = await db.MaintenanceRecords
            .Where(w => w.TargetType == LinkTargetType.BuildingComponent && w.TargetId == id)
            .ToListAsync(ct);

        db.MaintenanceRecords.RemoveRange(ihre);
        db.BuildingComponents.Remove(anlage);

        await db.SaveChangesAsync(ct);
        return true;
    }

    // ── Der Lebenslauf ─────────────────────────────────────────────────────────────────────

    /// <summary>Was an einer Sache getan wurde, das Jüngste zuerst.</summary>
    public async Task<IReadOnlyList<MaintenanceRecordDto>> GetMaintenanceAsync(
        LinkTargetType art, int ziel, CancellationToken ct = default)
    {
        var zeilen = await db.MaintenanceRecords.AsNoTracking()
            .Where(w => w.TargetType == art && w.TargetId == ziel)
            .OrderByDescending(w => w.PerformedOn)
            .ThenByDescending(w => w.Id)
            .ToListAsync(ct);

        if (zeilen.Count == 0)
        {
            return [];
        }

        var name = await labels.ResolveAsync(art, ziel, ct);

        return [.. zeilen.Select(w => ZurZeile(w, name))];
    }

    /// <summary>Trägt ein, was getan wurde.</summary>
    public async Task<MaintenanceRecordDto?> AddMaintenanceAsync(
        SaveMaintenanceRequest request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.Title))
        {
            throw new ArgumentException("Der Eintrag braucht eine Bezeichnung.");
        }

        if (!Traegerarten.Contains(request.TargetType))
        {
            throw new ArgumentException(
                "An dieser Art von Sache wird nichts gewartet — nur an Anlage, Fahrzeug und Objekt.");
        }

        // Durch den Lesefilter, aus demselben Grund wie beim Anlegen einer Anlage. Das
        // Speichern prüft danach noch die Stufe; hier geht es allein darum, nicht zu verraten,
        // dass es die Sache gibt.
        if (await labels.StandAsync(request.TargetType, request.TargetId, ct)
            is not Zielstand.Sichtbar)
        {
            return null;
        }

        var zeile = new MaintenanceRecord
        {
            TargetType = request.TargetType,
            TargetId = request.TargetId,
            PerformedOn = request.PerformedOn,
            Kind = request.Kind,
            Title = request.Title.Trim(),
            Detail = Sauber(request.Detail),
            Contractor = Sauber(request.Contractor),
            Cost = request.Cost,
            Mileage = request.Mileage,
            NextDueOn = request.NextDueOn,
            CreatedAt = clock.Now,
            UpdatedAt = clock.Now,
        };

        db.MaintenanceRecords.Add(zeile);

        // Der Kilometerstand am Fahrzeug zieht mit, wenn er größer ist als der dort stehende.
        // Kleiner heißt: Es ist ein nachgetragener alter Eintrag, und der setzt den Stand nicht
        // zurück — ein Auto fährt nicht rückwärts in seine Historie.
        if (request.TargetType == LinkTargetType.Vehicle && request.Mileage is { } stand)
        {
            var wagen = await db.Vehicles.FirstOrDefaultAsync(f => f.Id == request.TargetId, ct);

            if (wagen is not null && stand > (wagen.Mileage ?? 0))
            {
                wagen.Mileage = stand;
            }
        }

        await db.SaveChangesAsync(ct);

        return ZurZeile(zeile, await labels.ResolveAsync(request.TargetType, request.TargetId, ct));
    }

    /// <summary>Nimmt einen Eintrag aus dem Lebenslauf.</summary>
    public async Task<bool> DeleteMaintenanceAsync(int id, CancellationToken ct = default)
    {
        var zeile = await db.MaintenanceRecords.FirstOrDefaultAsync(w => w.Id == id, ct);

        if (zeile is null)
        {
            return false;
        }

        db.MaintenanceRecords.Remove(zeile);
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>
    /// Woran überhaupt gewartet wird.
    /// </summary>
    /// <remarks>
    /// Dieselben drei, die Lesefilter und Schreibprüfung kennen. Eine vierte hier einzutragen
    /// und dort zu vergessen hieße: Die Zeile entsteht und ist danach für niemanden sichtbar.
    /// </remarks>
    public static readonly IReadOnlyList<LinkTargetType> Traegerarten =
    [
        LinkTargetType.BuildingComponent,
        LinkTargetType.Vehicle,
        LinkTargetType.Property,
    ];

    private static MaintenanceRecordDto ZurZeile(MaintenanceRecord w, string? name) => new()
    {
        Id = w.Id,
        TargetType = w.TargetType,
        TargetId = w.TargetId,
        TargetName = name,
        PerformedOn = w.PerformedOn,
        Kind = w.Kind,
        Title = w.Title,
        Detail = w.Detail,
        Contractor = w.Contractor,
        Cost = w.Cost,
        Mileage = w.Mileage,
        NextDueOn = w.NextDueOn,
    };

    private static void Uebernehmen(BuildingComponent anlage, SaveBuildingComponentRequest r)
    {
        anlage.Manufacturer = Sauber(r.Manufacturer);
        anlage.Model = Sauber(r.Model);
        anlage.SerialNumber = Sauber(r.SerialNumber);
        anlage.Location = Sauber(r.Location);
        anlage.YearBuilt = r.YearBuilt;
        anlage.InstalledOn = r.InstalledOn;
        anlage.WarrantyUntil = r.WarrantyUntil;
        anlage.Note = Sauber(r.Note);
    }

    /// <summary>Leer bleibt leer: Ein Feld voller Leerzeichen ist kein Inhalt.</summary>
    private static string? Sauber(string? wert)
        => string.IsNullOrWhiteSpace(wert) ? null : wert.Trim();
}
