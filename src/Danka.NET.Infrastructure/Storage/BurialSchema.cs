using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

internal static class BurialSchema
{
    internal static void Configure(ModelBuilder model, int version)
    {
        var sites = DatasetSchema.Row<BurialSite>(model);
        DatasetSchema.Check(sites, "Name", "length(trim(NameRaw)) > 0");
        var locations = DatasetSchema.Row<LocationNode>(model);
        locations.HasOne<BurialSite>().WithMany().HasForeignKey(value => value.BurialSiteId);
        locations.HasOne<LocationNode>().WithMany().HasForeignKey(value => value.ParentId);
        locations.HasIndex(value => new { value.BurialSiteId, value.ParentId, value.SortOrder });
        locations.HasIndex(value => value.BurialSiteId).IsUnique().HasFilter("Kind = 'Root'");
        DatasetSchema.Check(locations, "Root", "(Kind = 'Root' AND ParentId IS NULL) OR (Kind <> 'Root' AND ParentId IS NOT NULL AND ParentId <> Id)");
        DatasetSchema.Check(locations, "Name", "length(trim(NameRaw)) > 0");
        var spaces = DatasetSchema.Row<BurialSpace>(model);
        if (version < 3) spaces.Ignore(value => value.CodeSearchKey);
        else spaces.HasIndex(value => new { value.IsDeleted, value.CodeKey });
        spaces.HasOne<BurialSite>().WithMany().HasForeignKey(value => value.BurialSiteId);
        spaces.HasOne<LocationNode>().WithMany().HasForeignKey(value => value.NumberingScopeNodeId);
        spaces.HasOne<AppUser>().WithMany().HasForeignKey(value => value.CheckedByUserId);
        spaces.HasIndex(value => new { value.BurialSiteId, value.NumberingScopeNodeId, value.CodeKey }).IsUnique();
        DatasetSchema.Check(spaces, "Code", "length(trim(CodeRaw)) > 0 AND length(trim(CodeKey)) > 0");
        DatasetSchema.Check(spaces, "Confirmed", "CheckStatus <> 'Confirmed' OR (CheckedByUserId IS NOT NULL AND CheckedAtUtc IS NOT NULL)");
        var rights = DatasetSchema.Row<BurialRight>(model);
        rights.HasOne<BurialSpace>().WithMany().HasForeignKey(value => value.BurialSpaceId);
        rights.HasOne<Household>().WithMany().HasForeignKey(value => value.HouseholdId);
        rights.HasOne<Person>().WithMany().HasForeignKey(value => value.HolderPersonId);
        rights.HasOne<Person>().WithMany().HasForeignKey(value => value.ContactPersonId);
        rights.HasOne<BurialRight>().WithMany().HasForeignKey(value => value.CorrectsRecordId);
        DatasetSchema.Check(rights, "Holder", "HouseholdId IS NOT NULL OR HolderPersonId IS NOT NULL");
        DatasetSchema.Check(rights, "Correction", "(EntryKind = 'Baseline' AND CorrectsRecordId IS NULL AND CorrectionReason IS NULL) OR (EntryKind = 'Correction' AND CorrectsRecordId IS NOT NULL AND CorrectsRecordId <> Id AND CorrectionReason IS NOT NULL AND length(trim(CorrectionReason)) > 0)");
        DatasetSchema.Date(rights, value => value.KnownSince, "KnownSince");
        var interments = DatasetSchema.Row<IntermentRecord>(model);
        interments.HasOne<DeceasedRecord>().WithMany().HasForeignKey(value => value.DeceasedRecordId);
        interments.HasOne<BurialSpace>().WithMany().HasForeignKey(value => value.BurialSpaceId);
        interments.HasOne<IntermentRecord>().WithMany().HasForeignKey(value => value.CorrectsRecordId);
        interments.HasIndex(value => new { value.DeceasedRecordId, value.BurialSpaceId }).IsUnique().HasFilter("Status = 'Current'");
        DatasetSchema.Check(interments, "Correction", "(EntryKind = 'Baseline' AND CorrectsRecordId IS NULL AND CorrectionReason IS NULL) OR (EntryKind = 'Correction' AND CorrectsRecordId IS NOT NULL AND CorrectsRecordId <> Id AND CorrectionReason IS NOT NULL AND length(trim(CorrectionReason)) > 0)");
        DatasetSchema.Date(interments, value => value.IntermentDate, "IntermentDate");
    }
}
