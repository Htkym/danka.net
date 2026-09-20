using Zendiator;
namespace Danka.NET.Application.Burial;
public sealed record GetBurialSpace(Guid Id) : IQuery<BurialSpaceDetails?>;
