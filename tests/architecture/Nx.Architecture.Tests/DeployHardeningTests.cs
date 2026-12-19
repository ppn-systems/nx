// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Guards the direct-SSH deploy: pinned host key, per-environment credentials, short-lived registry login,
/// disk guard, bounded prune and the Docker-free script tests running in CI.
/// </summary>
public sealed class DeployHardeningTests
{
    private const string Workflow = ".github/workflows/deploy.yml";
    private const string RemoteDeploy = "deploy/remote-deploy.sh";

    private static string Read(string relative)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative)).Replace("\r", string.Empty, StringComparison.Ordinal);

    [Fact]
    public void DeployWorkflow_HasNoCloudflareAccessSsh()
    {
        foreach (string file in new[] { Workflow, "scripts/gh-bootstrap-environments.sh", "docs/deploy/secrets-and-variables.md" })
        {
            string text = Read(file);
            Assert.DoesNotContain("cloudflared access", text, StringComparison.Ordinal);
            Assert.DoesNotContain("ProxyCommand", text, StringComparison.Ordinal);
            Assert.DoesNotContain("CF_ACCESS", text, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("cloudflared", Read(Workflow), StringComparison.Ordinal);
    }

    [Fact]
    public void DeployWorkflow_PinsHostKey_NeverAcceptsNew()
    {
        string workflow = Read(Workflow);
        Assert.Contains("StrictHostKeyChecking yes", workflow, StringComparison.Ordinal);
        Assert.DoesNotContain("accept-new", workflow, StringComparison.Ordinal);
        Assert.DoesNotContain("ssh-keyscan", workflow, StringComparison.Ordinal);
        Assert.Contains("DEPLOY_SSH_KNOWN_HOSTS CLOUDFLARE_TUNNEL_TOKEN", workflow.Replace("\\\n            ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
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
    public void RemoteDeploy_TrapLogsOutAndRemovesCredentialFiles()
    {
        string script = Read(RemoteDeploy);
        int trap = script.IndexOf("trap cleanup EXIT", StringComparison.Ordinal);
        int firstRead = script.IndexOf(". ./.ghcr-login", StringComparison.Ordinal);
        Assert.True(trap >= 0 && firstRead > trap);
        int start = script.IndexOf("cleanup() {", StringComparison.Ordinal);
        string body = script[start..script.IndexOf("\n}", start, StringComparison.Ordinal)];
        Assert.Contains("docker logout ghcr.io", body, StringComparison.Ordinal);
        Assert.Contains(".env.fragment", body, StringComparison.Ordinal);
        Assert.Contains(".ghcr-login", body, StringComparison.Ordinal);
    }

    [Fact]
    public void RemoteDeploy_ChecksDiskBeforeFirstDeployStack()
    {
        string script = Read(RemoteDeploy);
        string[] lines = script.Split('\n');
        int checks = Array.FindIndex(lines, l => l.StartsWith("pre_deploy_checks ", StringComparison.Ordinal));
        int deploy = Array.FindIndex(lines, l => l.StartsWith("if deploy_stack", StringComparison.Ordinal));
        Assert.True(checks >= 0 && deploy > checks);
        Assert.Contains("check_free_space", script, StringComparison.Ordinal);
        Assert.Contains("pre_deploy_backup_hook", script, StringComparison.Ordinal);
    }

    [Fact]
    public void DeployLib_PruneIsAlwaysAgeBounded()
    {
        string lib = Read("deploy/deploy-lib.sh");
        Assert.DoesNotContain("system prune", lib, StringComparison.Ordinal);
        Assert.DoesNotContain("--volumes", lib, StringComparison.Ordinal);
        string[] aggressive = [.. lib.Split('\n').Where(l => l.Contains("image prune -a", StringComparison.Ordinal))];
        Assert.NotEmpty(aggressive);
        Assert.All(aggressive, l => Assert.Contains("--filter \"until=", l, StringComparison.Ordinal));
    }

    [Fact]
    public void CiRunsDeployScriptTests_InLightShardOnly()
    {
        string ci = Read(".github/workflows/ci.yml");
        int step = ci.IndexOf("name: Deploy script tests", StringComparison.Ordinal);
        Assert.True(step >= 0);
        Assert.Equal(step, ci.LastIndexOf("name: Deploy script tests", StringComparison.Ordinal));
        string block = ci[step..ci.IndexOf("- name: Build", step, StringComparison.Ordinal)];
        Assert.Contains("if: matrix.shard == 'light'", block, StringComparison.Ordinal);
        Assert.Contains("run: bash deploy/remote-deploy.test.sh", block, StringComparison.Ordinal);
        Assert.Equal(1, ci.Split("remote-deploy.test.sh", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public void HostHardeningDoc_CoversKeyOnlyAuthFirewallAndKnownHosts()
    {
        string doc = Read("docs/deploy/host-hardening.md");
        foreach (string needle in new[] { "PasswordAuthentication no", "ssh-keyscan", "ssh-keygen -lf", "fail2ban", "docker" })
        {
            Assert.Contains(needle, doc, StringComparison.Ordinal);
        }
    }
}
