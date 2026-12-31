// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Infrastructure.Omnichannel;
using Nx.Sidecar.Messenger;
using Xunit;

namespace Nx.Sidecar.Tests;

/// <summary>One staged event per attachment of a Messenger message (no database).</summary>
public sealed class MessengerWebhookAttachmentSplitTests
{
    private readonly RecordingStore _store = new();
    private readonly ListLogger _logger = new();

    [Fact]
    public async Task ThreePhotosWithText_StageThreeEvents_TextAndQuoteOnTheFirstOnly()
    {
        MessengerWebhookResult result = await this.ProcessAsync(Body("xin chào", "mid.quoted", Photo("a"), Photo("b"), Photo("c"))).ConfigureAwait(true);

        Assert.Equal(new MessengerWebhookResult(3, 0, 0, 0, false), result);
        Assert.Equal(["mid.1", "mid.1 #2", "mid.1 #3"], _store.Rows.Select(static r => r.Key));
        InboundEventPayload[] payloads = [.. _store.Rows.Select(static r => Parse(r.Json))];
        Assert.Equal(_store.Rows.Select(static r => r.Key), payloads.Select(static p => p.MessageId));
        Assert.Equal(["xin chào", null, null], payloads.Select(static p => p.Text));
        Assert.Equal(["mid.quoted", "", ""], payloads.Select(static p => p.QuotedMessageId));
        Assert.All(payloads, static p => Assert.Equal(1700000000000L, p.TimestampMs));
        Assert.All(payloads, static p => Assert.Equal("[chat.photo]", p.Placeholder));
        Assert.Equal(["https://cdn.test/a", "https://cdn.test/b", "https://cdn.test/c"], payloads.Select(static p => Assert.Single(p.Attachments!).SourceUrl));
    }

    [Fact]
    public async Task SameRequestTwice_StagesNothingNew()
    {
        byte[] body = Body("hi", null, Photo("a"), Photo("b"), Photo("c"));

        _ = await this.ProcessAsync(body).ConfigureAwait(true);
        MessengerWebhookResult second = await this.ProcessAsync(body).ConfigureAwait(true);

        Assert.Equal(new MessengerWebhookResult(0, 3, 0, 0, false), second);
        Assert.Equal(["mid.1", "mid.1 #2", "mid.1 #3"], _store.Rows.Select(static r => r.Key));
    }

    [Fact]
    public async Task FailureAfterTheSecondInsert_ThenFullRetry_CompletesTheRestWithoutDuplicates()
    {
        byte[] body = Body("hi", null, Photo("a"), Photo("b"), Photo("c"));
        _store.FailOnceAfter = 2;

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => this.ProcessAsync(body)).ConfigureAwait(true);
        Assert.Equal(["mid.1", "mid.1 #2"], _store.Rows.Select(static r => r.Key));
        MessengerWebhookResult retry = await this.ProcessAsync(body).ConfigureAwait(true);

        Assert.Equal(new MessengerWebhookResult(1, 2, 0, 0, false), retry);
        Assert.Equal(["mid.1", "mid.1 #2", "mid.1 #3"], _store.Rows.Select(static r => r.Key));
    }

    // A type Meta adds later is unsupported: its own word is never stored as what is missing.
    [Theory]
    [InlineData("image", "[chat.photo]")]
    [InlineData("video", "[chat.video.msg]")]
    [InlineData("audio", "[chat.voice]")]
    [InlineData("file", "[share.file]")]
    [InlineData("sticker", "[sticker]")]
    [InlineData("fallback", "[link]")]
    [InlineData("template", "[unsupported]")]
    [InlineData("ig_reel", "[unsupported]")]
    [InlineData("added_later", "[unsupported]")]
    [InlineData("", "[unsupported]")]
    public async Task AnAttachmentType_IsStagedAsAWordOfTheClosedSet(string type, string placeholder)
    {
        _ = await this.ProcessAsync(Body("hi", null, "{\"type\":\"" + type + "\",\"payload\":{\"url\":\"https://cdn.test/a\"}}")).ConfigureAwait(true);

        Assert.Equal(placeholder, Parse(Assert.Single(_store.Rows).Json).Placeholder);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{\"type\":\"template\",\"payload\":{}}")]
    public async Task AMessageWithNothingToFetch_IsStagedAsUnsupported(string attachment)
    {
        _ = await this.ProcessAsync(Body("", null, attachment)).ConfigureAwait(true);

        Assert.Equal("[unsupported]", Parse(Assert.Single(_store.Rows).Json).Placeholder);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public async Task AttachmentWithoutAddress_KeepsItsPosition(int missing)
    {
        List<string> attachments = [Photo("a"), Photo("b"), Photo("c")];
        attachments[missing] = "{\"type\":\"image\",\"payload\":{}}";

        _ = await this.ProcessAsync(Body("hi", null, [.. attachments])).ConfigureAwait(true);

        Assert.Equal(["mid.1", "mid.1 #3"], _store.Rows.Select(static r => r.Key));
        Assert.Equal("hi", Parse(_store.Rows[0].Json).Text);
        Assert.Null(Parse(_store.Rows[1].Json).Text);
    }

    // The literals are what the webhook staged before attachments were split: these two shapes must not move.
    [Fact]
    public async Task OneAttachment_IsStagedByteForByteAsBefore()
    {
        _ = await this.ProcessAsync(Body("hi", "mid.q", Photo("a"))).ConfigureAwait(true);

        (string key, string json) = Assert.Single(_store.Rows);
        Assert.Equal("mid.1", key);
        Assert.Equal(
            "{\"v\":4,\"threadId\":\"PSID-1\",\"messageId\":\"mid.1\",\"clientMessageId\":\"\",\"quotedMessageId\":\"mid.q\",\"contactName\":\"\","
            + "\"timestampMs\":1700000000000,\"text\":\"hi\",\"placeholder\":\"[chat.photo]\",\"attachments\":[{\"type\":\"image\",\"fileName\":\"\","
            + "\"contentType\":\"\",\"sourceUrl\":\"https://cdn.test/a\"}],\"senderId\":\"\",\"senderName\":\"\"}",
            json);
    }

    [Fact]
    public async Task MoreAttachmentsThanTheLimit_StagesTheLimit_AndCountsTheRestWithoutContent()
    {
        string[] photos = [.. Enumerable.Range(1, MessengerWebhookProcessor.MaxEventsPerMessage + 4).Select(static i => Photo("p" + i.ToString(CultureInfo.InvariantCulture)))];

        MessengerWebhookResult result = await this.ProcessAsync(Body("SENTINEL-TEXT", null, photos)).ConfigureAwait(true);

        Assert.Equal(MessengerWebhookProcessor.MaxEventsPerMessage, result.Staged);
        Assert.Equal("mid.1 #30", _store.Rows[^1].Key);
        string line = Assert.Single(_logger.Lines);
        Assert.Contains("Count=4", line, StringComparison.Ordinal);
        Assert.DoesNotContain("SENTINEL", line, StringComparison.Ordinal);
        Assert.DoesNotContain("PSID", line, StringComparison.Ordinal);
        Assert.DoesNotContain("mid.", line, StringComparison.Ordinal);
        Assert.DoesNotContain("cdn.test", line, StringComparison.Ordinal);
    }

    private static InboundEventPayload Parse(string json)
        => JsonSerializer.Deserialize(json, OmnichannelPayloadJsonContext.Default.InboundEventPayload)!;

    private static string Photo(string name)
        => "{\"type\":\"image\",\"payload\":{\"url\":\"https://cdn.test/" + name + "\"}}";

    private static byte[] Body(string text, string? quoted, params string[] attachments)
    {
        string reply = quoted is null ? string.Empty : ",\"reply_to\":{\"mid\":\"" + quoted + "\"}";
        return Encoding.UTF8.GetBytes(
            "{\"object\":\"page\",\"entry\":[{\"id\":\"PAGE-1\",\"messaging\":[{\"sender\":{\"id\":\"PSID-1\"},\"timestamp\":1700000000000,"
            + "\"message\":{\"mid\":\"mid.1\",\"text\":\"" + text + "\"" + reply + ",\"attachments\":[" + string.Join(',', attachments) + "]}}]}]}");
    }

    private Task<MessengerWebhookResult> ProcessAsync(byte[] body)
        => new MessengerWebhookProcessor(new OnePage(), _store, _logger).ProcessAsync(body, CancellationToken.None);

    internal sealed class OnePage : IExternalChannelAccountResolver
    {
        private readonly (OrganizationId, Guid) _account = (OrganizationId.NewVersion7(), Guid.CreateVersion7());

        public Task<(OrganizationId OrganizationId, Guid ChannelAccountId)?> FindAsync(ChannelKind kind, string externalAccountUid, CancellationToken ct = default)
            => Task.FromResult<(OrganizationId OrganizationId, Guid ChannelAccountId)?>(_account);
    }

    internal sealed class ListLogger : ILogger<MessengerWebhookProcessor>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Lines.Add(formatter(state, exception));
    }

    // Idempotent on the event key, like the real store; only staging is used by the webhook.
    internal sealed class RecordingStore : IInboundEventStore
    {
        public List<(string Key, string Json)> Rows { get; } = [];

        public int? FailOnceAfter { get; set; }

        public Task<bool> TryEnqueueInboundEventAsync(OrganizationId organizationId, Guid channelAccountId, string providerEventKey, string payloadJson, CancellationToken ct = default)
        {
            if (this.Rows.Any(r => r.Key == providerEventKey))
            {
                return Task.FromResult(false);
            }

            if (this.Rows.Count == this.FailOnceAfter)
            {
                this.FailOnceAfter = null;
                throw new InvalidOperationException("database down");
            }

            this.Rows.Add((providerEventKey, payloadJson));
            return Task.FromResult(true);
        }

        public Task<bool> InboundEventExistsAsync(OrganizationId organizationId, Guid channelAccountId, string providerEventKey, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<InboundEventRecord>> ClaimInboundEventsAsync(OrganizationId organizationId, int limit, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task MarkInboundEventProcessedAsync(OrganizationId organizationId, Guid eventId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task ReleaseInboundEventAsync(OrganizationId organizationId, Guid eventId, string errorCode, TimeSpan retryDelay, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task DeadLetterInboundEventAsync(OrganizationId organizationId, Guid eventId, string errorCode, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<int> CountDeadLetteredInboundEventsAsync(OrganizationId organizationId, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<int> RedactProcessedInboundPayloadsAsync(OrganizationId organizationId, DateTimeOffset processedBefore, int limit, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<int> RedactDeadLetteredInboundPayloadsAsync(OrganizationId organizationId, DateTimeOffset deadLetteredBefore, int limit, CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
