namespace Danka.NET.Infrastructure.Storage;

internal sealed record RestoreJournal(int FormatVersion, Guid OperationId, WorkspacePointer NewPointer, WorkspacePointer? PreviousPointer);
