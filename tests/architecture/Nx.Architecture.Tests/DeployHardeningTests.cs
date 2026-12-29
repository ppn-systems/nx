// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Guards the direct-SSH deploy workflow: pinned host key, per-environment credentials, read-only registry permission,
/// whole-string input validation and the Docker-free script tests running in CI.
/// </summary>
public sealed partial class DeployHardeningTests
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

    [GeneratedRegex(@"^        options: \[(?<list>[^\]]+)\]$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex TargetOptions();

    [GeneratedRegex(@"^\s+TARGET:.*$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex TierAssignment();

    [GeneratedRegex(@"^      TARGET: \$\{\{ inputs\.target == '(?<only>[a-z]+)' && '(?<then>[a-z]+)' \|\| '(?<other>[a-z]+)' \}\}$", RegexOptions.CultureInvariant)]
    private static partial Regex TierExpression();

    [GeneratedRegex(@"\bsto\b", RegexOptions.CultureInvariant)]
    private static partial Regex CustomerEnvironment();

    private static string[] Choices()
        => [.. TargetOptions().Match(Read(Workflow)).Groups["list"].Value.Split(',').Select(c => c.Trim())];

    // A GitHub expression runs only on GitHub, so its text is read and evaluated here.
    [Fact]
    public void DeployWorkflow_MapsEveryEnvironmentToItsTier_InOnePlace()
    {
        Match assignment = Assert.Single(TierAssignment().Matches(Read(Workflow)));
        Match tier = TierExpression().Match(assignment.Value);
        Assert.True(tier.Success, assignment.Value);
        Assert.Equal(
            ["staging=staging", "production=production", "sto=production"],
            Choices().Select(c => c + "=" + (c == tier.Groups["only"].Value ? tier.Groups["then"].Value : tier.Groups["other"].Value)));
    }

    // The next customer costs one line in the choice list: nothing else names an environment of a customer.
    [Fact]
    public void DeployScripts_NameACustomerEnvironmentOnlyInTheChoiceList()
    {
        string[] files = [Workflow, "deploy/remote-deploy.sh", "deploy/deploy-lib.sh", "deploy/backup/check-config.sh"];
        string[] naming = [.. files.SelectMany(f => Read(f).Split('\n')).Where(l => CustomerEnvironment().IsMatch(l)).Select(l => l.Trim())];
        Assert.Equal(["options: [staging, production, sto]"], naming);
    }

    // Shown by GitHub only: it cannot be run here.
    [Fact]
    public void DeployWorkflow_RunTitleShowsEnvironmentAndVersion()
        => Assert.Contains("\nrun-name: Deploy ${{ inputs.target }} ${{ inputs.version }}\n", Read(Workflow), StringComparison.Ordinal);

    private static (int Exit, string Output, string Error) RunStep(string step, string stubs, Dictionary<string, string> environment)
    {
        // The summary file is printed when the step ends, after what the step itself printed.
        const string Summary = """
            GITHUB_STEP_SUMMARY="$(mktemp)"
            trap 'echo "--- summary"; cat "$GITHUB_STEP_SUMMARY"; rm -f "$GITHUB_STEP_SUMMARY"' EXIT

            """;
        return OptionalFeatureDeploymentTests.RunShell(
            (Summary + stubs + "\n").Replace("\r", string.Empty, StringComparison.Ordinal) + OptionalFeatureDeploymentTests.RunBlock(step),
            "bash", environment);
    }

    public static TheoryData<string, bool> EnvironmentNames => new()
    {
        { "staging", true },
        { "sto", true },
        { "a" + new string('0', 31), true },
        { "a" + new string('0', 32), false },
        { "", false },
        { "Sto", false },
        { "1sto", false },
        { "sto'; true '", false },
        { "sto\nx", false },
    };

    [Theory]
    [MemberData(nameof(EnvironmentNames))]
    public void DeployWorkflow_ChecksTheEnvironmentNameBeforeItIsUsed(string name, bool valid)
    {
        // Made-up values in the required formats; the key is not a key.
        Dictionary<string, string> environment = new(StringComparer.Ordinal)
        {
            ["ENVIRONMENT_NAME"] = name,
            ["VERSION"] = "1.2.3",
            ["DEPLOY_HOST"] = "host.invalid",
            ["DEPLOY_USER"] = "deploy",
            ["DEPLOY_PORT"] = "22",
            ["DEPLOY_PATH"] = "/srv/nx",
            ["DEPLOY_SSH_KEY"] = "-----BEGIN OPENSSH " + "PRIVATE KEY-----\nnot-a-key\n-----END OPENSSH " + "PRIVATE KEY-----",
            ["DEPLOY_SSH_KNOWN_HOSTS"] = "ssh-ed25519 " + new string('A', 40),
            ["POSTGRES_PASSWORD"] = "x",
            ["NX_DB_RUNTIME_PASSWORD"] = "x",
        };

        (int exit, string output, string error) = RunStep("Validate inputs and required configuration", string.Empty, environment);

        Assert.True(exit == (valid ? 0 : 1), output + error);
        Assert.Equal(!valid, output.Contains("::error::Invalid environment name", StringComparison.Ordinal));
        Assert.Contains("\n      ENVIRONMENT_NAME: ${{ inputs.target }}\n", Read(Workflow), StringComparison.Ordinal);
    }

    [Fact]
    public void DeployWorkflow_SummaryShowsEnvironmentAndVersion()
    {
        (int exit, string output, string error) = RunStep("\"Summary: environment and version\"", string.Empty,
            new(StringComparer.Ordinal) { ["ENVIRONMENT_NAME"] = "sto", ["VERSION"] = "1.2.3" });

        Assert.True(exit == 0, error);
        Assert.Equal("--- summary\nEnvironment: `sto`\n\nVersion: `1.2.3`\n", output.Replace("\r", string.Empty, StringComparison.Ordinal));
    }

    private static (int Exit, string Output, string Error) RunDeployStep(string hostOutput, int sshExit)
        => RunStep(
            "Deploy, health gate and automatic rollback",
            "ssh() { printf '%s\\n' \"$2\" >&2; printf '%s\\n' \"$STUB_OUTPUT\"; return \"$STUB_EXIT\"; }",
            new(StringComparer.Ordinal)
            {
                ["DEPLOY_PATH"] = "/srv/nx",
                ["VERSION"] = "1.2.3",
                ["TARGET"] = "production",
                ["ENVIRONMENT_NAME"] = "sto",
                ["STUB_OUTPUT"] = hostOutput,
                ["STUB_EXIT"] = sshExit.ToString(System.Globalization.CultureInfo.InvariantCulture),
            });

    [Fact]
    public void DeployWorkflow_PassesTierAndEnvironment_AndSummarizesThePublicKey()
    {
        string key = new('a', 64);

        (int exit, string output, string error) = RunDeployStep("Server public key: " + key + "\nDeployed version 1.2.3: healthy.", 0);

        Assert.True(exit == 0, error);
        Assert.Equal("bash '/srv/nx/remote-deploy.sh' '/srv/nx' '1.2.3' 'production' 'sto'", error.Trim());
        string[] parts = output.Replace("\r", string.Empty, StringComparison.Ordinal).Split("--- summary\n");
        // The output of the host stays in the job log.
        Assert.Contains("Deployed version 1.2.3: healthy.", parts[0], StringComparison.Ordinal);
        Assert.Equal("\nServer public key: `" + key + "`\n", parts[1]);
    }

    [Theory]
    [InlineData("Deployed version 1.2.3: healthy.", 0)]
    [InlineData("Server public key: not-a-key", 0)]
    [InlineData("Deploy or health gate failed for 1.2.3.", 1)]
    public void DeployWorkflow_WithoutAKey_SummarizesNone_AndKeepsTheResult(string hostOutput, int sshExit)
    {
        (int exit, string output, string _) = RunDeployStep(hostOutput, sshExit);

        Assert.Equal(sshExit, exit);
        Assert.EndsWith("--- summary\n", output.Replace("\r", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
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
