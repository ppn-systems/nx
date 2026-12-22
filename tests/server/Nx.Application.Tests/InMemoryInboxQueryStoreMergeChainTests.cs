// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Proves the in-memory inbox double follows the same bounded, fail-closed merge-chain rule as the SQL.</summary>
public sealed class InMemoryInboxQueryStoreMergeChainTests
{
    private static readonly OrganizationId s_organizationA = new(Guid.Parse("01930000-0000-7000-8000-00000000f101"));
    private static readonly OrganizationId s_organizationB = new(Guid.Parse("01930000-0000-7000-8000-00000000f102"));
    private static readonly DateTimeOffset s_now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static ContactProfile Profile(Guid id)
        => new() { Id = id, DisplayName = "root", ProviderDisplayName = "root", UpdatedAt = s_now };

    private static InMemoryInboxQueryStore CreateStore() => new(new InMemoryOmnichannelStore());

    private static Guid[] SeedChain(InMemoryInboxQueryStore store, OrganizationId organization, int hops)
    {
        Guid[] ids = new Guid[hops + 1];
        for (int i = 0; i <= hops; i++)
        {
            ids[i] = Guid.CreateVersion7();
        }

        for (int i = 0; i < hops; i++)
        {
            store.SeedMerge(organization, ids[i], ids[i + 1]);
        }

        store.SeedContact(organization, Profile(ids[hops]));
        return ids;
    }

    [Fact]
    public async Task GetContact_EightHopChain_ResolvesToRoot()
    {
        InMemoryInboxQueryStore store = CreateStore();
        Guid[] ids = SeedChain(store, s_organizationA, 8);

        ContactProfile? result = await store.GetContactAsync(s_organizationA, ids[0]).ConfigureAwait(true);

        Assert.NotNull(result);
        Assert.Equal(ids[8], result.Id);
    }

    [Fact]
    public async Task GetContact_NineHopChain_ReturnsNull()
    {
        InMemoryInboxQueryStore store = CreateStore();
        Guid[] ids = SeedChain(store, s_organizationA, 9);

        ContactProfile? result = await store.GetContactAsync(s_organizationA, ids[0]).ConfigureAwait(true);

        Assert.Null(result);
    }

    [Fact]
    public async Task GetContact_MergeCycle_ReturnsNullAndDoesNotHang()
    {
        InMemoryInboxQueryStore store = CreateStore();
        Guid a = Guid.CreateVersion7();
        Guid b = Guid.CreateVersion7();
        store.SeedMerge(s_organizationA, a, b);
        store.SeedMerge(s_organizationA, b, a);

        ContactProfile? result = await store.GetContactAsync(s_organizationA, a).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);

        Assert.Null(result);
    }

    [Fact]
    public async Task GetContact_PointerSeededInAnotherOrganization_IsNeverFollowed()
    {
        InMemoryInboxQueryStore store = CreateStore();
        Guid stale = Guid.CreateVersion7();
        Guid survivor = Guid.CreateVersion7();
        store.SeedMerge(s_organizationA, stale, survivor);
        store.SeedContact(s_organizationB, Profile(survivor));

        ContactProfile? fromA = await store.GetContactAsync(s_organizationA, stale).ConfigureAwait(true);
        ContactProfile? fromB = await store.GetContactAsync(s_organizationB, survivor).ConfigureAwait(true);

        Assert.Null(fromA);
        Assert.NotNull(fromB);
        Assert.Equal(survivor, fromB.Id);
    }

    [Fact]
    public async Task GetContact_SingleHopMerge_StillResolvesToSurvivor()
    {
        InMemoryInboxQueryStore store = CreateStore();
        Guid[] ids = SeedChain(store, s_organizationA, 1);

        ContactProfile? result = await store.GetContactAsync(s_organizationA, ids[0]).ConfigureAwait(true);

        Assert.NotNull(result);
        Assert.Equal(ids[1], result.Id);
    }
}
