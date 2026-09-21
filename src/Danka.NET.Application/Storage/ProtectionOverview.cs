namespace Danka.NET.Application.Storage;

public sealed record ProtectionOverview(ProtectionConfiguration Configuration, long CurrentContentSequence, IReadOnlyList<MaintenanceRunDetails> Runs);
