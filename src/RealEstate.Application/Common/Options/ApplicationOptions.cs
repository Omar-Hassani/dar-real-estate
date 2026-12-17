using System.ComponentModel.DataAnnotations;

namespace RealEstate.Application.Common.Options;

/// <summary>Business rules for listings (section "Listings").</summary>
public sealed class ListingOptions
{
    public const string SectionName = "Listings";

    [Range(1, 365)] public int DurationDays { get; set; } = 60;
    [Range(1, 60)] public int RenewWindowDays { get; set; } = 7;
    /// <summary>Max simultaneously active (pending + published) listings for users without a subscription.</summary>
    [Range(1, 1000)] public int FreeActiveListingsLimit { get; set; } = 5;
    [Range(1, 50)] public int MaxImagesPerListing { get; set; } = 20;
    [Range(1, 50)] public int MaxImageSizeMb { get; set; } = 10;
    [Range(1, 100)] public int MaxSavedSearches { get; set; } = 20;
    [Range(1, 100)] public int SimilarPriceTolerancePercent { get; set; } = 25;
    [Range(100, 10000)] public int MaxMapPoints { get; set; } = 2000;
}

/// <summary>Section "Search".</summary>
public sealed class SearchOptions
{
    public const string SectionName = "Search";

    /// <summary>Use SQL Server Full-Text CONTAINS for the q parameter (falls back to LIKE when false, e.g. on LocalDB).</summary>
    public bool UseFullTextSearch { get; set; } = true;
    [Range(1, 200)] public double MaxRadiusKm { get; set; } = 50;
}

/// <summary>Section "Site": the public website (links in sitemap / emails) and where contact messages go.</summary>
public sealed class SiteOptions
{
    public const string SectionName = "Site";

    /// <summary>Public URL of the Angular site, without a trailing slash (e.g. https://dar.sy).</summary>
    [Required, Url] public string PublicUrl { get; set; } = "http://localhost:4200";
    /// <summary>Inbox for the contact form.</summary>
    [Required, EmailAddress] public string SupportEmail { get; set; } = "support@example.com";
    [Range(100, 49_000)] public int SitemapMaxListings { get; set; } = 20_000;
}
