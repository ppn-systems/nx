// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Workspace;

public sealed class WorkspacePresenceDisposeTests
{
    [Fact]
    public async Task DisposingWorkspace_StopsPresenceSubscriptionsAndExpiryTimer()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
        AppShellViewModel shell = ShowcaseShellFactory.Create(new SynchronousUIDispatcher(), time, startInWorkspace: false);
        await using (shell.ConfigureAwait(true))
        {
            ShowcaseWorkspaceSession session = new(time);
            await using (session.ConfigureAwait(true))
            {
                await shell.AttachSessionAsync(session).ConfigureAwait(true);
                WorkspaceViewModel vm = shell.ActiveWorkspace!;
                Guid room = vm.ConversationList.Conversations.First(static c => c.RoomId != Guid.Empty).RoomId;
                await vm.SelectRoomAsync(room).ConfigureAwait(true);
                Guid peer = vm.Room.RoomMembers.Entries.First(m => m.MemberId != vm.Account.MemberId).MemberId;

                session.ShowcasePresence.RaiseTyping(room, peer, true);
                string label = vm.Room.Presence.TypingLabel;
                Assert.NotEmpty(label);

                await vm.DisposeAsync().ConfigureAwait(true);

                // Subscriptions are gone: a stop event no longer changes the label.
                session.ShowcasePresence.RaiseTyping(room, peer, false);
                Assert.Equal(label, vm.Room.Presence.TypingLabel);

                // The 1 s expiry timer is gone: it would have cleared the label after the 6 s TTL.
                time.Advance(TimeSpan.FromSeconds(10));
                Assert.Equal(label, vm.Room.Presence.TypingLabel);
            }
        }
    }
}
