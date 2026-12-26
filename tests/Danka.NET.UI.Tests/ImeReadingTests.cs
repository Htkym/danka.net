using Danka.NET.UI.WinUI;

namespace Danka.NET.Tests;

public sealed class ImeReadingTests
{
    [Fact]
    public void PreconversionKanaSurviveConversionAndOnlyAppendToAnUntouchedReading()
    {
        var ime = new ImeReading();
        ime.Start();
        ime.Observe("やまだ", 0, 3);
        ime.Observe("山田", 0, 2);
        var first = ime.Finish("山田", 0, 2, "");
        Assert.Equal("やまだ", first);
        ime.Start();
        ime.Observe("山田　タロウ", 3, 3);
        Assert.Equal("やまだ　たろう", ime.Finish("山田　太郎", 3, 2, first));
        ime.Start();
        ime.Observe("山田　太郎さん", 5, 2);
        Assert.Null(ime.Finish("山田　太郎様", 5, 1, "やまた　たろう"));
    }

    [Fact]
    public void WindowsImeCanEndWithAnEmptyRangeEvenAfterSeveralCommittedSegments()
    {
        var ime = new ImeReading();
        ime.Start();
        ime.Observe("やまだ", 0, 3);
        ime.Observe("山田", 0, 2);
        var first = ime.Finish("山田", 0, 0, "");
        Assert.Equal("やまだ", first);
        ime.Start();
        ime.Observe("山田はなこ", 2, 3);
        Assert.Equal("やまだはなこ", ime.Finish("山田花子", 0, 0, first));
        ime.Start();
        ime.Observe("山田花子さん", 4, 2);
        Assert.Null(ime.Finish("山田花子", 0, 0, "やまだはなこ"));
    }

    [Fact]
    public void CancellationAndMidNameEditsNeverGenerateAPartialReading()
    {
        var ime = new ImeReading();
        ime.Observe("たなか", 0, 3);
        Assert.Null(ime.Finish("", 0, 0, null));
        ime.Start();
        Assert.Null(ime.Finish("田中", 0, 2, null));
        ime.Observe("田なか", 1, 2);
        Assert.Null(ime.Finish("田中", 1, 1, null));
    }
}
