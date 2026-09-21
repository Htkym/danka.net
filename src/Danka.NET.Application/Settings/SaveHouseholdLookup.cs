using Danka.NET.Domain.Records;
using Zendiator;

namespace Danka.NET.Application.Settings;

public sealed record SaveHouseholdLookup(Guid OperationId, Guid Id, long ExpectedRevision, LookupKind Kind,
    string Code, string LabelRaw, int SortOrder, bool IsActive, string Reason) : ICommand<LookupOption>;
