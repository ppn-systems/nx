// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Models;
using Xunit;

namespace Nx.UI.Tests.Session;

/// <summary>Facade behaviour of the tag concern that <c>OmnichannelTagsWiringTests</c> does not pin.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; sessions are disposed via await using.")]
public sealed class TagBehaviourTests
{
    private static readonly string[] s_all = [OmnichannelPermissions.Read, OmnichannelPermissions.Handle, OmnichannelPermissions.Assign];
    private static readonly string[] s_readHandle = [OmnichannelPermissions.Read, OmnichannelPermissions.Handle];
    private static readonly Guid s_tag = Guid.Parse("01930000-0000-7000-8000-00000000b0e1");
    private static readonly Guid s_roomA = Guid.Parse("01930000-0000-7000-8000-00000000b001");
    private static readonly Guid s_roomB = Guid.Parse("01930000-0000-7000-8000-00000000b002");

    [Fact]
    public async Task UpsertLabel_SendsUpsertTagThenBulkAddThenBulkRemove_InThatOrder()
    {
        SessionHarness h = new(s_all);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(
                ChannelSnapshots.Conv(s_roomA, tags: [s_tag]),
                ChannelSnapshots.Conv(s_roomB)).ConfigureAwait(true);
            ArrangeUpsert(h, s_tag);
            ArrangeBulk(h, _ => OpStatus.Ok, (add, _) => h.Mark(add.Count > 0 ? "BulkAdd" : "BulkRemove"));

            (OpStatus status, ConversationLabelItem? label) = await h.Session
                .UpsertOmnichannelLabelAsync(s_tag, "VIP", 1, 0, [s_roomB]).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.NotNull(label);
            string[] calls = [.. h.Log.Where(e => e is "UpsertTag" or "BulkAdd" or "BulkRemove")];
            Assert.Equal(["UpsertTag", "BulkAdd", "BulkRemove"], calls);
        }
    }

    [Fact]
    public async Task UpsertLabel_MoreThan100Rooms_ChunksBulkTagBy100()
    {
        SessionHarness h = new(s_all);
        await using (h.ConfigureAwait(true))
        {
            Guid[] ids = [.. Enumerable.Range(1, 250).Select(i => Guid.Parse($"01930000-0000-7000-8000-{i + 0xc000:x12}"))];
            await h.SeedChannelRoomsAsync([.. ids.Select(id => ChannelSnapshots.Conv(id))]).ConfigureAwait(true);
            Guid newTag = Guid.Parse("01930000-0000-7000-8000-00000000b0e2");
            ArrangeUpsert(h, newTag);
            List<(int Rooms, Guid[] Add, Guid[] Remove)> chunks = [];
            _ = h.Socket.Tags.BulkTagConversationsAsync(
                    Arg.Any<IReadOnlyList<Guid>>(),
                    Arg.Any<IReadOnlyList<Guid>>(),
                    Arg.Any<IReadOnlyList<Guid>>(),
                    Arg.Any<CancellationToken>())
                .Returns(ci =>
                {
                    lock (chunks)
                    {
                        chunks.Add((ci.ArgAt<IReadOnlyList<Guid>>(0).Count, [.. ci.ArgAt<IReadOnlyList<Guid>>(1)], [.. ci.ArgAt<IReadOnlyList<Guid>>(2)]));
                    }

                    return Task.FromResult(OpStatus.Ok);
                });

            (OpStatus status, _) = await h.Session
                .UpsertOmnichannelLabelAsync(Guid.Empty, "Tag", 1, 0, ids).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.Equal([100, 100, 50], chunks.Select(c => c.Rooms));
            Assert.All(chunks, c =>
            {
                Assert.Equal([newTag], c.Add);
                Assert.Empty(c.Remove);
            });
        }
    }

    [Fact]
    public async Task UpsertLabel_BulkAddFails_SkipsRemoveAndRaisesLabelsOnceWithPartialLabel()
    {
        SessionHarness h = new(s_all);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(
                ChannelSnapshots.Conv(s_roomA, tags: [s_tag]),
                ChannelSnapshots.Conv(s_roomB)).ConfigureAwait(true);
            ArrangeUpsert(h, s_tag);
            ArrangeBulk(h, _ => OpStatus.Forbidden, null);
            List<IReadOnlyList<ConversationLabelItem>> raised = [];
            h.Session.OmnichannelLabelsChanged += raised.Add;

            (OpStatus status, ConversationLabelItem? label) = await h.Session
                .UpsertOmnichannelLabelAsync(s_tag, "VIP", 1, 0, [s_roomB]).ConfigureAwait(true);

            Assert.Equal(OpStatus.Forbidden, status);
            Assert.NotNull(label);
            Assert.Equal(s_tag, label.LabelId);
            _ = await h.Socket.Tags.Received(1).BulkTagConversationsAsync(
                Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = Assert.Single(raised);
        }
    }

    [Fact]
    public async Task UpsertLabel_Success_AppliesRoomTagsBeforeRaisingLabelsChangedOnce()
    {
        SessionHarness h = new(s_all);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_roomA), ChannelSnapshots.Conv(s_roomB)).ConfigureAwait(true);
            ArrangeUpsert(h, s_tag);
            ArrangeBulk(h, _ => OpStatus.Ok, null);
            List<IReadOnlyList<ConversationLabelItem>> raised = [];
            h.Session.OmnichannelLabelsChanged += raised.Add;

            (OpStatus status, _) = await h.Session
                .UpsertOmnichannelLabelAsync(Guid.Empty, "VIP", 1, 0, [s_roomA, s_roomB]).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            IReadOnlyList<ConversationLabelItem> payload = Assert.Single(raised);
            ConversationLabelItem label = Assert.Single(payload);
            Assert.Equal([s_roomA, s_roomB], label.RoomIds.Order());
        }
    }

    [Fact]
    public async Task UpsertLabel_NoSubscriber_DoesNotThrow()
    {
        SessionHarness h = new(s_all);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_roomA)).ConfigureAwait(true);
            ArrangeUpsert(h, s_tag);
            ArrangeBulk(h, _ => OpStatus.Ok, null);

            (OpStatus status, _) = await h.Session
                .UpsertOmnichannelLabelAsync(Guid.Empty, "VIP", 1, 0, [s_roomA]).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
        }
    }

    [Fact]
    public async Task DeleteLabel_Success_RemovesTheTagFromEveryRoomThenRaisesOnce()
    {
        SessionHarness h = new(s_all);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(
                ChannelSnapshots.Conv(s_roomA, tags: [s_tag]),
                ChannelSnapshots.Conv(s_roomB, tags: [s_tag])).ConfigureAwait(true);
            _ = h.Socket.Tags.ArchiveTagAsync(s_tag, true, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
            List<IReadOnlyList<ConversationLabelItem>> raised = [];
            h.Session.OmnichannelLabelsChanged += raised.Add;

            OpStatus status = await h.Session.DeleteOmnichannelLabelAsync(s_tag).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            _ = Assert.Single(raised);

            // A push without tags keeps the in-memory tags: they must be empty now.
            List<ConversationRoomItem> seen = [];
            h.Session.OmnichannelConversationChanged += seen.Add;
            h.PushConversation(ChannelSnapshots.Conv(s_roomA));
            h.PushConversation(ChannelSnapshots.Conv(s_roomB));
            Assert.Equal(2, seen.Count);
            Assert.All(seen, r => Assert.Empty(r.ChannelTagIds));
        }
    }

    [Fact]
    public async Task DeleteLabel_WithoutAssign_ReturnsForbiddenAndNeverCallsSocket()
    {
        SessionHarness h = new(s_readHandle);
        await using (h.ConfigureAwait(true))
        {
            OpStatus status = await h.Session.DeleteOmnichannelLabelAsync(s_tag).ConfigureAwait(true);

            Assert.Equal(OpStatus.Forbidden, status);
            _ = await h.Socket.Tags.DidNotReceive().ArchiveTagAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SetRoomLabels_DuplicateIds_AreSentDistinct_AndWithoutHandleNeverCallSocket()
    {
        Guid other = Guid.Parse("01930000-0000-7000-8000-00000000b0e3");
        SessionHarness h = new(s_readHandle);
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_roomA)).ConfigureAwait(true);
            _ = h.Socket.Tags.SetConversationTagsAsync(s_roomA, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);

            OpStatus status = await h.Session.SetOmnichannelRoomLabelsAsync(s_roomA, [s_tag, s_tag, other]).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            _ = await h.Socket.Tags.Received(1).SetConversationTagsAsync(
                s_roomA,
                Arg.Is<IReadOnlyList<Guid>>(l => l.SequenceEqual(new[] { s_tag, other })),
                Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }

        SessionHarness readOnly = new([OmnichannelPermissions.Read]);
        await using (readOnly.ConfigureAwait(true))
        {
            OpStatus denied = await readOnly.Session.SetOmnichannelRoomLabelsAsync(s_roomA, [s_tag]).ConfigureAwait(true);

            Assert.Equal(OpStatus.Forbidden, denied);
            _ = await readOnly.Socket.Tags.DidNotReceive().SetConversationTagsAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task TagsPush_RaisesLabelsChangedOnTheCallingThread_WithoutSynchronizationContextPosts()
    {
        SessionHarness h = new(s_all);
        await using (h.ConfigureAwait(true))
        {
            CountingSynchronizationContext context = new();
            SynchronizationContext? previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(context);
            try
            {
                int? handlerThread = null;
                int raised = 0;
                h.Session.OmnichannelLabelsChanged += _ =>
                {
                    handlerThread = Environment.CurrentManagedThreadId;
                    raised++;
                };

                h.PushTags(new TagSnapshot(s_tag, "VIP", 0xFF112233, 0, false));

                Assert.Equal(1, raised);
                Assert.Equal(Environment.CurrentManagedThreadId, handlerThread);
                Assert.Equal(0, context.PostCount);
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previous);
            }
        }
    }

    private static void ArrangeUpsert(SessionHarness h, Guid tagId)
        => _ = h.Socket.Tags.UpsertTagAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<uint>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                h.Mark("UpsertTag");
                return Task.FromResult(new UpsertTagOutcome(OpStatus.Ok, tagId));
            });

    private static void ArrangeBulk(SessionHarness h, Func<IReadOnlyList<Guid>, OpStatus> result, Action<IReadOnlyList<Guid>, IReadOnlyList<Guid>>? onCall)
        => _ = h.Socket.Tags.BulkTagConversationsAsync(
                Arg.Any<IReadOnlyList<Guid>>(),
                Arg.Any<IReadOnlyList<Guid>>(),
                Arg.Any<IReadOnlyList<Guid>>(),
                Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                onCall?.Invoke(ci.ArgAt<IReadOnlyList<Guid>>(1), ci.ArgAt<IReadOnlyList<Guid>>(2));
                return Task.FromResult(result(ci.ArgAt<IReadOnlyList<Guid>>(0)));
            });
}
