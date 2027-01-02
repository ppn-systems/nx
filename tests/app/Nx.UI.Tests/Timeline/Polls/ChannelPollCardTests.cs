// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.UI.Components.Views.Timeline.Polls;
using Nx.UI.Core.Channels;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.Polls;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Timeline.Polls;

/// <summary>The card of a poll of a platform's group: what it shows, and the one request it makes, only when asked.</summary>
[Collection("Headless")]
public sealed class ChannelPollCardTests
{
    private static readonly Guid s_message = Guid.Parse("01930000-0000-7000-8000-0000000000d1");
    private static readonly Guid s_peer = Guid.Parse("01930000-0000-7000-8000-0000000000d2");
    private static readonly DateTimeOffset s_now = new(2026, 12, 23, 8, 0, 0, TimeSpan.Zero);

    private static ChannelPollItem Poll(int version = 1, int options = 2, bool outdated = false) => new()
    {
        Options = [.. Enumerable.Range(0, options).Select(static i => new ChannelPollOptionItem($"Phương án {i}", i == 0 ? 3 : 1, i == 0))],
        RefreshedAtUtc = options == 0 ? null : s_now,
        IsOutdated = outdated,
        Version = version,
    };

    private static ChatMessageItem Asking(ChannelPollItem poll, Guid? id = null, long seq = 1) => new()
    {
        MessageId = id ?? s_message,
        ClientMessageId = Guid.CreateVersion7(),
        RoomId = PhoneRoom.Room,
        RoomSeq = seq,
        SenderId = s_peer,
        SenderName = "A",
        IsFromCustomer = true,
        Body = "Ăn gì?",
        CreatedAtUtc = s_now,
        ChannelPoll = poll,
    };

    private static ConversationRoomItem Group(ConversationRoomItem room)
        => room with { ExternalChannel = ChannelKind.ZaloPersonal, Section = WorkspaceSection.Omnichannel, IsGroup = true };

    private static IWorkspaceSession Session(bool canRead = true)
    {
        IWorkspaceSession session = TestSessions.Substitute();
        _ = session.ConnectionState.Returns(WorkspaceConnectionState.Connected);
        _ = session.ChannelPolls.CanReadChannelPolls.Returns(canRead);
        _ = session.ChannelPolls.RefreshChannelPollAsync(default, default, default).ReturnsForAnyArgs(Task.FromResult(new ChannelPollRefresh(OpStatus.Ok)));
        return session;
    }

    private static Task<WorkspaceViewModel> OpenAsync(IWorkspaceSession session, params ChatMessageItem[] messages)
        => PhoneRoom.OpenAsync(messages, compact: false, session, Group);

    private static MessageEntryViewModel Row(WorkspaceViewModel vm)
        => vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single(r => r.MessageId == s_message);

    private static ChannelPollCardViewModel Card(WorkspaceViewModel vm) => Row(vm).ChannelPoll!;

    private static void Push(IWorkspaceSession session, ChannelPollItem poll)
        => session.ChannelPolls.ChannelPollChanged += Raise.Event<Action<Guid, Guid, ChannelPollItem>>(PhoneRoom.Room, s_message, poll);

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The view host disposes the view model.")]
    public async Task TheCard_ShowsTheOptionsReadAndTheButton()
    {
        IWorkspaceSession session = Session();
        await ConversationViewHost.RunAsync(() => OpenAsync(session, Asking(Poll())), host =>
        {
            WorkspaceViewModel vm = host.Workspace;
            PhoneRoom.AddTheme(host.Window);
            host.Pump();
            ChannelPollCardView card = host.View.GetVisualDescendants().OfType<ChannelPollCardView>().Single(static c => c.IsEffectivelyVisible);
            string[] texts = [.. card.GetVisualDescendants().OfType<TextBlock>().Where(static t => t.IsEffectivelyVisible).Select(static t => t.Text ?? string.Empty)];
            Assert.Contains("Phương án 0", texts);
            Assert.Contains(string.Format(vm.L.ActiveCulture, vm.L.Get("ChannelPollCount"), 3), texts);
            Assert.Contains(vm.L.Get("ChannelPollRefresh"), texts);
            Assert.Contains(string.Format(vm.L.ActiveCulture, vm.L.Get("ChannelPollTitle"), vm.L.Get(ChannelPresentationTable.For(ChannelKind.ZaloPersonal).NameKey)), texts);
            Assert.DoesNotContain(vm.L.Get("ChannelPollNotRead"), texts);
            return Task.CompletedTask;
        }, width: 1280).ConfigureAwait(true);
    }

    [SingleThreadFact]
    public async Task TheBarIsTheShareOfAllChoices_AndTenOptionsShowUntilAskedForMore()
    {
        IWorkspaceSession session = Session();
        WorkspaceViewModel vm = await OpenAsync(session, Asking(Poll(options: 12))).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.Equal(10, Card(vm).Options.Count);
            Assert.True(Card(vm).CanShowMore);
            Assert.Equal(3d * 100 / 14, Card(vm).Options[0].Share, 6);
            Assert.True(Card(vm).Options[0].IsChosen);

            Card(vm).ShowMoreCommand.Execute(null);

            Assert.Equal(12, Card(vm).Options.Count);
            Assert.False(Card(vm).CanShowMore);
        }
    }

    [SingleThreadFact]
    public async Task NothingIsAskedFor_WhenARoomIsOpenedOrTheConnectionComesBack()
    {
        IWorkspaceSession session = Session();
        ChatMessageItem[] messages = [.. Enumerable.Range(1, 49).Select(i => Asking(Poll(options: 0), Guid.CreateVersion7(), i)), Asking(Poll(options: 0), seq: 50)];
        WorkspaceViewModel vm = await OpenAsync(session, messages).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            ISessionConnectionWorkspaceSession connection = session;
            Assert.True(Card(vm).IsNotRead);

            _ = connection.ConnectionState.Returns(WorkspaceConnectionState.Reconnecting);
            connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Reconnecting);
            Assert.False(Card(vm).CanRead);

            _ = connection.ConnectionState.Returns(WorkspaceConnectionState.Connected);
            connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);
            Assert.True(Card(vm).CanRead);

            _ = await session.ChannelPolls.DidNotReceiveWithAnyArgs().RefreshChannelPollAsync(default, default, default).ConfigureAwait(true);
        }
    }

    [SingleThreadFact]
    public async Task WithoutTheFeature_TheCardHasNoButton()
    {
        WorkspaceViewModel vm = await OpenAsync(Session(canRead: false), Asking(Poll(options: 0))).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.False(Card(vm).CanRead);
            Assert.True(Card(vm).IsNotRead);
        }
    }

    [SingleThreadFact]
    public async Task TheButtonIsOffWhileARead_AndAFailedOneSaysSo_AlsoOnARowBuiltAgain()
    {
        IWorkspaceSession session = Session();
        TaskCompletionSource<bool> finished = new();
        _ = session.ChannelPolls.RefreshChannelPollAsync(default, default, default).ReturnsForAnyArgs(Task.FromResult(new ChannelPollRefresh(OpStatus.Ok, finished.Task)));
        WorkspaceViewModel vm = await OpenAsync(session, Asking(Poll())).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Task pressed = Card(vm).ReadCommand.ExecuteAsync(null);
            Assert.False(Card(vm).ReadCommand.CanExecute(null));

            // The same version arrives outdated: the row is built again and the read is still on its way.
            Push(session, Poll(outdated: true));
            Assert.True(Card(vm).IsOutdated);
            Assert.False(Card(vm).ReadCommand.CanExecute(null));

            finished.SetResult(false);
            await pressed.ConfigureAwait(true);

            Assert.True(Card(vm).ReadCommand.CanExecute(null));
            Assert.Equal(string.Format(vm.L.ActiveCulture, vm.L.Get("ChannelPollFailed"), vm.L.Get(ChannelPresentationTable.For(ChannelKind.ZaloPersonal).NameKey)), Card(vm).NoticeText);

            // A newer read answers what was said.
            Push(session, Poll(version: 2));
            Assert.False(Card(vm).HasNotice);
        }
    }

    [SingleThreadTheory]
    [InlineData(OpStatus.Ok, "ChannelPollTooSoon")]
    [InlineData(OpStatus.RateLimited, "ChannelPollTooSoon")]
    [InlineData(OpStatus.Unavailable, "ChannelPollFailed")]
    public async Task AnAnswerWithoutARead_SaysWhy(OpStatus status, string key)
    {
        IWorkspaceSession session = Session();
        _ = session.ChannelPolls.RefreshChannelPollAsync(default, default, default).ReturnsForAnyArgs(Task.FromResult(new ChannelPollRefresh(status)));
        WorkspaceViewModel vm = await OpenAsync(session, Asking(Poll())).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            await Card(vm).ReadCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(string.Format(vm.L.ActiveCulture, vm.L.Get(key), vm.L.Get(ChannelPresentationTable.For(ChannelKind.ZaloPersonal).NameKey)), Card(vm).NoticeText);
        }
    }

    [SingleThreadFact]
    public async Task AnOlderState_NeverReplacesANewerOne()
    {
        IWorkspaceSession session = Session();
        WorkspaceViewModel vm = await OpenAsync(session, Asking(Poll(version: 5, options: 3))).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Push(session, Poll(version: 4, options: 2, outdated: true));

            Assert.Equal(3, Card(vm).Options.Count);
            Assert.False(Card(vm).IsOutdated);

            Push(session, Poll(version: 5, options: 3, outdated: true));
            Assert.True(Card(vm).IsOutdated);

            // A snapshot of the same version read before the mark does not take it back.
            Push(session, Poll(version: 5, options: 3));
            Assert.True(Card(vm).IsOutdated);
        }
    }

    [SingleThreadFact]
    public async Task APlatformPoll_CannotBeEditedForwardedOrQuoted()
    {
        WorkspaceViewModel vm = await OpenAsync(Session(), Asking(Poll())).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Assert.False(Row(vm).CanReply);
            Assert.False(Row(vm).CanShare);
            Assert.Null(Row(vm).EditMessageCommand);
        }
    }

    // A session of an agent who may vote: connected, holding handle and assign.
    private static IWorkspaceSession Actor()
    {
        IWorkspaceSession session = Session();
        _ = session.ChannelPolls.CanActOnChannelPolls.Returns(true);
        _ = session.OmnichannelPermissions.Returns(OmnichannelPermissionSet.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle, OmnichannelPermissions.Assign));
        return session;
    }

    [SingleThreadFact]
    public async Task MarkingSendsNothing_AndOnePressOfSendIsOneVoteWithTheWholeChoice()
    {
        IWorkspaceSession session = Actor();
        _ = session.ChannelPolls.VoteChannelPollAsync(default, default, default, default!, default).ReturnsForAnyArgs(Task.FromResult(ChannelPollActResult.Done));
        WorkspaceViewModel vm = await OpenAsync(session, Asking(Poll())).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            for (int tap = 0; tap < 9; tap++)
            {
                Card(vm).Options[1].Toggle!.Execute(null);
            }

            _ = await session.ChannelPolls.DidNotReceiveWithAnyArgs().VoteChannelPollAsync(default, default, default, default!, default).ConfigureAwait(true);
            Assert.True(Card(vm).ShowsSend);

            await Card(vm).SendCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await session.ChannelPolls.Received(1).VoteChannelPollAsync(
                PhoneRoom.Room,
                s_message,
                1,
                Arg.Is<IReadOnlyList<int>>(static choice => choice.Count == 1 && choice[0] == 1),
                Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [SingleThreadFact]
    public async Task AChangedPoll_DropsTheUnsentChoiceAndSaysSo()
    {
        IWorkspaceSession session = Actor();
        WorkspaceViewModel vm = await OpenAsync(session, Asking(Poll())).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Card(vm).Options[1].Toggle!.Execute(null);

            Push(session, Poll(version: 2, options: 3));

            Assert.False(Card(vm).ShowsSend);
            Assert.Equal(vm.L.Get("ChannelPollChangedNotice"), Card(vm).ActNoticeText);
        }
    }

    [SingleThreadFact]
    public async Task Refused_Unknown_AndNotSent_AreSaidInDifferentWords()
    {
        List<string> said = [];
        foreach (ChannelPollActResult outcome in new[] { ChannelPollActResult.Refused, ChannelPollActResult.Unknown, ChannelPollActResult.NotSent })
        {
            IWorkspaceSession session = Actor();
            _ = session.ChannelPolls.VoteChannelPollAsync(default, default, default, default!, default).ReturnsForAnyArgs(Task.FromResult(outcome));
            WorkspaceViewModel vm = await OpenAsync(session, Asking(Poll())).ConfigureAwait(true);
            await using (vm.ConfigureAwait(true))
            {
                Card(vm).Options[1].Toggle!.Execute(null);
                await Card(vm).SendCommand.ExecuteAsync(null).ConfigureAwait(true);
                said.Add(Card(vm).ActNoticeText);
            }
        }

        Assert.Equal(3, said.Where(static s => s.Length > 0).Distinct(StringComparer.Ordinal).Count());
    }
}
