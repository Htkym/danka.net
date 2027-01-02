using Zendiator;
namespace Danka.NET.Application.Maps;
public sealed record ApproveVisitorBackground(Guid OperationId, Guid RevisionId, long ExpectedRevision) : ICommand<MapSaveResult>;
