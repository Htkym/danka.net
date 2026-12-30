using Danka.NET.Domain.Records;
using ZenMapper;

namespace Danka.NET.Application.Security;

public sealed class SecurityMappingProfile : Profile
{
    public SecurityMappingProfile() =>
        CreateMap<AppUser, AppUserDetails>()
            .ForMember(d => d.DisplayName, o => o.MapFrom(s => s.DisplayNameRaw))
            .ForMember(d => d.SecurityVersion, o => o.MapFrom(s => s.SecurityVersion))
            .ForMember(d => d.LockoutUntilUtc, o => o.MapFrom(s => s.LockoutUntilUtc))
            .EnableProjection();
}
