// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Guards that NuGet restore uses nuget.org only and that the computed image tag is documented as never set by hand.</summary>
public sealed class NuGetSourceTests
{
    private const string SecretsDoc = "docs/deploy/secrets-and-variables.md";

    private static string Read(string relative)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative)).Replace("\r", string.Empty, StringComparison.Ordinal);

    [Fact]
    public void NuGetConfig_MapsNalixOnlyToNuGetOrg()
    {
        string text = Read("nuget.config");
        Assert.DoesNotContain("key=\"github\"", text, StringComparison.Ordinal);
        Assert.Contains("<packageSource key=\"nuget.org\">", text, StringComparison.Ordinal);
    }

    [Fact]
    public void CiAndDeployAdmin_DoNotConfigureGitHubPackagesFeed()
    {
        foreach (string file in new[]
        {
            ".github/actions/setup-dotnet/action.yml",
            ".github/workflows/ci.yml",
            ".github/workflows/deploy-admin.yml",
            "scripts/gh-bootstrap-environments.sh",
            SecretsDoc,
        })
        {
            string text = Read(file);
            Assert.DoesNotContain("GH_PACKAGES_TOKEN", text, StringComparison.Ordinal);
            Assert.DoesNotContain("nuget.pkg.github.com", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ImageTagDoc_StatesComputedNeverSetByHand()
    {
        string text = Read(SecretsDoc);
        Assert.Contains("không bao giờ đặt tay", text, StringComparison.Ordinal);
        Assert.Contains("\n| `NX_IMAGE_TAG`", text, StringComparison.Ordinal);
    }
}
