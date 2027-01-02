using Zendiator;

namespace Danka.NET.Application.Settings;

public sealed record SaveTempleName(Guid OperationId, long ExpectedContentSequence, string TempleNameRaw, int? AutoLockMinutes = null) : ICommand<DirectorySettings>;
