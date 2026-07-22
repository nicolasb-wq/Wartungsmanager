using Wm.Api.Common;
using Wm.Domain.Assets;
using Wm.Domain.Crm;
using Wm.Domain.Maintenance;

namespace Wm.Api.Assets;

// ---- §3 Objekte ----
public sealed record PropertyDto(
    Guid Id, Guid CustomerId, string Label,
    string? Street, string? PostalCode, string? City, string? AccessNotes)
{
    public static PropertyDto From(Property p) =>
        new(p.Id, p.CustomerId, p.Label, p.Street, p.PostalCode, p.City, p.AccessNotes);
}

public sealed record PropertyInput(
    string? Label, string? Street, string? PostalCode, string? City, string? AccessNotes)
{
    public IResult? Validate() => new Validator()
        .Require("label", Label, "Die Objektbezeichnung darf nicht leer sein.")
        .PostalCode("postalCode", PostalCode)
        .ToResult();

    public Property ToEntity(Guid customerId) => new()
    {
        CustomerId = customerId,
        Label = Label!.Trim(),
        Street = Norm(Street), PostalCode = Norm(PostalCode), City = Norm(City),
        AccessNotes = Norm(AccessNotes),
    };

    internal static string? Norm(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

// ---- §3 Räume ----
public sealed record RoomDto(Guid Id, Guid PropertyId, string Name)
{
    public static RoomDto From(Room r) => new(r.Id, r.PropertyId, r.Name);
}

public sealed record RoomInput(string? Name)
{
    public IResult? Validate() => new Validator()
        .Require("name", Name, "Der Raumname darf nicht leer sein.")
        .ToResult();
}

// ---- §3 Anlagen ----
public sealed record AssetDto(
    Guid Id, Guid PropertyId, Guid? RoomId, Guid? CategoryId, string Label,
    string? Manufacturer, string? Model, string? SerialNumber, DateOnly? InstalledOn,
    DateTimeOffset UpdatedAt)   // ADR-0023: Client merkt sich das als `base` für Merge/Delete
{
    public static AssetDto From(Asset a) => new(
        a.Id, a.PropertyId, a.RoomId, a.AssetCategoryId, a.Label,
        a.Manufacturer, a.Model, a.SerialNumber, a.InstalledOn, a.UpdatedAt);
}

// ---- §3 Anlagen: feldweiser Merge (ADR-0023) ----
/// <summary>Werte eines Feld-Sets. Bei Base/Patch zählen nur die in ChangedFields
/// genannten Felder — so bleibt „nicht geändert" von „auf null gesetzt" unterscheidbar.</summary>
public sealed record AssetFields(
    Guid? RoomId, Guid? CategoryId, string? Label,
    string? Manufacturer, string? Model, string? SerialNumber, DateOnly? InstalledOn)
{
    /// <summary>In eine Asset-Trägerinstanz (nur Feldwerte, PropertyId irrelevant).</summary>
    public Asset ToCarrier() => new()
    {
        Label = Label ?? "",   // required; bei nicht geändertem Label ungenutzt
        RoomId = RoomId, AssetCategoryId = CategoryId,
        Manufacturer = PropertyInput.Norm(Manufacturer), Model = PropertyInput.Norm(Model),
        SerialNumber = PropertyInput.Norm(SerialNumber), InstalledOn = InstalledOn,
    };
}

/// <summary>Merge-Patch: NUR geänderte Felder (ChangedFields), je Feld Ausgangswert
/// (Base) + neuer Wert (Patch), plus EditedAt (LWW-Tiebreak bei echtem Feldkonflikt).</summary>
public sealed record AssetMergePatch(
    string[] ChangedFields, AssetFields Base, AssetFields Patch, DateTimeOffset EditedAt)
{
    public IResult? Validate() => new Validator()
        .Check(ChangedFields is { Length: > 0 }, "changedFields", "Kein geändertes Feld angegeben.")
        .Check(!ChangedFields.Contains("label") || !string.IsNullOrWhiteSpace(Patch.Label),
            "label", "Die Anlagenbezeichnung darf nicht leer sein.")
        .ToResult();
}

/// <summary>Antwort des Merge: die zusammengeführte Anlage + Felder, bei denen ein
/// zwischenzeitlicher Server-Konflikt erkannt und per LWW aufgelöst wurde.</summary>
public sealed record AssetMergeResult(AssetDto Asset, string[] Conflicts);

public sealed record AssetInput(
    Guid? RoomId, Guid? CategoryId, string? Label,
    string? Manufacturer, string? Model, string? SerialNumber, DateOnly? InstalledOn)
{
    public IResult? Validate() => new Validator()
        .Require("label", Label, "Die Anlagenbezeichnung darf nicht leer sein.")
        .ToResult();

    public Asset ToEntity(Guid propertyId) => new()
    {
        PropertyId = propertyId,
        RoomId = RoomId,
        AssetCategoryId = CategoryId,
        Label = Label!.Trim(),
        Manufacturer = PropertyInput.Norm(Manufacturer),
        Model = PropertyInput.Norm(Model),
        SerialNumber = PropertyInput.Norm(SerialNumber),
        InstalledOn = InstalledOn,
    };
}

// ---- §3 Katalog ----
public sealed record AssetCategoryDto(Guid Id, string Name, int DefaultIntervalMonths, bool IsSystem)
{
    public static AssetCategoryDto From(AssetCategory c) =>
        new(c.Id, c.Name, c.DefaultIntervalMonths, c.OrganizationId is null);
}

// ---- §4 Wartungsplan ----
public sealed record MaintenancePlanDto(
    Guid Id, Guid AssetId, int IntervalMonths, int? PreferredMonth,
    bool IsActive, DateOnly? LastCompletedOn)
{
    public static MaintenancePlanDto From(MaintenancePlan p) => new(
        p.Id, p.AssetId, p.IntervalMonths, p.PreferredMonth, p.IsActive, p.LastCompletedOn);
}

/// <summary>Vertrag §4 PlanInput. assetId kommt aus der Route, isActive setzt PUT auf true.</summary>
public sealed record PlanInput(int IntervalMonths, int? PreferredMonth, DateOnly? LastCompletedOn)
{
    public IResult? Validate() => new Validator()
        .Check(IntervalMonths is >= 1 and <= 120, "intervalMonths",
            "Das Intervall muss zwischen 1 und 120 Monaten liegen.")
        .Check(PreferredMonth is null or (>= 1 and <= 12), "preferredMonth",
            "Der bevorzugte Monat muss zwischen 1 und 12 liegen.")
        .ToResult();
}

/// <summary>Vertrag §4: PUT-Antwort {plan, deleted, created} (Recalc-Hinweis fürs Büro).</summary>
public sealed record PlanSaveResponse(MaintenancePlanDto Plan, int Deleted, int Created);
