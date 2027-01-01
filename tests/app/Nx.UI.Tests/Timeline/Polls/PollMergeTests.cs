// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Storage.LocalStore;
using Xunit;

namespace Nx.UI.Tests.Timeline.Polls;

/// <summary>
/// The member's choice is said by the reply to a vote and not by a push, so it is merged by its own version: the two
/// can arrive in either order.
/// </summary>
public sealed class PollMergeTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-0000000000c1");

    private static PollItem State(long version, int? mask, int second) => new()
    {
        Options = ["Phở", "Cơm"],
        Counts = [1, second],
        VoterCount = 1 + second,
        Version = version,
        ViewerMask = mask,
    };

    private static readonly PollItem s_held = State(2, 1, 0);
    private static readonly PollItem s_reply = State(3, 2, 1);
    private static readonly PollItem s_push = State(4, null, 2);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheReplyAndALaterPush_EndTheSame_InEitherOrder(bool pushFirst)
    {
        PollItem merged = PollItem.Merge(PollItem.Merge(s_held, pushFirst ? s_push : s_reply), pushFirst ? s_reply : s_push)!;

        Assert.Equal(4, merged.Version);
        Assert.Equal([1, 2], merged.Counts);
        Assert.Equal(2, merged.ViewerMask);
        Assert.Equal(3, merged.ChoiceVersion);
    }

    [Fact]
    public void AnOlderReply_DoesNotUndoANewerChoice()
    {
        PollItem held = State(5, 0, 0);

        Assert.Same(held, PollItem.Merge(held, s_reply));
    }

    [Fact]
    public void AStateStoredBefore_LoadsWithTheChoiceAsNewAsItsVersion()
    {
        const string stored = """{"Options":["Phở","Cơm"],"Counts":[1,0],"Version":5,"ViewerMask":1}""";

        PollItem held = JsonSerializer.Deserialize<PollItem>(stored)!;

        Assert.Null(held.ChoiceVersion);
        Assert.Equal(1, PollItem.Merge(held, s_reply)!.ViewerMask);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The await using below disposes either store.")]
    public async Task BothLocalStores_KeepTheChoiceAndItsVersion(bool onDisk)
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("nx-poll-");
        try
        {
            string path = Path.Combine(directory.FullName, "workspace.db");
            Guid message = Guid.CreateVersion7();
            ILocalWorkspaceStore store = onDisk
                ? await SqliteLocalWorkspaceStore.OpenAsync("0123456789abcdef", path).ConfigureAwait(true)
                : new InMemoryLocalWorkspaceStore();
            await using (store.ConfigureAwait(true))
            {
                await store.UpsertMessagesAsync(s_room, [new StoredMessage(Asked(message), 1)]).ConfigureAwait(true);
                await store.UpdatePollAsync(s_room, message, s_push).ConfigureAwait(true);
                await store.UpdatePollAsync(s_room, message, s_reply).ConfigureAwait(true);
                // Older than the choice now held, though the poll held carries the push's version.
                await store.UpdatePollAsync(s_room, message, State(2, 1, 0)).ConfigureAwait(true);

                IReadOnlyList<ChatMessageItem> loaded = await store.LoadMessagesAsync(s_room, 10).ConfigureAwait(true);

                PollItem poll = Assert.Single(loaded).Poll!;
                Assert.Equal(2, poll.ViewerMask);
                Assert.Equal(3, poll.ChoiceVersion);
                Assert.Equal(4, poll.Version);
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            directory.Delete(true);
        }
    }

    private static ChatMessageItem Asked(Guid message) => new()
    {
        MessageId = message,
        ClientMessageId = Guid.CreateVersion7(),
        RoomId = s_room,
        RoomSeq = 1,
        SenderId = Guid.CreateVersion7(),
        SenderName = "Lan Anh",
        Body = "Ăn gì?",
        CreatedAtUtc = new DateTimeOffset(2026, 12, 23, 8, 0, 0, TimeSpan.Zero),
        Poll = s_held,
    };
}
