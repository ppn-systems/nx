// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Infrastructure.Omnichannel;
using Nx.Sidecar.Messenger;
using Xunit;

namespace Nx.Sidecar.Tests;

/// <summary>Which echoes of the Page's own messages are staged (no database).</summary>
public sealed class MessengerWebhookEchoTests
{
    private const string Customer =
        "{\"sender\":{\"id\":\"PSID-2\"},\"recipient\":{\"id\":\"PAGE-1\"},\"timestamp\":1700000000001,\"message\":{\"mid\":\"mid.customer\",\"text\":\"hi\"}}";

    private readonly MessengerWebhookAttachmentSplitTests.RecordingStore _store = new();
    private readonly MessengerWebhookAttachmentSplitTests.ListLogger _logger = new();

    [Theory]
    [InlineData("26390203743090")]
    [InlineData("263902037430900")]
    [InlineData("\"26390203743090\"")]
    [InlineData("\"263902037430900\"")]
    public async Task PageInboxEcho_IsStagedAsAnAccountMessageInTheRecipientsThread(string appId)
    {
        MessengerWebhookResult result = await this.ProcessAsync(Echo(",\"app_id\":" + appId + ",\"reply_to\":{\"mid\":\"mid.quoted\"}", customer: false)).ConfigureAwait(true);

        Assert.Equal(new MessengerWebhookResult(1, 0, 0, 0, false), result);
        (string key, string json) = Assert.Single(_store.Rows);
        Assert.Equal("mid.echo", key);
        InboundEventPayload payload = Parse(json);
        Assert.Equal("PSID-1", payload.ThreadId);
        Assert.True(payload.IsSelf);
        Assert.Equal("chào bạn", payload.Text);
        Assert.Equal("mid.quoted", payload.QuotedMessageId);
    }

    [Fact]
    public async Task PageInboxEchoWithTwoAttachments_StagesTwoEvents_KeyedLikeACustomerMessage()
    {
        _ = await this.ProcessAsync(Echo(
            ",\"app_id\":26390203743090,\"attachments\":[{\"type\":\"image\",\"payload\":{\"url\":\"https://cdn.test/a\"}},{\"type\":\"file\",\"payload\":{\"url\":\"https://cdn.test/b\"}}]", customer: false)).ConfigureAwait(true);

        Assert.Equal(["mid.echo", "mid.echo #2"], _store.Rows.Select(static r => r.Key));
        InboundEventPayload[] payloads = [.. _store.Rows.Select(static r => Parse(r.Json))];
        Assert.All(payloads, static p => Assert.True(p.IsSelf));
        Assert.All(payloads, static p => Assert.Equal("PSID-1", p.ThreadId));
        Assert.Equal(["[chat.photo]", "[share.file]"], payloads.Select(static p => p.Placeholder));
        Assert.Equal(["chào bạn", null], payloads.Select(static p => p.Text));
    }

    [Theory]
    [InlineData(",\"app_id\":1234567890,\"metadata\":\"nx:abc\"")]
    [InlineData(",\"app_id\":1234567890")]
    [InlineData("")]
    [InlineData(",\"app_id\":{\"id\":26390203743090}")]
    [InlineData(",\"app_id\":\"1234567890\"")]
    [InlineData(",\"app_id\":\"\"")]
    [InlineData(",\"app_id\":\" 26390203743090\"")]
    [InlineData(",\"app_id\":\"+26390203743090\"")]
    [InlineData(",\"app_id\":\"99999999999999999999\"")]
    public async Task AnotherEcho_StagesNothing_AndTheCustomerMessageBesideItIsStaged(string extra)
    {
        MessengerWebhookResult result = await this.ProcessAsync(Echo(extra)).ConfigureAwait(true);

        Assert.Equal(new MessengerWebhookResult(1, 0, 1, 0, false), result);
        Assert.Equal("mid.customer", Assert.Single(_store.Rows).Key);
    }

    [Fact]
    public async Task PageInboxEchoWithoutRecipient_StagesNothing_AndTheCustomerMessageBesideItIsStaged()
    {
        MessengerWebhookResult result = await this.ProcessAsync(Echo(",\"app_id\":26390203743090", recipient: false)).ConfigureAwait(true);

        Assert.Equal(new MessengerWebhookResult(1, 0, 1, 0, false), result);
        Assert.Equal("mid.customer", Assert.Single(_store.Rows).Key);
    }

    [Fact]
    public async Task SameEchoTwice_StagesOneRow()
    {
        byte[] body = Echo(",\"app_id\":26390203743090");

        _ = await this.ProcessAsync(body).ConfigureAwait(true);
        MessengerWebhookResult second = await this.ProcessAsync(body).ConfigureAwait(true);

        Assert.Equal(new MessengerWebhookResult(0, 2, 0, 0, false), second);
        Assert.Equal(["mid.echo", "mid.customer"], _store.Rows.Select(static r => r.Key));
    }

    private static InboundEventPayload Parse(string json)
        => JsonSerializer.Deserialize(json, OmnichannelPayloadJsonContext.Default.InboundEventPayload)!;

    // An echo (from the Page to PSID-1), by default followed by a customer message of another person in the same body.
    private static byte[] Echo(string extra, bool recipient = true, bool customer = true)
    {
        string to = recipient ? ",\"recipient\":{\"id\":\"PSID-1\"}" : string.Empty;
        return Encoding.UTF8.GetBytes(
            "{\"object\":\"page\",\"entry\":[{\"id\":\"PAGE-1\",\"messaging\":[{\"sender\":{\"id\":\"PAGE-1\"}" + to + ",\"timestamp\":1700000000000,"
            + "\"message\":{\"is_echo\":true,\"mid\":\"mid.echo\",\"text\":\"chào bạn\"" + extra + "}}" + (customer ? "," + Customer : string.Empty) + "]}]}");
    }

    private Task<MessengerWebhookResult> ProcessAsync(byte[] body)
        => new MessengerWebhookProcessor(new MessengerWebhookAttachmentSplitTests.OnePage(), _store, _logger).ProcessAsync(body, CancellationToken.None);
}
