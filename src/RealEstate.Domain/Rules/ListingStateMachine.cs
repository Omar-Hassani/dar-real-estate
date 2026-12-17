using RealEstate.Domain.Enums;

namespace RealEstate.Domain.Rules;

/// <summary>Single source of truth for allowed listing status transitions.</summary>
public static class ListingStateMachine
{
    private static readonly Dictionary<ListingStatus, ListingStatus[]> Transitions = new()
    {
        [ListingStatus.Draft] = [ListingStatus.PendingReview],
        [ListingStatus.PendingReview] = [ListingStatus.Published, ListingStatus.Rejected],
        [ListingStatus.Rejected] = [ListingStatus.PendingReview],
        // Published -> PendingReview happens when the owner edits significant content.
        [ListingStatus.Published] = [ListingStatus.Sold, ListingStatus.Rented, ListingStatus.Expired,
                                     ListingStatus.Rejected, ListingStatus.PendingReview, ListingStatus.Published],
        [ListingStatus.Expired] = [ListingStatus.Published],
        [ListingStatus.Rented] = [ListingStatus.Published],   // available again (renew)
        [ListingStatus.Sold] = []
    };

    public static bool CanTransition(ListingStatus from, ListingStatus to) =>
        Transitions.TryGetValue(from, out var targets) && targets.Contains(to);

    /// <summary>Statuses the owner can still edit.</summary>
    public static bool IsEditable(ListingStatus status) =>
        status is ListingStatus.Draft or ListingStatus.Rejected or ListingStatus.PendingReview or ListingStatus.Published;

    /// <summary>Statuses counted against the active-listings quota.</summary>
    public static readonly ListingStatus[] ActiveStatuses = [ListingStatus.PendingReview, ListingStatus.Published];
}
