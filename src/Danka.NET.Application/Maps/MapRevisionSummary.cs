using Danka.NET.Domain.Records;
namespace Danka.NET.Application.Maps;
public sealed record MapRevisionSummary(Guid Id, long Revision, int Version, MapRevisionStatus Status);
