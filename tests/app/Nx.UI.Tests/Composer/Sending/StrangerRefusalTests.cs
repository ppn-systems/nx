// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Omnichannel.Messages;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Composer.Sending;

/// <summary>A text message a stranger refuses for good stays in its room as failed.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class StrangerRefusalTests
{
    private static readonly Guid s_first = Guid.Parse("01930000-0000-7000-8000-00000000c001");
    private static readonly Guid s_second = Guid.Parse("01930000-0000-7000-8000-00000000c002");
    private static readonly DateTimeOffset s_now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);

    private readonly LocalizationService _loc = new();
    private readonly TaskCompletionSource<ChatMessageItem> _answer = new();
    private readonly IWorkspaceSession _session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);

    [Fact]
    public Task RefusedWithTheRoomOpen_ShowsTheNoticeAndTheFailedMessage() => this.RunAsync(async vm =>
    {
        Task send = TypeAndSendAsync(vm, "Xin chào");

        this.Refuse();
        await send.ConfigureAwait(true);

        Assert.Equal(_loc.StrangerMessageBlockedNotice, vm.Room.Relationship.StrangerBannerText);
        AssertFailedRow(vm, "Xin chào");
    });

    [Fact]
    public Task RefusedAfterAChangeOfRoom_KeepsTheFailedMessageInItsRoomOnly() => this.RunAsync(async vm =>
    {
        Task send = TypeAndSendAsync(vm, "Xin chào");
        await vm.SelectRoomAsync(s_second).ConfigureAwait(true);

        this.Refuse();
        await send.ConfigureAwait(true);

        Assert.NotEqual(_loc.StrangerMessageBlockedNotice, vm.Room.Relationship.StrangerBannerText);
        Assert.Empty(Rows(vm));
        await vm.SelectRoomAsync(s_first).ConfigureAwait(true);
        AssertFailedRow(vm, "Xin chào");
    });

    private static IEnumerable<MessageEntryViewModel> Rows(WorkspaceViewModel vm)
        => vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>();

    private static void AssertFailedRow(WorkspaceViewModel vm, string body)
    {
        MessageEntryViewModel row = Assert.Single(Rows(vm));
        Assert.Equal(body, row.Message.Body);
        Assert.Equal(MessageDeliveryState.Failed, row.Message.DeliveryState);
    }

    private static Task TypeAndSendAsync(WorkspaceViewModel vm, string text)
    {
        vm.MessageComposer.ComposerText = text;
        return vm.MessageComposer.SendMessageCommand.ExecuteAsync(null);
    }

    private static ConversationRoomItem Stranger(Guid roomId, string title) => new()
    {
        RoomId = roomId,
        Section = WorkspaceSection.InternalChat,
        Kind = ConversationKind.Direct,
        PeerMemberId = Guid.CreateVersion7(),
        IsStranger = true,
        Title = title,
        LastActivityAtUtc = s_now,
    };

    // The answer to the one send: a refusal that cannot pass, as the session returns it.
    private void Refuse() => _answer.SetResult(new ChatMessageItem
    {
        MessageId = _clientMessageId,
        ClientMessageId = _clientMessageId,
        RoomId = s_first,
        RoomSeq = 0,
        SenderId = ChannelSessionFixture.Me,
        SenderName = "Tôi",
        IsMine = true,
        Body = "Xin chào",
        DeliveryState = MessageDeliveryState.Failed,
        CreatedAtUtc = s_now,
    });

    private Guid _clientMessageId;

    private async Task RunAsync(Func<WorkspaceViewModel, Task> body)
    {
        IReadOnlyList<ConversationRoomItem> rooms = [Stranger(s_first, "An"), Stranger(s_second, "Bình")];
        _ = _session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = _session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = _session.LoadKeptMessagesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<KeptMessage>>([]));
        _ = _session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
        IRoomPresenceSource presence = Substitute.For<IRoomPresenceSource>();
        _ = _session.Presence.Returns(presence);
        _ = _session.SendMessageAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<QuoteReplyPreview?>(), Arg.Any<bool>(),
                Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _clientMessageId = call.ArgAt<Guid>(1);
                return _answer.Task;
            });

        WorkspaceViewModel vm = new(_session, new FakeSynchronousUIDispatcher(), _loc, new FakeFilePickerService(), new FakeTimeProvider(s_now));
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.SelectRoomAsync(s_first).ConfigureAwait(true);
            await body(vm).ConfigureAwait(true);
        }
    }
}
