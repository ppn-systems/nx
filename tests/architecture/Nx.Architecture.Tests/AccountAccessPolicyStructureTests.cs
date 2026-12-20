// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins that account-state access decisions live in exactly one pure Domain policy.</summary>
public sealed class AccountAccessPolicyStructureTests
{
    private static string IdentitySource(string file)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Identity", file));

    [Fact]
    public void IdentitySessionService_DecidesSignInAndResumeThroughAccountAccessPolicy()
    {
        string text = IdentitySource("IdentitySessionService.cs");
        Assert.Contains("AccountAccessPolicy.EvaluateSignIn(", text, StringComparison.Ordinal);
        Assert.Contains("AccountAccessPolicy.EvaluateSessionResume(", text, StringComparison.Ordinal);
        Assert.Contains("AccountAccessPolicy.RequiresActivationOnSignIn(", text, StringComparison.Ordinal);
        Assert.DoesNotContain("OrganizationStatus.Suspended", text, StringComparison.Ordinal);
        Assert.DoesNotContain("MemberStatus.Active", text, StringComparison.Ordinal);
        Assert.DoesNotContain("MemberStatus.Invited", text, StringComparison.Ordinal);
    }

    [Fact]
    public void MemberAccountService_UsesCanActAsSelf()
    {
        string text = IdentitySource("MemberAccountService.cs");
        Assert.Contains("AccountAccessPolicy.CanActAsSelf(", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Status != MemberStatus.Active", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AccountAccessPolicy_IsPure()
    {
        string path = Path.Combine(RepositoryLayout.Root, "server", "Nx.Domain", "Identity", "AccountAccessPolicy.cs");
        Assert.True(File.Exists(path));
        string text = File.ReadAllText(path);
        Assert.Contains("static class AccountAccessPolicy", text, StringComparison.Ordinal);
        foreach (string forbidden in new[] { "Task", "async ", "using Nx.Application", "using Nx.Abstractions", "DateTime" })
        {
            Assert.DoesNotContain(forbidden, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AccountAccessPolicy_IsOnlyCalledFromTheIdentityApplicationServices()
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
            string name = Path.GetFileName(file);
            bool allowed = name is "IdentitySessionService.cs" or "MemberAccountService.cs";
            Assert.Equal(allowed, File.ReadAllText(file).Contains("AccountAccessPolicy.", StringComparison.Ordinal));
        }
    }
}
