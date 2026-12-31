// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

#pragma warning disable CA2000 // Test doubles hand ownership of handlers and responses to the code under test.

using System;
using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Zalo.Media;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Connector.Zalo.Runtime;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Satellites.Http;
using Nx.Satellites.Media;
using Nx.Satellites.TestDoubles;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Nx.Connector.Zalo.Inbound;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Omnichannel;
using Xunit;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests.Inbound;

public sealed class ZaloInboundMapperTests
{
    [Fact]
    public void GroupFrame_IsKept_WithSenderAndGroupFlag()
    {
        InboundEventPayload? payload = ZaloInboundMapper.ToPayload(TestData.Message(type: ZaloThreadType.Group, uidFrom: "u-7", displayName: "Lan"));

        Assert.NotNull(payload);
        Assert.True(payload.IsGroup);
        Assert.Equal("u-7", payload.SenderId);
        Assert.Equal("Lan", payload.SenderName);
        Assert.Equal("thread-1", payload.ThreadId);
    }

    [Fact]
    public void DirectPayload_HasNoGroupFields()
    {
        InboundEventPayload payload = ZaloInboundMapper.ToPayload(TestData.Message())!;

        Assert.False(payload.IsGroup);
        Assert.True(string.IsNullOrEmpty(payload.GroupName));
        Assert.Equal(0, payload.GroupMemberCount);
        string json = JsonSerializer.Serialize(payload, OmnichannelPayloadJsonContext.Default.InboundEventPayload);
        Assert.DoesNotContain("isGroup", json, StringComparison.Ordinal);
        Assert.DoesNotContain("groupName", json, StringComparison.Ordinal);
        Assert.DoesNotContain("groupMemberCount", json, StringComparison.Ordinal);
    }

    [Fact]
    public void TextContent_IsKept_AndKeyIsMsgPrefixed()
    {
        ZaloMessageEvent message = TestData.Message("m-42", content: "chào bạn");

        InboundEventPayload? payload = ZaloInboundMapper.ToPayload(message);

        Assert.NotNull(payload);
        Assert.Equal("chào bạn", payload.Text);
        Assert.Equal(InboundEventPayload.CurrentVersion, payload.V);
        Assert.Equal("m-42", payload.MessageId);
        Assert.Equal("cli-m-42", payload.ClientMessageId);
        Assert.Equal(1700000000000L, payload.TimestampMs);
        Assert.Equal("msg:m-42", ZaloInboundMapper.ProviderEventKey(message));
        Assert.Equal("chat.photo", Assert.Single(payload.Attachments!).Type);
    }

    [Fact]
    public void ObjectContent_OfTextType_GivesUnsupportedTextAndPlaceholder()
    {
        using JsonDocument node = JsonDocument.Parse("{\"href\":\"x\"}");

        InboundEventPayload? payload = ZaloInboundMapper.ToPayload(TestData.Message(content: node.RootElement.Clone()));

        Assert.NotNull(payload);
        Assert.Equal(MessagePlaceholders.Unsupported, payload.Text);
        Assert.Equal(MessagePlaceholders.Unsupported, payload.Placeholder);
    }

    [Fact]
    public void LiveJsonValueText_IsKept()
    {
        InboundEventPayload? payload = ZaloInboundMapper.ToPayload(TestData.Message(content: JsonNode.Parse("\"xin chào\"")));

        Assert.NotNull(payload);
        Assert.Equal("xin chào", payload.Text);
    }

    // Without a re-hoster no file is stored, so the placeholder is the body; the provider's own type is in neither field.
    [Theory]
    [InlineData("chat.photo", "{}", null, "[chat.photo]")]
    [InlineData("chat.gif", "{}", null, "[chat.photo]")]
    [InlineData("chat.video.msg", "{}", null, "[chat.video.msg]")]
    [InlineData("chat.voice", "{}", null, "[chat.voice]")]
    [InlineData("share.file", "{}", null, "[share.file]")]
    [InlineData("chat.sticker", "{\"thumb\":\"https://cdn.example.invalid/s.png\"}", null, "[sticker]")]
    [InlineData("chat.sticker", "{}", "[sticker]", "[sticker]")]
    [InlineData("chat.recommended", "{}", "[link]", "[unsupported]")]
    [InlineData("chat.recommended", "{\"action\":\"recommened.misscall\"}", "[call.missed]", "[unsupported]")]
    [InlineData("chat.recommended", "{\"action\":\"recommened.calltime\"}", "[call.answered]", "[unsupported]")]
    [InlineData("chat.location", "{}", "[unsupported]", "[unsupported]")]
    [InlineData("chat.added.later", "{}", "[unsupported]", "[unsupported]")]
    public async Task AProviderMessage_IsStoredWithWordsOfTheClosedSet(string msgType, string content, string? text, string placeholder)
    {
        (IInboundEventStore store, Func<string?> captured) = CapturingStore();
        ZaloInboundMapper mapper = new(store, NullLogger.Instance, TestData.Recalls());

        _ = await mapper
            .HandleAsync(OrganizationId.NewVersion7(), Guid.CreateVersion7(), ZaloContentClassifierTests.Event(msgType, JsonNode.Parse(content)), default)
            .ConfigureAwait(true);

        InboundEventPayload payload = JsonSerializer.Deserialize(captured()!, OmnichannelPayloadJsonContext.Default.InboundEventPayload)!;
        Assert.Equal(text, payload.Text);
        Assert.Equal(placeholder, payload.Placeholder);
    }

    private static ZaloHistoryMessage History(string msgType, string content)
        => new(
            MsgId: "h-1",
            CliMsgId: "c-1",
            MsgType: msgType,
            IsGroup: false,
            ThreadId: "thread-1",
            SenderId: "peer-1",
            SenderName: "Peer",
            Content: content,
            Timestamp: 1700000000000L,
            IsSelf: false);

    private static (IInboundEventStore Store, Func<string?> Captured) CapturingStore()
    {
        IInboundEventStore store = Substitute.For<IInboundEventStore>();
        string? captured = null;
        _ = store.TryEnqueueInboundEventAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Do<string>(j => captured = j), Arg.Any<System.Threading.CancellationToken>())
            .Returns(true);
        return (store, () => captured);
    }

    [Fact]
    public async Task FromHistory_NonTextMessage_IsSkipped_AndNeverEnqueued()
    {
        IInboundEventStore store = Substitute.For<IInboundEventStore>();
        ZaloInboundMapper mapper = new(store, NullLogger.Instance, TestData.Recalls());

        InboundOutcome outcome = await mapper
            .HandleAsync(OrganizationId.NewVersion7(), Guid.CreateVersion7(), ZaloInboundMapper.FromHistory(History("chat.sticker", "{\"sentinel\":1}")), default)
            .ConfigureAwait(true);

        Assert.Equal(InboundOutcome.SkippedHistory, outcome);
        _ = store.DidNotReceiveWithAnyArgs()
            .TryEnqueueInboundEventAsync(default, default, default!, default!, default);
    }

    [Fact]
    public async Task FromHistory_TextMessage_StoresTheText()
    {
        (IInboundEventStore store, Func<string?> captured) = CapturingStore();
        ZaloInboundMapper mapper = new(store, NullLogger.Instance, TestData.Recalls());

        InboundOutcome outcome = await mapper
            .HandleAsync(OrganizationId.NewVersion7(), Guid.CreateVersion7(), ZaloInboundMapper.FromHistory(History("webchat", "xin chào")), default)
            .ConfigureAwait(true);

        Assert.Equal(InboundOutcome.Enqueued, outcome);
        InboundEventPayload payload = JsonSerializer.Deserialize(captured()!, OmnichannelPayloadJsonContext.Default.InboundEventPayload)!;
        Assert.Equal("xin chào", payload.Text);
    }

    [Fact]
    public async Task GroupHistoryEntry_ProducesTheSamePayloadSenderFieldsAsALiveGroupFrame()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        Guid account = Guid.CreateVersion7();
        ZaloMessageEvent live = TestData.Message("g-1", ZaloThreadType.Group, uidFrom: "u-7", displayName: "Lan");
        ZaloHistoryMessage history = new("g-1", "cli-g-1", "thread-1", true, "u-7", "Lan", "xin chào", "webchat", 1700000000000L, false);

        (string liveKey, InboundEventPayload livePayload) = await StoreAsync(live).ConfigureAwait(true);
        (string historyKey, InboundEventPayload historyPayload) = await StoreAsync(ZaloInboundMapper.FromHistory(history)).ConfigureAwait(true);

        Assert.Equal("msg:g-1", liveKey);
        Assert.Equal(liveKey, historyKey);
        Assert.True(historyPayload.IsGroup);
        Assert.Equal(livePayload.ThreadId, historyPayload.ThreadId);
        Assert.Equal(livePayload.SenderId, historyPayload.SenderId);
        Assert.Equal(livePayload.SenderName, historyPayload.SenderName);
        Assert.Equal(livePayload.MessageId, historyPayload.MessageId);

        async Task<(string, InboundEventPayload)> StoreAsync(ZaloMessageEvent message)
        {
            IInboundEventStore store = Substitute.For<IInboundEventStore>();
            string? key = null;
            string? json = null;
            _ = store.TryEnqueueInboundEventAsync(organization, account, Arg.Do<string>(k => key = k), Arg.Do<string>(j => json = j), Arg.Any<CancellationToken>()).Returns(true);
            ZaloInboundMapper mapper = new(store, NullLogger.Instance, TestData.Recalls());
            Assert.Equal(InboundOutcome.Enqueued, await mapper.HandleAsync(organization, account, message, default).ConfigureAwait(true));
            return (key!, JsonSerializer.Deserialize(json!, OmnichannelPayloadJsonContext.Default.InboundEventPayload)!);
        }
    }

    [Fact]
    public async Task Sticker_IsRehostedAsAnImageAttachment()
    {
        const string StickerUrl = "https://cdn.zadn.vn/sticker/s.png";
        IMediaObjectStore media = Substitute.For<IMediaObjectStore>();
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
        ScriptedHandler handler = new ScriptedHandler().Route(StickerUrl, () => MediaBytes.Ok(MediaBytes.Png));
        GuardedMediaDownloader downloader = new(["zadn.vn"], 1024 * 1024, TimeSpan.FromSeconds(5), MediaSniffer.SniffContentType, handler, (_, _) => Task.FromResult(new[] { IPAddress.Parse("8.8.8.8") }));
        ZaloMediaRehoster rehoster = new(new MediaRehoster(downloader, new FakeBlobStore(), media, time, NullLogger.Instance));
        (IInboundEventStore store, Func<string?> captured) = CapturingStore();
        ZaloInboundMapper mapper = new(store, NullLogger.Instance, TestData.Recalls(), rehoster);
        ZaloMessageEvent message = ZaloContentClassifierTests.Event("chat.sticker", JsonNode.Parse("{\"thumb\":\"" + StickerUrl + "\"}"));

        InboundOutcome outcome = await mapper.HandleAsync(OrganizationId.NewVersion7(), Guid.CreateVersion7(), message, default).ConfigureAwait(true);

        Assert.Equal(InboundOutcome.Enqueued, outcome);
        Assert.DoesNotContain("zadn.vn", captured(), StringComparison.Ordinal);
        InboundEventPayload payload = JsonSerializer.Deserialize(captured()!, OmnichannelPayloadJsonContext.Default.InboundEventPayload)!;
        InboundEventAttachment attachment = Assert.Single(payload.Attachments!);
        Assert.Equal("chat.sticker", attachment.Type);
        Assert.NotEqual(Guid.Empty, attachment.ObjectId);
        Assert.Null(attachment.SourceUrl);
        Assert.Null(payload.Text);
        Assert.Equal(MessagePlaceholders.Sticker, payload.Placeholder);
        Assert.DoesNotContain("sourceUrl", captured(), StringComparison.Ordinal);
    }

    [Fact]
    public void Sticker_WithoutMediaRehoster_KeepsTypeAndNoUrl()
    {
        ZaloMessageEvent message = ZaloContentClassifierTests.Event("chat.sticker", JsonNode.Parse("{\"thumb\":\"https://cdn.example.invalid/s.png\"}"));

        InboundEventPayload? payload = ZaloInboundMapper.ToPayload(message);

        Assert.NotNull(payload);
        InboundEventAttachment attachment = Assert.Single(payload.Attachments!);
        Assert.Equal("chat.sticker", attachment.Type);
        Assert.Null(attachment.SourceUrl);
        Assert.Equal(Guid.Empty, attachment.ObjectId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnknownMsgType_NeverStoresProviderContent(bool objectContent)
    {
        (IInboundEventStore store, Func<string?> captured) = CapturingStore();
        ZaloInboundMapper mapper = new(store, NullLogger.Instance, TestData.Recalls());
        const string Json = "{\"sentinel\":\"SENTINEL-CONTENT\"}";
        ZaloMessageEvent message = ZaloContentClassifierTests.Event("chat.mystery", objectContent ? JsonNode.Parse(Json) : Json) with { RawJson = "RAW-JSON-SENTINEL" };

        InboundOutcome outcome = await mapper.HandleAsync(OrganizationId.NewVersion7(), Guid.CreateVersion7(), message, default).ConfigureAwait(true);

        Assert.Equal(InboundOutcome.Enqueued, outcome);
        Assert.DoesNotContain("SENTINEL-CONTENT", captured(), StringComparison.Ordinal);
        Assert.DoesNotContain("RAW-JSON-SENTINEL", captured(), StringComparison.Ordinal);
        Assert.Equal(MessagePlaceholders.Unsupported, JsonSerializer.Deserialize(captured()!, OmnichannelPayloadJsonContext.Default.InboundEventPayload)!.Text);
    }

    [Fact]
    public async Task RawJson_IsNeverSerialized()
    {
        IInboundEventStore store = Substitute.For<IInboundEventStore>();
        string? captured = null;
        _ = store.TryEnqueueInboundEventAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Do<string>(j => captured = j), Arg.Any<System.Threading.CancellationToken>())
            .Returns(true);
        ZaloInboundMapper mapper = new(store, NullLogger.Instance, TestData.Recalls());

        InboundOutcome outcome = await mapper
            .HandleAsync(OrganizationId.NewVersion7(), Guid.CreateVersion7(), TestData.Message(rawJson: "RAW-JSON-SENTINEL"), default)
            .ConfigureAwait(true);

        Assert.Equal(InboundOutcome.Enqueued, outcome);
        Assert.NotNull(captured);
        Assert.DoesNotContain("RAW-JSON-SENTINEL", captured, StringComparison.Ordinal);
        Assert.DoesNotContain("rawJson", captured, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GroupEvent_IsEnqueued_WithMetaFromTheDirectory()
    {
        (IInboundEventStore store, Func<string?> captured) = CapturingStore();
        IZaloSessionApi api = Substitute.For<IZaloSessionApi>();
        _ = api.GetAllGroupsAsync(Arg.Any<ZaloSession>(), Arg.Any<System.Threading.CancellationToken>())
            .Returns([new ZaloGroupInfo("thread-1", "Nhóm bán hàng", null, 42, "o")]);
        ZaloGroupDirectory directory = new(api, TimeProvider.System, NullLogger.Instance);
        ZaloInboundMapper mapper = new(store, NullLogger.Instance, TestData.Recalls(), groups: directory);

        InboundOutcome outcome = await mapper
            .HandleAsync(OrganizationId.NewVersion7(), Guid.CreateVersion7(), TestData.Message(type: ZaloThreadType.Group), default, TestData.Session(TestData.Material()))
            .ConfigureAwait(true);

        Assert.Equal(InboundOutcome.Enqueued, outcome);
        InboundEventPayload payload = JsonSerializer.Deserialize(captured()!, OmnichannelPayloadJsonContext.Default.InboundEventPayload)!;
        Assert.True(payload.IsGroup);
        Assert.Equal("Nhóm bán hàng", payload.GroupName);
        Assert.Equal(42, payload.GroupMemberCount);
    }

    [Fact]
    public async Task GroupEvent_WithoutSession_IsEnqueuedWithoutMeta()
    {
        (IInboundEventStore store, Func<string?> captured) = CapturingStore();
        IZaloSessionApi api = Substitute.For<IZaloSessionApi>();
        ZaloInboundMapper mapper = new(store, NullLogger.Instance, TestData.Recalls(), groups: new ZaloGroupDirectory(api, TimeProvider.System, NullLogger.Instance));

        InboundOutcome outcome = await mapper
            .HandleAsync(OrganizationId.NewVersion7(), Guid.CreateVersion7(), TestData.Message(type: ZaloThreadType.Group), default)
            .ConfigureAwait(true);

        Assert.Equal(InboundOutcome.Enqueued, outcome);
        InboundEventPayload payload = JsonSerializer.Deserialize(captured()!, OmnichannelPayloadJsonContext.Default.InboundEventPayload)!;
        Assert.True(payload.IsGroup);
        Assert.True(string.IsNullOrEmpty(payload.GroupName));
        Assert.Equal(0, payload.GroupMemberCount);
        _ = api.DidNotReceiveWithAnyArgs().GetAllGroupsAsync(default!, default);
    }

    [Fact]
    public async Task GroupEvent_NeverRequestsAnAvatarRefresh()
    {
        (IInboundEventStore store, _) = CapturingStore();
        IZaloSessionApi api = Substitute.For<IZaloSessionApi>();
        _ = api.GetAllGroupsAsync(Arg.Any<ZaloSession>(), Arg.Any<System.Threading.CancellationToken>()).Returns([]);
        _ = api.GetUserProfileAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<System.Threading.CancellationToken>())
            .Returns(new ZaloUserProfile("x", "X", string.Empty));
        IContactAvatarStore avatarStore = Substitute.For<IContactAvatarStore>();
        _ = avatarStore.GetContactAvatarStateAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<System.Threading.CancellationToken>())
            .Returns(new ContactAvatarState(Guid.CreateVersion7(), null));
        ZaloMediaRehoster rehoster = new(new MediaRehoster(
            new GuardedMediaDownloader(["zadn.vn"], 1024, TimeSpan.FromSeconds(5), MediaSniffer.SniffContentType, new ScriptedHandler(), (_, _) => Task.FromResult(new[] { IPAddress.Parse("8.8.8.8") })),
            Substitute.For<IMediaBlobStore>(),
            Substitute.For<IMediaObjectStore>(),
            TimeProvider.System,
            NullLogger.Instance));
        ZaloAvatarRefresher avatars = new(avatarStore, api, rehoster, TimeProvider.System, NullLogger.Instance);
        ZaloInboundMapper mapper = new(store, NullLogger.Instance, TestData.Recalls(), avatars: avatars, groups: new ZaloGroupDirectory(api, TimeProvider.System, NullLogger.Instance));
        ZaloSession session = TestData.Session(TestData.Material());
        Guid account = Guid.CreateVersion7();
        using SemaphoreSlim profileRead = new(0);
        api.When(static a => a.GetUserProfileAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<System.Threading.CancellationToken>()))
            .Do(_ => profileRead.Release());
        using System.Threading.CancellationTokenSource cts = new();
        Task worker = avatars.RunAsync(cts.Token);

        // The direct message is the positive control: its avatar check must reach the profile API, the group's must not.
        _ = await mapper.HandleAsync(OrganizationId.NewVersion7(), account, TestData.Message("g-1", ZaloThreadType.Group) with { ThreadId = "grp-9" }, default, session).ConfigureAwait(true);
        _ = await mapper.HandleAsync(OrganizationId.NewVersion7(), account, TestData.Message("d-1"), default, session).ConfigureAwait(true);
        Assert.True(await profileRead.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true), "Timed out waiting for the profile read.");

        await cts.CancelAsync().ConfigureAwait(true);
        await worker.ConfigureAwait(true);

        // The queue is FIFO and the group frame went in first: had it queued a check, its call would precede the direct one.
        _ = api.Received(1).GetUserProfileAsync(Arg.Any<ZaloSession>(), "thread-1", Arg.Any<System.Threading.CancellationToken>());
        _ = api.DidNotReceive().GetUserProfileAsync(Arg.Any<ZaloSession>(), "grp-9", Arg.Any<System.Threading.CancellationToken>());
    }

    private static (ZaloAvatarRefresher Avatars, IContactAvatarStore Store, IZaloSessionApi Api) GroupAvatarRig(string? avatarUrl)
    {
        IZaloSessionApi api = Substitute.For<IZaloSessionApi>();
        _ = api.GetAllGroupsAsync(Arg.Any<ZaloSession>(), Arg.Any<System.Threading.CancellationToken>())
            .Returns([new ZaloGroupInfo("thread-1", "Nhóm bán hàng", avatarUrl, 42, "o")]);
        IContactAvatarStore avatarStore = Substitute.For<IContactAvatarStore>();
        if (avatarUrl is not null)
        {
            _ = avatarStore.GetContactAvatarStateAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<System.Threading.CancellationToken>())
                .Returns(new ContactAvatarState(Guid.CreateVersion7(), ZaloAvatarRefresher.HashSource(avatarUrl)));
        }

        ZaloMediaRehoster rehoster = new(new MediaRehoster(
            new GuardedMediaDownloader(["zadn.vn"], 1024, TimeSpan.FromSeconds(5), MediaSniffer.SniffContentType, new ScriptedHandler(), (_, _) => Task.FromResult(new[] { IPAddress.Parse("8.8.8.8") })),
            Substitute.For<IMediaBlobStore>(),
            Substitute.For<IMediaObjectStore>(),
            TimeProvider.System,
            NullLogger.Instance));
        return (new ZaloAvatarRefresher(avatarStore, api, rehoster, TimeProvider.System, NullLogger.Instance), avatarStore, api);
    }

    /// <summary>
    /// Queues a marker contact and waits until the worker looks it up. The queue is FIFO, so every job queued before it has then run.
    /// </summary>
    private static async Task FenceQueueAsync(ZaloAvatarRefresher avatars, IContactAvatarStore store, OrganizationId organization, Guid account, ZaloSession session, string marker)
    {
        TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        store.When(s => s.GetContactAvatarStateAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), marker, Arg.Any<System.Threading.CancellationToken>()))
            .Do(_ => reached.TrySetResult());
        Assert.True(avatars.Enqueue(organization, account, marker, session));
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
    }

    [Fact]
    public async Task GroupEvent_WithAvatarInTheDirectory_EnqueuesOneGroupAvatarJob()
    {
        (IInboundEventStore store, _) = CapturingStore();
        (ZaloAvatarRefresher avatars, IContactAvatarStore avatarStore, IZaloSessionApi api) = GroupAvatarRig("https://s120-ava-talk.zadn.vn/g/1.jpg?ts=1");
        ZaloInboundMapper mapper = new(store, NullLogger.Instance, TestData.Recalls(), avatars: avatars, groups: new ZaloGroupDirectory(api, TimeProvider.System, NullLogger.Instance));
        ZaloSession session = TestData.Session(TestData.Material());
        OrganizationId organization = OrganizationId.NewVersion7();
        Guid account = Guid.CreateVersion7();
        using System.Threading.CancellationTokenSource cts = new();
        Task worker = avatars.RunAsync(cts.Token);

        _ = await mapper.HandleAsync(organization, account, TestData.Message(type: ZaloThreadType.Group), default, session).ConfigureAwait(true);
        await FenceQueueAsync(avatars, avatarStore, organization, account, session, "fence-1").ConfigureAwait(true);
        _ = await mapper.HandleAsync(organization, account, TestData.Message(type: ZaloThreadType.Group), default, session).ConfigureAwait(true);
        await FenceQueueAsync(avatars, avatarStore, organization, account, session, "fence-2").ConfigureAwait(true);
        await cts.CancelAsync().ConfigureAwait(true);
        await worker.ConfigureAwait(true);

        _ = avatarStore.Received(1).GetContactAvatarStateAsync(organization, account, "group:thread-1", Arg.Any<System.Threading.CancellationToken>());
        _ = api.DidNotReceive().GetUserProfileAsync(Arg.Any<ZaloSession>(), Arg.Is<string>(static id => !id.StartsWith("fence-", StringComparison.Ordinal)), Arg.Any<System.Threading.CancellationToken>());
    }

    [Fact]
    public async Task GroupEvent_WithoutAvatar_EnqueuesNothing()
    {
        (IInboundEventStore store, _) = CapturingStore();
        (ZaloAvatarRefresher avatars, IContactAvatarStore avatarStore, IZaloSessionApi api) = GroupAvatarRig(null);
        ZaloInboundMapper mapper = new(store, NullLogger.Instance, TestData.Recalls(), avatars: avatars, groups: new ZaloGroupDirectory(api, TimeProvider.System, NullLogger.Instance));
        ZaloSession session = TestData.Session(TestData.Material());
        OrganizationId organization = OrganizationId.NewVersion7();
        Guid account = Guid.CreateVersion7();
        using System.Threading.CancellationTokenSource cts = new();
        Task worker = avatars.RunAsync(cts.Token);

        _ = await mapper.HandleAsync(organization, account, TestData.Message(type: ZaloThreadType.Group), default, session).ConfigureAwait(true);
        await FenceQueueAsync(avatars, avatarStore, organization, account, session, "fence-1").ConfigureAwait(true);
        await cts.CancelAsync().ConfigureAwait(true);
        await worker.ConfigureAwait(true);

        _ = avatarStore.DidNotReceive().GetContactAvatarStateAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Is<string>(static key => !key.StartsWith("fence-", StringComparison.Ordinal)), Arg.Any<System.Threading.CancellationToken>());
    }

    [Fact]
    public async Task GroupEvent_WithoutRefresher_StillEnqueuesTheInboundEvent()
    {
        (IInboundEventStore store, Func<string?> captured) = CapturingStore();
        (_, _, IZaloSessionApi api) = GroupAvatarRig("https://s120-ava-talk.zadn.vn/g/1.jpg?ts=1");
        ZaloInboundMapper mapper = new(store, NullLogger.Instance, TestData.Recalls(), avatars: null, groups: new ZaloGroupDirectory(api, TimeProvider.System, NullLogger.Instance));

        InboundOutcome outcome = await mapper
            .HandleAsync(OrganizationId.NewVersion7(), Guid.CreateVersion7(), TestData.Message(type: ZaloThreadType.Group), default, TestData.Session(TestData.Material()))
            .ConfigureAwait(true);

        Assert.Equal(InboundOutcome.Enqueued, outcome);
        Assert.NotNull(captured());
    }

    [Fact]
    public async Task DirectEvent_StillEnqueuesTheContactAvatar_NotTheGroupPath()
    {
        (IInboundEventStore store, _) = CapturingStore();
        (ZaloAvatarRefresher avatars, IContactAvatarStore avatarStore, IZaloSessionApi api) = GroupAvatarRig("https://s120-ava-talk.zadn.vn/g/1.jpg?ts=1");
        _ = api.GetUserProfileAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<System.Threading.CancellationToken>())
            .Returns(new ZaloUserProfile("thread-1", "X", string.Empty));
        ZaloInboundMapper mapper = new(store, NullLogger.Instance, TestData.Recalls(), avatars: avatars, groups: new ZaloGroupDirectory(api, TimeProvider.System, NullLogger.Instance));
        ZaloSession session = TestData.Session(TestData.Material());
        OrganizationId organization = OrganizationId.NewVersion7();
        Guid account = Guid.CreateVersion7();
        using System.Threading.CancellationTokenSource cts = new();
        Task worker = avatars.RunAsync(cts.Token);

        _ = await mapper.HandleAsync(organization, account, TestData.Message(), default, session).ConfigureAwait(true);
        await FenceQueueAsync(avatars, avatarStore, organization, account, session, "fence-1").ConfigureAwait(true);
        await cts.CancelAsync().ConfigureAwait(true);
        await worker.ConfigureAwait(true);

        _ = avatarStore.Received(1).GetContactAvatarStateAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), "thread-1", Arg.Any<System.Threading.CancellationToken>());
        _ = api.Received(1).GetUserProfileAsync(Arg.Any<ZaloSession>(), "thread-1", Arg.Any<System.Threading.CancellationToken>());
    }
}
