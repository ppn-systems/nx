// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Context;
using Nx.Abstractions.Identity.Members;
using Nx.Abstractions.Persistence;
using Nx.Application.Identity.Members;
using Nx.Application.Tests.Identity.Roles;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Server.TestDoubles;
using NSubstitute;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Identity.Members;

/// <summary>The bounds of the read of picture ids, and that nobody is asked without a principal.</summary>
public sealed class MemberPicturesServiceTests
{
    private readonly IMemberDirectoryReader _directory = Substitute.For<IMemberDirectoryReader>();

    private MemberAccountService Service()
    {
        InMemoryIdentityStore identity = new();
        return new MemberAccountService(
            _directory, identity, identity, identity, new RoleChangeHarness.RecordingRealtime(), new FakeTimeProvider(),
            new InMemoryStorageObjectStore(), new InMemoryPushDeviceRegistry(), identity);
    }

    private static RequestContext Caller(OrganizationId organization, MemberId member)
        => new(organization, member, DeviceSessionId.NewVersion7(), Guid.NewGuid(), OrganizationRole.Member,
            OrganizationCapabilities.None, EffectivePermissionSet.Empty, 1, 101, default);

    [Theory]
    [InlineData(0, OpStatus.Invalid, false)]
    [InlineData(1, OpStatus.Ok, true)]
    [InlineData(100, OpStatus.Ok, true)]
    [InlineData(101, OpStatus.Invalid, false)]
    public async Task TheList_HoldsOneToOneHundredMembers(int count, OpStatus expected, bool read)
    {
        MemberId[] ids = [.. Enumerable.Range(0, count).Select(static _ => MemberId.NewVersion7())];
        OrganizationId organization = OrganizationId.NewVersion7();

        MemberPicturesOutcome outcome = await this.Service().GetMemberPicturesAsync(Caller(organization, MemberId.NewVersion7()), ids).ConfigureAwait(true);

        Assert.Equal(expected, outcome.Status);
        Assert.Equal(read ? 1 : 0, _directory.ReceivedCalls().Count());
    }

    [Fact]
    public async Task WithoutAPrincipal_NothingIsRead()
    {
        MemberPicturesOutcome outcome = await this.Service()
            .GetMemberPicturesAsync(Caller(default, default), [MemberId.NewVersion7()]).ConfigureAwait(true);

        Assert.Equal(OpStatus.Unauthorized, outcome.Status);
        Assert.Empty(_directory.ReceivedCalls());
    }
}
