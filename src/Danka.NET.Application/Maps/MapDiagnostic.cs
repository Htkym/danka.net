namespace Danka.NET.Application.Maps;
public sealed record MapDiagnostic(string Code, string Message, Guid? ShapeId = null, Guid? BurialSpaceId = null);
