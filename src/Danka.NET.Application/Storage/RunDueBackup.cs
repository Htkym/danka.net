using Danka.NET.Domain.Records;
using Zendiator;

namespace Danka.NET.Application.Storage;

/// <summary>Runs only the administrator-configured due backup. It accepts no caller-selected output path or export data.</summary>
public sealed record RunDueBackup(MaintenanceTrigger Trigger) : ICommand<AutomaticBackupResult>;
