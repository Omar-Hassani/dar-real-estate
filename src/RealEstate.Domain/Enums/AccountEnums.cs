namespace RealEstate.Domain.Enums;

// All enums use byte as underlying type => stored as tinyint (1 byte) in SQL Server.
// Values are explicit and must NEVER be renumbered (they are persisted).
// UI translation lives in the Angular i18n files (key = enum name).

public enum AccountType : byte
{
    Individual = 1,
    Agency = 2,
    Admin = 3
}

public enum VerificationStatus : byte
{
    Unverified = 0,
    Pending = 1,
    Verified = 2,
    Rejected = 3
}

public enum Language : byte
{
    Arabic = 1,
    English = 2
}

public enum VerificationDocumentType : byte
{
    NationalId = 1,
    Passport = 2,
    AgencyLicense = 3,
    CommercialRegister = 4,
    Other = 99
}

public enum OtpPurpose : byte
{
    Registration = 1,
    Login = 2,
    PasswordReset = 3,
    PhoneChange = 4
}

public enum OtpChannel : byte
{
    Sms = 1,
    WhatsApp = 2
}
