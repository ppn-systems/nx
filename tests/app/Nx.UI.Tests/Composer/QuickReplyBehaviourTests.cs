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
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Composer;

/// <summary>Facade behaviour of the quick-reply concern that <c>OmnichannelQuickReplyWiringTests</c> does not pin.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; sessions are disposed via await using.")]
public sealed class QuickReplyBehaviourTests
{
    private static readonly string[] s_read = [OmnichannelPermissions.Read];
    private static readonly string[] s_readHandle = [OmnichannelPermissions.Read, OmnichannelPermissions.Handle];

    [Fact]
    public async Task Hint_AfterDispose_DoesNotRelist()
    {
        SessionHarness h = new(s_read);
        await h.DisposeAsync().ConfigureAwait(true);

        h.PushQuickReplies(QuickReplyScope.Organization);

        _ = await h.Socket.QuickReplies.DidNotReceive().ListQuickRepliesAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Hint_WithoutRead_DoesNotRelist()
    {
        SessionHarness h = new([]);
        await using (h.ConfigureAwait(true))
        {
            h.PushQuickReplies(QuickReplyScope.Organization);

            _ = await h.Socket.QuickReplies.DidNotReceive().ListQuickRepliesAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Hint_RelistFails_RaisesNoEventAndDoesNotThrow()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            TaskCompletionSource called = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _ = h.Socket.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns<Task<ListQuickRepliesOutcome>>(ci =>
            {
                _ = called.TrySetResult();
                throw new InvalidOperationException("list failed");
            });
            int raised = 0;
            h.Session.QuickRepliesChanged += list => _ = Interlocked.Increment(ref raised);

            Exception? thrown = Record.Exception(() => h.PushQuickReplies(QuickReplyScope.Personal));

            Assert.Null(thrown);
            Assert.True(called.Task.IsCompleted);
            Assert.Equal(0, Volatile.Read(ref raised));
        }
    }

    [Fact]
    public async Task Load_SharedReplyOfAnotherMember_IsNotMine()
    {
        Guid personal = Guid.CreateVersion7();
        Guid mine = Guid.CreateVersion7();
        Guid theirs = Guid.CreateVersion7();
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            _ = h.Socket.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(new ListQuickRepliesOutcome(
                OpStatus.Ok,
                [
                    new QuickReplySnapshot(personal, QuickReplyScope.Personal, SessionHarness.Other, "/a", "A", "a", false, 0, 0, []),
                    new QuickReplySnapshot(mine, QuickReplyScope.Organization, SessionHarness.Me, "/b", "B", "b", false, 0, 0, []),
                    new QuickReplySnapshot(theirs, QuickReplyScope.Organization, SessionHarness.Other, "/c", "C", "c", false, 0, 0, []),
                ]));

            LoadQuickRepliesResult result = await h.Session.LoadQuickRepliesAsync().ConfigureAwait(true);

            Dictionary<Guid, bool> isMine = result.Templates.ToDictionary(t => t.Id, t => t.IsMine);
            Assert.True(isMine[personal]);
            Assert.True(isMine[mine]);
            Assert.False(isMine[theirs]);
        }
    }

    [Fact]
    public async Task Events_DoNotCaptureASynchronizationContext()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            TaskCompletionSource<ListQuickRepliesOutcome> gate = new();
            _ = h.Socket.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(gate.Task);
            TaskCompletionSource raised = new();
            h.Session.QuickRepliesChanged += list => _ = raised.TrySetResult();
            CountingSynchronizationContext context = new();

            SynchronizationContext? previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(context);
            try
            {
                h.PushQuickReplies(QuickReplyScope.Organization);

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

    [Fact]
    public async Task Upsert_ShortcutNormalization_SendsLowercaseSlashPrefixedWithoutSpaces()
    {
        SessionHarness h = new(s_readHandle);
        await using (h.ConfigureAwait(true))
        {
            QuickReplySnapshot? sent = null;
            _ = h.Socket.QuickReplies.UpsertQuickReplyTemplateAsync(Arg.Do<QuickReplySnapshot>(d => sent = d), Arg.Any<CancellationToken>())
                .Returns(new UpsertQuickReplyTemplateOutcome(OpStatus.Ok, Guid.CreateVersion7()));
            _ = h.Socket.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(new ListQuickRepliesOutcome(OpStatus.Ok, []));

            (OpStatus status, _) = await h.Session
                .UpsertQuickReplyAsync(Guid.Empty, QuickReplyScope.Personal, "  Hello World ", "Title", "Body")
                .ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.NotNull(sent);
            Assert.Equal("/helloworld", sent.Shortcut);
        }
    }
}
