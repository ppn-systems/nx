// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using NSubstitute;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Performance;

/// <summary>Messages that arrive together refresh the conversation list once.</summary>
public sealed class PushedBurstTests
{
    [Fact]
    public async Task MessagesThatArriveTogether_RefreshTheListOnce_WithEveryCountAndTheNewOrder()
    {
        QueuedUIDispatcher ui = new();
        SectionScene scene = new(3, 0, 5, ui);
        await using (scene.ConfigureAwait(true))
        {
            WorkspaceViewModel workspace = scene.Workspace;
            await workspace.InitializeAsync().ConfigureAwait(true);
            ui.RunAll();
            Guid open = SectionScene.InternalId(0);
            Assert.Equal(open, workspace.Room.ActiveRoomId);

            int refreshes = 0;
            workspace.MessageTimeline.ListInvalidated += () => refreshes++;

            for (int i = 0; i < 10; i++)
            {
                Push(scene, open, 6 + i, i);
                Push(scene, SectionScene.InternalId(2), 2 + i, 20 + i);
            }

            ui.RunAll();

            Assert.Equal(1, refreshes);
            Assert.Equal(
                [SectionScene.InternalId(2), open, SectionScene.InternalId(1)],
                workspace.ConversationList.Conversations.Select(static c => c.RoomId));
            Assert.Equal(10, workspace.ConversationList.Conversations[0].UnreadCount);
            Assert.Equal("tin 29", workspace.ConversationList.Conversations[0].PreviewText);

            // The next one refreshes again.
            Push(scene, SectionScene.InternalId(1), 2, 40);
            ui.RunAll();

            Assert.Equal(2, refreshes);
            Assert.Equal(SectionScene.InternalId(1), workspace.ConversationList.Conversations[0].RoomId);
        }
    }

    private static void Push(SectionScene scene, Guid room, long seq, int second)
        => scene.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(new ChatMessageItem
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = room,
            RoomSeq = seq,
            ModSeq = seq,
            SenderId = Guid.Parse("01930000-0000-7000-8000-000000000003"),
            SenderName = "Đồng nghiệp",
            Body = $"tin {second}",
            CreatedAtUtc = SectionScene.Now.AddSeconds(second + 1),
        });
}
