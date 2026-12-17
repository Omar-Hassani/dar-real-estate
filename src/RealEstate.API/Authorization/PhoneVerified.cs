using Microsoft.AspNetCore.Authorization;
using RealEstate.Application.Common.Security;

namespace RealEstate.API.Authorization;

/// <summary>The caller's phone was confirmed by OTP (claim "phone_verified" = true in the access token).</summary>
public sealed class PhoneVerifiedRequirement : IAuthorizationRequirement;

public sealed class PhoneVerifiedHandler : AuthorizationHandler<PhoneVerifiedRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PhoneVerifiedRequirement requirement)
    {
        if (context.User.FindFirst(AppClaims.PhoneVerified)?.Value == "true")
            context.Succeed(requirement);
        return Task.CompletedTask;
    }
}
