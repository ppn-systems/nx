// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Timeline;

/// <summary>Every display path shows the localized text, never the raw connector token.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; the view model is disposed via await using.")]
public sealed class ChannelPlaceholderBodyCallSiteTests
{
    private const string Token = "[call.missed]";
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000f501");
    private static readonly Guid s_peer = Guid.Parse("01930000-0000-7000-8000-00000000f511");
    private static readonly Guid s_message = Guid.Parse("01930000-0000-7000-8000-00000000f5a1");
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 13, 30, 0, TimeSpan.Zero);

    private static string Shown(LocalizationService loc) => loc.Get("ChannelBodyCallMissed");

    [Fact]
    public async Task Timeline_Bubble_ShowsLocalizedTextNotToken()
    {
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness.CreateAsync(Incoming(s_message, Token), ChannelKind.ZaloPersonal).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            MessageEntryViewModel entry = h.Entry();
            Assert.Equal("Cuộc gọi nhỡ", Shown(h.Loc));
            Assert.Equal(Shown(h.Loc), entry.Model.Content.ShownBody);
            Assert.Equal(Shown(h.Loc), entry.PlaceholderText);
            Assert.True(entry.IsPlaceholderBody);
            Assert.False(entry.HasVisibleBodyText);
            Assert.False(entry.HasCopyableText);
            Assert.Empty(entry.BodySpans);
            Assert.DoesNotContain(Token, entry.AccessibleSummary, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Timeline_InternalRoom_KeepsTypedToken()
    {
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness.CreateAsync(Incoming(s_message, Token), kind: null).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            MessageEntryViewModel entry = h.Entry();
            Assert.False(entry.IsPlaceholderBody);
            Assert.Equal(Token, entry.Model.Content.ShownBody);
            Assert.True(entry.HasVisibleBodyText);
        }
    }

    [Fact]
    public async Task Timeline_ReplyQuote_ShowsLocalizedTextNotToken()
    {
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness.CreateAsync(Incoming(s_message, Token), ChannelKind.ZaloPersonal).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Guid replyId = Guid.Parse("01930000-0000-7000-8000-00000000f5a2");
            h.Raise(Incoming(replyId, "ok", seq: 2) with { QuoteReply = new QuoteReplyPreview(s_message, "Khách", Token) });
            MessageEntryViewModel reply = h.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single(m => m.MessageId == replyId);
            Assert.Equal(Shown(h.Loc), reply.QuoteSnippet);
        }
    }

    [Fact]
    public async Task RoomListPreview_ShowsLocalizedTextNotToken()
    {
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness.CreateAsync(Incoming(s_message, "xin chào"), ChannelKind.ZaloPersonal).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Raise(Incoming(Guid.Parse("01930000-0000-7000-8000-00000000f5a3"), Token, seq: 2));
            string preview = h.Vm.ConversationList.Conversations.Single().PreviewText;
            Assert.Equal(Shown(h.Loc), preview);
            Assert.DoesNotContain(Token, preview, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task PinnedPreview_ShowsLocalizedTextNotToken()
    {
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness.CreateAsync(Incoming(s_message, Token), ChannelKind.ZaloPersonal).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            IRelayCommand? pin = h.Entry().TogglePinCommand;
            Assert.NotNull(pin);
            await ((IAsyncRelayCommand)pin).ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal(Shown(h.Loc), h.Vm.Room.PinnedBannerText);
        }
    }

    [Fact]
    public void ShareModal_SourcePreview_ShowsLocalizedTextNotToken()
    {
        LocalizationService loc = new();
        ShareMessageModalViewModel vm = new(loc, (_, _, _) => Task.CompletedTask);
        ConversationRoomItem external = new() { RoomId = s_room, Section = WorkspaceSection.Omnichannel, Kind = ConversationKind.Direct, ExternalChannel = ChannelKind.ZaloPersonal, Title = "Khách" };
        ConversationRoomItem internalRoom = external with { RoomId = Guid.CreateVersion7(), Section = WorkspaceSection.InternalChat, ExternalChannel = null, Title = "Team" };

        vm.Open(Incoming(s_message, Token), [external, internalRoom], []);
        Assert.Equal(Shown(loc), vm.SourcePreviewText);

        vm.Open(Incoming(s_message, Token) with { RoomId = internalRoom.RoomId }, [external, internalRoom], []);
        Assert.Equal(Token, vm.SourcePreviewText);
    }

    [Fact]
    public void MessageDetails_Body_ShowsLocalizedTextNotToken()
    {
        LocalizationService loc = new();
        MessageDetailsModalViewModel vm = new(loc, _ => "Khách", null, _ => ChannelKind.ZaloPersonal);
        vm.Show(Incoming(s_message, Token));
        Assert.Equal(Shown(loc), vm.Body);

        MessageDetailsModalViewModel internalVm = new(loc, _ => "Team", null, _ => null);
        internalVm.Show(Incoming(s_message, Token));
        Assert.Equal(Token, internalVm.Body);
    }

    [Fact]
    public async Task SidebarSearchSnippet_ShowsLocalizedTextNotToken()
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
        FakeTimeProvider time = new(s_now);
        FakeActiveRoomContext context = new();
        ConversationRoomItem room = new() { RoomId = s_room, Section = WorkspaceSection.InternalChat, Kind = ConversationKind.Direct, ExternalChannel = ChannelKind.ZaloPersonal, Title = "Khách" };
        MessageJumpCoordinator jump = new(context, _ => Task.CompletedTask, _ => true, (_, _, _) => Task.FromResult((OpStatus.Ok, true)));
        LocalizationService loc = new();
        SidebarMessageSearchViewModel vm = new(session, loc, time, jump, id => id == s_room ? room : null, () => WorkspaceSection.InternalChat);
        _ = session.SearchRoomMessagesAsync(Guid.Empty, "call", null, null, null, SidebarMessageSearchViewModel.PageSize, null, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new MessageSearchPage(OpStatus.Ok, [Incoming(s_message, Token)])));

        vm.SetQuery("call");
        time.Advance(SidebarMessageSearchViewModel.Debounce);
        await vm.Settled.ConfigureAwait(true);

        SidebarMessageHitViewModel hit = Assert.Single(vm.Results);
        string text = hit.SnippetBefore + hit.SnippetMatch + hit.SnippetAfter;
        Assert.Contains(Shown(loc), text, StringComparison.Ordinal);
        Assert.DoesNotContain(Token, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InChatSearchHit_ShowsLocalizedTextNotToken()
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
        FakeActiveRoomContext context = new()
        {
            ActiveRoomId = s_room,
            ActiveRoom = new ConversationRoomItem { RoomId = s_room, Section = WorkspaceSection.Omnichannel, Kind = ConversationKind.Direct, ExternalChannel = ChannelKind.ZaloPersonal, Title = "Khách" },
        };
        MessageJumpCoordinator jump = new(context, _ => Task.CompletedTask, _ => true, (_, _, _) => Task.FromResult((OpStatus.Ok, true)));
        LocalizationService loc = new();
        RoomInChatSearchViewModel vm = new(session, loc, new FakeTimeProvider(s_now), context, jump, () => []);
        _ = session.SearchRoomMessagesAsync(s_room, "call", null, null, null, Arg.Any<int>(), Arg.Any<MessageSearchCursor?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new MessageSearchPage(OpStatus.Ok, [Incoming(s_message, Token)])));
        vm.Query = "call";

        await vm.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);

        RoomSearchHitViewModel row = Assert.Single(vm.Results);
        Assert.Equal(Shown(loc), row.Snippet);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PinnedBanner_OnRoomOpen_MapsSnapshotPreviewOnlyInExternalRooms(bool external)
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
        _ = session.Account.Returns(new ServerAccountDescriptor
        {
            ScopeKey = "0123456789abcdef",
            Server = new PinnedServerEndpoint
            {
                HostKey = "chat.example.test:443",
                WebSocketUrl = "wss://chat.example.test/ws/",
                ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
            },
            OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
            OrganizationName = "Organization",
            OrganizationSlug = "organization",
            MemberId = Guid.Parse("01930000-0000-7000-8000-00000000f510"),
            DisplayName = "Tôi",
        });
        _ = session.OmnichannelPermissions.Returns(OmnichannelPermissionSet.Create([OmnichannelPermissions.Read]));
        ConversationRoomItem room = new()
        {
            RoomId = s_room,
            Section = external ? WorkspaceSection.Omnichannel : WorkspaceSection.InternalChat,
            Kind = external ? ConversationKind.Direct : ConversationKind.PublicChannel,
            ExternalChannel = external ? ChannelKind.ZaloPersonal : null,
            Title = "Khách",
            LastSeq = 1,
            LastReadSeq = 1,
            LastActivityAtUtc = s_now,
            PinnedMessageId = s_message,
            PinnedMessagePreview = Token,
        };
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadMessagesAsync(s_room, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([Incoming(s_message, Token)]));
        _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
        LocalizationService loc = new();
        WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), loc, new InMemoryFilePickerService(), new FakeTimeProvider(s_now));
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            if (external)
            {
                vm.Navigation.ActiveSection = WorkspaceSection.Omnichannel;
            }

            await vm.SelectRoomAsync(s_room).ConfigureAwait(true);

            Assert.True(vm.Room.HasPinnedBanner);
            Assert.Equal(external ? Shown(loc) : Token, vm.Room.PinnedBannerText);
        }
    }

    [Fact]
    public async Task RoomListPreview_InternalRoom_KeepsTypedToken()
    {
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness.CreateAsync(Incoming(s_message, "xin chào"), kind: null).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            h.Raise(Incoming(Guid.Parse("01930000-0000-7000-8000-00000000f5a3"), Token, seq: 2));
            Assert.Equal(Token, h.Vm.ConversationList.Conversations.Single().PreviewText);
        }
    }

    [Fact]
    public async Task PinnedToggle_InternalRoom_KeepsTypedToken()
    {
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness.CreateAsync(Incoming(s_message, Token), kind: null).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            await ((IAsyncRelayCommand)h.Entry().TogglePinCommand!).ExecuteAsync(null).ConfigureAwait(true);
            Assert.Equal(Token, h.Vm.Room.PinnedBannerText);
        }
    }

    [Fact]
    public async Task SidebarSearchSnippet_InternalRoom_KeepsTypedToken()
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
        FakeTimeProvider time = new(s_now);
        ConversationRoomItem room = new() { RoomId = s_room, Section = WorkspaceSection.InternalChat, Kind = ConversationKind.PublicChannel, Title = "Team" };
        MessageJumpCoordinator jump = new(new FakeActiveRoomContext(), _ => Task.CompletedTask, _ => true, (_, _, _) => Task.FromResult((OpStatus.Ok, true)));
        SidebarMessageSearchViewModel vm = new(session, new LocalizationService(), time, jump, id => id == s_room ? room : null, () => WorkspaceSection.InternalChat);
        _ = session.SearchRoomMessagesAsync(Guid.Empty, "call", null, null, null, SidebarMessageSearchViewModel.PageSize, null, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new MessageSearchPage(OpStatus.Ok, [Incoming(s_message, Token)])));

        vm.SetQuery("call");
        time.Advance(SidebarMessageSearchViewModel.Debounce);
        await vm.Settled.ConfigureAwait(true);

        SidebarMessageHitViewModel hit = Assert.Single(vm.Results);
        Assert.Equal(Token, hit.SnippetBefore + hit.SnippetMatch + hit.SnippetAfter);
    }

    [Fact]
    public async Task InChatSearchHit_InternalRoom_KeepsTypedToken()
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
        FakeActiveRoomContext context = new()
        {
            ActiveRoomId = s_room,
            ActiveRoom = new ConversationRoomItem { RoomId = s_room, Section = WorkspaceSection.InternalChat, Kind = ConversationKind.PublicChannel, Title = "Team" },
        };
        MessageJumpCoordinator jump = new(context, _ => Task.CompletedTask, _ => true, (_, _, _) => Task.FromResult((OpStatus.Ok, true)));
        RoomInChatSearchViewModel vm = new(session, new LocalizationService(), new FakeTimeProvider(s_now), context, jump, () => []);
        _ = session.SearchRoomMessagesAsync(s_room, "call", null, null, null, Arg.Any<int>(), Arg.Any<MessageSearchCursor?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new MessageSearchPage(OpStatus.Ok, [Incoming(s_message, Token)])));
        vm.Query = "call";

        await vm.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.Equal(Token, Assert.Single(vm.Results).Snippet);
    }

    private static ChatMessageItem Incoming(Guid id, string body, long seq = 1)
        => new()
        {
            MessageId = id,
            RoomId = s_room,
            RoomSeq = seq,
            SenderId = s_peer,
            SenderName = "Khách",
            IsMine = false,
            Body = body,
            DeliveryState = MessageDeliveryState.Sent,
            CreatedAtUtc = s_now.AddMinutes(-5 + seq),
        };
}
