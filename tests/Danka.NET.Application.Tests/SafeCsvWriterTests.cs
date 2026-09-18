using System.Text;
using Danka.NET.Application.Export;

namespace Danka.NET.Application.Tests;

public sealed class SafeCsvWriterTests
{
    [Fact]
    public void WritesUtf8BomCrlfQuotedFieldsAndPreservesUnicode()
    {
        using var stream = new MemoryStream();
        SafeCsvWriter.Write(stream,
        [
            [null, "plain", "a,b", "q\"u", "line1\nline2"],
            ["=1+1", " \t+sum", "-2", "\uFEFF@cmd", "\u0001literal", "髙﨑辻\U000E0100"]
        ]);

        var expected = "\uFEFF\"\",\"plain\",\"a,b\",\"q\"\"u\",\"line1\nline2\"\r\n\"'=1+1\",\"' \t+sum\",\"'-2\",\"'\uFEFF@cmd\",\"'\u0001literal\",\"髙﨑辻\U000E0100\"\r\n";
        Assert.Equal(expected, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetString(stream.ToArray()));
        Assert.True(stream.ToArray().AsSpan(0, 3).SequenceEqual(new byte[] { 0xEF, 0xBB, 0xBF }));
    }

    [Fact]
    public void KeepsTheCallerStreamOpen()
    {
        using var stream = new MemoryStream();
        SafeCsvWriter.Write(stream, [["value"]]);
        stream.WriteByte(0);
        Assert.True(stream.Length > 0);
    }

    [Fact]
    public void CancelsWithoutReturningSuccessAndMayLeaveOnlyCommittedPrefix()
    {
        using var stream = new MemoryStream();
        using var cancellation = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => SafeCsvWriter.Write(stream, Rows(), cancellation.Token));
        var text = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true).GetString(stream.ToArray());
        Assert.StartsWith("\uFEFF\"first\"\r\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("second", text, StringComparison.Ordinal);

        IEnumerable<IReadOnlyList<string?>> Rows()
        {
            yield return ["first"];
            cancellation.Cancel();
            yield return ["second"];
        }
    }

    [Fact]
    public void CancelsAfterTheLastRowBeforeEndOfEnumeration()
    {
        using var stream = new MemoryStream();
        using var cancellation = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => SafeCsvWriter.Write(stream, Rows(), cancellation.Token));

        IEnumerable<IReadOnlyList<string?>> Rows()
        {
            yield return ["last"];
            cancellation.Cancel();
        }
    }

    [Fact]
    public void RejectsInvalidUtf16WithoutPuttingTheValueInTheError()
    {
        const string invalid = "private\uD800value";
        using var stream = new MemoryStream();
        var exception = Assert.Throws<ArgumentException>(() => SafeCsvWriter.Write(stream, [[invalid]]));
        Assert.DoesNotContain(invalid, exception.Message, StringComparison.Ordinal);
    }
}
