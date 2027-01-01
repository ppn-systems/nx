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
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;

namespace Nx.UI.Tests.Fixtures.Scenes;

/// <summary>A workspace over a substituted session with one open room, scrolled away from the newest message.</summary>
internal sealed class TimelineHarness
{
    private TimelineHarness(IWorkspaceSession session, WorkspaceViewModel vm, LocalizationService loc, List<ArrivedMessage> notifications)
    {
        this.Notifications = notifications;
        this.Session = session;
        this.Vm = vm;
        this.Loc = loc;
    }

    public IWorkspaceSession Session { get; }

    public WorkspaceViewModel Vm { get; }

    public LocalizationService Loc { get; }

    /// <summary>The messages the incoming-notification callback was given.</summary>
    public List<ArrivedMessage> Notifications { get; }

    public void Raise(ChatMessageItem message) => this.Session.MessageReceived += NSubstitute.Raise.Event<Action<ChatMessageItem>>(message);

    public List<string> Bodies()
        => [.. this.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Select(static m => m.Model.Content.ShownBody)];

    /// <summary>The entry of the message whose id ends in <paramref name="seq"/>, the way the tests number their messages.</summary>
    public MessageEntryViewModel Entry(long seq)
    {
        Guid id = Guid.Parse($"01930000-0000-7000-8000-{seq:x12}");
        return this.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single(m => m.MessageId == id);
    }

    [SuppressMessage("Reliability", "CA2000", Justification = "The harness holds the workspace for as long as the test runs.")]
    public static async Task<TimelineHarness> OpenAsync(Guid me, ConversationRoomItem room, IReadOnlyList<ChatMessageItem> messages, DateTimeOffset now)
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
        SessionStub.SignIn(session, me);
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadMessagesAsync(room.RoomId, Arg.Any<CancellationToken>()).Returns(Task.FromResult(messages));
        LocalizationService loc = new();
        List<ArrivedMessage> notifications = [];
        TimelineHarness harness = new(session, new WorkspaceViewModel(
            session,
            new FakeSynchronousUIDispatcher(),
            loc,
            new FakeFilePickerService(),
            new FakeTimeProvider(now),
            onIncomingNotificationCandidate: notifications.Add), loc, notifications);
        await harness.Vm.InitializeAsync().ConfigureAwait(true);
        harness.Vm.MessageTimeline.UpdateScrollAtBottom(false);
        return harness;
    }
}
