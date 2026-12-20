// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins that member-target authority is decided in exactly one shared guard.</summary>
public sealed class MemberTargetAuthorityStructureTests
{
    private static readonly string[] s_services = ["MemberAdminService.cs", "IdentitySessionService.cs", "OrganizationRbacService.cs"];

    private static string IdentitySource(string file)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Identity", file));

    [Fact]
    public void IdentityServices_DoNotInlineThePriorityAndPermissionPair()
    {
        foreach (string file in s_services)
        {
            Assert.DoesNotContain("CallerHoldsAllEffectivePermissions(", IdentitySource(file), StringComparison.Ordinal);
        }

        Assert.DoesNotContain("HasStrictPriorityAuthority(", IdentitySource("MemberAdminService.cs"), StringComparison.Ordinal);
        Assert.DoesNotContain("HasStrictPriorityAuthority(", IdentitySource("IdentitySessionService.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void MemberAdminService_IdentitySessionService_OrganizationRbacService_UseTheSharedGuard()
    {
        foreach (string file in s_services)
        {
            Assert.Contains("MemberTargetAuthorityGuard.RequireAuthorityOverAsync(", IdentitySource(file), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void MemberTargetAuthorityGuard_IsTheOnlyApplicationCallerOfTheMemberPolicy()
    {
        string root = Path.Combine(RepositoryLayout.Root, "server", "Nx.Application");
        string[] files =
        [
            .. Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                    && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal)),
        ];
        Assert.NotEmpty(files);

        foreach (string file in files)
        {
            string text = File.ReadAllText(file);
            bool isGuard = Path.GetFileName(file) == "MemberTargetAuthorityGuard.cs";
            Assert.Equal(isGuard, text.Contains("CanActOnMemberPermissions(", StringComparison.Ordinal));
            Assert.DoesNotContain("CallerHoldsAllEffectivePermissions(", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void RoleAuthorizationPolicy_StaysPure()
    {
        string source = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Domain", "Identity", "RoleAuthorizationPolicy.cs"));

        Assert.Contains("CanActOnMemberPermissions(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Task", source, StringComparison.Ordinal);
        Assert.DoesNotContain("async ", source, StringComparison.Ordinal);
        Assert.DoesNotContain("IMemberPermissionResolver", source, StringComparison.Ordinal);
    }
}
