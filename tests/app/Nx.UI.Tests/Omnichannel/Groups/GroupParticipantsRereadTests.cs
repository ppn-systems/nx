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
using Nx.Contracts.Common;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Omnichannel.Contacts;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Groups;

/// <summary>The open members of a customer group are read again for a sender who is not listed and after a reconnect.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; view models are disposed via await using.")]
public sealed class GroupParticipantsRereadTests
{
    private static readonly Guid s_groupA = Guid.Parse("01930000-0000-7000-8000-0000000b0001");
    private static readonly Guid s_groupB = Guid.Parse("01930000-0000-7000-8000-0000000b0002");
    private static readonly Guid s_known = GroupSenderIdentity.ToSenderId("p1");
    private static readonly Guid s_stranger = GroupSenderIdentity.ToSenderId("p9");

    [SingleThreadFact]
    public async Task UnknownSender_ReadsWithoutALoadingState_AndKeepsTheRowsUntilTheAnswer()
    {
        using Panel p = await Panel.LoadedAsync().ConfigureAwait(true);

        p.Vm.NoteSender(s_groupA, s_stranger);

        Assert.Equal(2, p.Calls.Count);
        Assert.False(p.Vm.IsLoading);
        Assert.Equal(["An"], p.Names);
        await p.AnswerAsync(1, "An", "Bình").ConfigureAwait(true);
        Assert.Equal(["An", "Bình"], p.Names);
    }

    [SingleThreadFact]
    public async Task KnownSender_OrAnotherConversation_ReadsNothing()
    {
        using Panel p = await Panel.LoadedAsync().ConfigureAwait(true);

        p.Vm.NoteSender(s_groupA, s_known);
        p.Vm.NoteSender(s_groupB, s_stranger);

        _ = Assert.Single(p.Calls);
    }

    [SingleThreadFact]
    public async Task Burst_IsOneRead_AndOneTrailingReadTenSecondsAfterIt()
    {
        using Panel p = await Panel.LoadedAsync().ConfigureAwait(true);

        for (int i = 0; i < 5; i++)
        {
            p.Vm.NoteSender(s_groupA, s_stranger);
        }

        Assert.Equal(2, p.Calls.Count);
        await p.AnswerAsync(1, "An").ConfigureAwait(true);
        await p.AdvanceAsync(9).ConfigureAwait(true);
        Assert.Equal(2, p.Calls.Count);
        await p.AdvanceAsync(1).ConfigureAwait(true);
        Assert.Equal(3, p.Calls.Count);
        await p.AnswerAsync(2, "An").ConfigureAwait(true);
        await p.AdvanceAsync(60).ConfigureAwait(true);
        Assert.Equal(3, p.Calls.Count);

        // Long after the last read, the next one does not wait.
        p.Vm.ReadAgain();
        Assert.Equal(4, p.Calls.Count);
    }

    [SingleThreadFact]
    public async Task ChangeDuringTheFirstLoad_IsReadWhenItEnds()
    {
        using Panel p = new();
        p.Vm.SetConversation(s_groupA, true);

        p.Vm.ReadAgain();

        _ = Assert.Single(p.Calls);
        await p.AnswerAsync(0, "An").ConfigureAwait(true);
        Assert.Equal(2, p.Calls.Count);
        Assert.False(p.Vm.IsLoading);
    }

    [SingleThreadFact]
    public async Task SwitchDuringAQuietRead_DropsItsAnswer_AndTheNextGroupStartsFresh()
    {
        using Panel p = await Panel.LoadedAsync().ConfigureAwait(true);
        p.Vm.ReadAgain();

        p.Vm.SetConversation(s_groupB, true);

        Assert.True(p.Calls[1].Token.IsCancellationRequested);
        await p.AnswerAsync(2, "Chi").ConfigureAwait(true);
        await p.AnswerAsync(1, "Late").ConfigureAwait(true);
        Assert.Equal(["Chi"], p.Names);
        p.Vm.ReadAgain();
        Assert.Equal((4, s_groupB), (p.Calls.Count, p.Calls[3].Conversation));
    }

    [SingleThreadFact]
    public async Task SwitchWhileATrailingReadWaits_DropsIt()
    {
        using Panel p = await Panel.LoadedAsync().ConfigureAwait(true);
        p.Vm.ReadAgain();
        await p.AnswerAsync(1, "An").ConfigureAwait(true);
        p.Vm.ReadAgain();

        p.Vm.SetConversation(s_groupB, true);
        await p.AnswerAsync(2, "Chi").ConfigureAwait(true);
        await p.AdvanceAsync(60).ConfigureAwait(true);

        Assert.Equal(3, p.Calls.Count);
    }

    [SingleThreadTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedQuietRead_KeepsTheRowsAndShowsNoError(bool throws)
    {
        using Panel p = await Panel.LoadedAsync().ConfigureAwait(true);
        p.Vm.ReadAgain();
        p.Vm.ReadAgain();

        if (throws)
        {
            p.Calls[1].Answer.SetException(new TimeoutException());
        }
        else
        {
            p.Calls[1].Answer.SetResult(new GroupParticipantList(OpStatus.Fault, 0, false, []));
        }

        await p.PumpAsync().ConfigureAwait(true);

        Assert.Equal(["An"], p.Names);
        Assert.False(p.Vm.HasError);
        Assert.True(p.Vm.HasItems);
        // The trailing read still comes.
        await p.AdvanceAsync(10).ConfigureAwait(true);
        Assert.Equal(3, p.Calls.Count);
    }

    [SingleThreadFact]
    public async Task ClosedDetails_ReadNothing_AlsoNotTheTrailingRead()
    {
        using Panel p = await Panel.LoadedAsync().ConfigureAwait(true);
        p.Vm.ReadAgain();
        await p.AnswerAsync(1, "An").ConfigureAwait(true);
        p.Vm.ReadAgain();

        p.IsOpen = false;
        p.Vm.NotifyDetailsOpenChanged();
        p.Vm.ReadAgain();
        p.Vm.NoteSender(s_groupA, s_stranger);
        await p.AdvanceAsync(60).ConfigureAwait(true);

        Assert.Equal(2, p.Calls.Count);
    }

    [SingleThreadFact]
    public void AConversationThatIsNoGroup_ReadsNothing_ForAChangeOrANewSender()
    {
        using Panel p = new();
        p.Vm.SetConversation(s_groupA, false);

        p.Vm.ReadAgain();
        p.Vm.NoteSender(s_groupA, s_stranger);

        Assert.Empty(p.Calls);
    }

    [SingleThreadFact]
    public async Task Dispose_EndsAWaitingRead()
    {
        using Panel p = await Panel.LoadedAsync().ConfigureAwait(true);
        p.Vm.ReadAgain();
        await p.AnswerAsync(1, "An").ConfigureAwait(true);
        p.Vm.ReadAgain();

        p.Vm.Dispose();
        await p.AdvanceAsync(60).ConfigureAwait(true);

        Assert.Equal(2, p.Calls.Count);
    }

    [SingleThreadFact]
    public async Task AfterAFailedFirstLoad_AQuietReadThatWorksClearsTheError()
    {
        using Panel p = new();
        p.Vm.SetConversation(s_groupA, true);
        p.Calls[0].Answer.SetException(new TimeoutException());
        await p.PumpAsync().ConfigureAwait(true);
        Assert.True(p.Vm.HasError);

        p.Vm.ReadAgain();
        await p.AnswerAsync(1, "An").ConfigureAwait(true);

        Assert.False(p.Vm.HasError);
        Assert.Equal(["An"], p.Names);
    }

    [SingleThreadFact]
    public async Task Retry_TakesOverFromAQuietReadThatIsOut()
    {
        using Panel p = new();
        p.Vm.SetConversation(s_groupA, true);
        p.Calls[0].Answer.SetException(new TimeoutException());
        await p.PumpAsync().ConfigureAwait(true);
        p.Vm.ReadAgain();

        Task retry = p.Vm.RetryCommand.ExecuteAsync(null);

        Assert.True(p.Calls[1].Token.IsCancellationRequested);
        await p.AnswerAsync(2, "An").ConfigureAwait(true);
        await p.AnswerAsync(1, "Old").ConfigureAwait(true);
        await retry.ConfigureAwait(true);
        Assert.Equal(["An"], p.Names);
    }

    [SingleThreadFact]
    public async Task Workspace_NewCustomerSenderReads_AgentMessageDoesNot_AndTheWaitFollowsTheWorkspaceClock()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 13, 15, 0, TimeSpan.Zero));
        (IWorkspaceSession session, IGroupParticipantClient client) = GroupSession(withConnection: false);
        WorkspaceViewModel vm = await OpenAsync(session, time).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            int reads = Reads(client);

            Receive(session, s_stranger, fromCustomer: false);
            Receive(session, s_known, fromCustomer: true);
            Assert.Equal(reads, Reads(client));

            Receive(session, s_stranger, fromCustomer: true);
            Assert.Equal(reads + 1, Reads(client));
            Receive(session, s_stranger, fromCustomer: true);
            Assert.Equal(reads + 1, Reads(client));

            time.Advance(TimeSpan.FromSeconds(10));
            await Task.Delay(TimeSpan.FromMilliseconds(50)).ConfigureAwait(true);
            Assert.Equal(reads + 2, Reads(client));
        }
    }

    [SingleThreadFact]
    public async Task Workspace_Reconnect_ReadsTheOpenMembersAgain()
    {
        (IWorkspaceSession session, IGroupParticipantClient client) = GroupSession(withConnection: true);
        ISessionConnectionWorkspaceSession connection = (ISessionConnectionWorkspaceSession)session;
        WorkspaceViewModel vm = await OpenAsync(session, new FakeTimeProvider()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            int reads = Reads(client);

            connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Reconnecting);
            Assert.Equal(reads, Reads(client));
            connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);

            Assert.Equal(reads + 1, Reads(client));
        }
    }

    private static (IWorkspaceSession Session, IGroupParticipantClient Client) GroupSession(bool withConnection)
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions, withConnection: withConnection);
        ConversationRoomItem room = session.LoadRoomsAsync(CancellationToken.None).Result.Single() with { IsGroup = true };
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        IGroupParticipantClient client = Substitute.For<IGroupParticipantClient>();
        _ = client.GetAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(List("An")));
        _ = session.GroupParticipantClient.Returns(client);
        return (session, client);
    }

    private static async Task<WorkspaceViewModel> OpenAsync(IWorkspaceSession session, FakeTimeProvider time)
    {
        WorkspaceViewModel vm = new(session, new SingleThreadUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), time);
        await vm.InitializeAsync().ConfigureAwait(true);
        await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
        await vm.SelectRoomAsync(ChannelVmFixture.Room).ConfigureAwait(true);
        vm.Navigation.IsDetailsPaneOpen = true;
        return vm;
    }

    private static int Reads(IGroupParticipantClient client)
        => client.ReceivedCalls().Count(static call => call.GetMethodInfo().Name == nameof(IGroupParticipantClient.GetAsync));

    private static void Receive(IWorkspaceSession session, Guid sender, bool fromCustomer)
        => session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(new ChatMessageItem
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = ChannelVmFixture.Room,
            RoomSeq = 2,
            SenderId = sender,
            SenderName = "Someone",
            IsFromCustomer = fromCustomer,
        });

    private static GroupParticipantList List(params string[] names)
        => new(
            OpStatus.Ok,
            names.Length,
            false,
            [.. names.Select(static (name, i) => new GroupParticipantItem("p" + (i + 1), name, DateTimeOffset.UnixEpoch))]);

    private sealed class Panel : IGroupParticipantClient, IDisposable
    {
        private readonly FakeTimeProvider _time = new();

        public Panel() => this.Vm = new GroupParticipantsViewModel(this, new LocalizationService(), () => this.IsOpen, _time);

        public GroupParticipantsViewModel Vm { get; }

        public bool IsOpen { get; set; } = true;

        public List<(Guid Conversation, CancellationToken Token, TaskCompletionSource<GroupParticipantList> Answer)> Calls { get; } = [];

        public IEnumerable<string> Names => this.Vm.Items.Select(static i => i.DisplayName);

        public static async Task<Panel> LoadedAsync()
        {
            Panel p = new();
            p.Vm.SetConversation(s_groupA, true);
            await p.AnswerAsync(0, "An").ConfigureAwait(true);
            return p;
        }

        // The answer comes also after a cancellation, as a server's does.
        public Task<GroupParticipantList> GetAsync(Guid conversationId, CancellationToken ct = default)
        {
            TaskCompletionSource<GroupParticipantList> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
            this.Calls.Add((conversationId, ct, answer));
            return answer.Task;
        }

        public Task AnswerAsync(int call, params string[] names)
        {
            this.Calls[call].Answer.SetResult(List(names));
            return this.PumpAsync();
        }

        public Task AdvanceAsync(int seconds)
        {
            _time.Advance(TimeSpan.FromSeconds(seconds));
            return this.PumpAsync();
        }

        // Lets what was posted to the test's thread run.
        public Task PumpAsync() => Task.Delay(TimeSpan.FromMilliseconds(50));

        public void Dispose() => this.Vm.Dispose();
    }
}
