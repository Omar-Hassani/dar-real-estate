using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Localization;
using RealEstate.Application.Common.Notifications;
using RealEstate.Application.Common.Options;
using RealEstate.Application.Common.Realtime;
using RealEstate.Application.Features.Notifications;
using RealEstate.Domain.Entities.Interaction;
using RealEstate.Domain.Enums;
using RealEstate.Infrastructure.Persistence;
using RealEstate.UnitTests.Common;

namespace RealEstate.UnitTests.Notifications;

/// <summary>Adding / merging notifications inside a unit of work.</summary>
public class NotificationWriterTests : IDisposable
{
    private readonly ApplicationDbContext _db = TestDb.Create();
    private readonly NotificationOutbox _outbox = new();
    private readonly NotificationWriter _writer;

    public NotificationWriterTests() =>
        _writer = new NotificationWriter(_db, new BilingualTextProvider(Fakes.Localizer()), _outbox);

    private static NotificationMessage Chat(Guid userId, string preview) =>
        new(userId, NotificationType.NewMessage, "Notification.NewMessage.Title", "Notification.NewMessage.Body")
        {
            TitleArgs = ["Sender"],
            BodyArgs = [preview],
            GroupKey = "conversation:1",
            GroupedTitleKey = "Notification.NewMessage.GroupedTitle",
            PushOnlyWhenOffline = true
        };

    [Fact]
    public async Task Stores_both_languages_and_queues_the_dispatch()
    {
        var user = _db.AddUser();
        await _writer.AddAsync(new NotificationMessage(user.Id, NotificationType.ListingApproved, "T.Key", "B.Key")
        {
            BodyArgs = [new BilingualText("شقة", "Apartment"), 100245],
            LinkPath = "/listings/100245-x"
        }, default);
        await _db.SaveChangesAsync();

        var n = await _db.Notifications.SingleAsync();
        n.BodyAr.ShouldBe("B.Key|شقة|100245");   // a BilingualText argument is taken per language
        n.BodyEn.ShouldBe("B.Key|Apartment|100245");
        n.LinkPath.ShouldBe("/listings/100245-x");
        n.Count.ShouldBe(1);

        var queued = _outbox.TakePersisted(_ => true).Single();
        queued.Notification.ShouldBeSameAs(n);
        queued.Options.IsMerge.ShouldBeFalse();
    }

    [Fact]
    public async Task Same_group_while_unread_is_merged_into_one_item()
    {
        var user = _db.AddUser();
        await _writer.AddAsync(Chat(user.Id, "first"), default);
        await _db.SaveChangesAsync();
        _outbox.Clear();

        await _writer.AddAsync(Chat(user.Id, "second"), default);
        await _db.SaveChangesAsync();

        var n = await _db.Notifications.SingleAsync();
        n.Count.ShouldBe(2);
        n.TitleAr.ShouldBe("Notification.NewMessage.GroupedTitle|2|Sender");   // grouped key, count first
        n.BodyAr.ShouldBe("Notification.NewMessage.Body|second");               // latest event
        var queued = _outbox.TakePersisted(_ => true).Single();
        queued.Options.IsMerge.ShouldBeTrue();
        queued.Options.PushOnlyWhenOffline.ShouldBeTrue();
    }

    [Fact]
    public async Task Two_events_in_the_same_unit_of_work_merge_before_saving()
    {
        var user = _db.AddUser();
        await _writer.AddAsync(Chat(user.Id, "a"), default);
        await _writer.AddAsync(Chat(user.Id, "b"), default);
        await _db.SaveChangesAsync();

        (await _db.Notifications.SingleAsync()).Count.ShouldBe(2);
        _outbox.TakePersisted(_ => true).Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_read_item_is_never_reopened()
    {
        var user = _db.AddUser();
        await _writer.AddAsync(Chat(user.Id, "old"), default);
        await _db.SaveChangesAsync();
        (await _db.Notifications.SingleAsync()).IsRead = true;
        await _db.SaveChangesAsync();

        await _writer.AddAsync(Chat(user.Id, "new"), default);
        await _db.SaveChangesAsync();

        var all = await _db.Notifications.OrderBy(n => n.IsRead).ToListAsync();
        all.Count.ShouldBe(2);
        all[0].IsRead.ShouldBeFalse();
        all[0].Count.ShouldBe(1);
        all[0].TitleAr.ShouldBe("Notification.NewMessage.Title|Sender");
    }

    [Fact]
    public async Task Groups_are_per_user()
    {
        var a = _db.AddUser("+963933000001");
        var b = _db.AddUser("+963933000002");
        await _writer.AddAsync(Chat(a.Id, "x"), default);
        await _writer.AddAsync(Chat(b.Id, "y"), default);
        await _db.SaveChangesAsync();

        (await _db.Notifications.CountAsync()).ShouldBe(2);
    }

    [Fact]
    public void Outbox_returns_only_persisted_entries()
    {
        var saved = new Notification { UserId = Guid.NewGuid() };
        var failed = new Notification { UserId = Guid.NewGuid() };
        var options = new DeliveryOptions([], false, false, false);
        _outbox.Add(saved, options);
        _outbox.Add(failed, options);

        _outbox.TakePersisted(n => ReferenceEquals(n, saved)).Single().Notification.ShouldBeSameAs(saved);
        _outbox.IsEmpty.ShouldBeFalse(); // the unsaved one waits for a later successful save
    }

    public void Dispose() => _db.Dispose();
}

/// <summary>Background side: per-channel plan (with the delivery log) and the delivery itself.</summary>
public class NotificationDeliveryServiceTests : IDisposable
{
    private readonly ApplicationDbContext _db = TestDb.Create();
    private readonly INotificationJobScheduler _scheduler = Substitute.For<INotificationJobScheduler>();
    private readonly IPresenceTracker _presence = Substitute.For<IPresenceTracker>();
    private readonly IWebPushSender _push = Substitute.For<IWebPushSender>();
    private readonly IEmailSender _email = Substitute.For<IEmailSender>();
    private readonly ISmsSender _sms = Substitute.For<ISmsSender>();
    private readonly NotificationDeliveryService _service;

    private static readonly DeliveryOptions Normal = new([], false, false, false);

    public NotificationDeliveryServiceTests()
    {
        var texts = new BilingualTextProvider(Fakes.Localizer());
        _service = new NotificationDeliveryService(_db, _scheduler, _presence, _push, _email, _sms,
            new NotificationEmailRenderer(texts), texts, Options.Create(new SiteOptions { PublicUrl = "https://dar.example" }),
            Fakes.Clock(), NullLogger<NotificationDeliveryService>.Instance);
        _push.SendAsync(default!, default!, default!, default!, default).ReturnsForAnyArgs(PushSendResult.Sent);
    }

    private async Task<(Guid UserId, Notification Notification)> SeedAsync(NotificationType type, string? groupKey = null, bool withPush = true)
    {
        var user = _db.AddUser();
        user.Email = "user@example.com";
        if (withPush)
            _db.PushSubscriptions.Add(new PushSubscription
            {
                Id = Guid.NewGuid(), UserId = user.Id, Endpoint = $"https://fcm.googleapis.com/fcm/send/{Guid.NewGuid():N}",
                P256dh = "p", Auth = "a", CreatedAt = Fakes.Now.UtcDateTime
            });
        var n = new Notification
        {
            Id = Guid.NewGuid(), UserId = user.Id, Type = type, TitleAr = "عنوان", TitleEn = "Title", BodyAr = "نص", BodyEn = "Body",
            LinkPath = "/dashboard/listings", GroupKey = groupKey
        };
        _db.Notifications.Add(n);
        await _db.SaveChangesAsync();
        return (user.Id, n);
    }

    private Task<List<NotificationDelivery>> Deliveries(Guid id) =>
        _db.NotificationDeliveries.AsNoTracking().Where(d => d.NotificationId == id).OrderBy(d => d.Channel).ToListAsync();

    [Fact]
    public async Task Plan_schedules_each_enabled_channel_and_logs_it()
    {
        var (_, n) = await SeedAsync(NotificationType.ListingRejected);

        await _service.PlanAsync(n.Id, Normal, default);

        var rows = await Deliveries(n.Id);
        rows.Select(r => (r.Channel, r.Status)).ShouldBe(
        [
            (NotificationChannel.Push, NotificationDeliveryStatus.Pending),
            (NotificationChannel.Email, NotificationDeliveryStatus.Pending),
            (NotificationChannel.Sms, NotificationDeliveryStatus.Pending)
        ]);
        _scheduler.Received(3).EnqueueDelivery(n.Id, Arg.Any<NotificationChannel>(), Normal, null);
    }

    [Fact]
    public async Task Plan_logs_why_a_channel_was_skipped()
    {
        var (userId, n) = await SeedAsync(NotificationType.ListingRejected, withPush: false);
        _db.NotificationPreferences.Add(new NotificationPreference
        {
            UserId = userId, Type = NotificationType.ListingRejected, Channel = NotificationChannel.Sms, Enabled = false
        });
        await _db.SaveChangesAsync();

        await _service.PlanAsync(n.Id, Normal, default);

        var rows = await Deliveries(n.Id);
        rows.Single(r => r.Channel == NotificationChannel.Push).LastError.ShouldBe("no-push-subscription");
        rows.Single(r => r.Channel == NotificationChannel.Sms).LastError.ShouldBe("disabled-by-user");
        _scheduler.Received(1).EnqueueDelivery(n.Id, NotificationChannel.Email, Normal, null);
    }

    [Fact]
    public async Task Plan_delays_to_the_end_of_quiet_hours()
    {
        var (userId, n) = await SeedAsync(NotificationType.ListingApproved);
        // Fakes.Now = 10:00 UTC = 13:00 Damascus, inside 12:00–14:00.
        _db.UserNotificationSettings.Add(new UserNotificationSettings
        {
            UserId = userId, QuietHoursEnabled = true, QuietHoursStart = new TimeOnly(12, 0), QuietHoursEnd = new TimeOnly(14, 0)
        });
        await _db.SaveChangesAsync();

        await _service.PlanAsync(n.Id, Normal, default);

        var end = new DateTime(2026, 11, 17, 11, 0, 0, DateTimeKind.Utc);
        _scheduler.Received(1).EnqueueDelivery(n.Id, NotificationChannel.Email, Normal, end);
        // Push + email wait (SMS is off by default for an approval).
        (await Deliveries(n.Id)).Where(r => r.Channel != NotificationChannel.Sms)
            .ShouldAllBe(r => r.Status == NotificationDeliveryStatus.Pending && r.LastError!.StartsWith("quiet-hours"));
    }

    [Fact]
    public async Task A_rerun_of_the_plan_never_resends_a_channel_already_sent()
    {
        var (_, n) = await SeedAsync(NotificationType.ListingRejected);
        await _service.PlanAsync(n.Id, Normal, default);
        await _service.DeliverAsync(n.Id, NotificationChannel.Push, Normal, default);   // push went out
        _scheduler.ClearReceivedCalls();

        await _service.PlanAsync(n.Id, Normal, default);   // at-least-once: the plan job runs again

        _scheduler.DidNotReceive().EnqueueDelivery(n.Id, NotificationChannel.Push, Arg.Any<DeliveryOptions>(), Arg.Any<DateTime?>());
        (await Deliveries(n.Id)).Single(r => r.Channel == NotificationChannel.Push).Status.ShouldBe(NotificationDeliveryStatus.Sent);
    }

    [Fact]
    public async Task Merges_while_a_delivery_is_scheduled_do_not_add_more_pushes()
    {
        var (userId, n) = await SeedAsync(NotificationType.SavedSearchMatch, "saved-search:1");
        _db.UserNotificationSettings.Add(new UserNotificationSettings
        {
            UserId = userId, QuietHoursEnabled = true, QuietHoursStart = new TimeOnly(12, 0), QuietHoursEnd = new TimeOnly(14, 0)
        });
        await _db.SaveChangesAsync();
        await _service.PlanAsync(n.Id, Normal, default);   // first event: push delayed to the end of quiet hours
        _scheduler.ClearReceivedCalls();

        var merge = Normal with { IsMerge = true };
        for (var i = 0; i < 4; i++) await _service.PlanAsync(n.Id, merge, default);   // 4 more matches overnight

        _scheduler.DidNotReceiveWithAnyArgs().EnqueueDelivery(default, default, default!, default);
    }

    [Fact]
    public async Task A_merge_after_the_push_was_sent_refreshes_it_once()
    {
        var (_, n) = await SeedAsync(NotificationType.NewMessage, "conversation:1");
        await _service.PlanAsync(n.Id, Normal, default);
        await _service.DeliverAsync(n.Id, NotificationChannel.Push, Normal, default);
        _scheduler.ClearReceivedCalls();

        var merge = Normal with { IsMerge = true };
        await _service.PlanAsync(n.Id, merge, default);

        _scheduler.Received(1).EnqueueDelivery(n.Id, NotificationChannel.Push, merge, null);
    }

    [Fact]
    public async Task Excluded_channel_leaves_no_log_row()
    {
        var (_, n) = await SeedAsync(NotificationType.SavedSearchMatch);
        await _service.PlanAsync(n.Id, Normal with { ExcludedChannels = [NotificationChannel.Email] }, default);

        (await Deliveries(n.Id)).Select(r => r.Channel).ShouldNotContain(NotificationChannel.Email);
    }

    [Fact]
    public async Task Deliver_email_renders_in_the_user_language_with_the_link()
    {
        var (_, n) = await SeedAsync(NotificationType.ListingApproved);
        await _service.PlanAsync(n.Id, Normal, default);

        await _service.DeliverAsync(n.Id, NotificationChannel.Email, Normal, default);

        await _email.Received(1).SendAsync("user@example.com",
            Arg.Is<string>(s => s.StartsWith("عنوان")),
            Arg.Is<string>(h => h.Contains("dir=\"rtl\"") && h.Contains("https://dar.example/ar/dashboard/listings")),
            Arg.Any<CancellationToken>());
        (await Deliveries(n.Id)).Single(r => r.Channel == NotificationChannel.Email).Status.ShouldBe(NotificationDeliveryStatus.Sent);
    }

    [Fact]
    public async Task Chat_push_is_skipped_while_the_user_has_an_open_tab()
    {
        var (userId, n) = await SeedAsync(NotificationType.NewMessage, "conversation:1");
        var options = Normal with { PushOnlyWhenOffline = true };
        await _service.PlanAsync(n.Id, options, default);
        _presence.IsOnlineAsync(userId).Returns(true);

        await _service.DeliverAsync(n.Id, NotificationChannel.Push, options, default);

        await _push.DidNotReceiveWithAnyArgs().SendAsync(default!, default!, default!, default!, default);
        (await Deliveries(n.Id)).Single(r => r.Channel == NotificationChannel.Push).LastError.ShouldBe("online");
    }

    [Fact]
    public async Task Push_payload_carries_the_group_tag_and_the_language()
    {
        var (_, n) = await SeedAsync(NotificationType.NewMessage, "conversation:1");
        await _service.PlanAsync(n.Id, Normal, default);

        await _service.DeliverAsync(n.Id, NotificationChannel.Push, Normal, default);

        await _push.Received(1).SendAsync(Arg.Any<string>(), "p", "a",
            Arg.Is<PushPayload>(p => p.Title == "عنوان" && p.Tag == "conversation:1" && p.Lang == "ar" && p.Url == "https://dar.example/ar/dashboard/listings"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Gone_subscription_is_removed()
    {
        var (_, n) = await SeedAsync(NotificationType.ListingApproved);
        await _service.PlanAsync(n.Id, Normal, default);
        _push.SendAsync(default!, default!, default!, default!, default).ReturnsForAnyArgs(PushSendResult.Gone);

        await _service.DeliverAsync(n.Id, NotificationChannel.Push, Normal, default);

        (await _db.PushSubscriptions.CountAsync()).ShouldBe(0);
        (await Deliveries(n.Id)).Single(r => r.Channel == NotificationChannel.Push).LastError.ShouldBe("subscriptions-expired");
    }

    [Fact]
    public async Task Transient_push_failure_is_recorded_and_thrown_for_a_retry()
    {
        var (_, n) = await SeedAsync(NotificationType.ListingApproved);
        await _service.PlanAsync(n.Id, Normal, default);
        _push.SendAsync(default!, default!, default!, default!, default).ReturnsForAnyArgs(PushSendResult.Failed);

        await Should.ThrowAsync<InvalidOperationException>(() => _service.DeliverAsync(n.Id, NotificationChannel.Push, Normal, default));

        var row = (await Deliveries(n.Id)).Single(r => r.Channel == NotificationChannel.Push);
        row.Status.ShouldBe(NotificationDeliveryStatus.Failed);
        row.Attempts.ShouldBe(1);
        (await _db.PushSubscriptions.SingleAsync()).FailureCount.ShouldBe(1);
    }

    [Fact]
    public async Task A_notification_read_meanwhile_is_not_sent_again()
    {
        var (_, n) = await SeedAsync(NotificationType.ListingApproved);
        await _service.PlanAsync(n.Id, Normal, default);
        (await _db.Notifications.SingleAsync()).IsRead = true;
        await _db.SaveChangesAsync();

        await _service.DeliverAsync(n.Id, NotificationChannel.Email, Normal, default);

        await _email.DidNotReceiveWithAnyArgs().SendAsync(default!, default!, default!, default);
        (await Deliveries(n.Id)).Single(r => r.Channel == NotificationChannel.Email).LastError.ShouldBe("already-read");
    }

    public void Dispose() => _db.Dispose();
}
