using Zendiator;
namespace Danka.NET.Application.Maps;
public sealed record PublishMap(Guid OperationId, Guid RevisionId, long ExpectedRevision, string Reason) : ICommand<MapSaveResult>;
