using Danka.NET.Domain.Records;

namespace Danka.NET.Application.Settings;

public sealed record LookupOption(Guid Id, long Revision, LookupKind Kind, string Code, string LabelRaw, int SortOrder, bool IsActive);
