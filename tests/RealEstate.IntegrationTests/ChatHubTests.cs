using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Security;
using RealEstate.Domain.Entities.Identity;
using RealEstate.API.Extensions;
using RealEstate.Application.Features.Chat;
using RealEstate.IntegrationTests.Infrastructure;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace RealEstate.IntegrationTests;

/// <summary>
/// ChatHub / NotificationHub through the real pipeline: JWT from ?access_token= (as browsers send it) over WebSockets,
/// hub filter (culture + error codes), chat service on SQL Server, realtime fan-out to the other participant.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ChatHubTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private readonly List<HubConnection> _connections = [];

    private (string Token, Guid Id) _owner, _buyer, _other;
    private Guid _listingId;

    /// <summary>Each test gets its own buyer → its own fresh conversation about the shared listing.</summary>
    public async Task InitializeAsync()
    {
        if (!ApiFactory.Enabled) return;
        var data = await ChatHubData.EnsureAsync(factory);
        (_owner, _other, _listingId) = (data.Owner, data.Stranger, data.ListingId);
        _buyer = data.NextBuyer();
    }

    public async Task DisposeAsync()
    {
        foreach (var c in _connections) await c.DisposeAsync();
    }

    /// <summary>A hub connection over WebSockets to the in-memory server, token in the query string like a browser.</summary>
    private HubConnection Hub(string path, string? token, string lang = "en")
    {
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, path.TrimStart('/') + $"?lang={lang}"), o =>
            {
                o.Transports = HttpTransportType.WebSockets;
                o.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                o.WebSocketFactory = async (context, ct) =>
                {
                    var uri = token is null ? context.Uri : new Uri($"{context.Uri}&access_token={Uri.EscapeDataString(token)}");
                    return await factory.Server.CreateWebSocketClient().ConnectAsync(uri, ct);
                };
                if (token is not null) o.AccessTokenProvider = () => Task.FromResult<string?>(token); // negotiate request
            })
            .AddJsonProtocol(o => ServiceCollectionExtensions.ConfigureJson(o.PayloadSerializerOptions))
            .Build();
        _connections.Add(connection);
        return connection;
    }

    /// <summary>Completes with the first event of that name matching the predicate.</summary>
    private static Task<T> Next<T>(HubConnection connection, string eventName, Func<T, bool>? match = null)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.On<T>(eventName, payload =>
        {
            if (match is null || match(payload)) tcs.TrySetResult(payload);
        });
        return tcs.Task;
    }

    private static (string Code, string Message) HubError(HubException ex)
    {
        using var json = JsonDocument.Parse(ex.Message[ex.Message.IndexOf('{')..]);
        return (json.RootElement.GetProperty("code").GetString()!, json.RootElement.GetProperty("message").GetString()!);
    }

    private async Task<Guid> StartConversationAsync()
    {
        var (response, body) = await factory.CreateApiClient(_buyer.Token).SendJsonAsync(HttpMethod.Post, "conversations", new { listingId = _listingId });
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return body.Data().GetProperty("id").GetGuid();
    }

    // =====================================================================================
    // Tests
    // =====================================================================================

    [IntegrationFact]
    public async Task Hub_requires_a_valid_token()
    {
        var anonymous = Hub("/hubs/chat", token: null);
        var ex = await Should.ThrowAsync<HttpRequestException>(() => anonymous.StartAsync());
        ex.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        var forged = Hub("/hubs/chat", token: "not-a-jwt");
        (await Should.ThrowAsync<HttpRequestException>(() => forged.StartAsync())).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [IntegrationFact]
    public async Task Message_round_trip_with_receipts_typing_presence_and_badge()
    {
        var conversationId = await StartConversationAsync();

        var ownerChat = Hub("/hubs/chat", _owner.Token);
        var ownerNotifications = Hub("/hubs/notifications", _owner.Token);
        var buyerChat = Hub("/hubs/chat", _buyer.Token);

        var (_, before) = await factory.CreateApiClient(_owner.Token).SendJsonAsync(HttpMethod.Get, "conversations/unread-count");
        var unreadBefore = before.Data().GetProperty("totalUnread").GetInt32();

        var received = Next<MessageDto>(ownerChat, "MessageReceived");
        var badge = Next<ChatUnreadDto>(ownerNotifications, "ChatUnreadCountChanged", u => u.Alert is not null);
        var typing = Next<TypingDto>(ownerChat, "TypingChanged");
        var delivered = Next<MessagesDeliveredDto>(buyerChat, "MessagesDelivered");
        var read = Next<MessagesReadDto>(buyerChat, "MessagesRead");

        await ownerChat.StartAsync();
        await ownerNotifications.StartAsync();
        await buyerChat.StartAsync();

        // Presence: the owner is connected, so the buyer sees them online when opening the conversation.
        var presence = await buyerChat.InvokeAsync<PresenceDto>("JoinConversation", conversationId);
        presence.UserId.ShouldBe(_owner.Id);
        presence.IsOnline.ShouldBeTrue();
        await ownerChat.InvokeAsync<PresenceDto>("JoinConversation", conversationId);

        // Typing is relayed to the other side of the conversation.
        await buyerChat.InvokeAsync("Typing", conversationId, true);
        var typed = await typing.WaitAsync(Wait);
        typed.UserId.ShouldBe(_buyer.Id);
        typed.IsTyping.ShouldBeTrue();

        // Send: the ack is the stored message; the owner receives the same message live.
        var clientId = Guid.NewGuid();
        var ack = await buyerChat.InvokeAsync<MessageDto>("SendMessage", conversationId,
            new SendMessageRequest(clientId, "Hello, is the apartment still available?", null));
        ack.ClientMessageId.ShouldBe(clientId);
        ack.SenderId.ShouldBe(_buyer.Id);
        var live = await received.WaitAsync(Wait);
        live.Id.ShouldBe(ack.Id);
        live.Body.ShouldBe("Hello, is the apartment still available?");

        // Account-wide badge + alert on the always-on hub.
        var unread = await badge.WaitAsync(Wait);
        unread.TotalUnread.ShouldBe(unreadBefore + 1);   // the owner account is shared by the tests: compare with the baseline
        unread.Alert!.ConversationId.ShouldBe(conversationId);
        unread.Alert.SenderName.ShouldStartWith("Hub Buyer");

        // A retry with the same client id returns the same message (no duplicate).
        var retry = await buyerChat.InvokeAsync<MessageDto>("SendMessage", conversationId, new SendMessageRequest(clientId, "duplicate", null));
        retry.Id.ShouldBe(ack.Id);

        // Receipts: delivered (✓✓), then read.
        await ownerChat.InvokeAsync("MarkDelivered", new[] { ack.Id });
        (await delivered.WaitAsync(Wait)).MessageIds.ShouldContain(ack.Id);
        await ownerChat.InvokeAsync("MarkRead", conversationId, ack.Id);
        var readEvent = await read.WaitAsync(Wait);
        readEvent.ReaderId.ShouldBe(_owner.Id);
        readEvent.ConversationId.ShouldBe(conversationId);

        // Stored state agrees.
        var (_, messages) = await factory.CreateApiClient(_buyer.Token).SendJsonAsync(HttpMethod.Get, $"conversations/{conversationId}/messages");
        var items = messages.Data().GetProperty("items");
        items.GetArrayLength().ShouldBe(1);
        items[0].GetProperty("readAt").ValueKind.ShouldBe(JsonValueKind.String);
    }

    [IntegrationFact]
    public async Task Errors_come_back_as_codes_with_text_in_the_connection_language()
    {
        var conversationId = await StartConversationAsync();

        var buyerEn = Hub("/hubs/chat", _buyer.Token, "en");
        var buyerAr = Hub("/hubs/chat", _buyer.Token, "ar");
        await buyerEn.StartAsync();
        await buyerAr.StartAsync();

        var en = await Should.ThrowAsync<HubException>(() => buyerEn.InvokeAsync<MessageDto>("SendMessage", conversationId,
            new SendMessageRequest(Guid.NewGuid(), "see www.example.com", null)));
        HubError(en).ShouldBe(("Chat.LinkNotAllowed", "Links to other websites are not allowed in messages."));

        var ar = await Should.ThrowAsync<HubException>(() => buyerAr.InvokeAsync<MessageDto>("SendMessage", conversationId,
            new SendMessageRequest(Guid.NewGuid(), new string('x', 2001), null)));
        HubError(ar).Code.ShouldBe("Chat.MessageTooLong");
        HubError(ar).Message.ShouldBe("الحد الأقصى لطول الرسالة 2000 حرفاً.");
    }

    [IntegrationFact]
    public async Task Strangers_and_blocked_users_cannot_take_part()
    {
        var conversationId = await StartConversationAsync();

        // Not a participant: the conversation's existence is not revealed.
        var stranger = Hub("/hubs/chat", _other.Token);
        await stranger.StartAsync();
        var notFound = await Should.ThrowAsync<HubException>(() => stranger.InvokeAsync<PresenceDto>("JoinConversation", conversationId));
        HubError(notFound).Code.ShouldBe("Error.NotFound");
        var send = await Should.ThrowAsync<HubException>(() => stranger.InvokeAsync<MessageDto>("SendMessage", conversationId,
            new SendMessageRequest(Guid.NewGuid(), "hi", null)));
        HubError(send).Code.ShouldBe("Error.NotFound");

        // Blocked by the owner: the buyer can no longer send.
        (await factory.CreateApiClient(_owner.Token).SendJsonAsync(HttpMethod.Post, $"users/{_buyer.Id}/block"))
            .Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var buyer = Hub("/hubs/chat", _buyer.Token);
        await buyer.StartAsync();
        var blocked = await Should.ThrowAsync<HubException>(() => buyer.InvokeAsync<MessageDto>("SendMessage", conversationId,
            new SendMessageRequest(Guid.NewGuid(), "hello?", null)));
        HubError(blocked).Code.ShouldBe("Chat.Blocked");

        // Unblocked: sending works again.
        await factory.CreateApiClient(_owner.Token).SendJsonAsync(HttpMethod.Delete, $"users/{_buyer.Id}/block");
        var ok = await buyer.InvokeAsync<MessageDto>("SendMessage", conversationId, new SendMessageRequest(Guid.NewGuid(), "hello again", null));
        ok.Body.ShouldBe("hello again");
    }

    [IntegrationFact]
    public async Task Double_click_start_with_a_first_message_creates_one_conversation_and_one_message()
    {
        // Two tabs / a double click: both requests start the conversation with the same first message at once.
        var buyerApi = factory.CreateApiClient(_buyer.Token);
        var clientId = Guid.NewGuid();
        var body = new { listingId = _listingId, body = "Is it still available?", clientMessageId = clientId };
        var results = await Task.WhenAll(
            buyerApi.SendJsonAsync(HttpMethod.Post, "conversations", body),
            buyerApi.SendJsonAsync(HttpMethod.Post, "conversations", body));

        results.ShouldAllBe(r => r.Response.StatusCode == HttpStatusCode.OK);
        var ids = results.Select(r => r.Body.Data().GetProperty("id").GetGuid()).Distinct().ToList();
        ids.Count.ShouldBe(1);

        var (_, messages) = await buyerApi.SendJsonAsync(HttpMethod.Get, $"conversations/{ids[0]}/messages");
        messages.Data().GetProperty("items").GetArrayLength().ShouldBe(1);

        // The owner's counter matches the stored unread messages (recomputed, not incremented twice).
        var (_, unread) = await factory.CreateApiClient(_owner.Token).SendJsonAsync(HttpMethod.Get, "conversations?limit=50");
        unread.Data().GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == ids[0])
            .GetProperty("unreadCount").GetInt32().ShouldBe(1);
    }

    [IntegrationFact]
    public async Task Rest_fallback_and_hub_share_idempotency_and_the_inbox()
    {
        var conversationId = await StartConversationAsync();
        var buyerApi = factory.CreateApiClient(_buyer.Token);

        // Sent over REST (socket down), retried over the hub with the same client id: one message.
        var clientId = Guid.NewGuid();
        var (rest, restBody) = await buyerApi.SendJsonAsync(HttpMethod.Post, $"conversations/{conversationId}/messages",
            new { clientMessageId = clientId, body = "sent while offline" });
        rest.StatusCode.ShouldBe(HttpStatusCode.OK);
        var buyer = Hub("/hubs/chat", _buyer.Token);
        await buyer.StartAsync();
        var viaHub = await buyer.InvokeAsync<MessageDto>("SendMessage", conversationId, new SendMessageRequest(clientId, "sent while offline", null));
        viaHub.Id.ShouldBe(restBody.Data().GetProperty("id").GetGuid());

        // The owner's inbox shows one unread conversation with the latest message.
        var (_, inbox) = await factory.CreateApiClient(_owner.Token).SendJsonAsync(HttpMethod.Get, "conversations");
        var item = inbox.Data().GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == conversationId);
        item.GetProperty("unreadCount").GetInt32().ShouldBe(1);
        item.GetProperty("lastMessage").GetProperty("preview").GetString().ShouldBe("sent while offline");
    }
}

/// <summary>
/// Created once per test run (on the shared API host): owner, stranger, one published listing, and a pool of buyers (one per test, so each test
/// has a fresh conversation). Registering once also keeps the test run under the OTP rate limit.
/// </summary>
public sealed class ChatHubData
{
    private const int Buyers = 6;
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static ChatHubData? _instance;

    private readonly ApiFactory factory;
    private readonly List<(string Token, Guid Id)> _buyers = [];
    private int _next = -1;

    private ChatHubData(ApiFactory factory) => this.factory = factory;

    /// <summary>Set up once per test run on the shared API host.</summary>
    public static async Task<ChatHubData> EnsureAsync(ApiFactory factory)
    {
        await Gate.WaitAsync();
        try
        {
            if (_instance is null)
            {
                var data = new ChatHubData(factory);
                await data.InitializeAsync();
                _instance = data;
            }
            return _instance;
        }
        finally
        {
            Gate.Release();
        }
    }

    public (string Token, Guid Id) Owner { get; private set; }
    public (string Token, Guid Id) Stranger { get; private set; }
    public Guid ListingId { get; private set; }

    public (string Token, Guid Id) NextBuyer() => _buyers[Interlocked.Increment(ref _next) % _buyers.Count];

    private async Task InitializeAsync()
    {
        Owner = await RegisterAsync("0933100001", "Hub Owner");
        Stranger = await RegisterAsync("0933100002", "Hub Stranger");
        for (var i = 0; i < Buyers; i++) _buyers.Add(await RegisterAsync($"093310001{i}", $"Hub Buyer {i + 1}"));
        ListingId = await PublishListingAsync(Owner.Token);
    }

    /// <summary>
    /// Users are created through Identity with tokens from the API's own JWT service (OTP registration itself is covered by
    /// ApiEndToEndTests; going through it 7 times would hit the real OTP / sign-in rate limits of a single test IP).
    /// </summary>
    private async Task<(string Token, Guid Id)> RegisterAsync(string phone, string name)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var e164 = "+963" + phone[1..];
        var user = new ApplicationUser { UserName = e164, PhoneNumber = e164, PhoneNumberConfirmed = true, FullName = name };
        (await users.CreateAsync(user, "Passw0rd1")).Succeeded.ShouldBeTrue();
        (await users.AddToRoleAsync(user, Roles.User)).Succeeded.ShouldBeTrue();
        var token = scope.ServiceProvider.GetRequiredService<IJwtTokenService>().CreateAccessToken(user, [Roles.User]);
        return (token.Token, user.Id);
    }

    private async Task<Guid> PublishListingAsync(string ownerToken)
    {
        var owner = factory.CreateApiClient(ownerToken);
        var (_, listing) = await owner.SendJsonAsync(HttpMethod.Post, "listings", new
        {
            titleEn = "Apartment for the hub test",
            propertyTypeId = 1, offerType = "Sale", price = 90_000, currencyId = 1, area = 120, bedrooms = 3, bathrooms = 2,
            furnishing = "Unfurnished", powerBackup = new[] { "Solar" }, waterSource = new[] { "Mains" },
            governorateId = 1, cityId = 101, neighborhoodId = 10101, location = new { lat = 33.512, lng = 36.31 } /* ~6 km from the radius test point */, amenityIds = Array.Empty<int>()
        });
        var id = listing.Data().GetProperty("id").GetGuid();

        using var image = new Image<Rgba32>(800, 600, new Rgba32(200, 120, 40));
        using var png = new MemoryStream();
        await image.SaveAsPngAsync(png);
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(png.ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        form.Add(file, "files", "room.png");
        (await owner.PostAsync($"listings/{id}/media", form)).StatusCode.ShouldBe(HttpStatusCode.OK);
        await owner.SendJsonAsync(HttpMethod.Post, $"listings/{id}/submit");

        var (_, adminAuth) = await factory.CreateApiClient().SendJsonAsync(HttpMethod.Post, "auth/login",
            new { identifier = ApiFactory.AdminPhone, password = ApiFactory.AdminPassword });
        var admin = factory.CreateApiClient(adminAuth.Data().GetProperty("accessToken").GetString());
        (await admin.SendJsonAsync(HttpMethod.Post, $"admin/listings/{id}/approve", new { })).Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return id;
    }
}
