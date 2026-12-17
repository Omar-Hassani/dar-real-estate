using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RealEstate.Application.Common.Security;
using RealEstate.Domain.Entities.Identity;
using RealEstate.Domain.Enums;
using RealEstate.Domain.ValueObjects;
using RealEstate.Infrastructure.Options;
using RealEstate.Infrastructure.Persistence;

namespace RealEstate.Infrastructure.Identity;

/// <summary>
/// Creates the first admin from configuration (user-secrets / env vars) when no admin exists.
/// Roles themselves are seeded by migrations (HasData).
/// </summary>
public sealed class IdentitySeeder(
    ApplicationDbContext db,
    UserManager<ApplicationUser> userManager,
    IOptions<SeedOptions> options,
    ILogger<IdentitySeeder> logger)
{
    public async Task SeedAsync(CancellationToken ct)
    {
        var o = options.Value;
        if (string.IsNullOrWhiteSpace(o.AdminPhone) || string.IsNullOrWhiteSpace(o.AdminPassword))
        {
            logger.LogInformation("Seed:AdminPhone / Seed:AdminPassword not configured; admin seeding skipped");
            return;
        }

        var adminRoleId = await db.Roles.Where(r => r.Name == Roles.Admin).Select(r => r.Id).FirstOrDefaultAsync(ct);
        if (await db.UserRoles.AnyAsync(ur => ur.RoleId == adminRoleId, ct)) return;

        var phone = PhoneNumber.Parse(o.AdminPhone).Value;
        var admin = new ApplicationUser
        {
            UserName = phone,
            PhoneNumber = phone,
            PhoneNumberConfirmed = true,
            Email = o.AdminEmail,
            EmailConfirmed = o.AdminEmail is not null,
            FullName = o.AdminFullName,
            AccountType = AccountType.Admin,
            VerificationStatus = VerificationStatus.Verified
        };

        var result = await userManager.CreateAsync(admin, o.AdminPassword);
        if (!result.Succeeded)
        {
            logger.LogError("Admin seeding failed: {Errors}", string.Join("; ", result.Errors.Select(e => e.Description)));
            return;
        }

        await userManager.AddToRolesAsync(admin, [Roles.User, Roles.Admin]);
        logger.LogInformation("Seeded admin account {Phone}", phone);
    }
}
