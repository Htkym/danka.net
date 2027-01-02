using System.Collections.Immutable;
using Danka.NET.Application.Common;
using Danka.NET.Application.Export;
using Danka.NET.Domain.Records;
using Zendiator;

namespace Danka.NET.Application.Import;

public sealed record CsvLayout(ImmutableArray<string> Required, ImmutableArray<string> Optional)
{
    public ImmutableArray<string> Headers => [.. Required, .. Optional];

    public static CsvLayout For(CsvImportKind kind) => kind switch
    {
        CsvImportKind.Household => new(["世帯名"],
            ["世帯番号", "郵便番号", "住所", "電話番号", "地区", "区分", "代表者氏名", "代表者読み", "維持費", "墓の有無", "仏数", "備考"]),
        CsvImportKind.Person => new(["世帯番号", "氏名"],
            ["読み", "続柄", "生年月日", "日付精度", "郵便番号", "住所", "電話番号", "生前戒名・法名", "戒名・法名読み", "備考"]),
        CsvImportKind.Deceased => new(["世帯番号", "俗名", "没年月日"],
            ["読み", "日付精度", "名簿氏名", "続柄", "戒名・法名", "戒名・法名読み", "年齢種別", "年齢", "備考"]),
        CsvImportKind.BurialSpace => new(["施設名", "区画番号", "種別", "使用状況"], ["階層", "世帯番号", "備考"]),
        _ => throw new UseCaseException("CSV_KIND", "取込の種類を確認してください。")
    };

    public void WriteTemplate(Stream file) => SafeCsvWriter.Write(file, [Headers]);
}

public sealed record PreviewCsvImport(CsvImportKind Kind, ReadOnlyMemory<byte> Source,
    IReadOnlyDictionary<string, string>? ColumnNames = null) : IQuery<CsvPreview>
{
    public override string ToString() => nameof(PreviewCsvImport);
}

public sealed record CsvPreviewRow(int Line, ImmutableArray<string> Fields, ImmutableArray<string> Errors)
{
    public override string ToString() => nameof(CsvPreviewRow);
}

public sealed class CsvPreview
{
    public Guid BatchId { get; } = Guid.NewGuid();
    public CsvImportKind Kind => Document.Kind;
    public string EncodingName => Document.EncodingName;
    public ImmutableArray<string> Headers => Document.Headers;
    public ImmutableArray<CsvPreviewRow> Rows { get; }
    public int InvalidCount { get; }
    public bool IgnoredHouseholdReading => Document.IgnoredHouseholdReading;
    public bool CanApprove => Rows.Length > 0 && InvalidCount == 0;
    internal CsvDocument Document { get; }
    internal Guid SessionId { get; }
    internal Guid DatasetId { get; }
    internal long ContentSequence { get; }

    internal CsvPreview(CsvDocument document, ImmutableArray<CsvPreviewRow> rows, Guid sessionId, Guid datasetId, long sequence)
    {
        Document = document;
        Rows = rows;
        InvalidCount = rows.Count(row => !row.Errors.IsEmpty);
        SessionId = sessionId;
        DatasetId = datasetId;
        ContentSequence = sequence;
    }

    public void WriteErrors(Stream file, CancellationToken token = default) =>
        SafeCsvWriter.Write(file, ErrorRows(), token);

    private IEnumerable<IReadOnlyList<string?>> ErrorRows()
    {
        yield return ["元CSVの行", "確認事項"];
        foreach (var row in Rows)
            foreach (var error in row.Errors)
                yield return [row.Line.ToString(System.Globalization.CultureInfo.InvariantCulture), error];
    }
}

public sealed record ApproveCsvImport(CsvPreview Preview, bool Approved) : ICommand<CsvImportResult>;
public sealed record UndoCsvImport(Guid OperationId, Guid BatchId, bool Approved, string? Note = null) : ICommand<CsvImportResult>
{
    public override string ToString() => nameof(UndoCsvImport);
}

public sealed record CsvImportResult(Guid BatchId, int RowCount, bool Cancelled, long ContentSequence);
public sealed record CsvImportHistoryItem(Guid Id, CsvImportKind Kind, DateTimeOffset ImportedAt, string EncodingName, int Rows,
    DateTimeOffset? CancelledAt, string? CancelReason)
{
    public override string ToString() => nameof(CsvImportHistoryItem);
}

public sealed record GetCsvImportHistory : IQuery<IReadOnlyList<CsvImportHistoryItem>>;

[Handler]
public sealed class PreviewCsvImportHandler(CsvImportService service) : IQueryHandler<PreviewCsvImport, CsvPreview>
{
    public ValueTask<CsvPreview> HandleAsync(PreviewCsvImport request, CancellationToken cancellationToken) =>
        service.PreviewAsync(request, cancellationToken);
}

[Handler]
public sealed class ApproveCsvImportHandler(CsvImportService service) : ICommandHandler<ApproveCsvImport, CsvImportResult>
{
    public ValueTask<CsvImportResult> HandleAsync(ApproveCsvImport request, CancellationToken cancellationToken) =>
        service.ApproveAsync(request, cancellationToken);
}

[Handler]
public sealed class UndoCsvImportHandler(CsvImportService service) : ICommandHandler<UndoCsvImport, CsvImportResult>
{
    public ValueTask<CsvImportResult> HandleAsync(UndoCsvImport request, CancellationToken cancellationToken) =>
        service.UndoAsync(request, cancellationToken);
}

[Handler]
public sealed class GetCsvImportHistoryHandler(CsvImportService service) : IQueryHandler<GetCsvImportHistory, IReadOnlyList<CsvImportHistoryItem>>
{
    public ValueTask<IReadOnlyList<CsvImportHistoryItem>> HandleAsync(GetCsvImportHistory request, CancellationToken cancellationToken) =>
        service.GetHistoryAsync(cancellationToken);
}
