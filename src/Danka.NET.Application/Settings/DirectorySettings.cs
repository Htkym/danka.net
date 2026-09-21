namespace Danka.NET.Application.Settings;

public sealed record DirectorySettings(string TempleNameRaw, long ContentChangeSequence, IReadOnlyList<LookupOption> Lookups);
