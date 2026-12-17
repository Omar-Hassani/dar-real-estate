using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RealEstate.API.Contracts;
using static RealEstate.API.Extensions.ServiceCollectionExtensions;
using RealEstate.Application.Features.Contact;
using RealEstate.Application.Features.Seo;

namespace RealEstate.API.Controllers.V1;

/// <summary>"Contact us" form → support inbox (anonymous, 5 messages per hour per IP).</summary>
[Route("api/v{version:apiVersion}/contact"), AllowAnonymous]
public sealed class ContactController(IContactService contact) : ApiControllerBase
{
    [HttpPost, EnableRateLimiting(RateLimits.Contact)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<object>>> Send(ContactRequest request, CancellationToken ct)
    {
        await contact.SendAsync(request, ct);
        return Success("Contact.Sent");
    }
}

/// <summary>SEO files for crawlers (the Node SSR server serves them at /sitemap.xml).</summary>
[Route("api/v{version:apiVersion}/seo"), AllowAnonymous]
public sealed class SeoController(ISitemapService sitemap) : ApiControllerBase
{
    [HttpGet("sitemap.xml")]
    [Produces("application/xml")]
    [ResponseCache(Duration = 1800)]
    public async Task<ContentResult> Sitemap(CancellationToken ct) =>
        Content(await sitemap.GetSitemapXmlAsync(ct), "application/xml; charset=utf-8");
}
