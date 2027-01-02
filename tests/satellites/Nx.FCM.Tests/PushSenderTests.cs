// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Contracts.Identity.Push;
using Nx.Domain.Chat.Messages;
using Nx.Domain.Push;
using Nx.FCM.Payload;
using Nx.FCM.Providers;
using Nx.FCM.Providers.Apns;
using Nx.FCM.Providers.Fcm;
using Nx.FCM.Providers.Wns;
using Xunit;

namespace Nx.FCM.Tests;

public sealed class PushSenderTests
{
    private static readonly string[] s_dataKeys = ["v", "kind", "organization", "room", "seq", "reason"];
    private static readonly string[] s_messageKeys = ["token", "notification", "data", "android"];
    private static readonly string[] s_apnsKeys = ["aps", "v", "kind", "organization", "room", "seq", "reason"];
    private static readonly string[] s_locales = ["vi-VN", "en-US", "fr-FR", string.Empty];

    private static PushMessage Message(PushDeviceRecord device)
        => PushPayloadBuilder.Build(Samples.Entry(), device.Locale);

    [Fact]
    public async Task FcmSender_BuildsV1Request_WithBearerToken_AndNoContentFields()
    {
        FakeHandler handler = new(_ => FakeHandler.Json(HttpStatusCode.OK, "{\"name\":\"projects/p/messages/1\"}"));
        using HttpClient http = new(handler);
        FcmSender sender = new(http, new StaticTokenSource(), "nx-proj", TimeProvider.System);
        PushDeviceRecord device = Samples.Device(PushProvider.Fcm, PushPlatform.Android, "device-token-1");

        PushSendResult result = await sender.SendAsync(Message(device), device, CancellationToken.None);

        Assert.Equal(PushDeviceOutcome.Accepted, result.Outcome);
        CapturedRequest request = handler.Requests.Single();
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://fcm.googleapis.com/v1/projects/nx-proj/messages:send", request.Uri.ToString());
        Assert.Equal("Bearer test-bearer", request.Headers["Authorization"]);

        using JsonDocument doc = JsonDocument.Parse(request.Body);
        JsonElement message = doc.RootElement.GetProperty("message");
        Assert.Equal("device-token-1", message.GetProperty("token").GetString());
        Assert.Equal("Nx", message.GetProperty("notification").GetProperty("title").GetString());
        Assert.Equal("Bạn có tin nhắn mới", message.GetProperty("notification").GetProperty("body").GetString());
        Assert.Equal(
            s_dataKeys,
            message.GetProperty("data").EnumerateObject().Select(static p => p.Name).ToArray());
        Assert.Equal("high", message.GetProperty("android").GetProperty("priority").GetString());
        Assert.Equal("nx_messages", message.GetProperty("android").GetProperty("notification").GetProperty("channel_id").GetString());
        Assert.Equal(
            s_messageKeys,
            message.EnumerateObject().Select(static p => p.Name).ToArray());
    }

    [Fact]
    public async Task FcmSender_Ios_SetsApnsAlertTypeAndMutableContent()
    {
        FakeHandler handler = new(_ => FakeHandler.Json(HttpStatusCode.OK, "{}"));
        using HttpClient http = new(handler);
        FcmSender sender = new(http, new StaticTokenSource(), "nx-proj", TimeProvider.System);
        PushDeviceRecord device = Samples.Device(PushProvider.Fcm, PushPlatform.Ios, "ios-token", "en-US");

        _ = await sender.SendAsync(Message(device), device, CancellationToken.None);

        using JsonDocument doc = JsonDocument.Parse(handler.Requests.Single().Body);
        JsonElement apns = doc.RootElement.GetProperty("message").GetProperty("apns");
        Assert.Equal("alert", apns.GetProperty("headers").GetProperty("apns-push-type").GetString());
        Assert.Equal(1, apns.GetProperty("payload").GetProperty("aps").GetProperty("mutable-content").GetInt32());
        Assert.Equal("You have a new message", doc.RootElement.GetProperty("message").GetProperty("notification").GetProperty("body").GetString());
    }

    [Fact]
    public async Task FcmSender_Unregistered_InvalidatesDevice()
    {
        const string body = "{\"error\":{\"code\":404,\"status\":\"NOT_FOUND\",\"details\":[{\"errorCode\":\"UNREGISTERED\"}]}}";
        FakeHandler handler = new(_ => FakeHandler.Json(HttpStatusCode.NotFound, body));
        using HttpClient http = new(handler);
        FcmSender sender = new(http, new StaticTokenSource(), "nx-proj", TimeProvider.System);
        PushDeviceRecord device = Samples.Device(PushProvider.Fcm, PushPlatform.Android, "dead-token");

        PushSendResult result = await sender.SendAsync(Message(device), device, CancellationToken.None);
        Assert.Equal(PushDeviceOutcome.InvalidToken, result.Outcome);

        FakePushStore store = new();
        PushDispatcherHarness harness = new(store, sender);
        await harness.DispatchAsync(Samples.Entry(), device);
        Assert.Equal([device.Id], store.Invalidated);
        Assert.Equal("all_tokens_invalid", Assert.Single(store.NoDevice).Code);
    }

    [Fact]
    public async Task FcmSender_InvalidArgument_DoesNotInvalidateDevice()
    {
        FakeHandler handler = new(_ => FakeHandler.Json(HttpStatusCode.BadRequest, "{\"error\":{\"status\":\"INVALID_ARGUMENT\"}}"));
        using HttpClient http = new(handler);
        FcmSender sender = new(http, new StaticTokenSource(), "nx-proj", TimeProvider.System);
        PushDeviceRecord device = Samples.Device(PushProvider.Fcm, PushPlatform.Android, "token");

        PushSendResult result = await sender.SendAsync(Message(device), device, CancellationToken.None);

        Assert.Equal(PushDeviceOutcome.Rejected, result.Outcome);
    }

    [Fact]
    public async Task FcmSender_429_RetriesWithRetryAfter()
    {
        FakeHandler handler = new(_ =>
        {
            HttpResponseMessage response = FakeHandler.Json(HttpStatusCode.TooManyRequests, "{}");
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromMinutes(2));
            return response;
        });
        using HttpClient http = new(handler);
        FcmSender sender = new(http, new StaticTokenSource(), "nx-proj", TimeProvider.System);
        PushDeviceRecord device = Samples.Device(PushProvider.Fcm, PushPlatform.Android, "token");

        PushSendResult result = await sender.SendAsync(Message(device), device, CancellationToken.None);

        Assert.Equal(PushDeviceOutcome.Retry, result.Outcome);
        Assert.Equal(TimeSpan.FromMinutes(2), result.RetryAfter);
    }

    [Fact]
    public async Task ServiceAccountToken_IsCachedUntilFiveMinutesBeforeExpiry()
    {
        int exchanges = 0;
        FakeHandler handler = new(request =>
        {
            _ = Interlocked.Increment(ref exchanges);
            return FakeHandler.Json(HttpStatusCode.OK, "{\"access_token\":\"ya29.fake\",\"expires_in\":3600}");
        });
        using HttpClient http = new(handler);
        FakeTimeProvider time = new(DateTimeOffset.Parse("2026-01-01T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        GoogleServiceAccountKey key = GoogleServiceAccountKey.FromBase64(Samples.ServiceAccountBase64("https://oauth2.example.test/token"));
        using GoogleServiceAccountTokenSource source = new(http, key, time);

        Assert.Equal("ya29.fake", await source.GetTokenAsync(CancellationToken.None));
        time.Advance(TimeSpan.FromMinutes(54));
        Assert.Equal("ya29.fake", await source.GetTokenAsync(CancellationToken.None));
        Assert.Equal(1, exchanges);

        time.Advance(TimeSpan.FromMinutes(2));
        _ = await source.GetTokenAsync(CancellationToken.None);
        Assert.Equal(2, exchanges);

        CapturedRequest first = handler.Requests.First();
        Assert.Equal("https://oauth2.example.test/token", first.Uri.ToString());
        Assert.Contains("grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Ajwt-bearer", first.Body, StringComparison.Ordinal);
        string assertion = Uri.UnescapeDataString(first.Body.Split("assertion=")[1]);
        Assert.Equal(3, assertion.Split('.').Length);
    }

    [Fact]
    public async Task ApnsSender_UsesSandboxHost_WhenConfigured_AndSetsTopic()
    {
        FakeHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using HttpClient http = new(handler);
        using ApnsTokenSource jwt = new(Samples.ApnsKeyBase64(), "KEYID12345", "TEAMID1234");
        ApnsSender sender = new(http, jwt, "com.example.nx", useSandbox: true, TimeProvider.System);
        PushDeviceRecord device = Samples.Device(PushProvider.Apns, PushPlatform.MacOs, "aabbccddeeff00112233445566778899");

        PushSendResult result = await sender.SendAsync(Message(device), device, CancellationToken.None);

        Assert.Equal(PushDeviceOutcome.Accepted, result.Outcome);
        CapturedRequest request = handler.Requests.Single();
        Assert.Equal("api.sandbox.push.apple.com", request.Uri.Host);
        Assert.Equal("/3/device/aabbccddeeff00112233445566778899", request.Uri.AbsolutePath);
        Assert.Equal("com.example.nx", request.Headers["apns-topic"]);
        Assert.Equal("alert", request.Headers["apns-push-type"]);
        Assert.Equal("10", request.Headers["apns-priority"]);
        Assert.StartsWith("bearer ", request.Headers["Authorization"], StringComparison.Ordinal);

        using JsonDocument doc = JsonDocument.Parse(request.Body);
        Assert.Equal(
            s_apnsKeys,
            doc.RootElement.EnumerateObject().Select(static p => p.Name).ToArray());
    }

    [Fact]
    public async Task ApnsSender_UsesProductionHost_ByDefault()
    {
        FakeHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using HttpClient http = new(handler);
        using ApnsTokenSource jwt = new(Samples.ApnsKeyBase64(), "KEYID12345", "TEAMID1234");
        ApnsSender sender = new(http, jwt, "com.example.nx", useSandbox: false, TimeProvider.System);
        PushDeviceRecord device = Samples.Device(PushProvider.Apns, PushPlatform.MacOs, "aabbccddeeff00112233445566778899");

        _ = await sender.SendAsync(Message(device), device, CancellationToken.None);

        Assert.Equal("api.push.apple.com", handler.Requests.Single().Uri.Host);
    }

    [Fact]
    public async Task ApnsSender_410_InvalidatesDevice()
    {
        FakeHandler handler = new(_ => FakeHandler.Json(HttpStatusCode.Gone, "{\"reason\":\"Unregistered\"}"));
        using HttpClient http = new(handler);
        using ApnsTokenSource jwt = new(Samples.ApnsKeyBase64(), "KEYID12345", "TEAMID1234");
        ApnsSender sender = new(http, jwt, "com.example.nx", useSandbox: false, TimeProvider.System);
        PushDeviceRecord device = Samples.Device(PushProvider.Apns, PushPlatform.MacOs, "aabbccddeeff00112233445566778899");

        PushSendResult result = await sender.SendAsync(Message(device), device, CancellationToken.None);
        Assert.Equal(PushDeviceOutcome.InvalidToken, result.Outcome);

        FakePushStore store = new();
        await new PushDispatcherHarness(store, sender).DispatchAsync(Samples.Entry(), device);
        Assert.Equal([device.Id], store.Invalidated);
    }

    [Fact]
    public async Task ApnsSender_BadDeviceToken400_InvalidatesDevice()
    {
        FakeHandler handler = new(_ => FakeHandler.Json(HttpStatusCode.BadRequest, "{\"reason\":\"BadDeviceToken\"}"));
        using HttpClient http = new(handler);
        using ApnsTokenSource jwt = new(Samples.ApnsKeyBase64(), "KEYID12345", "TEAMID1234");
        ApnsSender sender = new(http, jwt, "com.example.nx", useSandbox: false, TimeProvider.System);
        PushDeviceRecord device = Samples.Device(PushProvider.Apns, PushPlatform.MacOs, "aabbccddeeff00112233445566778899");

        PushSendResult result = await sender.SendAsync(Message(device), device, CancellationToken.None);

        Assert.Equal(PushDeviceOutcome.InvalidToken, result.Outcome);
    }

    [Fact]
    public async Task FcmSender_Android_SetsOneHourTtl()
    {
        FakeHandler handler = new(_ => FakeHandler.Json(HttpStatusCode.OK, "{}"));
        using HttpClient http = new(handler);
        FcmSender sender = new(http, new StaticTokenSource(), "nx-proj", TimeProvider.System);
        PushDeviceRecord device = Samples.Device(PushProvider.Fcm, PushPlatform.Android, "token");

        _ = await sender.SendAsync(Message(device), device, CancellationToken.None);

        using JsonDocument doc = JsonDocument.Parse(handler.Requests.Single().Body);
        Assert.Equal("3600s", doc.RootElement.GetProperty("message").GetProperty("android").GetProperty("ttl").GetString());
    }

    [Fact]
    public async Task FcmSender_Ios_ExpiresOneHourAfterTheSend()
    {
        FakeHandler handler = new(_ => FakeHandler.Json(HttpStatusCode.OK, "{}"));
        using HttpClient http = new(handler);
        FakeTimeProvider time = new(DateTimeOffset.FromUnixTimeSeconds(1_800_000_000));
        FcmSender sender = new(http, new StaticTokenSource(), "nx-proj", time);
        PushDeviceRecord device = Samples.Device(PushProvider.Fcm, PushPlatform.Ios, "ios-token");

        _ = await sender.SendAsync(Message(device), device, CancellationToken.None);
        time.Advance(TimeSpan.FromMinutes(10));
        _ = await sender.SendAsync(Message(device), device, CancellationToken.None);

        string[] expirations =
        [
            .. handler.Requests.Select(static request =>
            {
                using JsonDocument doc = JsonDocument.Parse(request.Body);
                return doc.RootElement.GetProperty("message").GetProperty("apns").GetProperty("headers").GetProperty("apns-expiration").GetString()!;
            }),
        ];
        Assert.Equal(["1800003600", "1800004200"], expirations);
    }

    [Fact]
    public async Task ApnsSender_ExpiresOneHourAfterTheSend()
    {
        FakeHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using HttpClient http = new(handler);
        using ApnsTokenSource jwt = new(Samples.ApnsKeyBase64(), "KEYID12345", "TEAMID1234");
        FakeTimeProvider time = new(DateTimeOffset.FromUnixTimeSeconds(1_800_000_000));
        ApnsSender sender = new(http, jwt, "com.example.nx", useSandbox: false, time);
        PushDeviceRecord device = Samples.Device(PushProvider.Apns, PushPlatform.MacOs, "aabbccddeeff00112233445566778899");

        _ = await sender.SendAsync(Message(device), device, CancellationToken.None);
        time.Advance(TimeSpan.FromMinutes(10));
        _ = await sender.SendAsync(Message(device), device, CancellationToken.None);

        string[] expirations = [.. handler.Requests.Select(static request => request.Headers["apns-expiration"])];
        Assert.Equal(["1800003600", "1800004200"], expirations);
    }

    [Fact]
    public async Task WnsSender_SetsOneHourTtl()
    {
        FakeHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using HttpClient http = new(handler);
        WnsSender sender = new(http, new StaticTokenSource());
        PushDeviceRecord device = Samples.Device(PushProvider.Wns, PushPlatform.Windows, "https://db5.notify.windows.com/?token=abc");

        _ = await sender.SendAsync(Message(device), device, CancellationToken.None);

        Assert.Equal("3600", handler.Requests.Single().Headers["X-WNS-TTL"]);
    }

    [Theory]
    [InlineData("https://evil.example.com/notify")]
    [InlineData("http://db3.notify.windows.com/?token=x")]
    [InlineData("https://notify.windows.com.evil.example.com/x")]
    [InlineData("https://127.0.0.1/x")]
    [InlineData("https://user@db3.notify.windows.com/x")]
    public async Task WnsSender_RejectsNonWindowsChannelHost(string channel)
    {
        FakeHandler handler = new(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using HttpClient http = new(handler);
        WnsSender sender = new(http, new StaticTokenSource());
        PushDeviceRecord device = Samples.Device(PushProvider.Wns, PushPlatform.Windows, channel);

        PushSendResult result = await sender.SendAsync(Message(device), device, CancellationToken.None);

        Assert.Equal(PushDeviceOutcome.InvalidToken, result.Outcome);
        Assert.Empty(handler.Requests);
        Assert.False(WnsChannelUri.IsValid(channel));
    }

    [Fact]
    public async Task WnsSender_SendsToastToValidChannel_AndInvalidatesOn410()
    {
        int call = 0;
        FakeHandler handler = new(_ => ++call == 1 ? new HttpResponseMessage(HttpStatusCode.OK) : new HttpResponseMessage(HttpStatusCode.Gone));
        using HttpClient http = new(handler);
        WnsSender sender = new(http, new StaticTokenSource());
        PushDeviceRecord device = Samples.Device(PushProvider.Wns, PushPlatform.Windows, "https://db5.notify.windows.com/?token=abc");

        PushSendResult first = await sender.SendAsync(Message(device), device, CancellationToken.None);
        PushSendResult second = await sender.SendAsync(Message(device), device, CancellationToken.None);

        Assert.Equal(PushDeviceOutcome.Accepted, first.Outcome);
        Assert.Equal(PushDeviceOutcome.InvalidToken, second.Outcome);
        CapturedRequest request = handler.Requests.First();
        Assert.Equal("wns/toast", request.Headers["X-WNS-Type"]);
        Assert.Equal("Bearer test-bearer", request.Headers["Authorization"]);
        Assert.Contains("<text>Nx</text><text>Bạn có tin nhắn mới</text>", request.Body, StringComparison.Ordinal);
        Assert.Contains("launch=\"v=1&amp;kind=chat&amp;organization=", request.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WnsTokenSource_UsesClientCredentials_AndCaches()
    {
        int exchanges = 0;
        FakeHandler handler = new(request =>
        {
            _ = Interlocked.Increment(ref exchanges);
            return FakeHandler.Json(HttpStatusCode.OK, "{\"access_token\":\"wns-token\",\"expires_in\":86400}");
        });
        using HttpClient http = new(handler);
        FakeTimeProvider time = new(DateTimeOffset.UnixEpoch);
        using WnsTokenSource source = new(http, "ms-app://s-1-15-2-test", "secret", time);

        Assert.Equal("wns-token", await source.GetTokenAsync(CancellationToken.None));
        Assert.Equal("wns-token", await source.GetTokenAsync(CancellationToken.None));

        Assert.Equal(1, exchanges);
        CapturedRequest request = handler.Requests.Single();
        Assert.Equal("login.live.com", request.Uri.Host);
        Assert.Contains("scope=notify.windows.com", request.Body, StringComparison.Ordinal);
        Assert.Contains("grant_type=client_credentials", request.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void PayloadBuilder_EmitsOnlyAllowedKeys_ForEveryReasonAndLocale()
    {
        foreach (NotificationReason reason in Enum.GetValues<NotificationReason>())
        {
            foreach (string locale in s_locales)
            {
                NotificationOutboxEntry entry = Samples.Entry(reason);
                PushMessage message = PushPayloadBuilder.Build(entry, locale);

                // Each kind carries exactly its own ids: a room and sequence, a customer conversation, or neither.
                string kind = reason == NotificationReason.Announcement ? "announcement"
                    : reason is NotificationReason.CustomerMessage or NotificationReason.ConversationAssigned or NotificationReason.FollowUpDue ? "conversation"
                    : "chat";
                string[] ids = kind == "chat" ? ["room", "seq"] : kind == "conversation" ? ["conversation"] : [];
                string[] keys = [.. PushPayloadBuilder.AllowedKeys.Where(k => k is not ("room" or "seq" or "conversation" or "contact") || ids.Contains(k))];
                Assert.Equal(keys, message.Data.Select(static p => p.Key).ToArray());
                Assert.Equal("Nx", message.Title);
                Assert.False(string.IsNullOrWhiteSpace(message.Body));

                Dictionary<string, string> data = message.Data.ToDictionary(static p => p.Key, static p => p.Value);
                Assert.Equal("1", data["v"]);
                Assert.Equal(kind, data["kind"]);
                Assert.Equal(entry.OrganizationId.Value.ToString("D"), data["organization"]);
                if (kind == "chat")
                {
                    Assert.Equal(entry.RoomId.Value.ToString("D"), data["room"]);
                    Assert.Equal("42", data["seq"]);
                }

                if (kind == "conversation")
                {
                    Assert.Equal(entry.ConversationId.ToString("D"), data["conversation"]);
                }

                Assert.Equal(((int)reason).ToString(System.Globalization.CultureInfo.InvariantCulture), data["reason"]);
            }
        }
    }
}
