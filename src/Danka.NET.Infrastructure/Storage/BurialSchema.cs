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
        var initial = version < 3 ? "EntryKind = 'Baseline'" : "EntryKind <> 'Correction'";
        var reason = version < 5 ? " AND CorrectionReason IS NOT NULL AND length(trim(CorrectionReason)) > 0" : "";
        var correction = $"({initial} AND CorrectsRecordId IS NULL AND CorrectionReason IS NULL) OR (EntryKind = 'Correction' AND CorrectsRecordId IS NOT NULL AND CorrectsRecordId <> Id{reason})";
        var rights = DatasetSchema.Row<BurialRight>(model);
        rights.HasOne<BurialSpace>().WithMany().HasForeignKey(value => value.BurialSpaceId);
        rights.HasOne<Household>().WithMany().HasForeignKey(value => value.HouseholdId);
        rights.HasOne<Person>().WithMany().HasForeignKey(value => value.HolderPersonId);
        rights.HasOne<Person>().WithMany().HasForeignKey(value => value.ContactPersonId);
        rights.HasOne<BurialRight>().WithMany().HasForeignKey(value => value.CorrectsRecordId);
        DatasetSchema.Check(rights, "Holder", "HouseholdId IS NOT NULL OR HolderPersonId IS NOT NULL");
        if (version < 3)
        {
            rights.Ignore(value => value.EndedOn);
            rights.Ignore(value => value.PredecessorId);
        }
        else
        {
            rights.HasOne<BurialRight>().WithMany().HasForeignKey(value => value.PredecessorId);
            DatasetSchema.Date(rights, value => value.EndedOn, "EndedOn");
            DatasetSchema.Check(rights, "Predecessor", "(EntryKind IN ('Succession', 'Relinquished') AND PredecessorId IS NOT NULL AND PredecessorId <> Id) OR (EntryKind IN ('Baseline', 'Correction') AND PredecessorId IS NULL)");
            DatasetSchema.Check(rights, "Ended", "(Status = 'Historical') = (EndedOn_Precision IS NOT NULL)");
            DatasetSchema.Check(rights, "Return", "EntryKind <> 'Relinquished' OR Status = 'Historical'");
        }
        DatasetSchema.Check(rights, "Correction", correction);
        DatasetSchema.Date(rights, value => value.KnownSince, "KnownSince");
        var interments = DatasetSchema.Row<IntermentRecord>(model);
        interments.HasOne<DeceasedRecord>().WithMany().HasForeignKey(value => value.DeceasedRecordId);
        interments.HasOne<BurialSpace>().WithMany().HasForeignKey(value => value.BurialSpaceId);
        interments.HasOne<IntermentRecord>().WithMany().HasForeignKey(value => value.CorrectsRecordId);
        interments.HasIndex(value => new { value.DeceasedRecordId, value.BurialSpaceId }).IsUnique().HasFilter("Status = 'Current'");
        if (version < 3)
        {
            interments.Ignore(value => value.EndedOn);
            interments.Ignore(value => value.PredecessorId);
            interments.Ignore(value => value.IntermentKind);
        }
        else
        {
            interments.HasOne<IntermentRecord>().WithMany().HasForeignKey(value => value.PredecessorId);
            DatasetSchema.Date(interments, value => value.EndedOn, "EndedOn");
            DatasetSchema.Check(interments, "Predecessor", "(EntryKind IN ('Split', 'Reburial') AND PredecessorId IS NOT NULL AND PredecessorId <> Id) OR (EntryKind IN ('Baseline', 'Correction') AND PredecessorId IS NULL)");
            DatasetSchema.Check(interments, "Ended", "(Status = 'Historical') = (EndedOn_Precision IS NOT NULL)");
            DatasetSchema.Check(interments, "Split", "EntryKind <> 'Split' OR IntermentKind = 'Split'");
        }
        DatasetSchema.Check(interments, "Correction", correction);
        DatasetSchema.Date(interments, value => value.IntermentDate, "IntermentDate");

        if (version >= 5)
        {
            var tablets = DatasetSchema.Row<MemorialTabletRecord>(model);
            tablets.HasOne<BurialSpace>().WithMany().HasForeignKey(value => value.BurialSpaceId);
            tablets.HasOne<Household>().WithMany().HasForeignKey(value => value.HouseholdId);
            tablets.HasOne<DeceasedRecord>().WithMany().HasForeignKey(value => value.DeceasedRecordId);
            DatasetSchema.Check(tablets, "Subject", "HouseholdId IS NOT NULL OR DeceasedRecordId IS NOT NULL OR (InscriptionRaw IS NOT NULL AND length(trim(InscriptionRaw)) > 0)");
            DatasetSchema.Check(tablets, "Text", "length(InscriptionRaw) <= 256 AND length(NoteRaw) <= 2048");
        }
    }
}
