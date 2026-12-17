using Mapster;
using RealEstate.Application.Features.Users;
using RealEstate.Domain.Entities.Identity;

namespace RealEstate.Application.Common.Mapping;

/// <summary>
/// Mapster configuration for simple entity → DTO mappings (also usable in EF projections via ProjectToType).
/// Core business mappings (listings) are written by hand for explicitness and SQL control.
/// </summary>
public static class MappingConfig
{
    public static void Register(TypeAdapterConfig config)
    {
        config.NewConfig<ApplicationUser, MyProfileDto>()
            .Map(d => d.AvatarUrl, s => s.ProfileImageUrl)
            .Map(d => d.IsPhoneVerified, s => s.PhoneNumberConfirmed)
            .Map(d => d.MemberSince, s => s.CreatedAt);
    }
}
