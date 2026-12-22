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
using Nx.Socket.Identity;
using Nx.UI.Core.Models;
using Xunit;

namespace Nx.UI.Tests.Session;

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
    public async Task SetAssignees_AllNamesKnown_ListsTheDirectoryOnce_AcrossTwoCalls()
    {
        SessionHarness h = NewHarness();
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_room)).ConfigureAwait(true);

            (OpStatus first, _, string summaryFirst) = await h.Session.SetOmnichannelAssigneesAsync(s_room, [SessionHarness.Other]).ConfigureAwait(true);
            (OpStatus second, _, string summarySecond) = await h.Session.SetOmnichannelAssigneesAsync(s_room, [SessionHarness.Other]).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, first);
            Assert.Equal(OpStatus.Ok, second);
            Assert.Equal("Lan", summaryFirst);
            Assert.Equal("Lan", summarySecond);
            _ = await h.Socket.Members.Received(1).ListOrganizationMembersAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SetAssignees_UnknownMember_RefreshesTheDirectory()
    {
        SessionHarness h = NewHarness();
        await using (h.ConfigureAwait(true))
        {
            await h.SeedChannelRoomsAsync(ChannelSnapshots.Conv(s_room)).ConfigureAwait(true);

            (OpStatus status, IReadOnlyList<Guid> ids, string summary) = await h.Session
                .SetOmnichannelAssigneesAsync(s_room, [SessionHarness.Other, s_stranger]).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.Equal([SessionHarness.Other], ids);
            Assert.Equal("Lan", summary);
            _ = await h.Socket.Members.Received(2).ListOrganizationMembersAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task GetMemberNames_DirectoryThrows_FallsBackToTheCachedMapOrTheAccountOnly()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            _ = h.Socket.Members.ListOrganizationMembersAsync(Arg.Any<CancellationToken>())
                .Returns<(OpStatus, IReadOnlyList<OrganizationMemberSnapshot>)>(_ => throw new InvalidOperationException("down"));
            _ = h.Socket.Conversations.SetConversationAssigneesAsync(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);

            // No cache yet: only the account itself is known.
            (_, IReadOnlyList<Guid> accountOnly, string accountSummary) = await h.Session
                .SetOmnichannelAssigneesAsync(s_room, [SessionHarness.Me, SessionHarness.Other]).ConfigureAwait(true);
            Assert.Equal([SessionHarness.Me], accountOnly);
            Assert.Equal("Tôi", accountSummary);

            // Cache filled by a good directory, then the directory fails for an unknown id: the cached map answers.
            _ = h.Socket.Members.ListOrganizationMembersAsync(Arg.Any<CancellationToken>()).Returns(
                (OpStatus.Ok, (IReadOnlyList<OrganizationMemberSnapshot>)[new OrganizationMemberSnapshot(SessionHarness.Other, "Lan", "lan@example.test")]));
            _ = await h.Session.SetOmnichannelAssigneesAsync(s_room, [SessionHarness.Other]).ConfigureAwait(true);
            _ = h.Socket.Members.ListOrganizationMembersAsync(Arg.Any<CancellationToken>())
                .Returns<(OpStatus, IReadOnlyList<OrganizationMemberSnapshot>)>(_ => throw new InvalidOperationException("down"));

            (_, IReadOnlyList<Guid> cached, string cachedSummary) = await h.Session
                .SetOmnichannelAssigneesAsync(s_room, [SessionHarness.Other, s_stranger]).ConfigureAwait(true);

            Assert.Equal([SessionHarness.Other], cached);
            Assert.Equal("Lan", cachedSummary);
        }
    }

    [Fact]
    public async Task LoadOrganizationDirectory_ExcludesSelf_AndNotOkOrEmptyReturnsEmpty()
    {
        SessionHarness h = new(s_read);
        await using (h.ConfigureAwait(true))
        {
            _ = h.Socket.Members.ListOrganizationMembersAsync(Arg.Any<CancellationToken>()).Returns(
                (OpStatus.Ok, (IReadOnlyList<OrganizationMemberSnapshot>)
                [
                    new OrganizationMemberSnapshot(SessionHarness.Me, "Tôi", "me@example.test"),
                    new OrganizationMemberSnapshot(SessionHarness.Other, "Lan", "lan@example.test"),
                ]));

            IReadOnlyList<ConversationMemberItem> members = await h.Session.LoadOrganizationDirectoryAsync().ConfigureAwait(true);

            ConversationMemberItem only = Assert.Single(members);
            Assert.Equal(SessionHarness.Other, only.MemberId);

            _ = h.Socket.Members.ListOrganizationMembersAsync(Arg.Any<CancellationToken>())
                .Returns((OpStatus.Forbidden, (IReadOnlyList<OrganizationMemberSnapshot>)[new OrganizationMemberSnapshot(SessionHarness.Other, "Lan", "l")]));
            Assert.Empty(await h.Session.LoadOrganizationDirectoryAsync().ConfigureAwait(true));

            _ = h.Socket.Members.ListOrganizationMembersAsync(Arg.Any<CancellationToken>())
                .Returns((OpStatus.Ok, (IReadOnlyList<OrganizationMemberSnapshot>)[]));
            Assert.Empty(await h.Session.LoadOrganizationDirectoryAsync().ConfigureAwait(true));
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
            _ = await h.Socket.Members.DidNotReceive().ListOrganizationMembersAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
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
