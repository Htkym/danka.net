using Danka.NET.Application.Ledger;

namespace Danka.NET.Tests;

public sealed class PostalDirectoryTests
{
    [Fact]
    public void LocalSuggestionsRequireSevenDigitsAndNeverOverwriteAnAddressOrChooseAmongTowns()
    {
        Assert.Equal("東京都千代田区千代田", PostalDirectory.Complete("１００－０００１", null));
        Assert.Equal("番地を含む登録済みの住所", PostalDirectory.Complete("100-0001", "番地を含む登録済みの住所"));
        Assert.Null(PostalDirectory.Complete("004-0000", null));
        Assert.Contains("北海道札幌市清田区", PostalDirectory.Find("0040000"));
        Assert.Empty(PostalDirectory.Find("100-000"));
        Assert.Empty(PostalDirectory.Find("100-000a"));
    }
}
