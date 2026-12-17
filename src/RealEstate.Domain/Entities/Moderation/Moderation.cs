using RealEstate.Domain.Common;
using RealEstate.Domain.Entities.Identity;
using RealEstate.Domain.Entities.Listings;
using RealEstate.Domain.Entities.Lookups;
using RealEstate.Domain.Enums;

namespace RealEstate.Domain.Entities.Moderation;

/// <summary>A user report against a listing OR a user (at least one target).</summary>
public class Report : BaseEntity
{
    public Guid ReporterId { get; set; }
    public ApplicationUser Reporter { get; set; } = default!;

    public Guid? ListingId { get; set; }
    public Listing? Listing { get; set; }
    public Guid? ReportedUserId { get; set; }
    public ApplicationUser? ReportedUser { get; set; }
    /// <summary>Reported conversation (moderators then see its latest messages).</summary>
    public Guid? ConversationId { get; set; }
    public Interaction.Conversation? Conversation { get; set; }

    public int ReasonId { get; set; }
    public ReportReason Reason { get; set; } = default!;
    public string? Details { get; set; }

    public ReportStatus Status { get; set; } = ReportStatus.Open;
    public ReportAction ActionTaken { get; set; } = ReportAction.None;
    public string? AdminNote { get; set; }
    public Guid? HandledById { get; set; }
    public ApplicationUser? HandledBy { get; set; }
    public DateTime? HandledAt { get; set; }
}

/// <summary>Immutable history of every moderation decision on a listing.</summary>
public class ListingModerationLog : BaseEntity
{
    public Guid ListingId { get; set; }
    public Listing Listing { get; set; } = default!;

    /// <summary>Null when the decision was automatic (fraud engine / expiry job).</summary>
    public Guid? ReviewerId { get; set; }
    public ApplicationUser? Reviewer { get; set; }

    public ListingStatus FromStatus { get; set; }
    public ListingStatus ToStatus { get; set; }
    public ModerationDecision Decision { get; set; }
    /// <summary>Shown to the advertiser on rejection.</summary>
    public string? Reason { get; set; }
    public string? InternalNote { get; set; }
}
