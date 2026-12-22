// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins that system-role seeding and member-role assignment are set-based and tenant-scoped.</summary>
public sealed class IdentityRoleBatchStructureTests
{
    private static string Identity(string file)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Infrastructure", "Persistence", "Identity", file));

    private static string Constant(string text, string name)
    {
        int start = text.IndexOf(name + " =", StringComparison.Ordinal);
        Assert.True(start >= 0, name);
        return text[start..text.IndexOf("\"\"\";", start, StringComparison.Ordinal)];
    }

    [Fact]
    public void IdentitySql_RoleBatchConstants_AreSetBasedAndTenantScoped()
    {
        string text = Identity("IdentitySql.cs");

        Assert.DoesNotContain("EnsureSystemRole =", text, StringComparison.Ordinal);
        Assert.DoesNotContain("BumpEpochForRoleHolders", text, StringComparison.Ordinal);
        Assert.DoesNotContain("InsertMemberRole =", text, StringComparison.Ordinal);

        string seed = Constant(text, "EnsureSystemRoles");
        string bump = Constant(text, "BumpEpochForRolesHolders");
        string insert = Constant(text, "InsertMemberRoles");

        Assert.Contains("organization_id", seed, StringComparison.Ordinal);
        Assert.Contains("organization_id", bump, StringComparison.Ordinal);
        Assert.Contains("organization_id", insert, StringComparison.Ordinal);
        Assert.Contains("unnest(", seed, StringComparison.Ordinal);
        Assert.Contains("unnest(", insert, StringComparison.Ordinal);
        Assert.Contains("$1::uuid", seed, StringComparison.Ordinal);
        Assert.Contains("$1::uuid", insert, StringComparison.Ordinal);
        Assert.Contains("role_id = ANY($2::uuid[])", bump, StringComparison.Ordinal);
    }

    [Fact]
    public void Stores_UseOneBatchCommandPerOperation()
    {
        string roleStore = Identity("PostgresOrganizationRoleStore.cs");
        string credentialStore = Identity("PostgresMemberCredentialStore.cs");

        foreach (string text in new[] { roleStore, credentialStore })
        {
            Assert.DoesNotContain("IdentitySql.EnsureSystemRole,", text, StringComparison.Ordinal);
            Assert.DoesNotContain("IdentitySql.InsertMemberRole,", text, StringComparison.Ordinal);
            Assert.DoesNotContain("IdentitySql.BumpEpochForRoleHolders", text, StringComparison.Ordinal);
        }

        Assert.Equal(1, Count(roleStore, "IdentitySql.InsertMemberRoles"));
        Assert.Equal(1, Count(roleStore, "IdentitySql.EnsureSystemRoles"));
        Assert.Equal(1, Count(roleStore, "IdentitySql.BumpEpochForRolesHolders"));
        Assert.Equal(1, Count(credentialStore, "IdentitySql.InsertMemberRoles"));
    }

    private static int Count(string source, string needle)
    {
        int count = 0;
        int index = 0;
        while ((index = source.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }
}
