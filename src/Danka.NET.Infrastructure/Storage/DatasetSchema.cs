using System.Linq.Expressions;
using Danka.NET.Domain.Dates;
using Danka.NET.Domain.Records;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Danka.NET.Infrastructure.Storage;

internal static class DatasetSchema
{
    internal static EntityTypeBuilder<T> Row<T>(ModelBuilder model) where T : Entity
    {
        var row = model.Entity<T>();
        row.HasBaseType((Type?)null).ToTable(typeof(T).Name);
        row.HasKey(value => value.Id);
        row.Property(value => value.Id).ValueGeneratedNever();
        row.Property(value => value.Revision).IsConcurrencyToken();
        Check(row, "Revision", "Revision >= 1");
        if (typeof(SoftDeletableEntity).IsAssignableFrom(typeof(T)))
            row.HasOne<AppUser>().WithMany().HasForeignKey(nameof(SoftDeletableEntity.DeletedByUserId)).OnDelete(DeleteBehavior.Restrict);
        return row;
    }

    internal static void LegacyText<T>(EntityTypeBuilder<T> row, string name, params ReadOnlySpan<string> preceding) where T : class
    {
        for (var i = 0; i < preceding.Length; i++)
            row.Property(preceding[i]).HasColumnOrder(i);
        row.Property<string?>(name).HasColumnOrder(preceding.Length);
    }

    internal static void Check<T>(EntityTypeBuilder<T> row, string name, string sql) where T : class =>
        row.ToTable(table => table.HasCheckConstraint("CK_" + typeof(T).Name + "_" + name, sql));

    internal static void Date<T>(EntityTypeBuilder<T> row, Expression<Func<T, HistoricalDate?>> property, string prefix, bool required = false) where T : class
    {
        row.OwnsOne(property, date =>
        {
            foreach (var field in typeof(HistoricalDate).GetProperties())
                date.Property(field.Name).HasColumnName(prefix + "_" + field.Name);
            date.Property<long>("Revision").HasColumnName("Revision").IsConcurrencyToken();
            date.HasOne<AppUser>().WithMany().HasForeignKey(value => value.VerifiedByUserId).OnDelete(DeleteBehavior.Restrict);
        });
        row.Navigation(property).IsRequired(required);
        var p = prefix + "_";
        var precision = p + "Precision";
        var year = p + "GregorianYear";
        var month = p + "Month";
        var day = p + "Day";
        Check(row, prefix + "Parts", $"({precision} IS NULL AND {year} IS NULL AND {month} IS NULL AND {day} IS NULL) OR " +
            $"({precision} = 'Unknown' AND {year} IS NULL AND {month} IS NULL AND {day} IS NULL) OR " +
            $"({precision} = 'Year' AND {year} IS NOT NULL AND {year} BETWEEN 1 AND 9999 AND {month} IS NULL AND {day} IS NULL) OR " +
            $"({precision} = 'YearMonth' AND {year} IS NOT NULL AND {year} BETWEEN 1 AND 9999 AND {month} IS NOT NULL AND {month} BETWEEN 1 AND 12 AND {day} IS NULL) OR " +
            $"({precision} = 'FullDate' AND {year} IS NOT NULL AND {year} BETWEEN 1 AND 9999 AND {month} IS NOT NULL AND {month} BETWEEN 1 AND 12 AND {day} IS NOT NULL AND {day} BETWEEN 1 AND " +
            $"CASE WHEN {month} IN (4,6,9,11) THEN 30 WHEN {month} = 2 THEN 28 + CASE WHEN {year} % 4 = 0 AND ({year} % 100 <> 0 OR {year} % 400 = 0) THEN 1 ELSE 0 END ELSE 31 END)");
    }

    internal static void ConfigureCommon(ModelBuilder model, int version)
    {
        foreach (var entity in model.Model.GetEntityTypes().Where(e => typeof(ICsvImportedRecord).IsAssignableFrom(e.ClrType)).ToArray())
        {
            var row = model.Entity(entity.ClrType);
            if (version < 3) row.Ignore(nameof(ICsvImportedRecord.ImportBatchId));
            else row.HasOne(typeof(CsvImportBatch)).WithMany().HasForeignKey(nameof(ICsvImportedRecord.ImportBatchId));
        }
        model.Ignore<Entity>();
        model.Ignore<SoftDeletableEntity>();
        foreach (var entity in model.Model.GetEntityTypes().ToArray())
        {
            if (typeof(SoftDeletableEntity).IsAssignableFrom(entity.ClrType))
            {
                var reason = version < 5 ? " AND DeleteReason IS NOT NULL AND length(trim(DeleteReason)) > 0" : "";
                model.Entity(entity.ClrType).ToTable(table => table.HasCheckConstraint($"CK_{entity.GetTableName()}_Deletion",
                    "(IsDeleted = 0 AND DeletedAtUtc IS NULL AND DeletedByUserId IS NULL AND DeleteReason IS NULL) OR " +
                    $"(IsDeleted = 1 AND DeletedAtUtc IS NOT NULL AND DeletedByUserId IS NOT NULL{reason})"));
            }
            var store = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());
            foreach (var property in entity.GetProperties())
            {
                var column = property.GetColumnName(store)!;
                var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
                if (type.IsEnum)
                {
                    property.SetValueConverter((Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter)Activator.CreateInstance(
                        typeof(Microsoft.EntityFrameworkCore.Storage.ValueConversion.EnumToStringConverter<>).MakeGenericType(type), new object?[] { null })!);
                    var names = type.Name switch
                    {
                        nameof(EntryKind) when version < 3 => ["Baseline", "Correction"],
                        nameof(CurrentRecordStatus) when version < 3 => ["Current", "Voided"],
                        nameof(UsageStatus) when version < 3 => ["Unknown", "Vacant", "InUse"],
                        nameof(ShapeKind) when version < 3 => ["Rectangle"],
                        nameof(BurialSiteKind) when version < 5 => ["Cemetery", "Columbarium", "Combined"],
                        nameof(BurialSpaceKind) when version < 5 => ["GravePlot", "ColumbariumSlot", "CollectiveSpace"],
                        _ => Enum.GetNames(type)
                    };
                    var allowed = string.Join(",", names.Select(name => "'" + name + "'"));
                    var owner = entity.IsOwned() ? entity.FindOwnership()!.PrincipalEntityType : entity;
                    model.Entity(owner.ClrType).ToTable(table => table.HasCheckConstraint("CK_" + owner.GetTableName() + "_" + column, $"\"{column}\" IN ({allowed})"));
                }
                if (type == typeof(Guid))
                {
                    var owner = entity.IsOwned() ? entity.FindOwnership()!.PrincipalEntityType : entity;
                    model.Entity(owner.ClrType).ToTable(table => table.HasCheckConstraint("CK_" + owner.GetTableName() + "_" + column, $"\"{column}\" <> '00000000-0000-0000-0000-000000000000'"));
                }
                if (type == typeof(DateTimeOffset))
                    property.SetValueConverter(new Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<DateTimeOffset, string>(
                        value => value.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                        value => DateTimeOffset.ParseExact(value, "O", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None)));
            }
            foreach (var foreignKey in entity.GetForeignKeys())
                if (!foreignKey.IsOwnership && foreignKey.DeleteBehavior != DeleteBehavior.SetNull)
                    foreignKey.DeleteBehavior = DeleteBehavior.Restrict;
        }
    }
}
