namespace Danka.NET.Domain.Maps;

public enum FacilityKind { Entrance, Path, Stairs, Water, Parking, SharedBurial }

public sealed record MapMarkerDraft(Guid Id, FacilityKind Kind, MapPoint Position, string? LabelRaw = null);
