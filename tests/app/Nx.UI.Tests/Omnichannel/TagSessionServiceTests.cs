// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.SDK.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Contracts.Common;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>Direct tests of <see cref="TagSessionService"/>.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources.")]
public sealed class TagSessionServiceTests
{
    private static readonly Guid s_tag = Guid.Parse("01930000-0000-7000-8000-00000000e1e1");
    private static readonly Guid s_a = Guid.Parse("01930000-0000-7000-8000-00000000e101");
    private static readonly Guid s_b = Guid.Parse("01930000-0000-7000-8000-00000000e102");

    [Fact]
    public async Task LoadLabels_WithoutRead_NeverCallsSocket()
    {
        Fixture f = new(OmnichannelPermissionSet.Empty);

        IReadOnlyList<ConversationLabelItem> labels = await f.Service.LoadOmnichannelLabelsAsync().ConfigureAwait(true);

        Assert.Empty(labels);
        _ = await f.Socket.Tags.DidNotReceive().ListTagsAsync(Arg.Any<bool>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task LoadLabels_SkipsArchivedTags_AndFailureKeepsTheCatalog()
    {
        Fixture f = new(OmnichannelPermissionSet.Create(OmnichannelPermissions.Read));
        _ = f.Socket.Tags.ListTagsAsync(true, Arg.Any<CancellationToken>()).Returns(new ListTagsOutcome(
            OpStatus.Ok,
            [new TagSnapshot(s_tag, "VIP", 0xFF112233, 0, false), new TagSnapshot(Guid.NewGuid(), "Old", 0, 0, true)]));
        _ = Assert.Single(await f.Service.LoadOmnichannelLabelsAsync().ConfigureAwait(true));

        _ = f.Socket.Tags.ListTagsAsync(true, Arg.Any<CancellationToken>()).Returns(new ListTagsOutcome(OpStatus.Fault, []));

        _ = Assert.Single(await f.Service.LoadOmnichannelLabelsAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task UpsertLabel_GatesAreCheckedInOrder_AssignThenName_ThenHandleForRoomChanges()
    {
        Fixture f = new(OmnichannelPermissionSet.Create(OmnichannelPermissions.Read));
        Assert.Equal(OpStatus.Forbidden, (await f.Service.UpsertOmnichannelLabelAsync(s_tag, "x", 0, 0, []).ConfigureAwait(true)).Status);

        f.State.OmnichannelPermissions = OmnichannelPermissionSet.Create(OmnichannelPermissions.Assign);
        Assert.Equal(OpStatus.Invalid, (await f.Service.UpsertOmnichannelLabelAsync(s_tag, "  ", 0, 0, []).ConfigureAwait(true)).Status);
        Assert.Equal(OpStatus.Forbidden, (await f.Service.UpsertOmnichannelLabelAsync(s_tag, "x", 0, 0, [s_a]).ConfigureAwait(true)).Status);
        _ = await f.Socket.Tags.DidNotReceive().UpsertTagAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<uint>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task UpsertLabel_SendsUpsertThenBulkAddThenBulkRemove_InThatOrder()
    {
        Fixture f = new(All());
        _ = f.Rooms.Restore(ChannelRoomStoreTests.Room(s_a) with { ChannelTagIds = [s_tag] });
        _ = f.Rooms.Restore(ChannelRoomStoreTests.Room(s_b));
        List<string> calls = [];
        _ = f.Socket.Tags.UpsertTagAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<uint>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                calls.Add("Upsert");
                return Task.FromResult(new UpsertTagOutcome(OpStatus.Ok, s_tag));
            });
        _ = f.Socket.Tags.BulkTagConversationsAsync(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                calls.Add(ci.ArgAt<IReadOnlyList<Guid>>(1).Count > 0 ? "Add" : "Remove");
                return Task.FromResult(OpStatus.Ok);
            });

        (OpStatus status, ConversationLabelItem? label) = await f.Service.UpsertOmnichannelLabelAsync(s_tag, "VIP", 0, 0, [s_b]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Equal([s_b], label?.RoomIds);
        Assert.Equal(["Upsert", "Add", "Remove"], calls);
    }

    [Fact]
    public async Task SetRoomLabels_WithoutHandle_NeverCallsSocket_WithHandleSendsDistinct()
    {
        Fixture f = new(OmnichannelPermissionSet.Create(OmnichannelPermissions.Read));
        Assert.Equal(OpStatus.Forbidden, await f.Service.SetOmnichannelRoomLabelsAsync(s_a, [s_tag]).ConfigureAwait(true));
        _ = await f.Socket.Tags.DidNotReceive().SetConversationTagsAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);

        f.State.OmnichannelPermissions = OmnichannelPermissionSet.Create(OmnichannelPermissions.Handle);
        _ = f.Rooms.Restore(ChannelRoomStoreTests.Room(s_a));
        _ = f.Socket.Tags.SetConversationTagsAsync(s_a, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);

        Assert.Equal(OpStatus.Ok, await f.Service.SetOmnichannelRoomLabelsAsync(s_a, [s_tag, s_tag]).ConfigureAwait(true));

        Assert.Equal([s_tag], f.Rooms[s_a].ChannelTagIds);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SetRoomLabels_KeepsTheArchivedTagsTheServerKeeps(bool archivedByPush)
    {
        Guid archived = Guid.Parse("01930000-0000-7000-8000-00000000e1e2");
        Guid dropped = Guid.Parse("01930000-0000-7000-8000-00000000e1e3");
        Fixture f = new(All());
        _ = f.Socket.Tags.ListTagsAsync(true, Arg.Any<CancellationToken>()).Returns(new ListTagsOutcome(
            OpStatus.Ok,
            [
                new TagSnapshot(s_tag, "VIP", 0, 0, false),
                new TagSnapshot(dropped, "New", 0, 1, false),
                new TagSnapshot(archived, "Old", 0, 2, !archivedByPush),
            ]));
        _ = await f.Service.LoadOmnichannelLabelsAsync().ConfigureAwait(true);
        if (archivedByPush)
        {
            f.Service.OnPush([new TagSnapshot(archived, "Old", 0, 2, true)]);
        }

        _ = f.Rooms.Restore(ChannelRoomStoreTests.Room(s_a) with { ChannelTagIds = [dropped, archived] });
        _ = f.Socket.Tags.SetConversationTagsAsync(s_a, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);

        Assert.Equal(OpStatus.Ok, await f.Service.SetOmnichannelRoomLabelsAsync(s_a, [s_tag]).ConfigureAwait(true));

        Assert.Equal([s_tag, archived], f.Rooms[s_a].ChannelTagIds);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SetRoomLabels_Rejected_IsItsStatus_AndNoAnswerThrows(bool timesOut)
    {
        Fixture f = new(All());
        Exception failure = timesOut
            ? new TimeoutException()
            : new RequestRejectedException(ProtocolReason.FORBIDDEN, ProtocolAdvice.NONE, 0x2010, 7, TimeSpan.Zero, 0);
        _ = f.Socket.Tags.SetConversationTagsAsync(default, default!, default).ThrowsAsyncForAnyArgs(failure);
        Task<OpStatus> Save() => f.Service.SetOmnichannelRoomLabelsAsync(s_a, [s_tag]);

        if (timesOut)
        {
            _ = await Assert.ThrowsAsync<TimeoutException>(Save).ConfigureAwait(true);
        }
        else
        {
            Assert.Equal(OpStatus.Forbidden, await Save().ConfigureAwait(true));
        }
    }

    [Fact]
    public void OnPush_ArchivedTagsLeaveTheCatalog_AndLabelsAreRaisedOnce()
    {
        Fixture f = new(All());
        List<IReadOnlyList<ConversationLabelItem>> raised = [];
        f.Service.OmnichannelLabelsChanged += raised.Add;

        f.Service.OnPush([new TagSnapshot(s_tag, "VIP", 0xFF112233, 0, false)]);
        f.Service.OnPush([new TagSnapshot(s_tag, "VIP", 0xFF112233, 0, true)]);

        Assert.Equal(2, raised.Count);
        _ = Assert.Single(raised[0]);
        Assert.Empty(raised[1]);
    }

    [Fact]
    public void RaiseLabelsChanged_WithSubscriber_RaisesOnceWithCatalogAndRoomIds()
    {
        Fixture f = new(All());
        _ = f.Rooms.Restore(ChannelRoomStoreTests.Room(s_a) with { ChannelTagIds = [s_tag] });
        f.Service.OnPush([new TagSnapshot(s_tag, "VIP", 0xFF112233, 0, false)]);
        List<IReadOnlyList<ConversationLabelItem>> raised = [];
        f.Service.OmnichannelLabelsChanged += raised.Add;

        f.Service.RaiseLabelsChanged();

        ConversationLabelItem label = Assert.Single(Assert.Single(raised));
        Assert.Equal(s_tag, label.LabelId);
        Assert.Equal([s_a], label.RoomIds);
    }

    [Fact]
    public void RaiseLabelsChanged_NoSubscriber_DoesNotThrow()
    {
        Fixture f = new(All());

        Assert.Null(Record.Exception(f.Service.RaiseLabelsChanged));
    }

    [Fact]
    public async Task UpsertLabel_UsesLivePermissions_NotACachedCopy()
    {
        Fixture f = new(OmnichannelPermissionSet.Empty);
        f.State.OmnichannelPermissions = OmnichannelPermissionSet.Create(OmnichannelPermissions.Assign);

        Assert.Equal(OpStatus.Invalid, (await f.Service.UpsertOmnichannelLabelAsync(s_tag, " ", 0, 0, []).ConfigureAwait(true)).Status);
    }

    private static OmnichannelPermissionSet All()
        => OmnichannelPermissionSet.Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle, OmnichannelPermissions.Assign);

    private sealed class Fixture
    {
        public Fixture(OmnichannelPermissionSet permissions)
        {
            this.Socket = Substitute.For<ISocketSession>();
            this.State = new FakeWorkspaceSessionState { OmnichannelPermissions = permissions };
            this.Rooms = new ChannelRoomStore(new LoggedWorkspaceStore());
            this.Service = new TagSessionService(this.Socket.Tags, this.State, this.Rooms);
        }

        public ISocketSession Socket { get; }

        public FakeWorkspaceSessionState State { get; }

        public ChannelRoomStore Rooms { get; }

        public TagSessionService Service { get; }
    }
}
