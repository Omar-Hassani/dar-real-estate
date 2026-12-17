using System.Globalization;
using System.Security;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Options;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Localization;
using RealEstate.Application.Common.Options;
using RealEstate.Domain.Enums;

namespace RealEstate.Application.Features.Seo;

public interface ISitemapService
{
    /// <summary>sitemap.xml (urlset with hreflang alternates for ar / en).</summary>
    Task<string> GetSitemapXmlAsync(CancellationToken ct);
}

/// <summary>
/// One sitemap for the public, indexable pages: home, static pages, the agencies directory, search landing
/// pages (offer × governorate), published listings (newest first, capped) and verified agencies.
/// Every URL is listed per language with &lt;xhtml:link hreflang&gt; alternates. Cached for 30 minutes.
/// </summary>
public sealed class SitemapService(IApplicationDbContext db, HybridCache cache, IOptions<SiteOptions> site) : ISitemapService
{
    private static readonly string[] StaticPages = ["", "about", "contact", "terms", "privacy", "agencies", "search"];

    public async Task<string> GetSitemapXmlAsync(CancellationToken ct) =>
        await cache.GetOrCreateAsync("seo:sitemap", async token => await BuildAsync(token),
            new HybridCacheEntryOptions { Expiration = TimeSpan.FromMinutes(30), LocalCacheExpiration = TimeSpan.FromMinutes(30) },
            cancellationToken: ct);

    private async Task<string> BuildAsync(CancellationToken ct)
    {
        var o = site.Value;
        var listings = await db.Listings.AsNoTracking()
            .Where(x => x.Status == ListingStatus.Published)
            .OrderByDescending(x => x.PublishedAt)
            .Take(o.SitemapMaxListings)
            .Select(x => new { x.ReferenceNumber, x.Slug, Modified = x.UpdatedAt ?? x.PublishedAt ?? x.CreatedAt })
            .ToListAsync(ct);

        var agencies = await db.Agencies.AsNoTracking()
            .Where(a => a.VerificationStatus == VerificationStatus.Verified)
            .Select(a => new { a.Slug, Modified = a.UpdatedAt ?? a.VerifiedAt ?? a.CreatedAt })
            .ToListAsync(ct);

        // Search landing pages only where there is something to find.
        var landings = await db.Listings.AsNoTracking()
            .Where(x => x.Status == ListingStatus.Published)
            .GroupBy(x => new { x.OfferType, x.GovernorateId })
            .Select(g => new { g.Key.OfferType, g.Key.GovernorateId })
            .ToListAsync(ct);

        var xml = new StringBuilder(64 * 1024)
            .AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>")
            .AppendLine("<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\" xmlns:xhtml=\"http://www.w3.org/1999/xhtml\">");

        foreach (var page in StaticPages) AppendUrl(xml, o.PublicUrl, page, null, page == "" ? "daily" : "monthly");
        foreach (var offer in landings.Select(l => l.OfferType).Distinct())
            AppendUrl(xml, o.PublicUrl, $"search?offerType={offer}", null, "daily");
        foreach (var l in landings.OrderBy(l => l.OfferType).ThenBy(l => l.GovernorateId))
            AppendUrl(xml, o.PublicUrl, $"search?offerType={l.OfferType}&governorateId={l.GovernorateId}", null, "daily");
        foreach (var a in agencies) AppendUrl(xml, o.PublicUrl, $"agencies/{a.Slug}", a.Modified, "weekly");
        foreach (var l in listings) AppendUrl(xml, o.PublicUrl, $"listings/{l.ReferenceNumber}-{l.Slug}", l.Modified, "weekly");

        return xml.AppendLine("</urlset>").ToString();
    }

    /// <summary>One &lt;url&gt; per language, each listing both language versions as alternates (+ x-default = Arabic).</summary>
    private static void AppendUrl(StringBuilder xml, string baseUrl, string path, DateTime? modified, string changeFrequency)
    {
        string Url(string lang) => SecurityElement.Escape($"{baseUrl.TrimEnd('/')}/{lang}{(path.Length > 0 ? "/" + path : "")}");
        var lastModified = modified?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        foreach (var lang in Lang.Supported)
        {
            xml.Append("  <url><loc>").Append(Url(lang)).Append("</loc>");
            if (lastModified is not null) xml.Append("<lastmod>").Append(lastModified).Append("</lastmod>");
            xml.Append("<changefreq>").Append(changeFrequency).Append("</changefreq>");
            foreach (var alt in Lang.Supported)
                xml.Append("<xhtml:link rel=\"alternate\" hreflang=\"").Append(alt).Append("\" href=\"").Append(Url(alt)).Append("\"/>");
            xml.Append("<xhtml:link rel=\"alternate\" hreflang=\"x-default\" href=\"").Append(Url(Lang.Arabic)).Append("\"/>");
            xml.AppendLine("</url>");
        }
    }
}
