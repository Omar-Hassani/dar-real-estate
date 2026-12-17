using RealEstate.Application.Features.Notifications;
using RealEstate.Domain.Enums;

namespace RealEstate.UnitTests.Notifications;

/// <summary>The pure "send / delay / skip" rule set for push, email and SMS.</summary>
public class DeliveryPolicyTests
{
    // 2026-11-17 10:00 UTC = 13:00 in Damascus (UTC+3 all year).
    private static readonly DateTime Now = new(2026, 11, 17, 10, 0, 0, DateTimeKind.Utc);

    private static readonly DeliveryOptions Normal = new([], PushOnlyWhenOffline: false, IsMerge: false, Critical: false);

    private static RecipientProfile Recipient(
        bool email = true, bool phone = true, bool push = true, bool active = true, QuietHours? quiet = null,
        Dictionary<(NotificationType, NotificationChannel), bool>? overrides = null) =>
        new(email, phone, push, active, quiet ?? QuietHours.Off, overrides ?? []);

    private static DeliveryDecision Decide(NotificationType type, NotificationChannel channel, RecipientProfile? recipient = null,
        DeliveryOptions? options = null, DateTime? now = null) =>
        DeliveryPolicy.Decide(type, channel, options ?? Normal, recipient ?? Recipient(), now ?? Now);

    // ---------- default matrix ----------

    [Theory]
    [InlineData(NotificationType.ListingRejected, NotificationChannel.Push, DeliveryAction.Send)]
    [InlineData(NotificationType.ListingRejected, NotificationChannel.Email, DeliveryAction.Send)]
    [InlineData(NotificationType.ListingRejected, NotificationChannel.Sms, DeliveryAction.Send)]
    [InlineData(NotificationType.ListingApproved, NotificationChannel.Sms, DeliveryAction.Skip)]
    [InlineData(NotificationType.PriceDrop, NotificationChannel.Push, DeliveryAction.Send)]
    [InlineData(NotificationType.PriceDrop, NotificationChannel.Email, DeliveryAction.Skip)]
    [InlineData(NotificationType.VerificationUpdate, NotificationChannel.Sms, DeliveryAction.Send)]
    [InlineData(NotificationType.ReportUpdate, NotificationChannel.Push, DeliveryAction.Skip)]
    [InlineData(NotificationType.ReportUpdate, NotificationChannel.Email, DeliveryAction.Send)]
    [InlineData(NotificationType.NewMessage, NotificationChannel.Email, DeliveryAction.Skip)]
    [InlineData(NotificationType.System, NotificationChannel.Push, DeliveryAction.Skip)]   // outside the matrix: in-app only
    public void Default_matrix(NotificationType type, NotificationChannel channel, DeliveryAction expected) =>
        Decide(type, channel).Action.ShouldBe(expected);

    [Fact]
    public void In_app_is_never_part_of_the_external_pipeline() =>
        Decide(NotificationType.ListingApproved, NotificationChannel.InApp).Reason.ShouldBe("in-app-is-immediate");

    [Fact]
    public void In_app_is_always_enabled_even_with_an_override()
    {
        var overrides = new Dictionary<(NotificationType, NotificationChannel), bool> { [(NotificationType.NewMessage, NotificationChannel.InApp)] = false };
        NotificationMatrix.IsEnabled(NotificationType.NewMessage, NotificationChannel.InApp, overrides).ShouldBeTrue();
    }

    // ---------- user overrides ----------

    [Fact]
    public void User_can_turn_a_default_channel_off()
    {
        var recipient = Recipient(overrides: new() { [(NotificationType.ListingRejected, NotificationChannel.Sms)] = false });
        var decision = Decide(NotificationType.ListingRejected, NotificationChannel.Sms, recipient);
        decision.Action.ShouldBe(DeliveryAction.Skip);
        decision.Reason.ShouldBe("disabled-by-user");
    }

    [Fact]
    public void User_can_turn_a_non_default_channel_on()
    {
        var recipient = Recipient(overrides: new() { [(NotificationType.PriceDrop, NotificationChannel.Email)] = true });
        Decide(NotificationType.PriceDrop, NotificationChannel.Email, recipient).Action.ShouldBe(DeliveryAction.Send);
    }

    // ---------- event options ----------

    [Fact]
    public void Excluded_channel_is_skipped_before_anything_else()
    {
        var options = Normal with { ExcludedChannels = [NotificationChannel.Email] };
        Decide(NotificationType.SavedSearchMatch, NotificationChannel.Email, options: options).Reason.ShouldBe("excluded");
        Decide(NotificationType.SavedSearchMatch, NotificationChannel.Push, options: options).Action.ShouldBe(DeliveryAction.Send);
    }

    [Fact]
    public void A_merged_event_refreshes_push_only()
    {
        var merge = Normal with { IsMerge = true };
        Decide(NotificationType.ListingRejected, NotificationChannel.Push, options: merge).Action.ShouldBe(DeliveryAction.Send);
        Decide(NotificationType.ListingRejected, NotificationChannel.Email, options: merge).Reason.ShouldBe("merged");
        Decide(NotificationType.ListingRejected, NotificationChannel.Sms, options: merge).Reason.ShouldBe("merged");
    }

    // ---------- recipient ----------

    [Fact]
    public void Inactive_account_receives_nothing_outside_the_app() =>
        Decide(NotificationType.ListingRejected, NotificationChannel.Email, Recipient(active: false)).Reason.ShouldBe("inactive-account");

    [Theory]
    [InlineData(NotificationChannel.Push, "no-push-subscription")]
    [InlineData(NotificationChannel.Email, "no-email")]
    [InlineData(NotificationChannel.Sms, "no-phone")]
    public void Missing_contact_is_skipped_with_a_reason(NotificationChannel channel, string reason) =>
        Decide(NotificationType.ListingRejected, channel, Recipient(email: false, phone: false, push: false)).Reason.ShouldBe(reason);

    // ---------- quiet hours ----------

    [Fact]
    public void Quiet_hours_delay_until_the_end_of_the_period()
    {
        // 12:00–15:00 Damascus; it is 13:00 → wait until 15:00 Damascus = 12:00 UTC.
        var quiet = new QuietHours(true, new TimeOnly(12, 0), new TimeOnly(15, 0), "Asia/Damascus");
        var decision = Decide(NotificationType.ListingRejected, NotificationChannel.Email, Recipient(quiet: quiet));
        decision.Action.ShouldBe(DeliveryAction.Delay);
        decision.NotBefore.ShouldBe(new DateTime(2026, 11, 17, 12, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void Chat_push_is_dropped_during_quiet_hours_not_delayed()
    {
        var quiet = new QuietHours(true, new TimeOnly(12, 0), new TimeOnly(15, 0), "Asia/Damascus");
        var decision = Decide(NotificationType.NewMessage, NotificationChannel.Push, Recipient(quiet: quiet));
        decision.Action.ShouldBe(DeliveryAction.Skip);
        decision.Reason.ShouldBe("quiet-hours");
    }

    [Fact]
    public void Outside_quiet_hours_sends_now()
    {
        var quiet = new QuietHours(true, new TimeOnly(22, 0), new TimeOnly(7, 0), "Asia/Damascus");
        Decide(NotificationType.ListingRejected, NotificationChannel.Email, Recipient(quiet: quiet)).Action.ShouldBe(DeliveryAction.Send);
    }

    [Fact]
    public void Disabled_quiet_hours_never_delay()
    {
        var quiet = new QuietHours(false, new TimeOnly(12, 0), new TimeOnly(15, 0), "Asia/Damascus");
        Decide(NotificationType.ListingRejected, NotificationChannel.Email, Recipient(quiet: quiet)).Action.ShouldBe(DeliveryAction.Send);
    }
}

public class QuietHoursTests
{
    private static DateTime Utc(int day, int hour, int minute = 0) => new(2026, 11, day, hour, minute, 0, DateTimeKind.Utc);

    [Fact]
    public void Window_crossing_midnight_before_midnight_ends_the_next_morning()
    {
        // 23:30 Damascus (20:30 UTC) inside 22:00–07:00 → ends 18 Nov 07:00 Damascus = 04:00 UTC.
        var quiet = new QuietHours(true, new TimeOnly(22, 0), new TimeOnly(7, 0), "Asia/Damascus");
        quiet.EndOfQuietPeriod(Utc(17, 20, 30)).ShouldBe(Utc(18, 4));
    }

    [Fact]
    public void Window_crossing_midnight_after_midnight_ends_the_same_morning()
    {
        // 02:00 Damascus on the 18th (23:00 UTC on the 17th) → ends 07:00 Damascus on the 18th = 04:00 UTC.
        var quiet = new QuietHours(true, new TimeOnly(22, 0), new TimeOnly(7, 0), "Asia/Damascus");
        quiet.EndOfQuietPeriod(Utc(17, 23)).ShouldBe(Utc(18, 4));
    }

    [Fact]
    public void End_time_itself_is_outside_the_window()
    {
        var quiet = new QuietHours(true, new TimeOnly(22, 0), new TimeOnly(7, 0), "Asia/Damascus");
        quiet.EndOfQuietPeriod(Utc(18, 4)).ShouldBeNull();
    }

    [Fact]
    public void Damascus_is_utc_plus_three_in_winter_too()
    {
        // Syria dropped DST in 2022; outdated OS data (UTC+2 in winter) must not shift the window.
        var quiet = new QuietHours(true, new TimeOnly(9, 0), new TimeOnly(10, 0), "Asia/Damascus");
        quiet.EndOfQuietPeriod(Utc(17, 6, 30)).ShouldBe(Utc(17, 7));   // 09:30 Damascus → 10:00 Damascus = 07:00 UTC
        quiet.EndOfQuietPeriod(Utc(17, 7, 30)).ShouldBeNull();        // 10:30 Damascus
    }

    [Fact]
    public void Other_zones_use_their_own_offset()
    {
        // Berlin in November = UTC+1: 23:30 Berlin (22:30 UTC) inside 23:00–06:00 → 06:00 Berlin = 05:00 UTC.
        var quiet = new QuietHours(true, new TimeOnly(23, 0), new TimeOnly(6, 0), "Europe/Berlin");
        quiet.EndOfQuietPeriod(Utc(17, 22, 30)).ShouldBe(Utc(18, 5));
    }

    [Fact]
    public void Unknown_zone_falls_back_to_damascus()
    {
        var quiet = new QuietHours(true, new TimeOnly(12, 0), new TimeOnly(15, 0), "Mars/Olympus");
        quiet.EndOfQuietPeriod(Utc(17, 10)).ShouldBe(Utc(17, 12));
    }

    [Fact]
    public void Same_start_and_end_means_no_quiet_period()
    {
        var quiet = new QuietHours(true, new TimeOnly(8, 0), new TimeOnly(8, 0), "Asia/Damascus");
        quiet.EndOfQuietPeriod(Utc(17, 5)).ShouldBeNull();
    }
}
