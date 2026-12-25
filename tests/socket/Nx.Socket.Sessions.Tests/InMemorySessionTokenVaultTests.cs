// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Xunit;

namespace Nx.Socket.Sessions.Tests;

public sealed class InMemorySessionTokenVaultTests
{
    private static readonly Guid s_organization = Guid.Parse("01930000-0000-7000-8000-000000000001");
    private static readonly Guid s_otherOrganization = Guid.Parse("01930000-0000-7000-8000-000000000002");

    [Fact]
    public async Task ReadMostRecentOfOrganization_ReturnsItsNewestEntryOnly()
    {
        InMemorySessionTokenVault vault = new();
        Assert.Null(await vault.ReadMostRecentOfOrganizationAsync(s_organization).ConfigureAwait(true));
        SessionVaultEntry newest = Entry("b", s_organization, 30);
        await vault.WriteAsync(Entry("a", s_organization, 10)).ConfigureAwait(true);
        await vault.WriteAsync(newest).ConfigureAwait(true);
        await vault.WriteAsync(Entry("c", s_organization, 20)).ConfigureAwait(true);
        await vault.WriteAsync(Entry("d", s_otherOrganization, 40)).ConfigureAwait(true);

        Assert.Equal(newest, await vault.ReadMostRecentOfOrganizationAsync(s_organization).ConfigureAwait(true));
        Assert.Null(await vault.ReadMostRecentOfOrganizationAsync(Guid.CreateVersion7()).ConfigureAwait(true));
    }

    [Fact]
    public async Task ReadAll_ReturnsEveryEntry_TheMostRecentlyUsedFirst()
    {
        InMemorySessionTokenVault vault = new();
        Assert.Empty(await vault.ReadAllAsync().ConfigureAwait(true));
        SessionVaultEntry middle = Entry("a", s_organization, 20);
        SessionVaultEntry oldest = Entry("b", s_organization, 10);
        SessionVaultEntry newest = Entry("c", s_otherOrganization, 30);
        await vault.WriteAsync(middle).ConfigureAwait(true);
        await vault.WriteAsync(oldest).ConfigureAwait(true);
        await vault.WriteAsync(newest).ConfigureAwait(true);

        Assert.Equal([newest, middle, oldest], await vault.ReadAllAsync().ConfigureAwait(true));
    }

    private static SessionVaultEntry Entry(string slug, Guid organizationId, long lastUsed)
        => new(
            SessionVaultKey.Create("a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90", slug, organizationId),
            "chat.example.test:443",
            "wss://chat.example.test/ws/",
            organizationId,
            "Tôi",
            "me@example.test",
            "token-" + slug,
            lastUsed);
}
