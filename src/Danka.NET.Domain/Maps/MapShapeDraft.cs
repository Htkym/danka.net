namespace Danka.NET.Domain.Maps;

public sealed record MapShapeDraft(Guid ShapeId, MapRectangle Bounds, Guid? BurialSpaceId, Guid? VerificationRecordId, int ZIndex);
