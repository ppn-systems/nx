// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Socket.Identity.Members;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Xunit;

namespace Nx.UI.Tests.Contacts;

/// <summary>Facade behaviour of the cached member-name directory used by the omnichannel concern.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; sessions are disposed via await using.")]
public sealed class MemberDirectoryBehaviourTests
{
    private static readonly string[] s_read = [OmnichannelPermissions.Read];
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000d001");
    private static readonly Guid s_stranger = Guid.Parse("01930000-0000-7000-8000-00000000d101");

    [Fact]
    public async Task SetAssignees_UnknownMember_RefreshesTheDirectory()
    {
        SessionHarness h = NewHarness();
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_room)).ConfigureAwait(true);

            (OpStatus status, IReadOnlyList<Guid> ids, string summary) = await h.Session
                .CustomerConversations.SetOmnichannelAssigneesAsync(s_room, [SessionHarness.Other, s_stranger]).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.Equal([SessionHarness.Other], ids);
            Assert.Equal("Lan", summary);
            _ = await h.Socket.Members.Received(2).DirectoryPageAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ChannelMessagePush_UsesCachedNamesWithoutAnySocketCall()
    {
        SessionHarness h = NewHarness();
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_room)).ConfigureAwait(true);
            h.Socket.ClearFeatureCalls();
            List<ChatMessageItem> received = [];
            h.Session.MessageReceived += received.Add;

            h.PushChannelMessage(ChannelSnapshots.Msg(s_room, 1, SessionHarness.Other, MessageDirection.Outbound));

            Assert.Equal("Lan", Assert.Single(received).SenderName);
            _ = await h.Socket.Members.DidNotReceive().DirectoryPageAsync().ConfigureAwait(true);
            Assert.Empty(h.Socket.FeatureCalls());
        }
    }

    private static SessionHarness NewHarness()
    {
        SessionHarness h = new(s_read) { Directory = [new OrganizationMemberSnapshot(SessionHarness.Other, "Lan", "lan@example.test")] };
        _ = h.Socket.Conversations.SetConversationAssigneesAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        return h;
    }
}
