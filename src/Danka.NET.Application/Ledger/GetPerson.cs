using Zendiator;
namespace Danka.NET.Application.Ledger;
public sealed record GetPerson(Guid Id, bool Deleted = false) : IQuery<PersonDetails?>;
