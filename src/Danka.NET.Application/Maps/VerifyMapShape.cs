using Danka.NET.Domain.Dates;
using Zendiator;
namespace Danka.NET.Application.Maps;
public sealed record VerifyMapShape(Guid OperationId, Guid RevisionId, long ExpectedRevision, Guid ShapeId, VerificationStatus Result, string Reason) : ICommand<MapSaveResult>;
