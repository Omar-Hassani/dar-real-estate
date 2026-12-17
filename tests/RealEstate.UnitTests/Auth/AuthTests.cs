using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using RealEstate.Application.Common.Exceptions;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Security;
using RealEstate.Application.Features.Auth;
using RealEstate.Domain.Entities.Identity;
using RealEstate.Domain.Enums;
using RealEstate.Infrastructure.ExchangeRates;
using RealEstate.Infrastructure.Identity;
using RealEstate.Infrastructure.Options;
using RealEstate.Infrastructure.Persistence;
using RealEstate.UnitTests.Common;

namespace RealEstate.UnitTests.Auth;

public class JwtTokenServiceTests
{
    private static readonly IOptions<JwtOptions> Options = Microsoft.Extensions.Options.Options.Create(
        new JwtOptions { SigningKey = new string('k', 64) });

    [Fact]
    public void Access_token_contains_subject_roles_and_phone_verification()
    {
        var clock = Fakes.Clock();
        var user = new ApplicationUser { Id = Guid.NewGuid(), FullName = "Ali", PhoneNumberConfirmed = true };

        var result = new JwtTokenService(Options, clock).CreateAccessToken(user, [Roles.User, Roles.Agency]);

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(result.Token);
        jwt.Subject.ShouldBe(user.Id.ToString());
        jwt.Claims.Where(c => c.Type == AppClaims.Role).Select(c => c.Value).ShouldBe([Roles.User, Roles.Agency], ignoreOrder: true);
        jwt.Claims.Single(c => c.Type == AppClaims.PhoneVerified).Value.ShouldBe("true");
        result.ExpiresAt.ShouldBe(clock.GetUtcNow().UtcDateTime.AddMinutes(15));
    }

    [Fact]
    public void Verification_token_round_trips_only_for_the_same_purpose()
    {
        var service = new JwtTokenService(Options, TimeProvider.System);
        var token = service.CreateVerificationToken("+963933123456", OtpPurpose.Registration);

        service.ValidateVerificationToken(token, OtpPurpose.Registration).ShouldBe("+963933123456");
        service.ValidateVerificationToken(token, OtpPurpose.PasswordReset).ShouldBeNull();
        service.ValidateVerificationToken(token + "x", OtpPurpose.Registration).ShouldBeNull();
    }

    [Fact]
    public void Verification_token_expires()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var service = new JwtTokenService(Options, clock);
        var token = service.CreateVerificationToken("+963933123456", OtpPurpose.Registration);

        clock.Advance(TimeSpan.FromMinutes(16));
        service.ValidateVerificationToken(token, OtpPurpose.Registration).ShouldBeNull();
    }
}

public class OtpServiceTests : IDisposable
{
    private const string Phone = "+963933123456";
    private readonly ApplicationDbContext _db = TestDb.Create();
    private readonly FakeTimeProvider _clock = Fakes.Clock();
    private readonly ISmsSender _sms = Substitute.For<ISmsSender>();
    private string? _lastMessage;

    private OtpService Service()
    {
        _sms.When(s => s.SendAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<OtpChannel>(), Arg.Any<CancellationToken>()))
            .Do(ci => _lastMessage = (string)ci[1]);
        return new OtpService(_db, _sms, Fakes.User(null), Fakes.Localizer(),
            Options.Create(new OtpOptions()), Options.Create(new JwtOptions { SigningKey = new string('k', 64) }), _clock);
    }

    /// <summary>Fake localizer renders "Auth.OtpMessage|code|minutes".</summary>
    private string LastCode() => _lastMessage!.Split('|')[1];

    [Fact]
    public async Task Code_is_stored_hashed_and_verifies_once()
    {
        var service = Service();
        await service.SendAsync(Phone, OtpPurpose.Login, OtpChannel.Sms, default);
        var code = LastCode();

        code.Length.ShouldBe(6);
        (await _db.OtpCodes.SingleAsync()).CodeHash.ShouldNotContain(code);
        (await service.VerifyAsync(Phone, code, OtpPurpose.Login, default)).ShouldBeTrue();
        (await service.VerifyAsync(Phone, code, OtpPurpose.Login, default)).ShouldBeFalse(); // single use
    }

    [Fact]
    public async Task Resend_within_cooldown_is_throttled()
    {
        var service = Service();
        await service.SendAsync(Phone, OtpPurpose.Login, OtpChannel.Sms, default);

        var ex = await Should.ThrowAsync<TooManyRequestsException>(() => service.SendAsync(Phone, OtpPurpose.Login, OtpChannel.Sms, default));
        ex.MessageKey.ShouldBe("Auth.OtpCooldown");

        _clock.Advance(TimeSpan.FromSeconds(61));
        await service.SendAsync(Phone, OtpPurpose.Login, OtpChannel.Sms, default); // allowed again
    }

    [Fact]
    public async Task Hourly_cap_is_enforced()
    {
        var service = Service();
        for (var i = 0; i < 5; i++)
        {
            await service.SendAsync(Phone, OtpPurpose.Login, OtpChannel.Sms, default);
            _clock.Advance(TimeSpan.FromSeconds(61));
        }

        var ex = await Should.ThrowAsync<TooManyRequestsException>(() => service.SendAsync(Phone, OtpPurpose.Login, OtpChannel.Sms, default));
        ex.MessageKey.ShouldBe("Auth.OtpHourlyLimit");
    }

    [Fact]
    public async Task Too_many_wrong_attempts_lock_the_code()
    {
        var service = Service();
        await service.SendAsync(Phone, OtpPurpose.Login, OtpChannel.Sms, default);
        var code = LastCode();
        var wrong = code == "000000" ? "111111" : "000000";

        for (var i = 0; i < 4; i++)
            (await service.VerifyAsync(Phone, wrong, OtpPurpose.Login, default)).ShouldBeFalse();
        await Should.ThrowAsync<TooManyRequestsException>(() => service.VerifyAsync(Phone, wrong, OtpPurpose.Login, default));
        await Should.ThrowAsync<TooManyRequestsException>(() => service.VerifyAsync(Phone, code, OtpPurpose.Login, default));
    }

    [Fact]
    public async Task Expired_code_is_rejected()
    {
        var service = Service();
        await service.SendAsync(Phone, OtpPurpose.Login, OtpChannel.Sms, default);
        var code = LastCode();

        _clock.Advance(TimeSpan.FromMinutes(6));
        (await service.VerifyAsync(Phone, code, OtpPurpose.Login, default)).ShouldBeFalse();
    }

    [Fact]
    public async Task New_code_invalidates_the_previous_one()
    {
        var service = Service();
        await service.SendAsync(Phone, OtpPurpose.Login, OtpChannel.Sms, default);
        var first = LastCode();
        _clock.Advance(TimeSpan.FromSeconds(61));
        await service.SendAsync(Phone, OtpPurpose.Login, OtpChannel.Sms, default);

        if (first != LastCode())
            (await service.VerifyAsync(Phone, first, OtpPurpose.Login, default)).ShouldBeFalse();
        (await service.VerifyAsync(Phone, LastCode(), OtpPurpose.Login, default)).ShouldBeTrue();
    }

    public void Dispose() => _db.Dispose();
}

/// <summary>AuthService with the real ASP.NET Identity UserManager over the in-memory store.</summary>
public class AuthServiceTests : IDisposable
{
    private readonly ServiceProvider _provider;
    private readonly ApplicationDbContext _db;
    private readonly IOtpService _otp = Substitute.For<IOtpService>();
    private readonly IRefreshTokenService _refresh = Substitute.For<IRefreshTokenService>();
    private readonly JwtTokenService _jwt;

    public AuthServiceTests()
    {
        var dbName = $"auth-{Guid.NewGuid():N}";
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddDbContext<ApplicationDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddIdentityCore<ApplicationUser>(o =>
            {
                o.Password.RequireNonAlphanumeric = false;
                o.Password.RequireUppercase = false;
                o.Lockout.MaxFailedAccessAttempts = 3;
            })
            .AddRoles<ApplicationRole>()
            .AddEntityFrameworkStores<ApplicationDbContext>()
            .AddDefaultTokenProviders();
        _provider = services.BuildServiceProvider();
        _db = _provider.GetRequiredService<ApplicationDbContext>();
        _db.Database.EnsureCreated(); // seeds roles

        _jwt = new JwtTokenService(Options.Create(new JwtOptions { SigningKey = new string('k', 64) }), TimeProvider.System);
        _refresh.IssueAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new RefreshTokenResult("refresh-token", DateTime.UtcNow.AddDays(30)));
    }

    private AuthService Service(Guid? currentUserId = null) => new(
        _provider.GetRequiredService<UserManager<ApplicationUser>>(), _db, _otp, _jwt, _refresh,
        Fakes.User(currentUserId), Substitute.For<IEmailSender>(), Fakes.Localizer(), TimeProvider.System,
        NullLogger<AuthService>.Instance);

    private string VerificationToken(string phone = "+963933123456") => _jwt.CreateVerificationToken(phone, OtpPurpose.Registration);

    [Fact]
    public async Task Register_creates_user_with_role_and_returns_tokens()
    {
        var response = await Service().RegisterAsync(new RegisterRequest(VerificationToken(), "أحمد", "Passw0rd1", null), default);

        response.AccessToken.ShouldNotBeNullOrEmpty();
        response.RefreshToken.ShouldBe("refresh-token");
        response.User.PhoneNumber.ShouldBe("+963933123456");
        response.User.IsPhoneVerified.ShouldBeTrue();
        response.User.Roles.ShouldContain(Roles.User);
    }

    [Fact]
    public async Task Register_with_invalid_verification_token_fails()
    {
        var ex = await Should.ThrowAsync<BusinessRuleException>(() =>
            Service().RegisterAsync(new RegisterRequest("not-a-token", "Ali", null, null), default));
        ex.MessageKey.ShouldBe("Auth.InvalidVerificationToken");
    }

    [Fact]
    public async Task Register_same_phone_twice_conflicts()
    {
        await Service().RegisterAsync(new RegisterRequest(VerificationToken(), "Ali", null, null), default);
        var ex = await Should.ThrowAsync<ConflictException>(() =>
            Service().RegisterAsync(new RegisterRequest(VerificationToken(), "Ali 2", null, null), default));
        ex.MessageKey.ShouldBe("Auth.PhoneAlreadyRegistered");
    }

    [Fact]
    public async Task Send_registration_otp_for_existing_phone_conflicts()
    {
        await Service().RegisterAsync(new RegisterRequest(VerificationToken(), "Ali", null, null), default);
        await Should.ThrowAsync<ConflictException>(() =>
            Service().SendOtpAsync(new SendOtpRequest("0933123456", OtpPurpose.Registration), default));
    }

    [Fact]
    public async Task Login_otp_for_unknown_phone_does_not_reveal_anything()
    {
        var result = await Service().SendOtpAsync(new SendOtpRequest("0999999999", OtpPurpose.Login), default);

        result.ExpiresInSeconds.ShouldBeGreaterThan(0);
        await _otp.DidNotReceiveWithAnyArgs().SendAsync(default!, default, default, default);
    }

    [Fact]
    public async Task Password_login_works_with_local_phone_format()
    {
        await Service().RegisterAsync(new RegisterRequest(VerificationToken(), "Ali", "Passw0rd1", "ali@example.com"), default);

        (await Service().LoginWithPasswordAsync(new PasswordLoginRequest("0933 123 456", "Passw0rd1"), default)).AccessToken.ShouldNotBeNull();
        (await Service().LoginWithPasswordAsync(new PasswordLoginRequest("ali@example.com", "Passw0rd1"), default)).AccessToken.ShouldNotBeNull();
    }

    [Fact]
    public async Task Wrong_passwords_lock_the_account()
    {
        await Service().RegisterAsync(new RegisterRequest(VerificationToken(), "Ali", "Passw0rd1", null), default);

        for (var i = 0; i < 3; i++)
            await Should.ThrowAsync<UnauthorizedException>(() =>
                Service().LoginWithPasswordAsync(new PasswordLoginRequest("0933123456", "wrong-pass1"), default));

        var ex = await Should.ThrowAsync<ForbiddenException>(() =>
            Service().LoginWithPasswordAsync(new PasswordLoginRequest("0933123456", "Passw0rd1"), default));
        ex.MessageKey.ShouldBe("Auth.AccountLocked");
    }

    [Fact]
    public async Task Otp_login_returns_tokens_for_existing_user()
    {
        await Service().RegisterAsync(new RegisterRequest(VerificationToken(), "Ali", null, null), default);
        _otp.VerifyAsync("+963933123456", "123456", OtpPurpose.Login, Arg.Any<CancellationToken>()).Returns(true);

        var result = await Service().VerifyOtpAsync(new VerifyOtpRequest("0933123456", "123456", OtpPurpose.Login), default);

        result.Auth.ShouldNotBeNull();
        result.VerificationToken.ShouldBeNull();
    }

    [Fact]
    public async Task Wrong_otp_is_rejected()
    {
        _otp.VerifyAsync(default!, default!, default, default).ReturnsForAnyArgs(false);
        var ex = await Should.ThrowAsync<BusinessRuleException>(() =>
            Service().VerifyOtpAsync(new VerifyOtpRequest("0933123456", "000000", OtpPurpose.Registration), default));
        ex.MessageKey.ShouldBe("Auth.InvalidOtp");
    }

    public void Dispose() => _provider.Dispose();
}

public class RateNormalizerTests
{
    [Theory]
    [InlineData(149.5, 149.5)]
    [InlineData(14950, 149.5)]   // old-pound figure from a provider
    public void Old_pound_values_are_converted(double input, double expected) =>
        RateNormalizer.ToNewPound((decimal)input, NullLogger.Instance, "test").ShouldBe((decimal)expected);
}
