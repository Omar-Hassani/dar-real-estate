using RealEstate.Domain.Enums;

namespace RealEstate.Domain.Exceptions;

/// <summary>
/// A business rule of the domain model was violated.
/// MessageKey is a resource key translated by the API layer (Arabic / English).
/// </summary>
public class DomainException(string messageKey, params object[] args) : Exception(messageKey)
{
    public string MessageKey { get; } = messageKey;
    public object[] Args { get; } = args;
}

public sealed class InvalidListingStateException(ListingStatus current, ListingStatus target)
    : DomainException("Listing.InvalidStatusTransition", current)
{
    public ListingStatus Current { get; } = current;
    public ListingStatus Target { get; } = target;
}
