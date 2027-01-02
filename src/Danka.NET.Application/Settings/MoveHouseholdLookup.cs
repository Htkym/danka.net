using Zendiator;

namespace Danka.NET.Application.Settings;

public sealed record MoveHouseholdLookup(Guid OperationId, Guid Id, long ExpectedRevision, Guid NeighborId, long ExpectedNeighborRevision, bool Up)
    : ICommand<DirectorySettings>;
