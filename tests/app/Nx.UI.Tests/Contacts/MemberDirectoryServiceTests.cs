// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Shell.Services.Contacts;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Contacts;

/// <summary>Direct tests of <see cref="MemberDirectoryService"/>.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class MemberDirectoryServiceTests
{
    private static readonly Guid s_stranger = Guid.Parse("01930000-0000-7000-8000-00000000e401");

    [Fact]
    public async Task GetMemberNames_AllKnown_ListsTheDirectoryOnce()
    {
        Fixture f = new();
        _ = f.Socket.Members.ListOrganizationMembersAsync(Arg.Any<CancellationToken>()).Returns(Members());

        _ = await f.Service.GetMemberNamesAsync([SessionHarness.Other], CancellationToken.None).ConfigureAwait(true);
        IReadOnlyDictionary<Guid, string> second = await f.Service.GetMemberNamesAsync([SessionHarness.Other, Guid.Empty], CancellationToken.None).ConfigureAwait(true);

        Assert.Equal("Lan", second[SessionHarness.Other]);
        Assert.Equal("Tôi", second[SessionHarness.Me]);
        _ = await f.Socket.Members.Received(1).ListOrganizationMembersAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task GetMemberNames_UnknownId_RefreshesTheDirectory()
    {
        Fixture f = new();
        _ = f.Socket.Members.ListOrganizationMembersAsync(Arg.Any<CancellationToken>()).Returns(Members());
        _ = await f.Service.GetMemberNamesAsync([SessionHarness.Other], CancellationToken.None).ConfigureAwait(true);

        _ = await f.Service.GetMemberNamesAsync([s_stranger], CancellationToken.None).ConfigureAwait(true);

        _ = await f.Socket.Members.Received(2).ListOrganizationMembersAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task GetMemberNames_DirectoryThrows_FallsBackToTheCachedMapOrTheAccountOnly_AndCancellationPropagates()
    {
        Fixture f = new();
        _ = f.Socket.Members.ListOrganizationMembersAsync(Arg.Any<CancellationToken>())
            .Returns<(OpStatus, IReadOnlyList<OrganizationMemberSnapshot>)>(_ => throw new InvalidOperationException("down"));

        IReadOnlyDictionary<Guid, string> accountOnly = await f.Service.GetMemberNamesAsync([SessionHarness.Other], CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(["Tôi"], accountOnly.Values);

        _ = f.Socket.Members.ListOrganizationMembersAsync(Arg.Any<CancellationToken>()).Returns(Members());
        _ = await f.Service.GetMemberNamesAsync([SessionHarness.Other], CancellationToken.None).ConfigureAwait(true);
        _ = f.Socket.Members.ListOrganizationMembersAsync(Arg.Any<CancellationToken>())
            .Returns<(OpStatus, IReadOnlyList<OrganizationMemberSnapshot>)>(_ => throw new InvalidOperationException("down"));
        IReadOnlyDictionary<Guid, string> cached = await f.Service.GetMemberNamesAsync([s_stranger], CancellationToken.None).ConfigureAwait(true);
        Assert.Equal("Lan", cached[SessionHarness.Other]);

        _ = f.Socket.Members.ListOrganizationMembersAsync(Arg.Any<CancellationToken>())
            .Returns<(OpStatus, IReadOnlyList<OrganizationMemberSnapshot>)>(_ => throw new OperationCanceledException());
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => f.Service.GetMemberNamesAsync([s_stranger], CancellationToken.None)).ConfigureAwait(true);
    }

    [Fact]
    public async Task Search_ExcludesSelf_PassesTheCursorOn_LearnsTheNames_AndNotOkReturnsNothing()
    {
        Fixture f = new();
        Guid last = Guid.CreateVersion7();
        _ = f.Socket.Members.SearchOrganizationMembersAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new MemberSearchSnapshot(OpStatus.Ok, Members().Item2, true, "lan", last));

        MemberSearchPage page = await f.Service.SearchAsync("la", null).ConfigureAwait(true);

        Assert.Equal(SessionHarness.Other, Assert.Single(page.Members).MemberId);
        Assert.Equal(new MemberSearchCursor("lan", last), page.Next);
        Assert.Equal("Lan", f.Service.CachedNames()[SessionHarness.Other]);

        _ = await f.Service.SearchAsync("la", page.Next).ConfigureAwait(true);
        _ = await f.Socket.Members.Received(1).SearchOrganizationMembersAsync("la", MemberDirectoryService.SearchPageSize, "lan", last, Arg.Any<CancellationToken>()).ConfigureAwait(true);

        _ = f.Socket.Members.SearchOrganizationMembersAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new MemberSearchSnapshot(OpStatus.Forbidden, [], false, string.Empty, Guid.Empty));
        MemberSearchPage refused = await f.Service.SearchAsync("la", null).ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, refused.Status);
        Assert.Empty(refused.Members);
    }

    [Fact]
    public async Task ResolveNames_AsksTheProfileOfAMemberTheListingDoesNotHold()
    {
        Fixture f = new();
        _ = f.Socket.Members.ListOrganizationMembersAsync(Arg.Any<CancellationToken>()).Returns(Members());
        _ = await f.Service.GetMemberNamesAsync([SessionHarness.Other], CancellationToken.None).ConfigureAwait(true);
        _ = f.Socket.Members.GetMemberProfileAsync(s_stranger, Arg.Any<CancellationToken>())
            .Returns((OpStatus.Ok, new MemberProfileSnapshot(s_stranger, "Xa", string.Empty, string.Empty, string.Empty, default, 0, 0, 0, Guid.Empty, Guid.Empty)));

        IReadOnlyDictionary<Guid, string> names = await f.Service.ResolveNamesAsync([SessionHarness.Other, s_stranger], CancellationToken.None).ConfigureAwait(true);

        Assert.Equal("Lan", names[SessionHarness.Other]);
        Assert.Equal("Xa", names[s_stranger]);
    }

    [Fact]
    public async Task CachedNames_EmptyBeforeALoad_ThenTheLoadedMap_WithoutSocketCalls()
    {
        Fixture f = new();
        Assert.Empty(f.Service.CachedNames());
        _ = f.Socket.Members.ListOrganizationMembersAsync(Arg.Any<CancellationToken>()).Returns(Members());
        _ = await f.Service.GetMemberNamesAsync([SessionHarness.Other], CancellationToken.None).ConfigureAwait(true);
        f.Socket.ClearFeatureCalls();

        Assert.Equal("Lan", f.Service.CachedNames()[SessionHarness.Other]);
        Assert.Empty(f.Socket.FeatureCalls());
    }

    [Fact]
    public async Task CachedNames_BeforeALoad_ReturnsTheSameEmptyInstanceEveryTime()
    {
        Fixture f = new();
        IReadOnlyDictionary<Guid, string> first = f.Service.CachedNames();
        Assert.Same(first, f.Service.CachedNames());
        Assert.Empty(first);

        _ = f.Socket.Members.ListOrganizationMembersAsync(Arg.Any<CancellationToken>()).Returns(Members());
        _ = await f.Service.GetMemberNamesAsync([SessionHarness.Other], CancellationToken.None).ConfigureAwait(true);

        Assert.NotSame(first, f.Service.CachedNames());
    }

    [Fact]
    public async Task GetMemberNames_UsesTheLiveAccount_NotACachedCopy()
    {
        Fixture f = new();
        _ = f.Socket.Members.ListOrganizationMembersAsync(Arg.Any<CancellationToken>())
            .Returns<(OpStatus, IReadOnlyList<OrganizationMemberSnapshot>)>(_ => throw new InvalidOperationException("down"));
        Assert.Equal("Tôi", (await f.Service.GetMemberNamesAsync([], CancellationToken.None).ConfigureAwait(true))[SessionHarness.Me]);

        f.State.Account = f.State.Account with { DisplayName = "Mới" };

        Assert.Equal("Mới", (await f.Service.GetMemberNamesAsync([], CancellationToken.None).ConfigureAwait(true))[SessionHarness.Me]);
    }

    private static (OpStatus, IReadOnlyList<OrganizationMemberSnapshot>) Members()
        => (OpStatus.Ok,
        [
            new OrganizationMemberSnapshot(SessionHarness.Me, "Tôi", "me@example.test"),
            new OrganizationMemberSnapshot(SessionHarness.Other, "Lan", "lan@example.test"),
        ]);

    private sealed class Fixture
    {
        public Fixture()
        {
            this.Socket = Substitute.For<ISocketSession>();
            this.State = new FakeWorkspaceSessionState();
            this.Service = new MemberDirectoryService(this.Socket.Members, this.State);
        }

        public ISocketSession Socket { get; }

        public FakeWorkspaceSessionState State { get; }

        public MemberDirectoryService Service { get; }
    }
}
