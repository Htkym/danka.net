using System.Collections.ObjectModel;

namespace Danka.NET.Domain.Common;

public sealed class DomainValidationException : Exception
{
    public DomainValidationException(IReadOnlyList<DomainIssue> issues)
        : base("The domain input is invalid.")
    {
        ArgumentNullException.ThrowIfNull(issues);
        Issues = new ReadOnlyCollection<DomainIssue>(issues.ToList());
    }

    public IReadOnlyList<DomainIssue> Issues { get; }
}
