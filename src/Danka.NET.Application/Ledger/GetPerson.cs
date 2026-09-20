using Zendiator;
namespace Danka.NET.Application.Ledger;
public sealed record GetPerson(Guid Id) : IQuery<PersonDetails?>;
