using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using RealEstate.Application;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Options;
using RealEstate.Application.Common.Security;
using RealEstate.Domain.Entities.Identity;
using RealEstate.Domain.Entities.Listings;
using RealEstate.Domain.Enums;
using RealEstate.Domain.ValueObjects;
using RealEstate.Infrastructure.Persistence;

namespace RealEstate.UnitTests.Common;

/// <summary>In-memory EF context with the real model + HasData seed (governorates, property types, currencies, roles...).</summary>
public static class TestDb
{
    public static ApplicationDbContext Create()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"tests-{Guid.NewGuid():N}")
            .Options;
        var db = new ApplicationDbContext(options);
        db.Database.EnsureCreated();
        return db;
    }

    public static ApplicationUser AddUser(this ApplicationDbContext db, string phone = "+963933000001", bool phoneVerified = true)
    {
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(), UserName = phone, PhoneNumber = phone, PhoneNumberConfirmed = phoneVerified,
            FullName = "Test User", CreatedAt = DateTime.UtcNow
        };
        db.Users.Add(user);
        db.SaveChanges();
        return user;
    }
}

public static class Fakes
{
    public static readonly DateTimeOffset Now = new(2026, 11, 17, 10, 0, 0, TimeSpan.Zero);

    public static FakeTimeProvider Clock() => new(Now);

    public static ICurrentUserService User(Guid? id, params string[] roles)
    {
        var user = Substitute.For<ICurrentUserService>();
        user.UserId.Returns(id);
        user.IsAuthenticated.Returns(id.HasValue);
        user.Roles.Returns(roles);
        user.IsInRole(Arg.Any<string>()).Returns(ci => roles.Contains((string)ci[0]));
        user.IpAddress.Returns("127.0.0.1");
        return user;
    }

    public static ICurrentUserService Staff() => User(Guid.NewGuid(), Roles.Moderator);

    /// <summary>USD = identity, SYP converted at <paramref name="usdToSyp"/>.</summary>
    public static IExchangeRateService Rates(decimal usdToSyp = 150m)
    {
        var rates = Substitute.For<IExchangeRateService>();
        rates.GetUsdToSypRateAsync(Arg.Any<CancellationToken>()).Returns(usdToSyp);
        rates.ToUsdAsync(Arg.Any<decimal>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(ci => (int)ci[1] == 2 ? Math.Round((decimal)ci[0] / usdToSyp, 2) : (decimal)ci[0]);
        return rates;
    }

    /// <summary>Returns "key|arg1|arg2" so tests can assert on keys and arguments.</summary>
    public static IStringLocalizer<SharedResource> Localizer()
    {
        var l = Substitute.For<IStringLocalizer<SharedResource>>();
        l[Arg.Any<string>()].Returns(ci => new LocalizedString((string)ci[0], (string)ci[0]));
        l[Arg.Any<string>(), Arg.Any<object[]>()].Returns(ci =>
            new LocalizedString((string)ci[0], string.Join('|', new[] { (string)ci[0] }.Concat(((object[])ci[1]).Select(a => a.ToString()!)))));
        return l;
    }

    public static IOptions<ListingOptions> ListingOptions(Action<ListingOptions>? configure = null)
    {
        var o = new ListingOptions();
        configure?.Invoke(o);
        return Options.Create(o);
    }
}

/// <summary>Builders for listings used across tests (Damascus / Mezzeh, apartment, USD).</summary>
public static class ListingFactory
{
    public static Listing Published(Guid ownerId, Action<Listing>? configure = null)
    {
        var listing = new Listing
        {
            Id = Guid.NewGuid(),
            OwnerId = ownerId,
            Slug = "test",
            TitleAr = "شقة للبيع",
            PropertyTypeId = 1,
            OfferType = OfferType.Sale,
            Price = 100_000,
            PriceInUsd = 100_000,
            CurrencyId = 1,
            Area = 120,
            Bedrooms = 3,
            GovernorateId = 1,
            CityId = 101,
            NeighborhoodId = 10101,
            Status = ListingStatus.Published,
            PublishedAt = Fakes.Now.UtcDateTime.AddDays(-1),
            ExpiresAt = Fakes.Now.UtcDateTime.AddDays(59),
            Location = new GeoCoordinate(33.50, 36.25).ToPoint(),
            CreatedAt = Fakes.Now.UtcDateTime.AddDays(-2)
        };
        configure?.Invoke(listing);
        return listing;
    }
}
