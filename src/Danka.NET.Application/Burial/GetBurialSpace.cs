using Zendiator;
namespace Danka.NET.Application.Burial;
public sealed record GetBurialSpace(Guid Id, bool Deleted = false) : IQuery<BurialSpaceDetails?>;
