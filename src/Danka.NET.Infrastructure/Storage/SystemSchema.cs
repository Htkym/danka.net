using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;

namespace Danka.NET.Infrastructure.Storage;

internal static class SystemSchema
{
    internal static IEnumerable<KeyValuePair<string, string>> TemplateProfiles(int version) => version switch
    {
        < 3 => GuideTemplateSettings.Profiles.Where(p => p.Key == "visitor-guide"),
        3 => GuideTemplateSettings.Profiles.Where(p => p.Key != "family-tree"),
        _ => GuideTemplateSettings.Profiles
    };

    internal static void Configure(ModelBuilder model, int version)
    {
        var metadata = model.Entity<DatasetMetadata>();
        metadata.ToTable(nameof(DatasetMetadata));
        metadata.HasKey(value => value.Singleton);
        metadata.Property(value => value.Singleton).ValueGeneratedNever();
        metadata.HasIndex(value => value.DatasetId).IsUnique();
        metadata.Property(value => value.ContentChangeSequence).IsConcurrencyToken();
        DatasetSchema.Check(metadata, "Singleton", $"Singleton = 1 AND SchemaVersion = {version} AND SearchNormalizationVersion = {(version < 3 ? 1 : 2)} AND ContentChangeSequence >= 0");

        var lookups = DatasetSchema.Row<BasicLookup>(model);
        lookups.HasIndex(value => new { value.Kind, value.Code }).IsUnique();
        DatasetSchema.Check(lookups, "Code", "length(trim(Code)) > 0 AND length(trim(LabelRaw)) > 0");
        var users = DatasetSchema.Row<AppUser>(model);
        users.HasIndex(value => value.NormalizedLoginName).IsUnique();
        DatasetSchema.Check(users, "Credentials", "length(trim(LoginName)) > 0 AND length(trim(NormalizedLoginName)) > 0 AND length(trim(DisplayNameRaw)) > 0 AND length(CredentialHash) > 0 AND CredentialProfileVersion >= 1 AND FailedAttemptCount >= 0 AND SecurityVersion >= 1");
        var protection = DatasetSchema.Row<ProtectionSettings>(model);
        protection.HasIndex(value => value.Singleton).IsUnique();
        DatasetSchema.Check(protection, "Settings", "Singleton = 1 AND BackupIntervalMinutes BETWEEN 1 AND 1440 AND RetainedBackupCount BETWEEN 1 AND 1000 AND AutoLockMinutes BETWEEN 1 AND 1440");
        var template = DatasetSchema.Row<GuideTemplateSettings>(model);
        if (version < 3)
        {
            template.HasIndex(value => value.Singleton).IsUnique();
            DatasetSchema.Check(template, "Profile", "Singleton = 1 AND TemplateId = 'visitor-guide' AND TemplateVersion = 1 AND PageProfile = 'A4-landscape' AND FixedLabelProfile = 'ja-v1'");
        }
        else
        {
            template.HasIndex(value => value.TemplateId).IsUnique();
            var profiles = string.Join(" OR ", TemplateProfiles(version).Select(p => $"(TemplateId = '{p.Key}' AND PageProfile = '{p.Value}')"));
            DatasetSchema.Check(template, "Profile", $"Singleton = 1 AND TemplateVersion = 1 AND FixedLabelProfile = 'ja-v1' AND ({profiles})");
        }
        var resources = model.Entity<GuideTemplateResource>();
        resources.ToTable(nameof(GuideTemplateResource));
        resources.HasKey(value => new { value.TemplateSettingsId, value.AssetId });
        resources.HasOne<GuideTemplateSettings>().WithMany().HasForeignKey(value => value.TemplateSettingsId);
        resources.HasOne<AssetDescriptor>().WithMany().HasForeignKey(value => value.AssetId);

        var audit = model.Entity<AuditEvent>();
        audit.ToTable(nameof(AuditEvent));
        audit.HasKey(value => value.Sequence);
        audit.Property(value => value.Sequence).ValueGeneratedOnAdd();
        audit.HasIndex(value => value.Id).IsUnique();
        audit.HasIndex(value => new { value.EntityType, value.EntityId, value.Sequence });
        audit.HasIndex(value => value.OperationId);
        audit.HasOne<AppUser>().WithMany().HasForeignKey(value => value.ActorUserId);
        DatasetSchema.Check(audit, "Actor", "Sequence > 0 AND ((ActorKind = 'User' AND ActorUserId IS NOT NULL) OR (ActorKind IN ('System', 'Recovery') AND ActorUserId IS NULL)) AND json_valid(BeforeAfterJson)");
        var receipt = model.Entity<OperationReceipt>();
        receipt.ToTable(nameof(OperationReceipt));
        receipt.HasKey(value => value.OperationId);
        receipt.Property(value => value.OperationId).ValueGeneratedNever();
        receipt.HasOne<AppUser>().WithMany().HasForeignKey(value => value.ActorUserId);
        DatasetSchema.Check(receipt, "Digest", "length(RequestDigest) = 64 AND length(trim(OperationKind)) > 0 AND json_valid(ResultReferenceJson)");
        var maintenance = DatasetSchema.Row<MaintenanceRun>(model);
        if (version < 3) maintenance.Ignore(value => value.VerificationJson);
        else maintenance.HasIndex(value => new { value.Kind, value.Status, value.StartedAtUtc });
        DatasetSchema.Check(maintenance, "Sequence", "SnapshotSequence >= 0");
    }
}
