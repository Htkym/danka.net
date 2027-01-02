using Danka.NET.Domain.Records;
using ZenMapper;

namespace Danka.NET.Application.Burial;

internal sealed class BurialMappingProfile : Profile
{
    public BurialMappingProfile()
    {
        CreateMap<BurialSite, BurialSiteInput>();
        CreateMap<LocationNode, LocationDetails>();
        CreateMap<LocationNode, LocationInput>()
            .ForMember(d => d.ParentId, o => o.MapFrom(s => s.ParentId!.Value));
        CreateMap<BurialSpace, BurialSpaceInput>();
        CreateMap<MemorialTabletRecord, MemorialTabletInput>();
        CreateMap<MemorialTabletRecord, MemorialTabletDetails>()
            .ForMember(d => d.Input, o => o.MapFrom(s => s));
        CreateMap<BurialRight, BurialRightInput>();
        CreateMap<BurialRight, BurialRightDetails>()
            .ForMember(d => d.Input, o => o.MapFrom(s => s));
        CreateMap<IntermentRecord, IntermentInput>();
        CreateMap<IntermentRecord, IntermentDetails>()
            .ForMember(d => d.Input, o => o.MapFrom(s => s));
    }
}
