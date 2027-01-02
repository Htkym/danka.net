using Danka.NET.Domain.Text;

namespace Danka.NET.Domain.Tests;

public sealed class HouseholdCodeGeneratorTests
{
    [Fact]
    public void GeneratedCodesUseUnambiguousLettersAndDigits()
    {
        for (var i = 0; i < 1000; i++)
            Assert.Matches("^H-[2-9A-HJKMNP-Z]{6}$", HouseholdCodeGenerator.Generate());
    }
}
