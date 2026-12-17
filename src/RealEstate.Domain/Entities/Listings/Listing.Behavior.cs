using RealEstate.Domain.Enums;
using RealEstate.Domain.Exceptions;
using RealEstate.Domain.Rules;

namespace RealEstate.Domain.Entities.Listings;

/// <summary>Status changes go through these methods only, so the state machine is always enforced.</summary>
public partial class Listing
{
    public bool IsFeatured(DateTime now) => FeaturedUntil > now;

    /// <summary>Owner submits a draft or a rejected listing (a live listing goes back to review only via SendBackToReview).</summary>
    public void SubmitForReview()
    {
        if (Status is not (ListingStatus.Draft or ListingStatus.Rejected))
            throw new InvalidListingStateException(Status, ListingStatus.PendingReview);
        TransitionTo(ListingStatus.PendingReview);
    }

    public void Approve(DateTime now, int durationDays)
    {
        TransitionTo(ListingStatus.Published);
        PublishedAt ??= now;
        ExpiresAt = now.AddDays(durationDays);
        ExpiryReminderSentAt = null; // new period → new "expires soon" reminder
    }

    public void Reject() => TransitionTo(ListingStatus.Rejected);

    /// <summary>Moderator removes a live listing.</summary>
    public void Unpublish()
    {
        if (Status != ListingStatus.Published) throw new InvalidListingStateException(Status, ListingStatus.Rejected);
        TransitionTo(ListingStatus.Rejected);
    }

    /// <summary>Owner edited significant content of a live listing => needs a new review.</summary>
    public void SendBackToReview() => TransitionTo(ListingStatus.PendingReview);

    public void MarkSold()
    {
        if (OfferType != OfferType.Sale) throw new DomainException("Listing.StatusNotAllowedForOffer");
        TransitionTo(ListingStatus.Sold);
    }

    public void MarkRented()
    {
        if (OfferType != OfferType.Rent) throw new DomainException("Listing.StatusNotAllowedForOffer");
        TransitionTo(ListingStatus.Rented);
    }

    public void Expire() => TransitionTo(ListingStatus.Expired);

    /// <summary>
    /// Published: only within <paramref name="renewWindowDays"/> of expiry.
    /// Expired / Rented: always (back on the market).
    /// </summary>
    public void Renew(DateTime now, int durationDays, int renewWindowDays)
    {
        if (Status == ListingStatus.Published && ExpiresAt is { } expires && expires - now > TimeSpan.FromDays(renewWindowDays))
            throw new DomainException("Listing.RenewNotAllowed", renewWindowDays);

        TransitionTo(ListingStatus.Published);
        ExpiresAt = now.AddDays(durationDays);
        ExpiryReminderSentAt = null; // new period → new "expires soon" reminder
    }

    private void TransitionTo(ListingStatus target)
    {
        if (!ListingStateMachine.CanTransition(Status, target))
            throw new InvalidListingStateException(Status, target);
        Status = target;
    }
}
