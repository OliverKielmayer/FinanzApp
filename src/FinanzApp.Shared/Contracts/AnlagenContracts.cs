namespace FinanzApp.Shared.Contracts;

/// <summary>Eine Anlage im Haus, wie sie in der Liste am Objekt steht.</summary>
public sealed record BuildingComponentDto
{
    public required int Id { get; init; }
    public required int PropertyId { get; init; }
    public required string Name { get; init; }
    public required BuildingComponentKind Kind { get; init; }

    public string? Manufacturer { get; init; }
    public string? Model { get; init; }
    public string? SerialNumber { get; init; }
    public string? Location { get; init; }
    public int? YearBuilt { get; init; }
    public DateOnly? InstalledOn { get; init; }
    public DateOnly? WarrantyUntil { get; init; }
    public string? Note { get; init; }

    /// <summary>Wie viele Einträge ihr Lebenslauf zählt.</summary>
    public required int MaintenanceCount { get; init; }

    /// <summary>Wann zuletzt etwas an ihr getan wurde.</summary>
    public DateOnly? LastMaintenanceOn { get; init; }

    /// <summary>Wann das Nächste ansteht — aus dem jüngsten Eintrag, der ein Datum nennt.</summary>
    public DateOnly? NextDueOn { get; init; }
}

public sealed record SaveBuildingComponentRequest
{
    public required string Name { get; init; }
    public required BuildingComponentKind Kind { get; init; }

    public string? Manufacturer { get; init; }
    public string? Model { get; init; }
    public string? SerialNumber { get; init; }
    public string? Location { get; init; }
    public int? YearBuilt { get; init; }
    public DateOnly? InstalledOn { get; init; }
    public DateOnly? WarrantyUntil { get; init; }
    public string? Note { get; init; }
}

/// <summary>Ein Eintrag im Lebenslauf einer Sache.</summary>
public sealed record MaintenanceRecordDto
{
    public required int Id { get; init; }
    public required LinkTargetType TargetType { get; init; }
    public required int TargetId { get; init; }

    /// <summary>Wie die Sache heißt, an der gearbeitet wurde.</summary>
    public string? TargetName { get; init; }

    public required DateOnly PerformedOn { get; init; }
    public required MaintenanceKind Kind { get; init; }
    public required string Title { get; init; }

    public string? Detail { get; init; }
    public string? Contractor { get; init; }
    public decimal? Cost { get; init; }
    public int? Mileage { get; init; }
    public DateOnly? NextDueOn { get; init; }
}

public sealed record SaveMaintenanceRequest
{
    public required LinkTargetType TargetType { get; init; }
    public required int TargetId { get; init; }
    public required DateOnly PerformedOn { get; init; }
    public required MaintenanceKind Kind { get; init; }
    public required string Title { get; init; }

    public string? Detail { get; init; }
    public string? Contractor { get; init; }
    public decimal? Cost { get; init; }
    public int? Mileage { get; init; }
    public DateOnly? NextDueOn { get; init; }
}
