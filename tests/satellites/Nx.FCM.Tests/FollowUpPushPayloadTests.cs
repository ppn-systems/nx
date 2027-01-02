// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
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

/// <summary>
/// A due follow-up is pushed with ids, the reason and a fixed sentence, on every provider: no customer name, phone or note
/// (PDP Law 91/2025).
/// </summary>
public sealed class FollowUpPushPayloadTests
{
    private const string Organization = "11111111-1111-1111-1111-111111111111";
    private const string Conversation = "55555555-5555-5555-5555-555555555555";

    [Theory]
    [InlineData("vi-VN", "Đã đến giờ chăm sóc khách hàng")]
    [InlineData("en-US", "A customer follow-up is due")]
    public void TheMessage_HoldsTheConversationIdAndTheReason(string locale, string body)
    {
        PushMessage message = PushPayloadBuilder.Build(Samples.Entry(NotificationReason.FollowUpDue), locale);

        Assert.Equal(("Nx", body), (message.Title, message.Body));
        Assert.Equal(["v", "kind", "organization", "conversation", "reason"], message.Data.Select(static p => p.Key));
        Assert.Equal(["1", "conversation", Organization, Conversation, "10"], message.Data.Select(static p => p.Value));
    }

    // A customer without a conversation is named by the contact id alone, with the same fixed text.
    [Theory]
    [InlineData("vi-VN", "Đã đến giờ chăm sóc khách hàng")]
    [InlineData("en-US", "A customer follow-up is due")]
    public void TheMessageAboutACustomerWithoutAConversation_HoldsTheContactIdAndTheReason(string locale, string body)
    {
        Guid contact = Guid.CreateVersion7();

        PushMessage message = PushPayloadBuilder.Build(
            Samples.Entry(NotificationReason.FollowUpDue) with { ConversationId = Guid.Empty, ContactId = contact }, locale);

        Assert.Equal(("Nx", body), (message.Title, message.Body));
        Assert.Equal(["v", "kind", "organization", "contact", "reason"], message.Data.Select(static p => p.Key));
        Assert.Equal(["1", "customer", Organization, contact.ToString("D"), "10"], message.Data.Select(static p => p.Value));
        Assert.All(message.Data, static p => Assert.Contains(p.Key, PushPayloadBuilder.AllowedKeys));
    }

    [Fact]
    public async Task Fcm_SendsNothingElse()
    {
        using JsonDocument doc = JsonDocument.Parse(await SendAsync(
            http => new FcmSender(http, new StaticTokenSource(), "nx-proj", TimeProvider.System),
            Samples.Device(PushProvider.Fcm, PushPlatform.Android, "token")));

        JsonElement message = doc.RootElement.GetProperty("message");
        Assert.Equal(["token", "notification", "data", "android"], message.EnumerateObject().Select(static p => p.Name));
        Assert.Equal(["v", "kind", "organization", "conversation", "reason"], message.GetProperty("data").EnumerateObject().Select(static p => p.Name));
        Assert.Equal(["title", "body"], message.GetProperty("notification").EnumerateObject().Select(static p => p.Name));
        Assert.Equal("Đã đến giờ chăm sóc khách hàng", message.GetProperty("notification").GetProperty("body").GetString());
    }

    [Fact]
    public async Task Apns_SendsNothingElse()
    {
        using ApnsTokenSource jwt = new(Samples.ApnsKeyBase64(), "KEYID12345", "TEAMID1234");

        using JsonDocument doc = JsonDocument.Parse(await SendAsync(
            http => new ApnsSender(http, jwt, "com.example.nx", useSandbox: false, TimeProvider.System),
            Samples.Device(PushProvider.Apns, PushPlatform.MacOs, "aabbccddeeff00112233445566778899")));

        Assert.Equal(["aps", "v", "kind", "organization", "conversation", "reason"], doc.RootElement.EnumerateObject().Select(static p => p.Name));
        JsonElement alert = doc.RootElement.GetProperty("aps").GetProperty("alert");
        Assert.Equal(["title", "body"], alert.EnumerateObject().Select(static p => p.Name));
        Assert.Equal("Đã đến giờ chăm sóc khách hàng", alert.GetProperty("body").GetString());
        Assert.Equal(Conversation, doc.RootElement.GetProperty("conversation").GetString());
    }

    [Fact]
    public async Task Wns_SendsNothingElse()
    {
        string body = await SendAsync(
            http => new WnsSender(http, new StaticTokenSource()),
            Samples.Device(PushProvider.Wns, PushPlatform.Windows, "https://db5.notify.windows.com/?token=abc"));

        Assert.Equal(
            $"<toast launch=\"v=1&amp;kind=conversation&amp;organization={Organization}&amp;conversation={Conversation}&amp;reason=10\"><visual><binding template=\"ToastGeneric\"><text>Nx</text><text>Đã đến giờ chăm sóc khách hàng</text></binding></visual></toast>",
            body);
    }

    private static async Task<string> SendAsync(Func<HttpClient, IPushSender> create, PushDeviceRecord device)
    {
        FakeHandler handler = new(static _ => FakeHandler.Json(HttpStatusCode.OK, "{}"));
        using HttpClient http = new(handler);

        PushSendResult result = await create(http).SendAsync(
            PushPayloadBuilder.Build(Samples.Entry(NotificationReason.FollowUpDue), device.Locale),
            device,
            CancellationToken.None).ConfigureAwait(false);

        Assert.Equal(PushDeviceOutcome.Accepted, result.Outcome);
        return handler.Requests.Single().Body;
    }
}
