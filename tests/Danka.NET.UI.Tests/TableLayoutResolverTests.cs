using Danka.NET.UI.WinUI;

namespace Danka.NET.Tests;

public sealed class TableLayoutResolverTests
{
    [Fact]
    public void LegacyDefaultsAndUnknownOrRepeatedKeysLeaveAtLeastOneUsableColumn()
    {
        TableColumnDef<int>[] catalog =
        [
            new("name", "世帯名", 180, number => number),
            new("address", "住所", 240, number => number),
            new("fee", "維持費", 108, number => number, false)
        ];
        Assert.Equal(["name", "address"], TableLayoutResolver.Resolve(catalog, new()).Select(c => c.Key));
        var custom = new TableLayout(ColumnOrder: ["fee", "obsolete", "fee"], HiddenColumns: ["address"]);
        Assert.Equal(["fee", "name"], TableLayoutResolver.Resolve(catalog, custom).Select(c => c.Key));
        var corrupt = custom with { HiddenColumns = ["name", "fee", "address"] };
        Assert.Equal("name", Assert.Single(TableLayoutResolver.Resolve(catalog, corrupt)).Key);
    }

    [Fact]
    public void NumericValuesSortByAmountWithBlankCellsLastInBothDirections()
    {
        int?[] amounts = [100, 2, null, 10];
        var column = new TableColumnDef<int?>("fee", "維持費", 108, fee => $"{fee:N0}円", false, fee => fee);
        Assert.Equal(new int?[] { 2, 10, 100, null }, TableLayoutResolver.Sort(amounts, column, false));
        Assert.Equal(new int?[] { 100, 10, 2, null }, TableLayoutResolver.Sort(amounts, column, true));
    }
}
