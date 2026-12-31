// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;

namespace Nx.UI.Tests.Performance;

/// <summary>
/// A session with two rooms: the first opens by itself with a message, the second is answered when the test says so.
/// </summary>
internal sealed class PerformanceRooms
{
    public static readonly Guid First = Guid.Parse("01930000-0000-7000-8000-0000000000a1");
    public static readonly Guid Second = Guid.Parse("01930000-0000-7000-8000-0000000000a2");
    private static readonly DateTimeOffset s_now = new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero);

    [SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The shell disposes the session it is given.")]
    public PerformanceRooms(string scopeKey = SessionStub.ScopeKey)
    {
        this.Session = Substitute.For<IWorkspaceSession>();
        SessionStub.SignIn(this.Session, scopeKey: scopeKey);
        _ = this.Session.LoadRoomsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([Room(First, s_now), Room(Second, s_now.AddMinutes(-1))]));
        _ = this.Session.LoadMessagesAsync(First, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([Message(First)]));
        _ = this.Session.LoadMessagesAsync(Second, Arg.Any<CancellationToken>()).Returns(_ => this.Answer.Task);
    }

    public IWorkspaceSession Session { get; }

    public TaskCompletionSource<IReadOnlyList<ChatMessageItem>> Answer { get; } = new();

    public static ChatMessageItem Message(Guid roomId)
        => new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = roomId,
            RoomSeq = 1,
            SenderId = Guid.CreateVersion7(),
            SenderName = "Người Gửi Giả",
            Body = "tin giả",
            CreatedAtUtc = s_now,
        };

    private static ConversationRoomItem Room(Guid id, DateTimeOffset activity)
        => new()
        {
            RoomId = id,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = "kênh giả",
            LastSeq = 1,
            LastActivityAtUtc = activity,
        };
}
