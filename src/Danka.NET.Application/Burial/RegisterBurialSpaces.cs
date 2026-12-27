using System.Globalization;
using Danka.NET.Application.Common;
using Danka.NET.Application.Ledger;
using Danka.NET.Domain.Records;
using Danka.NET.Domain.Text;
using Zendiator;

namespace Danka.NET.Application.Burial;

public sealed record BurialSeries(string Prefix, int First, int Digits, int Count)
{
    public string[] Codes()
    {
        if (Prefix is null || First < 0 || Digits is < 1 or > 10 || Count is < 1 or > 1000 || First > int.MaxValue - Count + 1)
            throw new UseCaseException("BURIAL_SERIES_INVALID", "開始番号は0以上、桁数は1～10、件数は1～1,000の範囲で指定してください。");
        InputValidation.Text(Prefix, "区画番号の接頭辞", 255);
        var format = "D" + Digits.ToString(CultureInfo.InvariantCulture);
        var codes = Enumerable.Range(First, Count).Select(number => Prefix + number.ToString(format, CultureInfo.InvariantCulture)).ToArray();
        InputValidation.Text(codes[^1], "区画番号", 256, true);
        return codes;
    }

    public Guid[] Resolve(IReadOnlyList<BurialSpaceListRow> spaces, Guid siteId, Guid scopeId)
    {
        var byCode = spaces.Where(row => !row.IsDeleted && row.Input.BurialSiteId == siteId && row.Input.NumberingScopeNodeId == scopeId)
            .ToDictionary(row => SearchText.Identity(row.Input.CodeRaw), row => row.Id);
        return Codes().Select(code => byCode.TryGetValue(SearchText.Identity(code), out var id) ? id
            : throw new UseCaseException("MAP_GRID_UNLINKED", "番号範囲に一致する区画が揃っていません。階層・接頭辞・開始番号・桁数を確認してください。")).ToArray();
    }
}

public sealed record RegisterBurialSpaces(Guid OperationId, Guid FirstSpaceId, Guid SiteId, Guid ScopeId,
    BurialSpaceKind Kind, BurialSeries Series, string? LocationEvidence = null, RestrictionStatus Restriction = RestrictionStatus.Unknown)
    : ICommand<LedgerSaveResult>
{
    public override string ToString() => nameof(RegisterBurialSpaces);
}

[Handler]
public sealed class RegisterBurialSpacesHandler(BurialService service) : ICommandHandler<RegisterBurialSpaces, LedgerSaveResult>
{
    public ValueTask<LedgerSaveResult> HandleAsync(RegisterBurialSpaces request, CancellationToken cancellationToken) =>
        service.RegisterSpacesAsync(request, cancellationToken);
}
