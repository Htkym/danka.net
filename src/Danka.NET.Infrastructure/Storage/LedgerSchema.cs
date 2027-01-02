using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

internal static class LedgerSchema
{
    internal static void Configure(ModelBuilder model, int version)
    {
        var households = DatasetSchema.Row<Household>(model);
        if (version < 5)
        {
            households.Ignore(value => value.MaintenanceFeeYen);
            households.Ignore(value => value.GraveStatus);
            households.Ignore(value => value.BuddhaCountOverride);
            DatasetSchema.LegacyText(households, "ReadingRaw", version < 3
                ? ["Id", "DisplayNameRaw"]
                : ["Id", "ImportBatchId", "HouseholdCode", "HouseholdCodeKey", "DisplayNameRaw"]);
        }
        else
        {
            households.Property(value => value.GraveStatus).HasDefaultValue(GraveStatus.Unknown);
            DatasetSchema.Check(households, "MaintenanceFee", "MaintenanceFeeYen IS NULL OR MaintenanceFeeYen BETWEEN 0 AND 99999999");
            DatasetSchema.Check(households, "BuddhaCount", "BuddhaCountOverride IS NULL OR BuddhaCountOverride BETWEEN 0 AND 9999");
        }
        if (version < 3)
        {
            households.Ignore(value => value.PhoneKey);
            households.Ignore(value => value.HouseholdCode);
            households.Ignore(value => value.HouseholdCodeKey);
        }
        else
        {
            households.HasIndex(value => value.Id).HasFilter("IsDeleted = 1");
            households.HasIndex(value => value.PhoneKey);
            households.HasIndex(value => value.HouseholdCodeKey).IsUnique();
            DatasetSchema.Check(households, "Code", "(HouseholdCode IS NULL AND HouseholdCodeKey IS NULL) OR " +
                "(HouseholdCode IS NOT NULL AND HouseholdCodeKey IS NOT NULL AND length(trim(HouseholdCodeKey)) > 0)");
            var schedule = DatasetSchema.Row<DayScheduleRule>(model);
            schedule.HasIndex(value => value.Version).IsUnique();
            schedule.HasOne<AppUser>().WithMany().HasForeignKey(value => value.ConfirmedByUserId);
            if (version < 5)
            {
                schedule.Property(value => value.ConfirmationNoteRaw).IsRequired();
                DatasetSchema.Check(schedule, "Confirmation", "Version > 0 AND length(trim(ConfirmationNoteRaw)) > 0");
            }
            else DatasetSchema.Check(schedule, "Version", "Version > 0");
            DatasetSchema.Check(schedule, "Obon", "ObonMonth BETWEEN 1 AND 12 AND ObonDay BETWEEN 1 AND " +
                "CASE WHEN ObonMonth IN (4,6,9,11) THEN 30 WHEN ObonMonth = 2 THEN 28 ELSE 31 END");
            var batches = DatasetSchema.Row<CsvImportBatch>(model);
            batches.HasOne<AppUser>().WithMany().HasForeignKey(b => b.ApprovedByUserId);
            batches.HasOne<AppUser>().WithMany().HasForeignKey(b => b.CancelledByUserId);
            DatasetSchema.Check(batches, "Size", "RowCount > 0 AND RecordCount >= RowCount");
            var reason = version < 5 ? " AND CancelReason IS NOT NULL AND length(trim(CancelReason)) > 0" : "";
            DatasetSchema.Check(batches, "Cancellation",
                "(CancelledAtUtc IS NULL AND CancelledByUserId IS NULL AND CancelReason IS NULL) OR " +
                $"(CancelledAtUtc IS NOT NULL AND CancelledByUserId IS NOT NULL{reason})");
        }
        households.HasIndex(value => value.SearchKey);
        households.HasIndex(value => new { value.DistrictId, value.CategoryId });
        households.HasOne<BasicLookup>().WithMany().HasForeignKey(value => value.DistrictId);
        households.HasOne<BasicLookup>().WithMany().HasForeignKey(value => value.CategoryId);
        households.HasOne<Person>().WithMany().HasForeignKey(value => value.RepresentativePersonId);
        DatasetSchema.Check(households, "Name", "length(trim(DisplayNameRaw)) > 0");

        var people = DatasetSchema.Row<Person>(model);
        if (version < 3) people.Ignore(value => value.PhoneKey);
        else
        {
            people.HasIndex(value => value.Id).HasFilter("IsDeleted = 1");
            people.HasIndex(value => value.PhoneKey);
        }
        people.HasIndex(value => value.SearchKey);
        DatasetSchema.Check(people, "Name", "length(trim(NameRaw)) > 0");
        DatasetSchema.Date(people, value => value.BirthDate, "BirthDate");

        var aliases = DatasetSchema.Row<PersonSearchAlias>(model);
        aliases.HasOne<Person>().WithMany().HasForeignKey(value => value.PersonId);
        aliases.HasIndex(value => value.SearchKey);
        if (version < 3)
        {
            aliases.Ignore(value => value.IdentityKey);
            aliases.HasIndex(value => new { value.PersonId, value.Kind, value.SearchKey }).IsUnique().HasFilter("IsDeleted = 0");
        }
        else aliases.HasIndex(value => new { value.PersonId, value.Kind, value.IdentityKey }).IsUnique().HasFilter("IsDeleted = 0");
        DatasetSchema.Check(aliases, "Name", "length(trim(TextRaw)) > 0");

        var peopleHouseholds = DatasetSchema.Row<PersonHouseholdLink>(model);
        peopleHouseholds.HasOne<Person>().WithMany().HasForeignKey(value => value.PersonId);
        peopleHouseholds.HasOne<Household>().WithMany().HasForeignKey(value => value.HouseholdId);
        peopleHouseholds.HasIndex(value => new { value.PersonId, value.HouseholdId }).IsUnique().HasFilter("IsDeleted = 0");

        if (version >= 4)
        {
            var links = DatasetSchema.Row<KinshipLink>(model);
            links.HasOne<Person>().WithMany().HasForeignKey(link => link.FirstPersonId);
            links.HasOne<Person>().WithMany().HasForeignKey(link => link.SecondPersonId);
            links.HasIndex(link => new { link.FirstPersonId, link.SecondPersonId, link.Kind }).IsUnique().HasFilter("IsDeleted = 0");
            DatasetSchema.Check(links, "Endpoints", "FirstPersonId <> SecondPersonId AND (Kind <> 'Spouse' OR FirstPersonId < SecondPersonId)");
            DatasetSchema.Check(links, "Lineage", "(Kind = 'ParentChild' AND LineageKind IN ('Standard','Adopted')) OR " +
                "(Kind = 'Spouse' AND LineageKind IN ('Standard','FormerSpouse'))");
            DatasetSchema.Check(links, "Text", "length(RelationLabelRaw) <= 128 AND length(NoteRaw) <= 4096");
        }

        var deceased = DatasetSchema.Row<DeceasedRecord>(model);
        deceased.HasOne<Person>().WithMany().HasForeignKey(value => value.PersonId);
        deceased.HasIndex(value => value.PersonId).IsUnique();
        deceased.HasIndex(value => value.SecularSearchKey);
        DatasetSchema.Check(deceased, "Name", "length(trim(SecularNameRaw)) > 0");
        DatasetSchema.Date(deceased, value => value.DeathDate, "DeathDate", required: true);

        var deceasedHouseholds = DatasetSchema.Row<DeceasedHouseholdLink>(model);
        deceasedHouseholds.HasOne<DeceasedRecord>().WithMany().HasForeignKey(value => value.DeceasedRecordId);
        deceasedHouseholds.HasOne<Household>().WithMany().HasForeignKey(value => value.HouseholdId);
        deceasedHouseholds.HasIndex(value => new { value.DeceasedRecordId, value.HouseholdId }).IsUnique().HasFilter("IsDeleted = 0");
        var related = DatasetSchema.Row<DeceasedPersonLink>(model);
        related.HasOne<DeceasedRecord>().WithMany().HasForeignKey(value => value.DeceasedRecordId);
        related.HasOne<Person>().WithMany().HasForeignKey(value => value.RelatedPersonId);
        related.HasIndex(value => new { value.DeceasedRecordId, value.RelatedPersonId }).IsUnique().HasFilter("IsDeleted = 0");

        if (version >= 3)
        {
            deceased.HasIndex(value => new { value.IsDeleted, value.PersonId, value.Id });
            deceasedHouseholds.HasIndex(value => new { value.HouseholdId, value.IsDeleted, value.DeceasedRecordId });
            related.HasIndex(value => new { value.RelatedPersonId, value.IsDeleted, value.DeceasedRecordId });
        }

        var names = DatasetSchema.Row<DharmaNameRecord>(model);
        names.HasOne<Person>().WithMany().HasForeignKey(value => value.PersonId);
        if (version < 3)
        {
            names.Ignore(value => value.Kind);
            names.Ignore(value => value.GrantedOn);
            names.Ignore(value => value.NoteRaw);
            names.Ignore(value => value.ChangeReasonRaw);
            names.HasOne<DharmaNameRecord>().WithMany().HasForeignKey(value => value.CorrectionOfId);
        }
        else
        {
            DatasetSchema.Date(names, value => value.GrantedOn, "GrantedOn");
            names.HasOne<DharmaNameRecord>().WithMany().HasForeignKey(value => new { value.PersonId, value.CorrectionOfId })
                .HasPrincipalKey(value => new { value.PersonId, value.Id });
            names.HasIndex(value => value.CorrectionOfId).IsUnique().HasFilter("CorrectionOfId IS NOT NULL");
            DatasetSchema.Check(names, "Predecessor", "CorrectionOfId IS NULL OR CorrectionOfId <> Id");
        }
        names.HasIndex(value => value.PersonId).IsUnique().HasFilter("Status = 'Current'");
        names.HasIndex(value => value.SearchKey);
        DatasetSchema.Check(names, "Name", "length(trim(NameRaw)) > 0");

        var rules = DatasetSchema.Row<MemorialRuleSet>(model);
        rules.HasIndex(value => new { value.RuleSetCode, value.Version }).IsUnique();
        rules.HasOne<AppUser>().WithMany().HasForeignKey(value => value.ConfirmedByUserId);
        DatasetSchema.Check(rules, "Version", "Version >= 1 AND EffectiveFromTargetYear BETWEEN 1 AND 9999 AND (EffectiveToTargetYear IS NULL OR EffectiveToTargetYear BETWEEN EffectiveFromTargetYear AND 9999)");
        if (version < 5) DatasetSchema.Check(rules, "Confirmed", "Status <> 'Confirmed' OR (ConfirmedByUserId IS NOT NULL AND ConfirmedAtUtc IS NOT NULL)");
        var items = DatasetSchema.Row<MemorialRuleItem>(model);
        items.HasOne<MemorialRuleSet>().WithMany().HasForeignKey(value => value.RuleSetId);
        items.HasIndex(value => new { value.RuleSetId, value.ItemCode }).IsUnique();
        DatasetSchema.Check(items, "Offset", "YearOffset BETWEEN 1 AND 9998 AND length(trim(ItemCode)) > 0 AND length(trim(Label)) > 0");
    }
}
