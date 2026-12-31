// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

#pragma warning disable CA2000 // Test doubles hand ownership of handlers and responses to the code under test.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Messenger.Inbound;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Satellites.Http;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Nx.Infrastructure.Omnichannel;
using Nx.Satellites.Media;
using Nx.Satellites.TestDoubles;
using Xunit;

namespace Nx.Connector.Messenger.Tests.Media;

public sealed class MessengerInboundMediaProcessorTests
{
    private const string Url = "https://scontent.xx.fbcdn.net/v/secret-path/a.jpg?sig=SECRET-SIG";
    private const string Url2 = "https://cdn.fbsbx.com/second.mp4?sig=SECRET-2";

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly IInboundEventStore _events = Substitute.For<IInboundEventStore>();
    private readonly IInboundMediaStore _mediaEvents = Substitute.For<IInboundMediaStore>();
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IMediaObjectStore _media = Substitute.For<IMediaObjectStore>();
    private readonly FakeBlobStore _blobs = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
    private readonly List<(Guid Id, string Json, string? Error)> _completed = [];

    public MessengerInboundMediaProcessorTests()
    {
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account));
        _ = _mediaEvents.CompleteMediaAsync(_organization, Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _completed.Add((call.ArgAt<Guid>(1), call.ArgAt<string>(2), call.ArgAt<string?>(3)));
                return true;
            });
    }

    private static string Payload(params InboundEventAttachment[] attachments)
        => JsonSerializer.Serialize(
            new InboundEventPayload(InboundEventPayload.CurrentVersion, TestData.Psid, "mid-1", TimestampMs: 1_800_000_000_000, Placeholder: "[image]", Attachments: attachments),
            OmnichannelPayloadJsonContext.Default.InboundEventPayload);

    private InboundEventRecord Event(string json, int attempts = 1)
        => new()
        {
            OrganizationId = _organization,
            Id = Guid.CreateVersion7(),
            ChannelAccountId = _account,
            ProviderEventKey = "msg:mid-1",
            PayloadJson = json,
            Attempts = attempts,
            ChannelKind = ChannelKind.FacebookPage,
        };

    private void Stage(params InboundEventRecord[] events)
        => _ = _mediaEvents.ClaimMediaEventsAsync(_organization, _account, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([.. events], (IReadOnlyList<InboundEventRecord>)[]);

    private MessengerInboundMediaProcessor Processor(ScriptedHandler handler, bool configured = true, int concurrency = 2, CapturingLogger? logger = null)
    {
        MediaRehoster? rehoster = configured
            ? new MediaRehoster(
                new GuardedMediaDownloader(["fbcdn.net", "fbsbx.com"], 1024 * 1024, TimeSpan.FromSeconds(5), MediaSniffer.SniffContentType, handler, (_, _) => Task.FromResult(new[] { IPAddress.Parse("8.8.8.8") })),
                _blobs,
                _media,
                _time,
                NullLogger.Instance)
            : null;
        return new MessengerInboundMediaProcessor(_events, _mediaEvents, _accounts, rehoster, new SemaphoreSlim(concurrency), (Microsoft.Extensions.Logging.ILogger?)logger ?? NullLogger.Instance);
    }

    private static InboundEventPayload Parse(string json)
        => JsonSerializer.Deserialize(json, OmnichannelPayloadJsonContext.Default.InboundEventPayload)!;

    [Fact]
    public async Task Success_RewritesPayload_WithoutUrl_AndAttachesFirstOnly()
    {
        InboundEventRecord inbound = this.Event(Payload(new InboundEventAttachment("image", SourceUrl: Url), new InboundEventAttachment("video", SourceUrl: Url2)));
        this.Stage(inbound);
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Ok(MediaBytes.Jpeg));

        await this.Processor(handler).ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        (Guid id, string json, string? error) = Assert.Single(_completed);
        Assert.Equal(inbound.Id, id);
        Assert.Null(error);
        Assert.DoesNotContain("http", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sourceUrl", json, StringComparison.Ordinal);
        InboundEventPayload payload = Parse(json);
        Assert.Equal(InboundEventPayload.CurrentVersion, payload.V);
        Assert.Equal(TestData.Psid, payload.ThreadId);
        Assert.Equal("mid-1", payload.MessageId);
        Assert.NotEqual(Guid.Empty, payload.Attachments![0].ObjectId);
        Assert.Equal("image/jpeg", payload.Attachments![0].ContentType);
        Assert.Equal("image.jpg", payload.Attachments![0].FileName);
        Assert.Equal(MediaBytes.Jpeg.Length, payload.Attachments![0].SizeBytes);
        Assert.Equal("video", payload.Attachments![1].Type);
        Assert.Equal(Guid.Empty, payload.Attachments![1].ObjectId);
        Assert.Equal(new[] { Url }, handler.Requested);
        await _media.Received(1).InsertOmniMediaObjectAsync(_organization, Arg.Any<StorageObjectRecord>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Transient_ReleasesWithBackoff_ThenDeadLettersAttachmentAtMaxAttempts()
    {
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Status(HttpStatusCode.ServiceUnavailable));
        MessengerInboundMediaProcessor processor = this.Processor(handler);
        int[] seconds = [15, 30, 60, 120];

        for (int attempt = 1; attempt <= 4; attempt++)
        {
            this.Stage(this.Event(Payload(new InboundEventAttachment("image", SourceUrl: Url)), attempts: attempt));
            await processor.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

            _ = await _mediaEvents.Received(1).ReleaseMediaAsync(
                _organization,
                Arg.Any<Guid>(),
                "media_transient:HttpStatus",
                TimeSpan.FromSeconds(seconds[attempt - 1]),
                Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _mediaEvents.ClearReceivedCalls();
        }

        Assert.Empty(_completed);

        this.Stage(this.Event(Payload(new InboundEventAttachment("image", SourceUrl: Url)), attempts: 5));
        await processor.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        (_, string json, string? error) = Assert.Single(_completed);
        Assert.Equal("media_dead_letter:HttpStatus", error);
        InboundEventPayload payload = Parse(json);
        Assert.Equal(InboundEventPayload.CurrentVersion, payload.V);
        Assert.All(payload.Attachments!, static a => Assert.Equal(Guid.Empty, a.ObjectId));
        Assert.DoesNotContain("http", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sourceUrl", json, StringComparison.Ordinal);
        _ = await _mediaEvents.DidNotReceiveWithAnyArgs().ReleaseMediaAsync(default, default, default!, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Transport_AtMaxAttempts_RecordsTransportCode()
    {
        ScriptedHandler handler = new();
        using HangingHandler hang = new();
        MediaRehoster rehoster = new(
            new GuardedMediaDownloader(["fbcdn.net"], 1024, TimeSpan.FromMilliseconds(50), MediaSniffer.SniffContentType, hang, (_, _) => Task.FromResult(new[] { IPAddress.Parse("8.8.8.8") })),
            _blobs,
            _media,
            _time,
            NullLogger.Instance);
        MessengerInboundMediaProcessor processor = new(_events, _mediaEvents, _accounts, rehoster, new SemaphoreSlim(1), NullLogger.Instance);
        this.Stage(this.Event(Payload(new InboundEventAttachment("image", SourceUrl: Url)), attempts: 5));

        await processor.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        Assert.Equal("media_dead_letter:Timeout", Assert.Single(_completed).Error);
        Assert.Empty(handler.Requested);
    }

    [Fact]
    public async Task Permanent_CompletesPlaceholderPayload_WithoutUrl_AndRecordsCode()
    {
        this.Stage(this.Event(Payload(new InboundEventAttachment("image", SourceUrl: Url))));
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Status(HttpStatusCode.NotFound));

        await this.Processor(handler).ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        (_, string json, string? error) = Assert.Single(_completed);
        Assert.Equal("media_dead_letter:HttpStatus", error);
        Assert.DoesNotContain("http", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sourceUrl", json, StringComparison.Ordinal);
        Assert.Equal("image", Parse(json).Attachments![0].Type);
        _ = await _mediaEvents.DidNotReceiveWithAnyArgs().ReleaseMediaAsync(default, default, default!, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task NotConfigured_CompletesImmediatelyWithoutUrl()
    {
        this.Stage(this.Event(Payload(new InboundEventAttachment("image", SourceUrl: Url))));
        ScriptedHandler handler = new();

        await this.Processor(handler, configured: false).ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        (_, string json, string? error) = Assert.Single(_completed);
        Assert.Equal("media_not_configured", error);
        Assert.DoesNotContain("http", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sourceUrl", json, StringComparison.Ordinal);
        Assert.Empty(handler.Requested);
    }

    [Fact]
    public async Task UnknownAttachmentType_IsNeverDownloaded()
    {
        this.Stage(this.Event(Payload(new InboundEventAttachment("location", SourceUrl: Url))));
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Ok(MediaBytes.Jpeg));

        await this.Processor(handler).ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        Assert.Empty(handler.Requested);
        Assert.Equal(Guid.Empty, Parse(Assert.Single(_completed).Json).Attachments![0].ObjectId);
    }

    [Fact]
    public async Task InvalidPayload_DeadLettersTheEvent()
    {
        InboundEventRecord inbound = this.Event("{not json");
        this.Stage(inbound);

        CapturingLogger logger = new();

        await this.Processor(new ScriptedHandler(), logger: logger).ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        string line = Assert.Single(logger.Lines);
        Assert.Contains(inbound.Id.ToString(), line, StringComparison.Ordinal);
        Assert.DoesNotContain("not json", line, StringComparison.Ordinal);
        await _events.Received(1).DeadLetterInboundEventAsync(_organization, inbound.Id, "invalid_payload", Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Empty(_completed);
    }

    [Fact]
    public async Task DisabledAccount_IsSkipped()
    {
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account, ChannelAccountState.Disabled));
        this.Stage(this.Event(Payload(new InboundEventAttachment("image", SourceUrl: Url))));

        await this.Processor(new ScriptedHandler()).ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = await _mediaEvents.DidNotReceiveWithAnyArgs().ClaimMediaEventsAsync(default, default, default, default).ConfigureAwait(true);
        Assert.Empty(_completed);
    }

    [Theory]
    [InlineData(ChannelAccountState.NeedsRelogin)]
    [InlineData(ChannelAccountState.Degraded)]
    [InlineData(ChannelAccountState.Connecting)]
    public async Task PausedAccounts_AreStillProcessed(ChannelAccountState state)
    {
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account, state));
        this.Stage(this.Event(Payload(new InboundEventAttachment("image", SourceUrl: Url))));
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Ok(MediaBytes.Jpeg));

        await this.Processor(handler).ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = Assert.Single(_completed);
    }

    [Fact]
    public async Task OrganizationScope_UsesTheEventsOrganizationForEveryStoreCall()
    {
        this.Stage(
            this.Event(Payload(new InboundEventAttachment("image", SourceUrl: Url))),
            this.Event("{not json"));
        ScriptedHandler handler = new ScriptedHandler().Route(Url, () => MediaBytes.Ok(MediaBytes.Jpeg));

        await this.Processor(handler).ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        foreach (NSubstitute.Core.ICall call in _events.ReceivedCalls().Concat(_mediaEvents.ReceivedCalls()))
        {
            if (call.GetArguments() is [OrganizationId organization, ..])
            {
                Assert.Equal(_organization, organization);
            }
        }

        foreach (NSubstitute.Core.ICall call in _media.ReceivedCalls())
        {
            Assert.Equal(_organization, Assert.IsType<OrganizationId>(call.GetArguments()[0]));
        }
    }
}
