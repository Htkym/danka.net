namespace Danka.NET.Application.Maps;

public interface IGuidePdfRenderer
{
    byte[] Render(VisitorGuide guide, CancellationToken cancellationToken = default);
}
