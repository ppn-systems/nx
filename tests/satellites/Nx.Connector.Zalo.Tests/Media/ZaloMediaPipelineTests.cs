// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

#pragma warning disable CA2000 // Test doubles hand ownership of handlers and responses to the code under test.

using System;
using System.Net;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Zalo.Inbound;
using Nx.Connector.Zalo.Media;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Satellites.Http;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Nx.Infrastructure.Omnichannel;
using Nx.Satellites.Media;
using Nx.Satellites.TestDoubles;
using Xunit;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests.Media;

public sealed class ZaloMediaPipelineTests
{
    private const string PhotoUrl = "https://photo.zadn.vn/secret-token-path/a.jpg?token=SECRET-QUERY";

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly IInboundEventStore _inboundEvents = Substitute.For<IInboundEventStore>();
    private readonly IMediaObjectStore _media = Substitute.For<IMediaObjectStore>();
    private readonly IContactAvatarStore _avatars = Substitute.For<IContactAvatarStore>();
    private readonly FakeBlobStore _blobs = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));

    private static GuardedMediaDownloader Downloader(ScriptedHandler handler)
        => new(["zadn.vn"], 1024 * 1024, TimeSpan.FromSeconds(5), MediaSniffer.SniffContentType, handler, (_, _) => Task.FromResult(new[] { IPAddress.Parse("8.8.8.8") }));

    private ZaloMediaRehoster Rehoster(ScriptedHandler handler)
        => new(new MediaRehoster(Downloader(handler), _blobs, _media, _time, NullLogger.Instance));

    [Fact]
    public void ObjectKey_UsesTheServerFormat()
    {
        StorageObjectId id = StorageObjectId.NewVersion7();

        string key = StorageDomainPolicy.BuildObjectKey(_organization, StorageObjectPurpose.OmniMedia, id);

        Assert.Equal($"{_organization.Value:N}/omni-media/{id.Value:N}", key);
    }

    [Fact]
    public async Task Photo_IsRehosted_AndPayloadCarriesNoUrl()
    {
        ScriptedHandler handler = new ScriptedHandler().Route(PhotoUrl, () => MediaBytes.Ok(MediaBytes.Png));
        string? enqueued = null;
        _ = _inboundEvents.TryEnqueueInboundEventAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Do<string>(j => enqueued = j), Arg.Any<CancellationToken>())
            .Returns(true);
        StorageObjectRecord? stored = null;
        await _media.InsertOmniMediaObjectAsync(_organization, Arg.Do<StorageObjectRecord>(r => stored = r), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        ZaloInboundMapper mapper = new(_inboundEvents, NullLogger.Instance, TestData.Recalls(), this.Rehoster(handler));
        ZaloMessageEvent message = TestData.Message() with { Attachments = [new ZaloAttachment(PhotoUrl, "cat.jpg", "chat.photo")] };

        InboundOutcome outcome = await mapper.HandleAsync(_organization, _account, message, default).ConfigureAwait(true);

        Assert.Equal(InboundOutcome.Enqueued, outcome);
        Assert.NotNull(enqueued);
        Assert.DoesNotContain("zadn.vn", enqueued, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET-QUERY", enqueued, StringComparison.Ordinal);
        Assert.DoesNotContain("http", enqueued, StringComparison.OrdinalIgnoreCase);
        InboundEventPayload payload = JsonSerializer.Deserialize(enqueued, OmnichannelPayloadJsonContext.Default.InboundEventPayload)!;
        Assert.Equal(InboundEventPayload.CurrentVersion, payload.V);
        Assert.Equal(MessagePlaceholders.Unsupported, payload.Placeholder);
        Assert.DoesNotContain("sourceUrl", enqueued, StringComparison.Ordinal);
        InboundEventAttachment attachment = Assert.Single(payload.Attachments!);
        Assert.NotEqual(Guid.Empty, attachment.ObjectId);
        Assert.Equal("image/png", attachment.ContentType);
        Assert.Equal(MediaBytes.Png.Length, attachment.SizeBytes);
        Assert.Equal("chat.photo", attachment.Type);
        Assert.NotNull(stored);
        Assert.Equal(StorageObjectPurpose.OmniMedia, stored.Purpose);
        Assert.Equal(StorageObjectStatus.Committed, stored.Status);
        Assert.Equal(attachment.ObjectId, stored.Id.Value);
        Assert.Equal((3, 2), (stored.ImageWidth, stored.ImageHeight));
        Assert.Equal(StorageDomainPolicy.BuildObjectKey(_organization, StorageObjectPurpose.OmniMedia, stored.Id), stored.ObjectKey);
        Assert.True(_blobs.Objects.ContainsKey(stored.ObjectKey));
    }

    [Fact]
    public async Task DownloadFailure_KeepsTheEventWithAnEmptyObjectId_AndNoUrl()
    {
        ScriptedHandler handler = new();
        string? enqueued = null;
        _ = _inboundEvents.TryEnqueueInboundEventAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Do<string>(j => enqueued = j), Arg.Any<CancellationToken>())
            .Returns(true);
        ZaloInboundMapper mapper = new(_inboundEvents, NullLogger.Instance, TestData.Recalls(), this.Rehoster(handler));
        ZaloMessageEvent message = TestData.Message() with { Attachments = [new ZaloAttachment(PhotoUrl, "cat.jpg", "chat.photo")] };

        InboundOutcome outcome = await mapper.HandleAsync(_organization, _account, message, default).ConfigureAwait(true);

        Assert.Equal(InboundOutcome.Enqueued, outcome);
        InboundEventPayload payload = JsonSerializer.Deserialize(enqueued!, OmnichannelPayloadJsonContext.Default.InboundEventPayload)!;
        InboundEventAttachment attachment = Assert.Single(payload.Attachments!);
        Assert.Equal(Guid.Empty, attachment.ObjectId);
        Assert.Equal("chat.photo", attachment.Type);
        Assert.DoesNotContain("zadn.vn", enqueued, StringComparison.Ordinal);
        Assert.Equal(0, _blobs.Puts);
    }

    [Fact]
    public async Task ReplayedMessageWithAttachments_IsADuplicate_WithNoDownloadUploadOrGroupLookup()
    {
        ScriptedHandler handler = new ScriptedHandler().Route(PhotoUrl, () => MediaBytes.Ok(MediaBytes.Png));
        ZaloMessageEvent message = TestData.Message(type: ZaloThreadType.Group) with { Attachments = [new ZaloAttachment(PhotoUrl, "cat.jpg", "chat.photo")] };
        _ = _inboundEvents.InboundEventExistsAsync(_organization, _account, ZaloInboundMapper.ProviderEventKey(message), Arg.Any<CancellationToken>())
            .Returns(true);
        IZaloSessionApi api = Substitute.For<IZaloSessionApi>();
        ZaloInboundMapper mapper = new(_inboundEvents, NullLogger.Instance, TestData.Recalls(), this.Rehoster(handler), groups: new ZaloGroupDirectory(api, _time, NullLogger.Instance));

        InboundOutcome outcome = await mapper
            .HandleAsync(_organization, _account, message, default, TestData.Session(TestData.Material()))
            .ConfigureAwait(true);

        Assert.Equal(InboundOutcome.Duplicate, outcome);
        Assert.Empty(handler.Requests);
        Assert.Equal(0, _blobs.Puts);
        Assert.Empty(_media.ReceivedCalls());
        Assert.Empty(api.ReceivedCalls());
        _ = _inboundEvents.DidNotReceiveWithAnyArgs().TryEnqueueInboundEventAsync(default, default, default!, default!, default);
    }

    // Another copy was stored between the question and the insert: the insert decides.
    [Fact]
    public async Task CopyStoredAfterTheQuestion_IsADuplicate()
    {
        ScriptedHandler handler = new ScriptedHandler().Route(PhotoUrl, () => MediaBytes.Ok(MediaBytes.Png));
        _ = _inboundEvents.InboundEventExistsAsync(default, default, default!, default).ReturnsForAnyArgs(false);
        _ = _inboundEvents.TryEnqueueInboundEventAsync(default, default, default!, default!, default).ReturnsForAnyArgs(false);
        ZaloInboundMapper mapper = new(_inboundEvents, NullLogger.Instance, TestData.Recalls(), this.Rehoster(handler));
        ZaloMessageEvent message = TestData.Message() with { Attachments = [new ZaloAttachment(PhotoUrl, "cat.jpg", "chat.photo")] };

        InboundOutcome outcome = await mapper.HandleAsync(_organization, _account, message, default).ConfigureAwait(true);

        Assert.Equal(InboundOutcome.Duplicate, outcome);
        Assert.Equal(1, _blobs.Puts);
    }

    [Fact]
    public async Task QuestionThatFailsOnce_StillStoresTheMessageWithItsMedia()
    {
        ScriptedHandler handler = new ScriptedHandler().Route(PhotoUrl, () => MediaBytes.Ok(MediaBytes.Png));
        _ = _inboundEvents.InboundEventExistsAsync(default, default, default!, default)
            .ReturnsForAnyArgs(Task.FromException<bool>(new Npgsql.NpgsqlException("db down")), Task.FromResult(false));
        string? enqueued = null;
        _ = _inboundEvents.TryEnqueueInboundEventAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Do<string>(j => enqueued = j), Arg.Any<CancellationToken>())
            .Returns(true);
        ZaloInboundMapper mapper = new(_inboundEvents, NullLogger.Instance, TestData.Recalls(), this.Rehoster(handler));
        ZaloMessageEvent message = TestData.Message() with { Attachments = [new ZaloAttachment(PhotoUrl, "cat.jpg", "chat.photo")] };

        InboundOutcome outcome = await mapper.HandleAsync(_organization, _account, message, default).ConfigureAwait(true);

        Assert.Equal(InboundOutcome.Enqueued, outcome);
        Assert.Equal(1, _blobs.Puts);
        InboundEventAttachment attachment = Assert.Single(JsonSerializer.Deserialize(enqueued!, OmnichannelPayloadJsonContext.Default.InboundEventPayload)!.Attachments!);
        Assert.NotEqual(Guid.Empty, attachment.ObjectId);
    }

    [Fact]
    public async Task CancelledQuestion_GetsOut_AndNothingIsStored()
    {
        ScriptedHandler handler = new ScriptedHandler().Route(PhotoUrl, () => MediaBytes.Ok(MediaBytes.Png));
        using CancellationTokenSource stop = new();
        await stop.CancelAsync().ConfigureAwait(true);
        _ = _inboundEvents.InboundEventExistsAsync(default, default, default!, default)
            .ReturnsForAnyArgs(Task.FromCanceled<bool>(stop.Token));
        ZaloInboundMapper mapper = new(_inboundEvents, NullLogger.Instance, TestData.Recalls(), this.Rehoster(handler));
        ZaloMessageEvent message = TestData.Message() with { Attachments = [new ZaloAttachment(PhotoUrl, "cat.jpg", "chat.photo")] };

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => mapper.HandleAsync(_organization, _account, message, stop.Token)).ConfigureAwait(true);

        Assert.Empty(handler.Requests);
        Assert.Equal(0, _blobs.Puts);
        _ = _inboundEvents.DidNotReceiveWithAnyArgs().TryEnqueueInboundEventAsync(default, default, default!, default!, default);
    }

    [Fact]
    public async Task TextMessage_DoesNotAskWhetherItIsStored()
    {
        _ = _inboundEvents.TryEnqueueInboundEventAsync(default, default, default!, default!, default).ReturnsForAnyArgs(true);
        ZaloInboundMapper mapper = new(_inboundEvents, NullLogger.Instance, TestData.Recalls(), this.Rehoster(new ScriptedHandler()));

        InboundOutcome outcome = await mapper
            .HandleAsync(_organization, _account, TestData.Message(content: System.Text.Json.Nodes.JsonNode.Parse("\"xin chào\"")) with { Attachments = [] }, default)
            .ConfigureAwait(true);

        Assert.Equal(InboundOutcome.Enqueued, outcome);
        _ = _inboundEvents.DidNotReceiveWithAnyArgs().InboundEventExistsAsync(default, default, default!, default);
    }

    // A media message is not replayed by the history backfill, so a failed insert must not stop the enqueue.
    [Fact]
    public async Task DatabaseFailureOnTheMediaInsert_StillEnqueuesTheMessageWithAPlaceholder()
    {
        ScriptedHandler handler = new ScriptedHandler().Route(PhotoUrl, () => MediaBytes.Ok(MediaBytes.Png));
        _ = _media.InsertOmniMediaObjectAsync(Arg.Any<OrganizationId>(), Arg.Any<StorageObjectRecord>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new Npgsql.NpgsqlException("db down"));
        string? enqueued = null;
        _ = _inboundEvents.TryEnqueueInboundEventAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Do<string>(j => enqueued = j), Arg.Any<CancellationToken>())
            .Returns(true);
        ZaloInboundMapper mapper = new(_inboundEvents, NullLogger.Instance, TestData.Recalls(), this.Rehoster(handler));
        ZaloMessageEvent message = TestData.Message() with { Attachments = [new ZaloAttachment(PhotoUrl, "cat.jpg", "chat.photo")] };

        InboundOutcome outcome = await mapper.HandleAsync(_organization, _account, message, default).ConfigureAwait(true);

        Assert.Equal(InboundOutcome.Enqueued, outcome);
        InboundEventAttachment attachment = Assert.Single(JsonSerializer.Deserialize(enqueued!, OmnichannelPayloadJsonContext.Default.InboundEventPayload)!.Attachments!);
        Assert.Equal(("chat.photo", Guid.Empty), (attachment.Type, attachment.ObjectId));
        Assert.DoesNotContain("zadn.vn", enqueued, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WithoutBucket_AttachmentsKeepTheirTypeButNeverTheUrl()
    {
        string? enqueued = null;
        _ = _inboundEvents.TryEnqueueInboundEventAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Do<string>(j => enqueued = j), Arg.Any<CancellationToken>())
            .Returns(true);
        ZaloInboundMapper mapper = new(_inboundEvents, NullLogger.Instance, TestData.Recalls());
        ZaloMessageEvent message = TestData.Message() with { Attachments = [new ZaloAttachment(PhotoUrl, "cat.jpg", "chat.photo")] };

        _ = await mapper.HandleAsync(_organization, _account, message, default).ConfigureAwait(true);

        Assert.DoesNotContain("zadn.vn", enqueued, StringComparison.Ordinal);
        Assert.Equal("chat.photo", Assert.Single(JsonSerializer.Deserialize(enqueued!, OmnichannelPayloadJsonContext.Default.InboundEventPayload)!.Attachments!).Type);
    }

    [Fact]
    public async Task Avatar_Changed_IsRehosted_AndPointedAt()
    {
        string avatarUrl = "https://s120-ava-talk.zadn.vn/a/b/c.jpg?ts=1";
        ScriptedHandler handler = new ScriptedHandler().Route(avatarUrl, () => MediaBytes.Ok(MediaBytes.Png));
        Guid contactId = Guid.CreateVersion7();
        _ = _avatars.GetContactAvatarStateAsync(_organization, _account, "peer-1", Arg.Any<CancellationToken>()).Returns(new ContactAvatarState(contactId, null));
        _ = _avatars.SetContactAvatarAsync(_organization, contactId, Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);
        IZaloSessionApi api = Substitute.For<IZaloSessionApi>();
        _ = api.GetUserProfileAsync(Arg.Any<ZaloSession>(), "peer-1", Arg.Any<CancellationToken>()).Returns(new ZaloUserProfile("peer-1", "Peer", avatarUrl));
        ZaloAvatarRefresher refresher = new(_avatars, api, this.Rehoster(handler), _time, NullLogger.Instance);

        string outcome = await refresher.ProcessAsync(this.Job("peer-1"), default).ConfigureAwait(true);

        Assert.Equal("updated", outcome);
        Assert.Equal(1, _blobs.Puts);
        _ = _avatars.Received(1).SetContactAvatarAsync(_organization, contactId, Arg.Any<Guid>(), ZaloAvatarRefresher.HashSource(avatarUrl), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Avatar_Unchanged_Hash_DoesNotReupload()
    {
        string avatarUrl = "https://s120-ava-talk.zadn.vn/a/b/c.jpg?ts=1";
        ScriptedHandler handler = new ScriptedHandler().Route(avatarUrl, () => MediaBytes.Ok(MediaBytes.Png));
        string rotatedQuery = "https://s120-ava-talk.zadn.vn/a/b/c.jpg?ts=999";
        Guid contactId = Guid.CreateVersion7();
        _ = _avatars.GetContactAvatarStateAsync(_organization, _account, "peer-1", Arg.Any<CancellationToken>())
            .Returns(new ContactAvatarState(contactId, ZaloAvatarRefresher.HashSource(avatarUrl)));
        IZaloSessionApi api = Substitute.For<IZaloSessionApi>();
        _ = api.GetUserProfileAsync(Arg.Any<ZaloSession>(), "peer-1", Arg.Any<CancellationToken>()).Returns(new ZaloUserProfile("peer-1", "Peer", rotatedQuery));
        ZaloAvatarRefresher refresher = new(_avatars, api, this.Rehoster(handler), _time, NullLogger.Instance);

        string outcome = await refresher.ProcessAsync(this.Job("peer-1"), default).ConfigureAwait(true);

        Assert.Equal("unchanged", outcome);
        Assert.Equal(0, _blobs.Puts);
        Assert.Empty(handler.Requested);
        _ = _avatars.DidNotReceiveWithAnyArgs().SetContactAvatarAsync(default, default, default, default!, default);
    }

    [Fact]
    public async Task Avatar_IsCheckedAtMostOncePerWeek()
    {
        IZaloSessionApi api = Substitute.For<IZaloSessionApi>();
        _ = _avatars.GetContactAvatarStateAsync(_organization, _account, "peer-1", Arg.Any<CancellationToken>()).Returns(new ContactAvatarState(Guid.CreateVersion7(), "h"));
        _ = api.GetUserProfileAsync(Arg.Any<ZaloSession>(), "peer-1", Arg.Any<CancellationToken>()).Returns(new ZaloUserProfile("peer-1", "Peer", string.Empty));
        ZaloAvatarRefresher refresher = new(_avatars, api, this.Rehoster(new ScriptedHandler()), _time, NullLogger.Instance);
        ZaloSession session = TestData.Session(TestData.Material());

        Assert.True(refresher.Enqueue(_organization, _account, "peer-1", session));
        _ = await refresher.ProcessAsync(this.Job("peer-1"), default).ConfigureAwait(true);

        Assert.False(refresher.Enqueue(_organization, _account, "peer-1", session));
        _time.Advance(TimeSpan.FromDays(8));
        Assert.True(refresher.Enqueue(_organization, _account, "peer-1", session));
    }

    [Fact]
    public async Task Avatar_Group_Changed_IsRehosted_AndPointedAtTheGroupContact()
    {
        string url = "https://s120-ava-talk.zadn.vn/g/1.jpg?ts=1";
        ScriptedHandler handler = new ScriptedHandler().Route(url, () => MediaBytes.Ok(MediaBytes.Png));
        Guid contactId = Guid.CreateVersion7();
        _ = _avatars.GetContactAvatarStateAsync(_organization, _account, "group:g-1", Arg.Any<CancellationToken>()).Returns(new ContactAvatarState(contactId, null));
        _ = _avatars.SetContactAvatarAsync(_organization, contactId, Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);
        IZaloSessionApi api = Substitute.For<IZaloSessionApi>();
        ZaloAvatarRefresher refresher = new(_avatars, api, this.Rehoster(handler), _time, NullLogger.Instance);

        string outcome = await refresher.ProcessAsync(this.GroupJob("g-1", url), default).ConfigureAwait(true);

        Assert.Equal("updated", outcome);
        Assert.Equal(1, _blobs.Puts);
        _ = _avatars.Received(1).SetContactAvatarAsync(_organization, contactId, Arg.Any<Guid>(), ZaloAvatarRefresher.HashSource(url), Arg.Any<CancellationToken>());
        _ = api.DidNotReceiveWithAnyArgs().GetUserProfileAsync(default!, default!, default);
        _ = api.DidNotReceiveWithAnyArgs().GetAllGroupsAsync(default!, default);
    }

    [Fact]
    public async Task Avatar_Group_UnchangedHash_DoesNotReupload()
    {
        string url = "https://s120-ava-talk.zadn.vn/g/1.jpg?ts=1";
        ScriptedHandler handler = new();
        _ = _avatars.GetContactAvatarStateAsync(_organization, _account, "group:g-1", Arg.Any<CancellationToken>())
            .Returns(new ContactAvatarState(Guid.CreateVersion7(), ZaloAvatarRefresher.HashSource(url)));
        ZaloAvatarRefresher refresher = new(_avatars, Substitute.For<IZaloSessionApi>(), this.Rehoster(handler), _time, NullLogger.Instance);

        string outcome = await refresher.ProcessAsync(this.GroupJob("g-1", "https://s120-ava-talk.zadn.vn/g/1.jpg?ts=999"), default).ConfigureAwait(true);

        Assert.Equal("unchanged", outcome);
        Assert.Equal(0, _blobs.Puts);
        Assert.Empty(handler.Requested);
    }

    [Fact]
    public async Task Avatar_Group_NoContactYet_RetriesThenGivesUp()
    {
        _ = _avatars.GetContactAvatarStateAsync(_organization, _account, "group:g-1", Arg.Any<CancellationToken>()).Returns((ContactAvatarState?)null);
        ZaloAvatarRefresher refresher = new(_avatars, Substitute.For<IZaloSessionApi>(), this.Rehoster(new ScriptedHandler()), _time, NullLogger.Instance);
        ZaloAvatarRefresher.AvatarJob job = this.GroupJob("g-1", "https://s120-ava-talk.zadn.vn/g/1.jpg?ts=1");

        for (int attempt = 0; attempt < 3; attempt++)
        {
            Assert.Equal("retry", await refresher.ProcessAsync(job with { Attempt = attempt }, default).ConfigureAwait(true));
        }

        Assert.Equal("no_contact", await refresher.ProcessAsync(job with { Attempt = 3 }, default).ConfigureAwait(true));
    }

    [Fact]
    public async Task EnqueueGroup_IsThrottled_ButAChangedPictureBypassesTheWeekGate()
    {
        string url = "https://s120-ava-talk.zadn.vn/g/1.jpg?ts=1";
        _ = _avatars.GetContactAvatarStateAsync(_organization, _account, "group:g-1", Arg.Any<CancellationToken>())
            .Returns(new ContactAvatarState(Guid.CreateVersion7(), ZaloAvatarRefresher.HashSource(url)));
        ZaloAvatarRefresher refresher = new(_avatars, Substitute.For<IZaloSessionApi>(), this.Rehoster(new ScriptedHandler()), _time, NullLogger.Instance);

        Assert.True(refresher.EnqueueGroup(_organization, _account, "g-1", url));
        Assert.Equal("unchanged", await refresher.ProcessAsync(this.GroupJob("g-1", url), default).ConfigureAwait(true));

        Assert.False(refresher.EnqueueGroup(_organization, _account, "g-1", url));
        Assert.True(refresher.EnqueueGroup(_organization, _account, "g-1", "https://s120-ava-talk.zadn.vn/g/2.jpg?ts=1"));
        _time.Advance(TimeSpan.FromDays(8));
        Assert.True(refresher.EnqueueGroup(_organization, _account, "g-1", url));
        Assert.False(refresher.EnqueueGroup(_organization, _account, "g-1", " "));
    }

    [Fact]
    public void EnqueueGroup_QueueFull_DropsWithoutBlocking()
    {
        ZaloAvatarRefresher refresher = new(_avatars, Substitute.For<IZaloSessionApi>(), this.Rehoster(new ScriptedHandler()), _time, NullLogger.Instance);

        for (int i = 0; i < ZaloAvatarRefresher.QueueCapacity; i++)
        {
            Assert.True(refresher.EnqueueGroup(_organization, _account, "g-" + i, "https://s120-ava-talk.zadn.vn/g/1.jpg"));
        }

        Assert.False(refresher.EnqueueGroup(_organization, _account, "g-over", "https://s120-ava-talk.zadn.vn/g/1.jpg"));
    }

    [Fact]
    public async Task Avatar_DatabaseFailure_DoesNotStopTheWorker()
    {
        IZaloSessionApi api = Substitute.For<IZaloSessionApi>();
        TaskCompletionSource bothSeen = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int seen = 0;
        _ = _avatars.GetContactAvatarStateAsync(_organization, _account, "peer-1", Arg.Any<CancellationToken>())
            .Returns<Task<ContactAvatarState?>>(call =>
            {
                if (Interlocked.Increment(ref seen) == 2)
                {
                    _ = bothSeen.TrySetResult();
                }

                throw new FakeDbException();
            });
        _ = _avatars.GetContactAvatarStateAsync(_organization, _account, "peer-2", Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                if (Interlocked.Increment(ref seen) == 2)
                {
                    _ = bothSeen.TrySetResult();
                }

                return Task.FromResult<ContactAvatarState?>(new ContactAvatarState(Guid.CreateVersion7(), "h"));
            });
        _ = api.GetUserProfileAsync(Arg.Any<ZaloSession>(), "peer-2", Arg.Any<CancellationToken>()).Returns(new ZaloUserProfile("peer-2", "Peer", string.Empty));
        ZaloAvatarRefresher refresher = new(_avatars, api, this.Rehoster(new ScriptedHandler()), _time, NullLogger.Instance);
        ZaloSession session = TestData.Session(TestData.Material());
        using CancellationTokenSource stop = new();
        Task worker = refresher.RunAsync(stop.Token);

        Assert.True(refresher.Enqueue(_organization, _account, "peer-1", session));
        Assert.True(refresher.Enqueue(_organization, _account, "peer-2", session));
        await bothSeen.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        Assert.False(worker.IsCompleted);
        await stop.CancelAsync().ConfigureAwait(true);
        await worker.ConfigureAwait(true);
    }

    [Theory]
    [InlineData(typeof(JsonException))]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(OperationCanceledException))]
    public async Task Avatar_UnexpectedFailure_DoesNotStopTheWorker_AndLogsOnlyTheType(Type type)
    {
        const string Secret = "SECRET-ERROR-TEXT";
        Exception failure = type == typeof(JsonException) ? new JsonException(Secret)
            : type == typeof(InvalidOperationException) ? new InvalidOperationException(Secret)
            : new OperationCanceledException(Secret);
        TaskCompletionSource secondSeen = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _avatars.GetContactAvatarStateAsync(_organization, _account, "peer-1", Arg.Any<CancellationToken>())
            .Returns<Task<ContactAvatarState?>>(_ => throw failure);
        _ = _avatars.GetContactAvatarStateAsync(_organization, _account, "peer-2", Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _ = secondSeen.TrySetResult();
                return Task.FromResult<ContactAvatarState?>(new ContactAvatarState(Guid.CreateVersion7(), "h"));
            });
        IZaloSessionApi api = Substitute.For<IZaloSessionApi>();
        _ = api.GetUserProfileAsync(Arg.Any<ZaloSession>(), "peer-2", Arg.Any<CancellationToken>()).Returns(new ZaloUserProfile("peer-2", "Peer", string.Empty));
        CapturingLogger logger = new();
        ZaloAvatarRefresher refresher = new(_avatars, api, this.Rehoster(new ScriptedHandler()), _time, logger);
        ZaloSession session = TestData.Session(TestData.Material());
        using CancellationTokenSource stop = new();
        Task worker = refresher.RunAsync(stop.Token);

        Assert.True(refresher.Enqueue(_organization, _account, "peer-1", session));
        Assert.True(refresher.Enqueue(_organization, _account, "peer-2", session));
        await secondSeen.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        Assert.False(worker.IsCompleted);
        await stop.CancelAsync().ConfigureAwait(true);
        await worker.ConfigureAwait(true);
        Assert.Contains(logger.Lines, m => m.Contains(type.Name, StringComparison.Ordinal));
        Assert.DoesNotContain(logger.Lines, m => m.Contains(Secret, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Avatar_Shutdown_EndsTheWorker_WithoutAFailedCheck()
    {
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _avatars.GetContactAvatarStateAsync(_organization, _account, "peer-1", Arg.Any<CancellationToken>())
            .Returns<Task<ContactAvatarState?>>(async call =>
            {
                _ = started.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, call.Arg<CancellationToken>()).ConfigureAwait(false);
                return null;
            });
        CapturingLogger logger = new();
        ZaloAvatarRefresher refresher = new(_avatars, Substitute.For<IZaloSessionApi>(), this.Rehoster(new ScriptedHandler()), _time, logger);
        using CancellationTokenSource stop = new();
        Task worker = refresher.RunAsync(stop.Token);

        Assert.True(refresher.Enqueue(_organization, _account, "peer-1", TestData.Session(TestData.Material())));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        await stop.CancelAsync().ConfigureAwait(true);
        await worker.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        Assert.Empty(logger.Lines);
    }

    private sealed class FakeDbException : System.Data.Common.DbException
    {
        public FakeDbException()
            : base("database unavailable")
        {
        }
    }

    private ZaloAvatarRefresher.AvatarJob Job(string user)
        => ZaloAvatarRefresher.AvatarJob.ForContact(_organization, _account, user, TestData.Session(TestData.Material()));

    private ZaloAvatarRefresher.AvatarJob GroupJob(string groupId, string url)
        => ZaloAvatarRefresher.AvatarJob.ForGroup(_organization, _account, groupId, url);
}
