using RealEstate.Domain.Common;
using RealEstate.Domain.Entities.Identity;
using RealEstate.Domain.Entities.Listings;
using RealEstate.Domain.Entities.Lookups;
using RealEstate.Domain.Enums;

namespace RealEstate.Domain.Entities.Finance;

/// <summary>
/// Rate history (fetched automatically from an API every N minutes, or entered manually by the admin).
/// Values = units of Currency for 1 USD, in the NEW Syrian pound (e.g. Buy 149.50 / Sell 150.00).
/// The platform converts with the latest ParallelMarket row's MidRate.
/// </summary>
public class ExchangeRate : BaseEntity<int>
{
    public int CurrencyId { get; set; }
    public Currency Currency { get; set; } = default!;

    public ExchangeRateType RateType { get; set; } = ExchangeRateType.ParallelMarket;

    // decimal(18,6): rates need more precision than money.
    public decimal BuyRate { get; set; }
    public decimal SellRate { get; set; }
    /// <summary>(Buy + Sell) / 2 — the value used for conversion.</summary>
    public decimal MidRate { get; set; }

    /// <summary>Time the provider says the rate was observed.</summary>
    public DateTime EffectiveFrom { get; set; }

    public ExchangeRateSource Source { get; set; }
    /// <summary>"LiraScope", "BankSyria", or null for manual entries.</summary>
    public string? ProviderName { get; set; }

    /// <summary>
    /// Manual override by the admin: while LockedUntil is in the future the automatic sync
    /// does not replace it (e.g. the API returns wrong values during a crisis).
    /// </summary>
    public DateTime? LockedUntil { get; set; }
    public string? Note { get; set; }
}

/// <summary>Sellable product: monthly subscription package, featured-listing package, or bump.</summary>
public class SubscriptionPlan : LookupEntity
{
    public string? DescriptionAr { get; set; }
    public string? DescriptionEn { get; set; }
    public PlanType PlanType { get; set; }

    public decimal Price { get; set; }
    public int CurrencyId { get; set; }
    public Currency Currency { get; set; } = default!;

    public int DurationDays { get; set; }
    /// <summary>Subscription: max simultaneously published listings (null = unlimited).</summary>
    public int? MaxActiveListings { get; set; }
    /// <summary>Subscription: number of featured slots included.</summary>
    public int FeaturedListingsQuota { get; set; }
    public bool IsForAgenciesOnly { get; set; }
}

public class UserSubscription : BaseEntity
{
    public Guid UserId { get; set; }
    public ApplicationUser User { get; set; } = default!;
    /// <summary>Set when the subscription belongs to an agency (shared by its agents).</summary>
    public Guid? AgencyId { get; set; }
    public Agency? Agency { get; set; }

    public int PlanId { get; set; }
    public SubscriptionPlan Plan { get; set; } = default!;

    public SubscriptionStatus Status { get; set; } = SubscriptionStatus.PendingPayment;
    public DateTime? StartsAt { get; set; }
    public DateTime? EndsAt { get; set; }
    public int FeaturedQuotaRemaining { get; set; }
    public bool AutoRenew { get; set; }

    public Guid? PaymentId { get; set; }
    public Payment? Payment { get; set; }
}

/// <summary>History of featuring a listing. Listing.FeaturedUntil holds the denormalized current value.</summary>
public class ListingPromotion : BaseEntity
{
    public Guid ListingId { get; set; }
    public Listing Listing { get; set; } = default!;

    public int PlanId { get; set; }
    public SubscriptionPlan Plan { get; set; } = default!;

    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }

    /// <summary>Null when consumed from a subscription quota.</summary>
    public Guid? PaymentId { get; set; }
    public Payment? Payment { get; set; }
    public Guid? UserSubscriptionId { get; set; }
    public UserSubscription? UserSubscription { get; set; }
}

public class Payment : BaseEntity
{
    /// <summary>Human-friendly invoice number from a SQL SEQUENCE (for receipts / phone support).</summary>
    public long ReferenceNumber { get; set; }

    public Guid UserId { get; set; }
    public ApplicationUser User { get; set; } = default!;

    public PaymentPurpose Purpose { get; set; }
    public int? PlanId { get; set; }
    public SubscriptionPlan? Plan { get; set; }
    public Guid? ListingId { get; set; }
    public Listing? Listing { get; set; }

    public decimal Amount { get; set; }
    public int CurrencyId { get; set; }
    public Currency Currency { get; set; } = default!;

    public int PaymentMethodId { get; set; }
    public PaymentMethod PaymentMethod { get; set; } = default!;
    public PaymentStatus Status { get; set; } = PaymentStatus.Pending;

    /// <summary>Transfer number / wallet transaction id entered by the user or returned by a gateway.</summary>
    public string? TransactionReference { get; set; }
    public string? ReceiptImageUrl { get; set; }
    public string? PayerNote { get; set; }
    public DateTime? PaidAt { get; set; }

    public Guid? VerifiedById { get; set; }
    public ApplicationUser? VerifiedBy { get; set; }
    public DateTime? VerifiedAt { get; set; }
    public string? AdminNote { get; set; }
}
