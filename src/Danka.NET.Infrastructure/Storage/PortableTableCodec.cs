using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Danka.NET.Application.Export;
using Danka.NET.Domain.Records;
using Danka.NET.Infrastructure.Protection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Danka.NET.Infrastructure.Storage;

/// <summary>Streams the fixed dataset schema as portable JSONL without reading credentials or key material.</summary>
internal static class PortableTableCodec
{
    private const int MaxLineBytes = 8 * 1024 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly byte[] NewLine = [(byte)'\n'];
    private static readonly HashSet<string> AppUserSecretColumns = new(StringComparer.OrdinalIgnoreCase)
    {
        "CredentialHash", "CredentialProfileVersion", "CredentialUpdatedAtUtc", "FailedAttemptCount", "LockoutUntilUtc", "SecurityVersion"
    };
    private static readonly Lazy<Dictionary<(string Table, string Name), LogicalColumnType>>[] LogicalColumns =
        Enumerable.Range(1, DatasetMetadata.CurrentSchemaVersion)
            .Select(version => new Lazy<Dictionary<(string, string), LogicalColumnType>>(() => CreateLogicalColumns(version))).ToArray();

    private static readonly string[] LegacyTables =
    [
        "Household", "Person", "PersonSearchAlias", "PersonHouseholdLink", "DeceasedRecord", "DeceasedHouseholdLink", "DeceasedPersonLink", "DharmaNameRecord", "MemorialRuleSet", "MemorialRuleItem",
        "BurialSite", "LocationNode", "BurialSpace", "BurialRight", "IntermentRecord",
        "MapDocument", "MapRevision", "MapShape", "MapVerificationRecord", "AssetDescriptor", "VisitorBackgroundApproval",
        "DatasetMetadata", "BasicLookup", "AppUser", "ProtectionSettings", "GuideTemplateSettings", "GuideTemplateResource", "AuditEvent", "OperationReceipt", "MaintenanceRun"
    ];

    private static readonly string[] Version3Tables = [.. LegacyTables, "MapFacility", "CsvImportBatch", "DayScheduleRule"];
    private static readonly string[] Version4Tables = [.. Version3Tables, "KinshipLink"];
    internal static IReadOnlyList<string> Tables { get; } = [.. Version4Tables, "TableExportTemplate", "MemorialTabletRecord"];
    internal static IReadOnlyList<string> TablesFor(int version) => version switch
    {
        1 or 2 => LegacyTables,
        3 => Version3Tables,
        4 => Version4Tables,
        5 => Tables,
        _ => throw new InvalidDataException("Unsupported dataset version.")
    };

    private static readonly IReadOnlyDictionary<string, HashSet<string>> LegacyColumns = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal)
    {
        ["Household"] = Soft("DisplayNameRaw", "ReadingRaw", "SearchKey", "PostalCodeRaw", "AddressRaw", "PhoneRaw", "DistrictId", "CategoryId", "RepresentativePersonId", "NoteRaw"),
        ["Person"] = WithDate(Soft("NameRaw", "ReadingRaw", "SearchKey", "PostalCodeRaw", "AddressRaw", "PhoneRaw", "NoteRaw"), "BirthDate"),
        ["PersonSearchAlias"] = Soft("PersonId", "Kind", "TextRaw", "ReadingRaw", "SearchKey"),
        ["PersonHouseholdLink"] = Soft("PersonId", "HouseholdId", "RelationshipRaw", "NoteRaw"),
        ["DeceasedRecord"] = WithDate(Soft("PersonId", "SecularNameRaw", "SecularReadingRaw", "SecularSearchKey", "RecordedAgeLabel", "RecordedAgeText", "NoteRaw"), "DeathDate"),
        ["DeceasedHouseholdLink"] = Soft("DeceasedRecordId", "HouseholdId", "RelationshipRaw", "NoteRaw"),
        ["DeceasedPersonLink"] = Soft("DeceasedRecordId", "RelatedPersonId", "RelationshipRaw", "RoleLabelRaw", "NoteRaw"),
        ["DharmaNameRecord"] = Entity("PersonId", "NameRaw", "ReadingRaw", "SearchKey", "Status", "CorrectionOfId"),
        ["MemorialRuleSet"] = Entity("RuleSetCode", "Version", "NameRaw", "EffectiveFromTargetYear", "EffectiveToTargetYear", "Status", "LeapDayPolicy", "ConfirmedByUserId", "ConfirmedAtUtc", "ConfirmationNoteRaw"),
        ["MemorialRuleItem"] = Entity("RuleSetId", "ItemCode", "Label", "YearOffset", "SortOrder", "IsEnabled"),
        ["BurialSite"] = Entity("NameRaw", "Kind", "NoteRaw"),
        ["LocationNode"] = Entity("BurialSiteId", "ParentId", "Kind", "CodeRaw", "NameRaw", "SortOrder"),
        ["BurialSpace"] = Soft("BurialSiteId", "NumberingScopeNodeId", "CodeRaw", "CodeKey", "Kind", "UsageStatus", "CheckStatus", "CheckReasonRaw", "CheckedByUserId", "CheckedAtUtc", "RestrictionStatus", "RestrictionNoteRaw", "NoteRaw"),
        ["BurialRight"] = WithDate(Entity("BurialSpaceId", "HouseholdId", "HolderPersonId", "ContactPersonId", "ContactNoteRaw", "EntryKind", "Status", "CorrectsRecordId", "CorrectionReason"), "KnownSince"),
        ["IntermentRecord"] = WithDate(Entity("DeceasedRecordId", "BurialSpaceId", "EntryKind", "Status", "CorrectsRecordId", "CorrectionReason", "NoteRaw"), "IntermentDate"),
        ["MapDocument"] = Entity("BurialSiteId", "InternalNameRaw", "PublishedRevisionId", "Status"),
        ["MapRevision"] = Entity("MapDocumentId", "Version", "BaseRevisionId", "Status", "SchemaVersion", "ContentDigest", "CanvasWidth", "CanvasHeight", "CoordinateUnit", "InternalBackgroundAssetId", "InternalBackgroundScale", "InternalBackgroundOffsetX", "InternalBackgroundOffsetY", "VisitorBackgroundAssetId", "VisitorBackgroundApprovalId", "VisitorBackgroundScale", "VisitorBackgroundOffsetX", "VisitorBackgroundOffsetY", "PublicationNoteRaw", "PublishedByUserId", "PublishedAtUtc"),
        ["MapShape"] = Names("MapRevisionId", "ShapeId", "ShapeKind", "X", "Y", "Width", "Height", "RotationDegrees", "BurialSpaceId", "VerificationRecordId", "DisplayOrder"),
        ["MapVerificationRecord"] = Entity("MapDocumentId", "SourceRevisionId", "ShapeId", "BurialSpaceId", "ContentDigest", "Result", "CheckedByUserId", "CheckedAtUtc", "ReasonRaw"),
        ["AssetDescriptor"] = Entity("StorageObjectId", "Kind", "DerivativeOfAssetId", "OriginalFileNameRaw", "MediaType", "PlaintextSha256", "CiphertextSha256", "PlaintextLength", "StoredLength", "WidthPx", "HeightPx", "CryptoProfileId", "KeyId", "MetadataPolicy"),
        ["VisitorBackgroundApproval"] = Entity("MapDocumentId", "AssetId", "PlaintextSha256", "PlacementDigest", "Status", "ApprovedByUserId", "ApprovedAtUtc", "ReviewNoteRaw"),
        ["DatasetMetadata"] = Names("Singleton", "DatasetId", "SchemaVersion", "TempleNameRaw", "IsDemo", "ContentChangeSequence", "SearchNormalizationVersion"),
        ["BasicLookup"] = Entity("Kind", "Code", "LabelRaw", "SortOrder", "IsActive"),
        ["AppUser"] = Entity("LoginName", "NormalizedLoginName", "DisplayNameRaw", "Role", "Status", "CredentialHash", "CredentialProfileVersion", "FailedAttemptCount", "LockoutUntilUtc", "CredentialUpdatedAtUtc", "SecurityVersion"),
        ["ProtectionSettings"] = Entity("Singleton", "BackupTarget", "BackupIntervalMinutes", "RetainedBackupCount", "AutoLockMinutes", "RecoveryKeyId", "LastRecoveryVerifiedAtUtc"),
        ["GuideTemplateSettings"] = Entity("Singleton", "TemplateId", "TemplateVersion", "PageProfile", "FixedLabelProfile"),
        ["GuideTemplateResource"] = Names("TemplateSettingsId", "AssetId"),
        ["AuditEvent"] = Names("Sequence", "Id", "ActorUserId", "ActorKind", "OccurredAtUtc", "OperationId", "EntityType", "EntityId", "Action", "Reason", "BeforeAfterJson"),
        ["OperationReceipt"] = Names("OperationId", "ActorUserId", "OperationKind", "RequestDigest", "ResultReferenceJson", "CommittedAtUtc"),
        ["MaintenanceRun"] = Entity("Kind", "TriggerKind", "SnapshotSequence", "StartedAtUtc", "FinishedAtUtc", "Status", "OutputReference", "ErrorCode")
    };

    private static readonly IReadOnlyDictionary<string, HashSet<string>> Version3Columns = CreateKnownColumns(3);
    private static readonly IReadOnlyDictionary<string, HashSet<string>> Version5Columns = CreateKnownColumns(5);

    private static IReadOnlyDictionary<string, HashSet<string>> ColumnsFor(int version) => version switch
    {
        < 3 => LegacyColumns,
        < 5 => Version3Columns,
        _ => Version5Columns
    };

    private static Dictionary<string, HashSet<string>> CreateKnownColumns(int version)
    {
        var columns = LegacyColumns.ToDictionary(item => item.Key, item => new HashSet<string>(item.Value, StringComparer.Ordinal));
        columns["KinshipLink"] = Soft("FirstPersonId", "SecondPersonId", "Kind", "LineageKind", "RelationLabelRaw", "SortOrder", "NoteRaw");
        columns["Person"].Add("PhoneKey");
        columns["Household"].UnionWith(["PhoneKey", "HouseholdCode", "HouseholdCodeKey"]);
        columns["DayScheduleRule"] = Entity("Version", "IncludeDeathDay", "ObonMonth", "ObonDay", "ObonAfterFortyNine",
            "ConfirmedByUserId", "ConfirmedAtUtc", "ConfirmationNoteRaw");
        columns["CsvImportBatch"] = Entity("Kind", "ApprovedByUserId", "EncodingName", "RowCount", "RecordCount",
            "CancelledAtUtc", "CancelledByUserId", "CancelReason");
        foreach (var table in new[] { "Household", "Person", "PersonHouseholdLink", "DeceasedRecord", "DeceasedHouseholdLink",
            "DharmaNameRecord", "BurialSpace", "BurialRight" })
            columns[table].Add("ImportBatchId");
        columns["PersonSearchAlias"].Add("IdentityKey");
        WithDate(columns["DharmaNameRecord"], "GrantedOn").UnionWith(["Kind", "NoteRaw", "ChangeReasonRaw"]);
        columns["BurialSpace"].Add("CodeSearchKey");
        columns["MaintenanceRun"].Add("VerificationJson");
        WithDate(columns["BurialRight"], "EndedOn").Add("PredecessorId");
        WithDate(columns["IntermentRecord"], "EndedOn").UnionWith(["PredecessorId", "IntermentKind"]);
        columns["MapShape"].Add("VerticesJson");
        columns["MapFacility"] = Names("MapRevisionId", "MarkerId", "Kind", "X", "Y");
        if (version >= 5)
        {
            columns["Household"].Remove("ReadingRaw");
            columns["Household"].UnionWith(["MaintenanceFeeYen", "GraveStatus", "BuddhaCountOverride"]);
            columns["AuditEvent"].Remove("Reason");
            columns["MapShape"].UnionWith(["Role", "LocationNodeId", "LabelRaw", "IsLocked", "StylePreset"]);
            columns["MapFacility"].Add("LabelRaw");
            columns["TableExportTemplate"] = Soft("NameRaw", "DescriptionRaw", "BuiltInKey", "SortOrder", "DefinitionJson");
            columns["MemorialTabletRecord"] = Soft("BurialSpaceId", "HouseholdId", "DeceasedRecordId", "InscriptionRaw", "NoteRaw");
        }
        return columns;
    }

    internal static async Task<PortableTableInventory[]> InspectAsync(SqliteConnection connection, CancellationToken cancellationToken = default, int version = DatasetMetadata.CurrentSchemaVersion)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var schemas = await ReadSchemasAsync(connection, cancellationToken, version).ConfigureAwait(false);
        var tables = TablesFor(version);
        var inventory = new PortableTableInventory[tables.Count];
        for (var index = 0; index < tables.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var schema = schemas[tables[index]];
            inventory[index] = new PortableTableInventory(schema.Table, LogicalPath(schema.Table),
                await CountAsync(connection, schema.Table, null, cancellationToken).ConfigureAwait(false),
                await DeletedCountAsync(connection, schema, cancellationToken).ConfigureAwait(false),
                await StatesAsync(connection, schema, cancellationToken).ConfigureAwait(false),
                schema.ExportColumns.Select(column => new PortableColumn(column.Name, column.SqliteType, column.IsNullable)).ToArray());
        }
        return inventory;
    }

    internal static IReadOnlyList<ArchiveSourceEntry> CreateSources(SqliteConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var entries = new List<ArchiveSourceEntry>(Tables.Count + 4);
        foreach (var table in Tables)
        {
            var capturedTable = table;
            entries.Add(new ArchiveSourceEntry(LogicalPath(capturedTable), (destination, token) => WriteTableAsync(connection, capturedTable, destination, token)));
        }
        entries.Add(new ArchiveSourceEntry("csv/households.csv", (destination, token) => WriteCsvAsync(connection, "Household", destination, token)));
        entries.Add(new ArchiveSourceEntry("csv/deceased-records.csv", (destination, token) => WriteCsvAsync(connection, "DeceasedRecord", destination, token)));
        entries.Add(new ArchiveSourceEntry("csv/burial-spaces.csv", (destination, token) => WriteCsvAsync(connection, "BurialSpace", destination, token)));
        entries.Add(new ArchiveSourceEntry("schema/portable-v1.json", (destination, token) => WriteSchemaAsync(connection, destination, token)));
        return entries;
    }

    internal static async Task ValidateLogicalRowsAsync(SqliteConnection connection, CancellationToken token, int version = DatasetMetadata.CurrentSchemaVersion)
    {
        foreach (var schema in (await ReadSchemasAsync(connection, token, version).ConfigureAwait(false)).Values)
        {
            using var command = connection.CreateCommand();
            var columns = schema.Columns.Where(column => column.LogicalType is not null).ToArray();
            if (columns.Length == 0) continue;
            command.CommandText = "SELECT " + string.Join(",", columns.Select(column => "\"" + column.Name + "\"")) + " FROM \"" + schema.Table + "\"";
            using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false))
                for (var index = 0; index < columns.Length; index++)
                    if (!reader.IsDBNull(index)) ValidateLogicalText(reader.GetString(index), schema.Table, columns[index]);
        }
    }

    internal static async Task<long> ImportTableAsync(SqliteConnection connection, string logicalName, Stream source, CancellationToken cancellationToken = default, int version = DatasetMetadata.CurrentSchemaVersion)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrEmpty(logicalName);
        var table = TablesFor(version).SingleOrDefault(value => string.Equals(LogicalPath(value), logicalName, StringComparison.Ordinal));
        if (table is null) throw new InvalidDataException("The portable table path is not allowed.");

        var schemas = await ReadSchemasAsync(connection, cancellationToken, version).ConfigureAwait(false);
        var schema = schemas[table];
        using var command = CreateInsertCommand(connection, schema);
        var reader = new Utf8LineReader(source);
        var line = new byte[MaxLineBytes];
        long rows = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var length = await reader.ReadLineAsync(line, cancellationToken).ConfigureAwait(false);
            if (length < 0) break;
            if (length == 0) throw new InvalidDataException("Portable JSONL cannot contain empty lines.");
            _ = StrictUtf8.GetString(line, 0, length);
            using var document = JsonDocument.Parse(line.AsMemory(0, length));
            var values = ReadRow(document.RootElement, schema);
            for (var index = 0; index < values.Length; index++) command.Parameters[index].Value = values[index] ?? DBNull.Value;
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            rows = checked(rows + 1);
        }
        return rows;
    }

    private static async Task WriteTableAsync(SqliteConnection connection, string table, Stream destination, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(destination);
        var schema = (await ReadSchemasAsync(connection, token).ConfigureAwait(false))[table];
        using var command = connection.CreateCommand();
        command.CommandText = SelectSql(schema);
        using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
        while (await reader.ReadAsync(token).ConfigureAwait(false))
        {
            token.ThrowIfCancellationRequested();
            using (var writer = new Utf8JsonWriter(destination))
            {
                writer.WriteStartObject();
                for (var index = 0; index < schema.ExportColumns.Count; index++) WriteJsonValue(writer, schema, schema.ExportColumns[index], reader.GetValue(index));
                writer.WriteEndObject();
                await writer.FlushAsync(token).ConfigureAwait(false);
            }
            await destination.WriteAsync(NewLine, token).ConfigureAwait(false);
        }
    }

    private static async Task WriteCsvAsync(SqliteConnection connection, string table, Stream destination, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(destination);
        var schema = (await ReadSchemasAsync(connection, token).ConfigureAwait(false))[table];
        SafeCsvWriter.Write(destination, CsvRows(connection, schema, token), token);
    }

    private static async Task WriteSchemaAsync(SqliteConnection connection, Stream destination, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(destination);
        var inventory = await InspectAsync(connection, token).ConfigureAwait(false);
        using var writer = new Utf8JsonWriter(destination, new JsonWriterOptions { Indented = false });
        writer.WriteStartObject();
        writer.WriteString("format", "portable-v1");
        writer.WriteStartArray("tables");
        foreach (var table in inventory)
        {
            writer.WriteStartObject();
            writer.WriteString("table", table.Table);
            writer.WriteString("path", table.LogicalPath);
            writer.WriteStartArray("columns");
            foreach (var column in table.Columns)
            {
                writer.WriteStartObject();
                writer.WriteString("name", column.Name);
                writer.WriteString("sqliteType", column.SqliteType);
                writer.WriteBoolean("nullable", column.IsNullable);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
        writer.WriteStartObject("omittedSecrets");
        writer.WriteStartArray("AppUser");
        foreach (var column in AppUserSecretColumns.OrderBy(value => value, StringComparer.Ordinal)) writer.WriteStringValue(column);
        writer.WriteEndArray();
        writer.WriteStartArray("AuditEvent.BeforeAfterJson");
        foreach (var column in AppUserSecretColumns.OrderBy(value => value, StringComparer.Ordinal)) writer.WriteStringValue(column);
        writer.WriteEndArray();
        writer.WriteEndObject();
        writer.WriteEndObject();
        await writer.FlushAsync(token).ConfigureAwait(false);
    }

    private static IEnumerable<IReadOnlyList<string?>> CsvRows(SqliteConnection connection, TableSchema schema, CancellationToken token)
    {
        yield return schema.ExportColumns.Select(column => column.Name).ToArray();
        using var command = connection.CreateCommand();
        command.CommandText = SelectSql(schema);
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            token.ThrowIfCancellationRequested();
            var row = new string?[schema.ExportColumns.Count];
            for (var index = 0; index < row.Length; index++) row[index] = CsvValue(schema.ExportColumns[index], reader.GetValue(index));
            yield return row;
        }
    }

    private static string? CsvValue(PhysicalColumn column, object value)
    {
        if (value is DBNull) return null;
        return column.SqliteType switch
        {
            "INTEGER" when value is long integer => integer.ToString(CultureInfo.InvariantCulture),
            "REAL" when value is double real && double.IsFinite(real) => real.ToString("R", CultureInfo.InvariantCulture),
            "TEXT" when value is string text => text,
            "BLOB" when value is byte[] blob => Convert.ToBase64String(blob),
            _ => throw new InvalidDataException($"{column.Name} has an unexpected SQLite value.")
        };
    }

    private static void WriteJsonValue(Utf8JsonWriter writer, TableSchema schema, PhysicalColumn column, object value)
    {
        if (value is DBNull)
        {
            if (!column.IsNullable) throw new InvalidDataException($"{column.Name} is unexpectedly null.");
            writer.WriteNull(column.Name);
            return;
        }
        switch (column.SqliteType)
        {
            case "INTEGER" when value is long integer:
                writer.WriteNumber(column.Name, integer);
                return;
            case "REAL" when value is double real && double.IsFinite(real):
                writer.WriteNumber(column.Name, real);
                return;
            case "TEXT" when value is string text && schema.Table == "AuditEvent" && column.Name == "BeforeAfterJson":
                writer.WritePropertyName(column.Name);
                WriteRedactedAuditJson(writer, text);
                return;
            case "TEXT" when value is string text:
                writer.WriteString(column.Name, text);
                return;
            case "BLOB" when value is byte[] blob:
                writer.WriteBase64String(column.Name, blob);
                return;
            default:
                throw new InvalidDataException($"{column.Name} has an unexpected SQLite value.");
        }
    }

    private static SqliteCommand CreateInsertCommand(SqliteConnection connection, TableSchema schema)
    {
        var columns = schema.Columns;
        var command = connection.CreateCommand();
        command.CommandText = $"INSERT INTO {Quote(schema.Table)} ({string.Join(", ", columns.Select(column => Quote(column.Name)))}) VALUES ({string.Join(", ", columns.Select((_, index) => "@p" + index.ToString(CultureInfo.InvariantCulture)))})";
        foreach (var column in columns)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = "@p" + command.Parameters.Count.ToString(CultureInfo.InvariantCulture);
            parameter.SqliteType = ToSqliteType(column.SqliteType);
            command.Parameters.Add(parameter);
        }
        return command;
    }

    private static object?[] ReadRow(JsonElement row, TableSchema schema)
    {
        if (row.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Each JSONL line must be an object.");
        var values = new object?[schema.ExportColumns.Count];
        var present = new bool[values.Length];
        foreach (var property in row.EnumerateObject())
        {
            if (!schema.ExportIndex.TryGetValue(property.Name, out var index)) throw new InvalidDataException($"{property.Name} is not an allowed portable column.");
            if (present[index]) throw new InvalidDataException($"{property.Name} occurs more than once.");
            present[index] = true;
            values[index] = ReadJsonValue(property.Value, schema, schema.ExportColumns[index]);
        }
        for (var index = 0; index < present.Length; index++)
            if (!present[index]) throw new InvalidDataException($"{schema.ExportColumns[index].Name} is missing.");
        return AppendAppUserSecrets(schema, values);
    }

    private static object?[] AppendAppUserSecrets(TableSchema schema, object?[] exported)
    {
        if (schema.Table != "AppUser") return exported;
        var values = new object?[schema.Columns.Count];
        foreach (var column in schema.Columns)
        {
            if (schema.ExportIndex.TryGetValue(column.Name, out var index)) values[schema.ColumnIndex[column.Name]] = exported[index];
            else values[schema.ColumnIndex[column.Name]] = column.Name switch
            {
                "CredentialHash" => "disabled-until-reset",
                "CredentialProfileVersion" => 1L,
                "CredentialUpdatedAtUtc" => DateTimeOffset.UnixEpoch.ToString("O", CultureInfo.InvariantCulture),
                "FailedAttemptCount" => 0L,
                "LockoutUntilUtc" => null,
                "SecurityVersion" => 1L,
                _ => throw new InvalidDataException("Unexpected AppUser secret column.")
            };
        }
        return values;
    }

    private static object? ReadJsonValue(JsonElement value, TableSchema schema, PhysicalColumn column)
    {
        if (value.ValueKind == JsonValueKind.Null)
        {
            if (!column.IsNullable) throw new InvalidDataException($"{column.Name} cannot be null.");
            return null;
        }
        return column.SqliteType switch
        {
            "INTEGER" when value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var integer) => integer,
            "REAL" when value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var real) && double.IsFinite(real) => real,
            "TEXT" when value.ValueKind == JsonValueKind.String => ValidateLogicalText(value.GetString() ?? throw new InvalidDataException($"{column.Name} cannot be null."), schema.Table, column),
            "BLOB" when value.ValueKind == JsonValueKind.String => DecodeBase64(value.GetString()!, column.Name),
            _ => throw new InvalidDataException($"{column.Name} has the wrong JSON type.")
        };
    }

    private static string ValidateLogicalText(string value, string table, PhysicalColumn column)
    {
        if (column.LogicalType is not { } type) return value;
        if (type == LogicalColumnType.Guid &&
            Guid.TryParseExact(value, "D", out var id) && id != Guid.Empty &&
            string.Equals(value, id.ToString("D").ToUpperInvariant(), StringComparison.Ordinal)) return value;
        if (type == LogicalColumnType.DateTimeOffset &&
            DateTimeOffset.TryParseExact(value, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out var timestamp) && timestamp.Offset == TimeSpan.Zero &&
            string.Equals(value, timestamp.ToString("O", CultureInfo.InvariantCulture), StringComparison.Ordinal)) return value;
        throw new InvalidDataException($"{table}.{column.Name} is not a canonical {type} value.");
    }

    private static void WriteRedactedAuditJson(Utf8JsonWriter writer, string value)
        => writer.WriteStringValue(RedactAuditJson(value));

    internal static string RedactAuditJson(string value)
    {
        using var document = JsonDocument.Parse(value);
        var buffer = new ArrayBufferWriter<byte>();
        using (var redacted = new Utf8JsonWriter(buffer))
        {
            WriteRedactedJsonValue(redacted, document.RootElement);
            redacted.Flush();
        }
        return StrictUtf8.GetString(buffer.WrittenSpan);
    }

    private static void WriteRedactedJsonValue(Utf8JsonWriter writer, JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in value.EnumerateObject())
                {
                    if (AppUserSecretColumns.Contains(property.Name)) continue;
                    writer.WritePropertyName(property.Name);
                    WriteRedactedJsonValue(writer, property.Value);
                }
                writer.WriteEndObject();
                return;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in value.EnumerateArray()) WriteRedactedJsonValue(writer, item);
                writer.WriteEndArray();
                return;
            default:
                value.WriteTo(writer);
                return;
        }
    }

    private static byte[] DecodeBase64(string value, string column)
    {
        try { return Convert.FromBase64String(value); }
        catch (FormatException exception) { throw new InvalidDataException($"{column} is not base64.", exception); }
    }

    private static async Task<Dictionary<string, TableSchema>> ReadSchemasAsync(SqliteConnection connection, CancellationToken token, int version = DatasetMetadata.CurrentSchemaVersion)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'";
            using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false)) names.Add(reader.GetString(0));
        }
        var tables = TablesFor(version);
        if (version >= 3) names.ExceptWith(SearchIndex.Tables);
        if (!names.SetEquals(tables)) throw new InvalidDataException("The SQLite table inventory does not match portable-v1.");

        var result = new Dictionary<string, TableSchema>(StringComparer.Ordinal);
        foreach (var table in tables) result.Add(table, await ReadSchemaAsync(connection, table, token, version).ConfigureAwait(false));
        return result;
    }

    private static async Task<TableSchema> ReadSchemaAsync(SqliteConnection connection, string table, CancellationToken token, int version)
    {
        var allowed = ColumnsFor(version)[table];
        var logical = LogicalColumns[version - 1].Value;
        var columns = new List<PhysicalColumn>();
        using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA table_info({Quote(table)})";
        using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
        while (await reader.ReadAsync(token).ConfigureAwait(false))
        {
            var name = reader.GetString(1);
            var sqliteType = reader.GetString(2).ToUpperInvariant();
            if (!allowed.Contains(name)) throw new InvalidDataException($"{table}.{name} is not in portable-v1.");
            if (sqliteType is not ("INTEGER" or "REAL" or "TEXT" or "BLOB")) throw new InvalidDataException($"{table}.{name} uses an unsupported SQLite type.");
            columns.Add(new PhysicalColumn(name, sqliteType, reader.GetInt64(3) == 0, logical.TryGetValue((table, name), out var type) ? type : null));
        }
        if (columns.Count != allowed.Count || !columns.Select(column => column.Name).ToHashSet(StringComparer.Ordinal).SetEquals(allowed))
            throw new InvalidDataException($"{table} does not have the portable-v1 columns.");
        var exported = table == "AppUser" ? columns.Where(column => !AppUserSecretColumns.Contains(column.Name)).ToArray() : columns.ToArray();
        return new TableSchema(table, columns.ToArray(), exported,
            exported.Select((column, index) => KeyValuePair.Create(column.Name, index)).ToDictionary(),
            columns.Select((column, index) => KeyValuePair.Create(column.Name, index)).ToDictionary());
    }

    private static Dictionary<(string, string), LogicalColumnType> CreateLogicalColumns(int version)
    {
        using var context = DankaDbContext.ForVersion(new DbContextOptionsBuilder<DankaDbContext>().UseSqlite("Data Source=:memory:").Options, version);
        var tables = TablesFor(version);
        var result = new Dictionary<(string, string), LogicalColumnType>();
        foreach (var entity in context.Model.GetEntityTypes())
        {
            var table = entity.GetTableName();
            if (table is null || !tables.Contains(table)) continue;
            var store = StoreObjectIdentifier.Table(table, entity.GetSchema());
            foreach (var property in entity.GetProperties())
            {
                var clrType = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
                var type = clrType == typeof(Guid) ? LogicalColumnType.Guid : clrType == typeof(DateTimeOffset) ? LogicalColumnType.DateTimeOffset : (LogicalColumnType?)null;
                if (type is null || property.GetColumnName(store) is not { } column) continue;
                if (result.TryGetValue((table, column), out var existing) && existing != type) throw new InvalidOperationException($"{table}.{column} has conflicting logical types.");
                result[(table, column)] = type.Value;
            }
        }
        return result;
    }

    private static async Task<long> CountAsync(SqliteConnection connection, string table, string? predicate, CancellationToken token)
    {
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT COUNT(*) FROM {Quote(table)}" + (predicate is null ? string.Empty : " WHERE " + predicate);
        return Convert.ToInt64(await command.ExecuteScalarAsync(token).ConfigureAwait(false), CultureInfo.InvariantCulture);
    }

    private static Task<long> DeletedCountAsync(SqliteConnection connection, TableSchema schema, CancellationToken token) =>
        schema.ColumnIndex.ContainsKey("IsDeleted") ? CountAsync(connection, schema.Table, "\"IsDeleted\" = 1", token) :
        schema.ColumnIndex.ContainsKey("DeletedAtUtc") ? CountAsync(connection, schema.Table, "\"DeletedAtUtc\" IS NOT NULL", token) : Task.FromResult(0L);

    private static async Task<IReadOnlyDictionary<string, long>> StatesAsync(SqliteConnection connection, TableSchema schema, CancellationToken token)
    {
        if (!schema.ColumnIndex.ContainsKey("Status")) return new Dictionary<string, long>(StringComparer.Ordinal);
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT \"Status\", COUNT(*) FROM {Quote(schema.Table)} GROUP BY \"Status\"";
        using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
        var states = new Dictionary<string, long>(StringComparer.Ordinal);
        while (await reader.ReadAsync(token).ConfigureAwait(false))
        {
            if (reader.IsDBNull(0) || reader.GetValue(0) is not string name) throw new InvalidDataException($"{schema.Table}.Status is invalid.");
            states.Add(name, reader.GetInt64(1));
        }
        return states;
    }

    private static string SelectSql(TableSchema schema) => $"SELECT {string.Join(", ", schema.ExportColumns.Select(column => Quote(column.Name)))} FROM {Quote(schema.Table)}";
    private static string LogicalPath(string table) => "data/" + table.ToLowerInvariant() + ".jsonl";
    private static string Quote(string identifier) => '"' + identifier + '"';
    private static SqliteType ToSqliteType(string type) => type switch { "INTEGER" => SqliteType.Integer, "REAL" => SqliteType.Real, "TEXT" => SqliteType.Text, "BLOB" => SqliteType.Blob, _ => throw new InvalidDataException("Unsupported SQLite type.") };

    private static HashSet<string> Entity(params string[] values) => Names(["Id", "CreatedAtUtc", "UpdatedAtUtc", "Revision", .. values]);
    private static HashSet<string> Soft(params string[] values) => Entity(["IsDeleted", "DeletedAtUtc", "DeletedByUserId", "DeleteReason", .. values]);
    private static HashSet<string> WithDate(HashSet<string> values, string prefix)
    {
        values.UnionWith([prefix + "_RawText", prefix + "_SourceCalendar", prefix + "_GregorianYear", prefix + "_Month", prefix + "_Day", prefix + "_Precision", prefix + "_GregorianBasis", prefix + "_VerificationStatus", prefix + "_VerifiedByUserId", prefix + "_VerifiedAtUtc", prefix + "_BasisNoteRaw"]);
        return values;
    }
    private static HashSet<string> Names(params string[] values) => new(values, StringComparer.Ordinal);

    private sealed record PhysicalColumn(string Name, string SqliteType, bool IsNullable, LogicalColumnType? LogicalType);
    private sealed record TableSchema(string Table, IReadOnlyList<PhysicalColumn> Columns, IReadOnlyList<PhysicalColumn> ExportColumns,
        IReadOnlyDictionary<string, int> ExportIndex, IReadOnlyDictionary<string, int> ColumnIndex);
    private enum LogicalColumnType { Guid, DateTimeOffset }

    private sealed class Utf8LineReader(Stream source)
    {
        private readonly byte[] readBuffer = new byte[4096];
        private int offset;
        private int length;

        internal async Task<int> ReadLineAsync(byte[] destination, CancellationToken token)
        {
            var count = 0;
            while (true)
            {
                if (offset == length)
                {
                    length = await source.ReadAsync(readBuffer, token).ConfigureAwait(false);
                    offset = 0;
                    if (length == 0) return count == 0 ? -1 : count;
                }
                var next = readBuffer[offset++];
                if (next == (byte)'\n') return count > 0 && destination[count - 1] == (byte)'\r' ? count - 1 : count;
                if (count == destination.Length) throw new InvalidDataException("A portable JSONL line exceeds 8 MiB.");
                destination[count++] = next;
            }
        }
    }
}
