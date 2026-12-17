namespace RealEstate.Application.Common.Security;

public static class Roles
{
    public const string User = "User";
    public const string Agency = "Agency";
    public const string Moderator = "Moderator";
    public const string Admin = "Admin";

    public const string Staff = Moderator + "," + Admin;
    public static readonly string[] All = [User, Agency, Moderator, Admin];
}

public static class Policies
{
    /// <summary>Phone confirmed by OTP — required to publish listings and reveal contacts.</summary>
    public const string PhoneVerified = nameof(PhoneVerified);
    public const string CanModerate = nameof(CanModerate);
    public const string AdminOnly = nameof(AdminOnly);
}

/// <summary>Custom JWT claim names.</summary>
public static class AppClaims
{
    public const string Subject = "sub";
    public const string Name = "name";
    public const string Role = "role";
    public const string PhoneVerified = "phone_verified";
    public const string AccountType = "account_type";
    public const string AgencyId = "agency_id";
    public const string Language = "lang";
}
