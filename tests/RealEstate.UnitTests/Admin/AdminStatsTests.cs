using RealEstate.Application.Features.Admin;
using RealEstate.Infrastructure.Persistence;
using RealEstate.UnitTests.Common;

namespace RealEstate.UnitTests.Admin;

public class AdminStatsTests : IDisposable
{
    private readonly ApplicationDbContext _db = TestDb.Create();
    private static readonly DateTime Now = Fakes.Now.UtcDateTime;

    [Fact]
    public async Task Overview_has_one_daily_point_per_day_with_zeros_and_ignores_older_data()
    {
        var owner = _db.AddUser();
        owner.CreatedAt = Now.AddDays(-40);                 // outside the 30-day window
        var recent = _db.AddUser("+963944000002");
        recent.CreatedAt = Now.AddDays(-10);

        for (var i = 0; i < 3; i++)
            _db.Listings.Add(ListingFactory.Published(owner.Id, l => { l.ReferenceNumber = 100_000 + i; l.CreatedAt = Now.AddDays(-2); }));
        _db.Listings.Add(ListingFactory.Published(owner.Id, l => { l.ReferenceNumber = 100_010; l.CreatedAt = Now.AddDays(-40); }));
        await _db.SaveChangesAsync();

        var stats = await new AdminStatsService(_db, Fakes.Rates(150m), Fakes.Clock()).GetOverviewAsync(30, default);

        stats.Daily.Count.ShouldBe(31);                      // since.Date … today, no gaps
        stats.Daily[0].Date.ShouldBe(DateOnly.FromDateTime(Now.AddDays(-30)));
        stats.Daily[^1].Date.ShouldBe(DateOnly.FromDateTime(Now));

        stats.Daily.Single(d => d.Date == DateOnly.FromDateTime(Now.AddDays(-2))).Listings.ShouldBe(3);
        stats.Daily.Single(d => d.Date == DateOnly.FromDateTime(Now.AddDays(-10))).Users.ShouldBe(1);
        stats.Daily.Sum(d => d.Listings).ShouldBe(stats.NewListings);
        stats.Daily.Sum(d => d.Users).ShouldBe(stats.NewUsers);
        stats.Daily.Count(d => d.Listings == 0 && d.Users == 0).ShouldBe(29);
    }

    public void Dispose() => _db.Dispose();
}
