// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.ViewModels.Timeline;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests;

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
            Assert.Equal(Shown(h.Loc), entry.Body);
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
            Assert.Equal(Token, entry.Body);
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
            MessageEntryViewModel reply = h.Vm.TimelineEntries.OfType<MessageEntryViewModel>().Single(m => m.MessageId == replyId);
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
            string preview = h.Vm.Conversations.Single().PreviewText;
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
            Assert.Equal(Shown(h.Loc), h.Vm.PinnedBannerText);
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
        MessageJumpCoordinator jump = new(context, _ => Task.CompletedTask, _ => true, (_, _) => Task.FromResult(false));
        LocalizationService loc = new();
        SidebarMessageSearchViewModel vm = new(session, loc, time, jump, id => id == s_room ? room : null, () => WorkspaceSection.InternalChat, () => { });
        _ = session.SearchRoomMessagesAsync(Guid.Empty, "call", null, null, null, SidebarMessageSearchViewModel.PageSize, null, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([Incoming(s_message, Token)]));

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
        MessageJumpCoordinator jump = new(context, _ => Task.CompletedTask, _ => true, (_, _) => Task.FromResult(false));
        LocalizationService loc = new();
        RoomInChatSearchViewModel vm = new(session, loc, new FakeTimeProvider(s_now), context, jump);
        _ = session.SearchRoomMessagesAsync(s_room, "call", null, null, null, Arg.Any<int>(), Arg.Any<MessageSearchCursor?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([Incoming(s_message, Token)]));
        vm.Query = "call";

        await vm.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);

        RoomSearchHitViewModel row = Assert.Single(vm.Results);
        Assert.Equal(Shown(loc), row.Snippet);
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
