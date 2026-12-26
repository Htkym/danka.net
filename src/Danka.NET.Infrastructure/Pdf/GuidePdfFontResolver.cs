using System.Security.Cryptography;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;

namespace Danka.NET.Infrastructure.Pdf;

internal sealed class GuidePdfFontResolver : IFontResolver
{
    internal const string FamilyName = "DankaDroidSansFallback";
    private const string FaceName = "DankaDroidSansFallback-Regular";
    private const string ResourceName = "Danka.NET.Fonts.DroidSansFallback.ttf";
    private const string ResourceSha256 = "05D71B179EF97B82CF1BB91CEF290C600A510F77F39B4964359E3EF88378C79D";
    private static readonly object Sync = new();
    private static readonly Lazy<byte[]> FontBytes = new(LoadFontBytes, LazyThreadSafetyMode.ExecutionAndPublication);

    internal static XFont Font(double size) => new(FamilyName, size, XFontStyleEx.Regular,
        new XPdfFontOptions(PdfFontEncoding.Unicode, PdfFontEmbedding.TryComputeSubset));

    internal static void EnsureInstalled()
    {
        _ = FontBytes.Value;
        lock (Sync)
        {
            if (GlobalFontSettings.FontResolver is null)
                GlobalFontSettings.FontResolver = new GuidePdfFontResolver();
            else if (GlobalFontSettings.FontResolver is not GuidePdfFontResolver)
                throw new InvalidOperationException("A different PDF font resolver is already configured.");
        }
    }

    public FontResolverInfo? ResolveTypeface(string familyName, bool isBold, bool isItalic) =>
        string.Equals(familyName, FamilyName, StringComparison.Ordinal) ? new FontResolverInfo(FaceName) : null;

    public byte[] GetFont(string faceName) =>
        string.Equals(faceName, FaceName, StringComparison.Ordinal) ? FontBytes.Value : throw new ArgumentException("Unknown PDF font face.", nameof(faceName));

    private static byte[] LoadFontBytes()
    {
        using var stream = typeof(GuidePdfFontResolver).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidDataException("The embedded PDF font is unavailable.");
        using var output = new MemoryStream();
        stream.CopyTo(output);
        var font = output.ToArray();
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(font)), ResourceSha256, StringComparison.Ordinal))
            throw new InvalidDataException("The embedded PDF font did not match its verified hash.");
        return font;
    }
}
