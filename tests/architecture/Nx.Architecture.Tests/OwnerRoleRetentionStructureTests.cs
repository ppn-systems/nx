// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins that the last-owner retention rule lives only in the pure Domain policy.</summary>
public sealed class OwnerRoleRetentionStructureTests
{
    [Fact]
    public void OrganizationRbacService_DecidesOwnerRetentionThroughPolicy()
    {
        string text = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Identity", "OrganizationRbacService.cs"));

        Assert.Contains("RoleAuthorizationPolicy.KeepsLiveOwnerRole(", text, StringComparison.Ordinal);
        Assert.DoesNotContain("SystemRoleCatalog.OwnerSlug", text, StringComparison.Ordinal);
        Assert.DoesNotContain("IsLiveAt(", text, StringComparison.Ordinal);
    }

    [Fact]
    public void RoleAuthorizationPolicy_OwnerRule_IsPure()
    {
        string text = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Domain", "Identity", "RoleAuthorizationPolicy.cs"));

        Assert.Contains("KeepsLiveOwnerRole", text, StringComparison.Ordinal);
        foreach (string forbidden in new[] { "Task", "async ", "using Nx.Application", "using Nx.Abstractions", "DateTime.", "TimeProvider" })
        {
            Assert.DoesNotContain(forbidden, text, StringComparison.Ordinal);
        }
    }
}
