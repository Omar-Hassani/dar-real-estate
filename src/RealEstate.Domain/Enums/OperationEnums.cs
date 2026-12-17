namespace RealEstate.Domain.Enums;

// ---------- Interaction ----------

public enum MessageType : byte
{
    Text = 1,
    Image = 2,
    System = 3,  // e.g. "viewing request accepted"
    /// <summary>Another listing shared inside the conversation (Message.SharedListingId).</summary>
    ListingShare = 4
}

public enum NotificationType : byte
{
    System = 0,
    NewMessage = 1,
    ListingApproved = 2,
    ListingRejected = 3,
    ListingExpiringSoon = 4,
    SavedSearchMatch = 5,
    PriceDrop = 6,
    ViewingRequestUpdate = 7,
    PaymentUpdate = 8,
    NewReview = 9,
    ListingExpired = 10,
    /// <summary>Account or agency verification approved / rejected.</summary>
    VerificationUpdate = 11,
    /// <summary>The moderators handled a report the user sent.</summary>
    ReportUpdate = 12,
    WeeklyDigest = 13
}

/// <summary>Where a notification can be delivered (user preferences are per type × channel).</summary>
public enum NotificationChannel : byte
{
    InApp = 1,
    Push = 2,
    Email = 3,
    Sms = 4
}

public enum NotificationDeliveryStatus : byte
{
    Pending = 1,
    Sent = 2,
    /// <summary>Not sent on purpose: channel disabled, no address/subscription, user online (chat push)...</summary>
    Skipped = 3,
    Failed = 4
}

public enum NotificationFrequency : byte
{
    Instant = 1,
    Daily = 2,
    Weekly = 3
}

public enum ViewingRequestStatus : byte
{
    Pending = 1,
    Accepted = 2,
    Scheduled = 3,
    Completed = 4,
    Rejected = 5,
    Cancelled = 6
}

public enum ViewingType : byte
{
    InPerson = 1,      // the requester (or a relative) attends
    ByProxy = 2,       // platform/agent inspects on behalf of a Syrian abroad and sends a report
    VideoCall = 3
}

public enum ReviewStatus : byte
{
    Pending = 1,
    Approved = 2,
    Hidden = 3
}

// ---------- Moderation ----------

public enum ReportStatus : byte
{
    Open = 1,
    UnderReview = 2,
    Resolved = 3,
    Dismissed = 4
}

public enum ReportAction : byte
{
    None = 0,
    Warning = 1,
    ListingEdited = 2,
    ListingRemoved = 3,
    UserSuspended = 4,
    UserBanned = 5
}

public enum ModerationDecision : byte
{
    Approved = 1,
    Rejected = 2,
    ChangesRequested = 3,
    Unpublished = 4
}

public enum FraudRiskLevel : byte
{
    Low = 1,
    Medium = 2,
    High = 3,
    Critical = 4
}

public enum FraudDecision : byte
{
    AutoApproved = 1,
    FlaggedForReview = 2,
    AutoRejected = 3
}

public enum FraudReviewOutcome : byte
{
    ConfirmedFraud = 1,
    FalsePositive = 2
}

// ---------- Finance ----------

public enum PlanType : byte
{
    Subscription = 1,      // monthly package for agencies/individuals
    FeaturedListing = 2,   // feature one listing for N days
    Bump = 3               // push listing to top once
}

public enum PaymentPurpose : byte
{
    Subscription = 1,
    FeaturedListing = 2,
    ViewingService = 3
}

public enum PaymentStatus : byte
{
    Pending = 1,               // created, waiting for the user to pay
    AwaitingVerification = 2,  // manual payment: receipt uploaded, admin must verify
    Completed = 3,
    Rejected = 4,
    Failed = 5,
    Refunded = 6,
    Cancelled = 7
}

public enum ExchangeRateType : byte
{
    Official = 1,        // مصرف سورية المركزي
    ParallelMarket = 2   // السوق الموازية (السوداء) — used for all conversions
}

public enum ExchangeRateSource : byte
{
    Api = 1,
    Manual = 2
}

public enum SubscriptionStatus : byte
{
    PendingPayment = 1,
    Active = 2,
    Expired = 3,
    Cancelled = 4
}

public enum AuditAction : byte
{
    Created = 1,
    Updated = 2,
    SoftDeleted = 3,
    Deleted = 4
}
