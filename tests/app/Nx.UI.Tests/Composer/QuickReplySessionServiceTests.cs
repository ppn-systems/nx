// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Shell.Services.Composer;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Composer;

/// <summary>Direct tests of <see cref="QuickReplySessionService"/> over a substituted socket and a fake session state.</summary>
public sealed class QuickReplySessionServiceTests
{
    private static readonly Guid s_id = Guid.Parse("01930000-0000-7000-8000-00000000f501");

    private static OmnichannelPermissionSet Perms(params string[] nodes) => OmnichannelPermissionSet.Create(nodes);

    private static (QuickReplySessionService Service, ISocketSession Socket, FakeWorkspaceSessionState State) Create(params string[] nodes)
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        FakeWorkspaceSessionState state = new() { OmnichannelPermissions = Perms(nodes) };
        return (new QuickReplySessionService(socket.QuickReplies, state), socket, state);
    }

    private static QuickReplySnapshot Snapshot(Guid id, QuickReplyScope scope = QuickReplyScope.Personal, Guid owner = default)
        => new(id, scope, owner, "/chao", "Chào", "Xin chào", false, 0, 0, []);

    [Fact]
    public async Task Load_WithoutRead_ReturnsForbiddenWithCachedListAndNeverCallsSocket()
    {
        (QuickReplySessionService service, ISocketSession socket, FakeWorkspaceSessionState state) = Create(OmnichannelPermissions.Read);
        _ = socket.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(new ListQuickRepliesOutcome(OpStatus.Ok, [Snapshot(s_id)]));
        _ = await service.LoadQuickRepliesAsync().ConfigureAwait(true);
        state.OmnichannelPermissions = OmnichannelPermissionSet.Empty;

        LoadQuickRepliesResult result = await service.LoadQuickRepliesAsync().ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, result.Status);
        Assert.Equal(s_id, Assert.Single(result.Templates).Id);
        _ = await socket.QuickReplies.Received(1).ListQuickRepliesAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Upsert_OrganizationScopeWithoutManageShared_ReturnsForbiddenAndNeverCallsSocket()
    {
        (QuickReplySessionService service, ISocketSession socket, _) = Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);

        (OpStatus status, _) = await service
            .UpsertQuickReplyAsync(Guid.Empty, QuickReplyScope.Organization, "/gia", "Giá", "Bảng giá")
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Forbidden, status);
        _ = await socket.QuickReplies.DidNotReceive().UpsertQuickReplyTemplateAsync(Arg.Any<QuickReplySnapshot>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Upsert_EmptyTitle_ReturnsInvalid()
    {
        (QuickReplySessionService service, ISocketSession socket, _) = Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);

        (OpStatus status, _) = await service
            .UpsertQuickReplyAsync(Guid.Empty, QuickReplyScope.Personal, "/x", "   ", "body")
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, status);
        _ = await socket.QuickReplies.DidNotReceive().UpsertQuickReplyTemplateAsync(Arg.Any<QuickReplySnapshot>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Upsert_ExistingId_EchoesLoadedSnapshotFields()
    {
        Guid attachment = Guid.CreateVersion7();
        QuickReplySnapshot loaded = new(s_id, QuickReplyScope.Personal, SessionHarness.Me, "/chao", "Chào", "x", true, 4, 9, [attachment]);
        (QuickReplySessionService service, ISocketSession socket, _) = Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);
        _ = socket.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(new ListQuickRepliesOutcome(OpStatus.Ok, [loaded]));
        _ = socket.QuickReplies.UpsertQuickReplyTemplateAsync(Arg.Any<QuickReplySnapshot>(), Arg.Any<CancellationToken>()).Returns(new UpsertQuickReplyTemplateOutcome(OpStatus.Ok, s_id));
        _ = await service.LoadQuickRepliesAsync().ConfigureAwait(true);

        (OpStatus status, _) = await service
            .UpsertQuickReplyAsync(s_id, QuickReplyScope.Personal, "Chao", " Mới ", " Nội dung ")
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        _ = await socket.QuickReplies.Received(1).UpsertQuickReplyTemplateAsync(
            Arg.Is<QuickReplySnapshot>(d =>
                d.Id == s_id
                && d.Shortcut == "/chao"
                && d.Title == "Mới"
                && d.Body == "Nội dung"
                && d.SendImmediately
                && d.SortOrder == 4
                && d.AttachmentObjectIds.SequenceEqual(new[] { attachment })),
            Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Upsert_RelistFails_MergesSavedReply()
    {
        Guid saved = Guid.CreateVersion7();
        (QuickReplySessionService service, ISocketSession socket, _) = Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);
        _ = socket.QuickReplies.UpsertQuickReplyTemplateAsync(Arg.Any<QuickReplySnapshot>(), Arg.Any<CancellationToken>()).Returns(new UpsertQuickReplyTemplateOutcome(OpStatus.Ok, saved));
        _ = socket.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(new ListQuickRepliesOutcome(OpStatus.Fault, []));

        (OpStatus status, IReadOnlyList<QuickReplyTemplate> templates) = await service
            .UpsertQuickReplyAsync(Guid.Empty, QuickReplyScope.Personal, "/moi", "Mới", "Nội dung")
            .ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        QuickReplyTemplate merged = Assert.Single(templates);
        Assert.Equal(saved, merged.Id);
        Assert.Equal("/moi", merged.Shortcut);
        Assert.True(merged.IsMine);
    }

    [Fact]
    public async Task Delete_EmptyId_ReturnsInvalid()
    {
        (QuickReplySessionService service, ISocketSession socket, _) = Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);

        (OpStatus status, _) = await service.DeleteQuickReplyAsync(Guid.Empty).ConfigureAwait(true);

        Assert.Equal(OpStatus.Invalid, status);
        _ = await socket.QuickReplies.DidNotReceive().DeleteQuickReplyTemplateAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Delete_RelistFails_RemovesFromView()
    {
        (QuickReplySessionService service, ISocketSession socket, _) = Create(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);
        _ = socket.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(
            new ListQuickRepliesOutcome(OpStatus.Ok, [Snapshot(s_id, owner: SessionHarness.Me)]),
            new ListQuickRepliesOutcome(OpStatus.Fault, []));
        _ = socket.QuickReplies.DeleteQuickReplyTemplateAsync(s_id, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        _ = await service.LoadQuickRepliesAsync().ConfigureAwait(true);

        (OpStatus status, IReadOnlyList<QuickReplyTemplate> templates) = await service.DeleteQuickReplyAsync(s_id).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        Assert.Empty(templates);
    }

    [Fact]
    public async Task OnChangedHint_RaisesEventOnceAfterRelist()
    {
        (QuickReplySessionService service, ISocketSession socket, _) = Create(OmnichannelPermissions.Read);
        _ = socket.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(new ListQuickRepliesOutcome(OpStatus.Ok, [Snapshot(s_id)]));
        TaskCompletionSource<IReadOnlyList<QuickReplyTemplate>> raised = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int count = 0;
        service.QuickRepliesChanged += list =>
        {
            _ = Interlocked.Increment(ref count);
            _ = raised.TrySetResult(list);
        };

        service.OnChangedHint(QuickReplyScope.Organization);

        Assert.True(raised.Task.IsCompleted);
        IReadOnlyList<QuickReplyTemplate> list = await raised.Task.ConfigureAwait(true);
        Assert.Equal(s_id, Assert.Single(list).Id);
        Assert.Equal(1, Volatile.Read(ref count));
        _ = await socket.QuickReplies.Received(1).ListQuickRepliesAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task OnChangedHint_WhenStateDisposed_DoesNothing()
    {
        (QuickReplySessionService service, ISocketSession socket, FakeWorkspaceSessionState state) = Create(OmnichannelPermissions.Read);
        state.IsDisposed = true;

        service.OnChangedHint(QuickReplyScope.Personal);

        _ = await socket.QuickReplies.DidNotReceive().ListQuickRepliesAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task OnChangedHint_UsesLivePermissions()
    {
        (QuickReplySessionService service, ISocketSession socket, FakeWorkspaceSessionState state) = Create();
        TaskCompletionSource raised = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = socket.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(new ListQuickRepliesOutcome(OpStatus.Ok, []));
        service.QuickRepliesChanged += list => _ = raised.TrySetResult();

        service.OnChangedHint(QuickReplyScope.Personal);
        _ = await socket.QuickReplies.DidNotReceive().ListQuickRepliesAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);

        state.OmnichannelPermissions = Perms(OmnichannelPermissions.Read);
        service.OnChangedHint(QuickReplyScope.Personal);

        Assert.True(raised.Task.IsCompleted);
        _ = await socket.QuickReplies.Received(1).ListQuickRepliesAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public void NoSynchronizationContextCapture()
    {
        (QuickReplySessionService service, ISocketSession socket, _) = Create(OmnichannelPermissions.Read);
        TaskCompletionSource<ListQuickRepliesOutcome> gate = new();
        _ = socket.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(gate.Task);
        TaskCompletionSource raised = new();
        service.QuickRepliesChanged += list => _ = raised.TrySetResult();
        CountingSynchronizationContext context = new();

        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            service.OnChangedHint(QuickReplyScope.Organization);

            // The relist is parked on the gate. The continuation only runs inline when no context is current
            // (the test runner's own context would force a thread-pool hop), so clear it before completing.
            SynchronizationContext.SetSynchronizationContext(null);
            gate.SetResult(new ListQuickRepliesOutcome(OpStatus.Ok, []));
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        Assert.True(raised.Task.IsCompleted);
        Assert.Equal(0, context.PostCount);
    }
}
