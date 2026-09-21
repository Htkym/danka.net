using Zendiator;

namespace Danka.NET.Application.Storage;

public sealed record CreateBackup(string Destination) : ICommand<WorkspaceArchiveResult>;
