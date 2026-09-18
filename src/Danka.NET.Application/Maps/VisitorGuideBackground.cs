using Danka.NET.Domain.Maps;

namespace Danka.NET.Application.Maps;

/// <summary>Only a separately sanitized, approved PNG may be supplied by the export use case.</summary>
public sealed record VisitorGuideBackground(byte[] Png, double Scale, MapPoint Offset);
