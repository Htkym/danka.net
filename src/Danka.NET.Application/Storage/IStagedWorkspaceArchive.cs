namespace Danka.NET.Application.Storage;

/// <summary>Owns an authenticated, verified temporary archive until the application authorizes promotion.</summary>
public interface IStagedWorkspaceArchive : IStagedOutputFile
{
    WorkspaceArchiveResult Result { get; }
}
