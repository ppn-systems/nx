// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Guards the direct-SSH deploy workflow: pinned host key, per-environment credentials, read-only registry permission,
/// whole-string input validation and the Docker-free script tests running in CI.
/// </summary>
public sealed class DeployHardeningTests
{
    private const string Workflow = ".github/workflows/deploy.yml";

    private static string Read(string relative)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative)).Replace("\r", string.Empty, StringComparison.Ordinal);

    [Fact]
    public void DeployWorkflow_PinsHostKey_NeverAcceptsNew()
    {
        string workflow = Read(Workflow);
        Assert.Contains("StrictHostKeyChecking yes", workflow, StringComparison.Ordinal);
        Assert.DoesNotContain("accept-new", workflow, StringComparison.Ordinal);
        Assert.DoesNotContain("ssh-keyscan", workflow, StringComparison.Ordinal);
        Assert.Contains("DEPLOY_SSH_KNOWN_HOSTS POSTGRES_PASSWORD", workflow.Replace("\\\n            ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("HostKeyAlgorithms ssh-ed25519", workflow, StringComparison.Ordinal);
        Assert.Contains("BatchMode yes", workflow, StringComparison.Ordinal);
        Assert.Contains("rm -rf ~/.ssh/deploy_key ~/.ssh/config ~/.ssh/known_hosts", workflow, StringComparison.Ordinal);
    }

    [Fact]
    public void DeployWorkflow_UsesPerEnvironmentSshSecrets()
    {
        string workflow = Read(Workflow);
        foreach (string key in new[] { "DEPLOY_HOST", "DEPLOY_USER", "DEPLOY_SSH_KEY" })
        {
            Assert.Contains($"{key}: ${{{{ secrets.{key} }}}}", workflow, StringComparison.Ordinal);
        }

        Assert.Contains("DEPLOY_SSH_KNOWN_HOSTS: ${{ vars.DEPLOY_SSH_KNOWN_HOSTS }}", workflow, StringComparison.Ordinal);
        Assert.DoesNotContain("secrets.DEPLOY_SSH_KNOWN_HOSTS", workflow, StringComparison.Ordinal);
    }

    [Fact]
    public void DeployWorkflow_GrantsOnlyPackagesRead()
    {
        string workflow = Read(Workflow);
        Assert.Contains("packages: read", workflow, StringComparison.Ordinal);
        Assert.DoesNotContain("packages: write", workflow, StringComparison.Ordinal);
        string packages = Read(".github/workflows/packages.yml");
        int start = packages.IndexOf("  deploy-staging:", StringComparison.Ordinal);
        Assert.True(start >= 0);
        string block = packages[start..];
        Assert.Contains("packages: read", block, StringComparison.Ordinal);
        Assert.DoesNotContain("packages: write", block, StringComparison.Ordinal);
    }

    [Fact]
    public void DeployWorkflow_RejectsLatestTag()
    {
        string workflow = Read(Workflow);
        Assert.Contains("::error::version must be one exact released tag, not 'latest'", workflow, StringComparison.Ordinal);
    }

    [Fact]
    public void DeployWorkflow_ValidatesWholeStrings_NotPerLine()
    {
        string workflow = Read(Workflow);
        foreach (string line in workflow.Split('\n'))
        {
            bool herestringGrep = line.Contains("grep", StringComparison.Ordinal) && line.Contains("<<<", StringComparison.Ordinal);
            if (!herestringGrep)
            {
                continue;
            }

            Assert.DoesNotContain("<<<\"$DEPLOY_", line, StringComparison.Ordinal);
            Assert.DoesNotContain("<<<\"$VERSION", line, StringComparison.Ordinal);
            Assert.DoesNotContain("<<<\"$NX_PAGE_TOKEN_KEY", line, StringComparison.Ordinal);
        }

        Assert.Contains("matches() { [[ $1 != *$'\\n'* && $1 != *$'\\r'* && $1 =~ $2 ]]; }", workflow, StringComparison.Ordinal);
        Assert.Contains("remote credential files", workflow, StringComparison.Ordinal);
        Assert.Contains("|| true", workflow, StringComparison.Ordinal);
    }

    [Fact]
    public void CiRunsDeployScriptTests_InSatellitesShardOnly()
    {
        string ci = Read(".github/workflows/ci.yml");
        int step = ci.IndexOf("name: Deploy script tests", StringComparison.Ordinal);
        Assert.True(step >= 0);
        Assert.Equal(step, ci.LastIndexOf("name: Deploy script tests", StringComparison.Ordinal));
        string block = ci[step..ci.IndexOf("- name: Build", step, StringComparison.Ordinal)];
        Assert.Contains("if: matrix.shard == 'satellites'", block, StringComparison.Ordinal);
        Assert.Contains("run: bash deploy/remote-deploy.test.sh", block, StringComparison.Ordinal);
        Assert.Equal(1, ci.Split("remote-deploy.test.sh", StringSplitOptions.None).Length - 1);
    }
}
