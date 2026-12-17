using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Options;
using RealEstate.Application.Features.Contact;
using RealEstate.Application.Features.Seo;
using RealEstate.Domain.Enums;
using RealEstate.Infrastructure.Persistence;
using RealEstate.UnitTests.Common;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace RealEstate.UnitTests.Site;

public class SitemapTests : IDisposable
{
    private readonly ApplicationDbContext _db = TestDb.Create();

    private static HybridCache Cache() =>
        new ServiceCollection().AddHybridCache().Services.BuildServiceProvider().GetRequiredService<HybridCache>();

    [Fact]
    public async Task Sitemap_lists_published_listings_in_both_languages_with_alternates_and_skips_others()
    {
        var owner = _db.AddUser();
        _db.Listings.Add(ListingFactory.Published(owner.Id, l => { l.ReferenceNumber = 100_001; l.Slug = "nice-flat"; }));
        _db.Listings.Add(ListingFactory.Published(owner.Id, l => { l.ReferenceNumber = 100_002; l.Slug = "draft-flat"; l.Status = ListingStatus.Draft; }));
        await _db.SaveChangesAsync();

        var options = MsOptions.Create(new SiteOptions { PublicUrl = "https://dar.example/" });
        var xml = await new SitemapService(_db, Cache(), options).GetSitemapXmlAsync(default);

        xml.ShouldStartWith("<?xml");
        xml.ShouldContain("<loc>https://dar.example/ar/listings/100001-nice-flat</loc>");
        xml.ShouldContain("<loc>https://dar.example/en/listings/100001-nice-flat</loc>");
        xml.ShouldContain("hreflang=\"x-default\" href=\"https://dar.example/ar/listings/100001-nice-flat\"");
        xml.ShouldNotContain("draft-flat");
        xml.ShouldContain("<loc>https://dar.example/ar</loc>");                       // home, no trailing slash
        xml.ShouldContain("search?offerType=Sale&amp;governorateId=1");                 // landing page, escaped
        xml.ShouldNotContain("&governorateId");                                         // never an unescaped &
    }

    public void Dispose() => _db.Dispose();
}

public class ContactTests
{
    [Fact]
    public async Task Contact_message_is_html_encoded_and_the_subject_cannot_inject_headers()
    {
        var email = Substitute.For<IEmailSender>();
        var service = new ContactService(email, Fakes.User(null), MsOptions.Create(new SiteOptions { SupportEmail = "help@dar.example" }), Fakes.Clock());

        await service.SendAsync(new ContactRequest("Sami\r\nBcc: evil@x.com", "s@x.com", null, ContactTopic.General, "<script>alert(1)</script> hello there"), default);

        await email.Received(1).SendAsync(
            "help@dar.example",
            Arg.Is<string>(s => !s.Contains('\n') && !s.Contains('\r')),
            Arg.Is<string>(b => b.Contains("&lt;script&gt;") && !b.Contains("<script>")),
            Arg.Any<CancellationToken>());
    }
}
