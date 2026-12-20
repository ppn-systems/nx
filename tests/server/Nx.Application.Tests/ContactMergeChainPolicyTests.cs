// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Infrastructure.Persistence.Omnichannel;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>Decision table for the pure contact merge-chain rule; it must match the recursive SQL row for row.</summary>
public sealed class ContactMergeChainPolicyTests
{
    private static (Guid[] Ids, Dictionary<Guid, Guid?> Rows) BuildChain(int hops)
    {
        Guid[] ids = new Guid[hops + 1];
        Dictionary<Guid, Guid?> rows = [];
        for (int i = 0; i <= hops; i++)
        {
            ids[i] = Guid.CreateVersion7();
        }

        for (int i = 0; i <= hops; i++)
        {
            rows[ids[i]] = i == hops ? null : ids[i + 1];
        }

        return (ids, rows);
    }

    private static MergedIntoLookup Over(Dictionary<Guid, Guid?> rows)
        => (id, out next) =>
        {
            if (rows.TryGetValue(id, out Guid? value))
            {
                next = value;
                return true;
            }

            next = null;
            return false;
        };

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(8)]
    public void ResolveRoot_ChainWithinCap_ReturnsRoot(int hops)
    {
        (Guid[] ids, Dictionary<Guid, Guid?> rows) = BuildChain(hops);

        Assert.Equal(ids[hops], ContactMergeChainPolicy.ResolveRoot(ids[0], Over(rows)));
    }

    [Fact]
    public void ResolveRoot_RootItself_ReturnsItself()
    {
        (Guid[] ids, Dictionary<Guid, Guid?> rows) = BuildChain(0);

        Assert.Equal(ids[0], ContactMergeChainPolicy.ResolveRoot(ids[0], Over(rows)));
    }

    [Fact]
    public void ResolveRoot_OneHop_ReturnsRoot()
    {
        (Guid[] ids, Dictionary<Guid, Guid?> rows) = BuildChain(1);

        Assert.Equal(ids[1], ContactMergeChainPolicy.ResolveRoot(ids[0], Over(rows)));
    }

    [Fact]
    public void ResolveRoot_EightHops_ReturnsRoot()
    {
        (Guid[] ids, Dictionary<Guid, Guid?> rows) = BuildChain(8);

        Assert.Equal(ids[8], ContactMergeChainPolicy.ResolveRoot(ids[0], Over(rows)));
    }

    [Fact]
    public void ResolveRoot_NineHops_ReturnsNull()
    {
        (Guid[] ids, Dictionary<Guid, Guid?> rows) = BuildChain(9);

        Assert.Null(ContactMergeChainPolicy.ResolveRoot(ids[0], Over(rows)));
    }

    [Fact]
    public void ResolveRoot_NineHopChain_FromNextContact_ReturnsRoot()
    {
        (Guid[] ids, Dictionary<Guid, Guid?> rows) = BuildChain(9);

        Assert.Equal(ids[9], ContactMergeChainPolicy.ResolveRoot(ids[1], Over(rows)));
    }

    [Fact]
    public void ResolveRoot_TwoContactCycle_ReturnsNull()
    {
        Guid a = Guid.CreateVersion7();
        Guid b = Guid.CreateVersion7();
        Dictionary<Guid, Guid?> rows = new() { [a] = b, [b] = a };

        Assert.Null(ContactMergeChainPolicy.ResolveRoot(a, Over(rows)));
    }

    [Fact]
    public void ResolveRoot_SelfPointer_ReturnsNull()
    {
        Guid a = Guid.CreateVersion7();
        Dictionary<Guid, Guid?> rows = new() { [a] = a };

        Assert.Null(ContactMergeChainPolicy.ResolveRoot(a, Over(rows)));
    }

    [Fact]
    public void ResolveRoot_StartContactMissing_ReturnsNull()
        => Assert.Null(ContactMergeChainPolicy.ResolveRoot(Guid.CreateVersion7(), Over([])));

    [Fact]
    public void ResolveRoot_PointerToMissingContact_ReturnsNull()
    {
        Guid a = Guid.CreateVersion7();
        Dictionary<Guid, Guid?> rows = new() { [a] = Guid.CreateVersion7() };

        Assert.Null(ContactMergeChainPolicy.ResolveRoot(a, Over(rows)));
    }

    [Fact]
    public void ResolveRoot_LookupIsNeverCalledMoreThanNinePerResolve()
    {
        (Guid[] ids, Dictionary<Guid, Guid?> rows) = BuildChain(20);
        MergedIntoLookup inner = Over(rows);
        int calls = 0;

        Guid? root = ContactMergeChainPolicy.ResolveRoot(
            ids[0],
            (id, out next) =>
            {
                calls++;
                return inner(id, out next);
            });

        Assert.Null(root);
        Assert.Equal(ContactMergeChainPolicy.MaxHops + 1, calls);
    }

    [Fact]
    public void ResolveRoot_NullLookup_Throws()
        => Assert.Throws<ArgumentNullException>(() => ContactMergeChainPolicy.ResolveRoot(Guid.CreateVersion7(), null!));

    [Fact]
    public void MaxHops_MatchesTheSqlCap()
    {
        string expected = $"chain.depth < {ContactMergeChainPolicy.MaxHops}";

        Assert.Contains(expected, InboxQuerySql.ResolveContact, StringComparison.Ordinal);
        Assert.Contains(expected, InboxQuerySql.GetContactProfile, StringComparison.Ordinal);
    }
}
