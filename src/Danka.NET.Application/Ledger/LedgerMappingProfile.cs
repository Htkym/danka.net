using Danka.NET.Domain.Records;
using ZenMapper;

namespace Danka.NET.Application.Ledger;

internal sealed class LedgerMappingProfile : Profile
{
    public LedgerMappingProfile()
    {
        CreateMap<Person, PersonInput>();
        CreateMap<PersonSearchAlias, SearchAliasInput>();
        CreateMap<PersonHouseholdLink, HouseholdRelationInput>();
        CreateMap<Household, HouseholdInput>();
    }
}
