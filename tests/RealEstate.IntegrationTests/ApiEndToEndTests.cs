using System.Net;
using System.Net.Http.Headers;
using RealEstate.IntegrationTests.Infrastructure;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace RealEstate.IntegrationTests;

/// <summary>
/// Full HTTP flows through the real pipeline (auth, validation, localization, EF Core on SQL Server incl. spatial).
/// Run: set RUN_INTEGRATION_TESTS=1 (+ Docker, or TEST_SQL_CONNECTION="Server=(localdb)\MSSQLLocalDB;Trusted_Connection=True;TrustServerCertificate=True").
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ApiEndToEndTests(ApiFactory factory)
{
    [IntegrationFact]
    public async Task Health_ready_reports_database_healthy()
    {
        var client = factory.CreateClient();
        var response = await client.GetAsync("/health/ready");
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).ShouldContain("Healthy");
    }

    [IntegrationFact]
    public async Task Validation_errors_are_localized()
    {
        var (en, enBody) = await factory.CreateApiClient(language: "en")
            .SendJsonAsync(HttpMethod.Post, "auth/otp/send", new { phoneNumber = "12", purpose = "Registration" });
        var (_, arBody) = await factory.CreateApiClient(language: "ar")
            .SendJsonAsync(HttpMethod.Post, "auth/otp/send", new { phoneNumber = "12", purpose = "Registration" });

        en.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        enBody.GetProperty("success").GetBoolean().ShouldBeFalse();
        enBody.GetProperty("message").GetString().ShouldBe("One or more fields are invalid.");
        arBody.GetProperty("message").GetString().ShouldBe("بعض الحقول المدخلة غير صحيحة.");
    }

    [IntegrationFact]
    public async Task Register_create_upload_submit_approve_then_find_by_radius()
    {
        // 1) Register with OTP
        var anonymous = factory.CreateApiClient();
        await anonymous.SendJsonAsync(HttpMethod.Post, "auth/otp/send", new { phoneNumber = "0933765432", purpose = "Registration" });
        var code = factory.Sms.LastCode("+963933765432");
        var (_, verified) = await anonymous.SendJsonAsync(HttpMethod.Post, "auth/otp/verify",
            new { phoneNumber = "0933765432", code, purpose = "Registration" });
        var (registered, auth) = await anonymous.SendJsonAsync(HttpMethod.Post, "auth/register", new
        {
            verificationToken = verified.Data().GetProperty("verificationToken").GetString(),
            fullName = "Integration User",
            password = "Passw0rd1"
        });
        registered.StatusCode.ShouldBe(HttpStatusCode.OK);
        var owner = factory.CreateApiClient(auth.Data().GetProperty("accessToken").GetString());

        // 2) Create a draft
        var (created, listing) = await owner.SendJsonAsync(HttpMethod.Post, "listings", new
        {
            titleEn = "Bright apartment in Mezzeh",
            propertyTypeId = 1, offerType = "Rent", rentPeriod = "Monthly",
            price = 450, currencyId = 1, area = 110, bedrooms = 2, bathrooms = 1,
            furnishing = "Furnished", powerBackup = new[] { "Solar" }, waterSource = new[] { "Mains" },
            governorateId = 1, cityId = 101, neighborhoodId = 10101,
            location = new { lat = 33.5005, lng = 36.2510 }, amenityIds = new[] { 1, 4 }
        });
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = listing.Data().GetProperty("id").GetGuid();

        // 3) Upload a photo
        using var image = new Image<Rgba32>(1200, 900, new Rgba32(30, 120, 200));
        using var png = new MemoryStream();
        await image.SaveAsPngAsync(png);
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(png.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(file, "files", "room.png");
        var upload = await owner.PostAsync($"listings/{id}/media", form);
        upload.StatusCode.ShouldBe(HttpStatusCode.OK);

        // 4) Submit → pending (hidden from search)
        var (submitted, _) = await owner.SendJsonAsync(HttpMethod.Post, $"listings/{id}/submit");
        submitted.StatusCode.ShouldBe(HttpStatusCode.OK);

        // 5) Admin approves
        var (_, adminAuth) = await anonymous.SendJsonAsync(HttpMethod.Post, "auth/login",
            new { identifier = ApiFactory.AdminPhone, password = ApiFactory.AdminPassword });
        var admin = factory.CreateApiClient(adminAuth.Data().GetProperty("accessToken").GetString());
        var (approved, _) = await admin.SendJsonAsync(HttpMethod.Post, $"admin/listings/{id}/approve", new { });
        approved.StatusCode.ShouldBe(HttpStatusCode.OK);

        // 6) Spatial search on SQL Server geography: 1 km around Mezzeh finds it, a point in Aleppo does not
        var (_, near) = await anonymous.SendJsonAsync(HttpMethod.Get, "search/listings?lat=33.50&lng=36.25&radiusKm=1&sort=Nearest");
        near.Data().GetProperty("totalCount").GetInt32().ShouldBe(1);
        near.Data().GetProperty("items")[0].GetProperty("distanceKm").GetDouble().ShouldBeLessThan(1);

        var (_, far) = await anonymous.SendJsonAsync(HttpMethod.Get, "search/listings?lat=36.20&lng=37.13&radiusKm=10");
        far.Data().GetProperty("totalCount").GetInt32().ShouldBe(0);

        var (_, map) = await anonymous.SendJsonAsync(HttpMethod.Get, "search/listings/map?minLat=33.4&minLng=36.1&maxLat=33.6&maxLng=36.4&offerType=Rent");
        map.Data().GetProperty("points").GetArrayLength().ShouldBe(1);
    }

    [IntegrationFact]
    public async Task Admin_endpoints_require_staff_role()
    {
        var (response, body) = await factory.CreateApiClient().SendJsonAsync(HttpMethod.Get, "admin/stats/overview");
        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        body.GetProperty("success").GetBoolean().ShouldBeFalse();
    }
}
