// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests.Deployment;

/// <summary>
/// Guards that every key of <c>deploy/.env.example</c> reaches the host: forwarded by the deploy workflow,
/// referenced by compose, documented and listed in the environment bootstrap catalog.
/// </summary>
public sealed partial class DeploymentConfigParityTests
{
    private const string ImageTag = "NX_IMAGE_TAG";
    private const string SelfHostStorage = "NX_SELF_HOST_STORAGE";
    private const string OmnichannelConnectors = "NX_OMNICHANNEL_CONNECTORS";

    // Keys read by deploy/remote-deploy.sh (compose profiles), never referenced in compose itself.
    private static readonly string[] s_scriptOnlyKeys = [SelfHostStorage, OmnichannelConnectors];

    private static readonly string[] s_backupSecretKeys = ["NX_BACKUP_AGE_RECIPIENT", "NX_BACKUP_S3_ACCESS_KEY", "NX_BACKUP_S3_SECRET_KEY"];

    private static readonly string[] s_deployOnlyKeys =
    [
        "DEPLOY_SSH_KEY", "DEPLOY_HOST", "DEPLOY_PORT", "DEPLOY_USER", "DEPLOY_PATH", "DEPLOY_SSH_KNOWN_HOSTS", "GHCR_PULL_TOKEN",
    ];

    [GeneratedRegex(@"^([A-Z][A-Z0-9_]*)=", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex EnvKey();

    [GeneratedRegex(@"^\s{6}([A-Z][A-Z0-9_]*): \$\{\{ (?:secrets|vars)\.\1 \}\}", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex WorkflowKey();

    [GeneratedRegex(@"\$\{([A-Z][A-Z0-9_]*)", RegexOptions.CultureInvariant)]
    private static partial Regex ComposeRef();

    [GeneratedRegex(@"^\|\s*`([A-Z][A-Z0-9_]*)`", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex DocKey();

    [GeneratedRegex(@"""(?:secret|variable)\|([A-Z][A-Z0-9_]*)\|", RegexOptions.CultureInvariant)]
    private static partial Regex CatalogKey();

    private static HashSet<string> Keys(Regex regex, string text) =>
        regex.Matches(text).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);

    private static HashSet<string> EnvExampleKeys() => Keys(EnvKey(), RepositoryLayout.ReadText("deploy/.env.example"));

    private static void AssertNone(IEnumerable<string> offending, string what)
    {
        List<string> list = [.. offending.OrderBy(k => k, StringComparer.Ordinal)];
        Assert.True(list.Count == 0, what + ": " + string.Join(", ", list));
    }

    [Fact]
    public void EnvExample_EveryKeyExceptImageTag_IsForwardedByDeployWorkflow()
    {
        HashSet<string> workflow = Keys(WorkflowKey(), RepositoryLayout.ReadText(".github/workflows/deploy.yml"));
        AssertNone(EnvExampleKeys().Where(k => k != ImageTag && !workflow.Contains(k)),
            "deploy/.env.example keys missing from the deploy.yml env block (they would be written as empty values)");
    }

    [Fact]
    public void EnvExample_EveryKeyExceptScriptOnlyKeys_IsReferencedByCompose()
    {
        HashSet<string> compose = Keys(ComposeRef(), RepositoryLayout.ReadText("deploy/docker-compose.yml"));
        AssertNone(EnvExampleKeys().Where(k => !s_scriptOnlyKeys.Contains(k) && !compose.Contains(k)),
            "deploy/.env.example keys never referenced by deploy/docker-compose.yml");
    }

    [Fact]
    public void SelfHostStorageSwitch_IsReadByRemoteDeployScript()
        => Assert.Contains(SelfHostStorage, RepositoryLayout.ReadText("deploy/remote-deploy.sh"), StringComparison.Ordinal);

    [Fact]
    public void EnvExample_EveryKey_IsDocumentedInSecretsAndVariables()
    {
        HashSet<string> docs = Keys(DocKey(), RepositoryLayout.ReadText("docs/deploy/secrets-and-variables.md"));
        AssertNone(EnvExampleKeys().Where(k => !docs.Contains(k)),
            "deploy/.env.example keys missing from docs/deploy/secrets-and-variables.md");
    }

    [Fact]
    public void EnvExample_EveryKeyExceptImageTag_IsInBootstrapCatalog()
    {
        HashSet<string> catalog = Keys(CatalogKey(), RepositoryLayout.ReadText("scripts/gh-bootstrap-environments.sh"));
        AssertNone(EnvExampleKeys().Where(k => k != ImageTag && !catalog.Contains(k)),
            "deploy/.env.example keys missing from scripts/gh-bootstrap-environments.sh CATALOG");
    }

    [GeneratedRegex(@"\b(?:vars|secrets)\.([A-Z][A-Z0-9_]*)", RegexOptions.CultureInvariant)]
    private static partial Regex WorkflowReference();

    [Fact]
    public void AdminDeployWorkflow_EveryVarsAndSecretsKey_IsInBootstrapCatalog()
    {
        HashSet<string> referenced = Keys(WorkflowReference(), RepositoryLayout.ReadText(".github/workflows/deploy-admin.yml"));
        _ = referenced.Remove("GITHUB_TOKEN"); // provided by GitHub, never set per environment
        Assert.NotEmpty(referenced);
        Assert.Contains("ADMIN_LEGAL_CONTACT_EMAIL", referenced);

        HashSet<string> catalog = Keys(CatalogKey(), RepositoryLayout.ReadText("scripts/gh-bootstrap-environments.sh"));
        AssertNone(referenced.Where(k => !catalog.Contains(k)),
            "deploy-admin.yml vars/secrets keys missing from scripts/gh-bootstrap-environments.sh CATALOG");
    }

    [Fact]
    public void DeployWorkflowSecretsAndVariables_AreAllInEnvExampleOrKnowns_deployOnlyKeys()
    {
        HashSet<string> envExample = EnvExampleKeys();
        HashSet<string> workflow = Keys(WorkflowKey(), RepositoryLayout.ReadText(".github/workflows/deploy.yml"));
        AssertNone(workflow.Where(k => !envExample.Contains(k) && !s_deployOnlyKeys.Contains(k)),
            "deploy.yml env keys that are neither in deploy/.env.example nor deploy-only keys");
    }

    [Fact]
    public void BackupSecretKeys_AreSecretsInDeployWorkflow()
    {
        string workflow = RepositoryLayout.ReadText(".github/workflows/deploy.yml");
        foreach (string key in s_backupSecretKeys)
        {
            Assert.Contains($"{key}: ${{{{ secrets.{key} }}}}", workflow, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void BackupSecretKeys_HaveNoValueInEnvExample()
    {
        string[] lines = RepositoryLayout.ReadText("deploy/.env.example").Split('\n');
        foreach (string key in s_backupSecretKeys)
        {
            string line = lines.Single(l => l.StartsWith(key + "=", StringComparison.Ordinal)).TrimEnd('\r');
            Assert.Equal(key + "=", line);
        }
    }

    [Fact]
    public void AddOwnerSwitch_ReachesTheHost_ButNeverThroughADeploy()
    {
        const string Name = "NX_BOOTSTRAP_ADD_OWNER";
        Assert.Contains(Name, Keys(ComposeRef(), RepositoryLayout.ReadText("deploy/docker-compose.yml")));
        Assert.DoesNotContain(Name, EnvExampleKeys());
        Assert.DoesNotContain(Name, RepositoryLayout.ReadText(".github/workflows/deploy.yml"), StringComparison.Ordinal);
    }

    [Fact]
    public void TrustedProxyDefault_IsThePinnedTunnelAddress()
    {
        string compose = RepositoryLayout.ReadText("deploy/docker-compose.yml");

        // One pinned address in the whole file: the tunnel's.
        string pinned = Assert.Single(PinnedAddress().Matches(compose)).Groups[1].Value;
        string trusted = Assert.Single(TrustedProxyDefault().Matches(compose)).Groups[1].Value;
        Assert.Equal(pinned + "/32", trusted);
    }

    [GeneratedRegex(@"^\s+ipv4_address:\s*([0-9.]+)\s*$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex PinnedAddress();

    [GeneratedRegex(@"\$\{NX_TRUSTED_PROXIES:-([^}]*)\}", RegexOptions.CultureInvariant)]
    private static partial Regex TrustedProxyDefault();

    [GeneratedRegex(@"^\s+(?:- |source:\s+)[""']?\./(?<path>[^:\s""']+)", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex RelativeBindMount();

    [GeneratedRegex(@"(?:^|[;(]|\s)(?:\.|source|sh)\s+\./(?<path>[\w./-]+\.sh)\b", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex ScriptRunByRemoteDeploy();

    // A file that compose mounts or remote-deploy.sh reads and the workflow does not upload becomes a directory on a new server.
    [Fact]
    public void UploadStackFiles_HoldsEveryFileTheHostReadsFromTheDeployPath()
    {
        string[] mounted = [.. RelativeBindMount().Matches(RepositoryLayout.ReadText("deploy/docker-compose.yml").Replace("\r", string.Empty, StringComparison.Ordinal))
            .Select(m => m.Groups["path"].Value)];
        Assert.Contains("postgres/runtime-role.sql", mounted);
        Assert.Contains("seaweedfs/entrypoint.sh", mounted);
        Assert.Contains("postgres/upgrade.sh", mounted);

        string[] scripts = [.. ScriptRunByRemoteDeploy().Matches(RepositoryLayout.ReadText("deploy/remote-deploy.sh").Replace("\r", string.Empty, StringComparison.Ordinal))
            .Select(m => m.Groups["path"].Value)];
        Assert.Contains("deploy-lib.sh", scripts);
        Assert.Contains("backup/check-config.sh", scripts);

        // The step itself runs, with ssh and scp that only say what they were asked to do.
        const string Stubs = """
            DEPLOY_PATH=/srv/nx
            ssh() { shift; printf 'ssh %s\n' "$*"; }
            scp() {
              local target="${@: -1}" source
              for source in "${@:1:$#-1}"; do printf 'scp %s %s\n' "$source" "${target#nx-deploy:}"; done
            }

            """;
        (int exit, string output, string error) = OptionalFeatureDeploymentTests.RunShell(
            Stubs.Replace("\r", string.Empty, StringComparison.Ordinal) + OptionalFeatureDeploymentTests.RunBlock("Upload stack files"), "bash", []);
        Assert.True(exit == 0, error);
        string[] lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        string mkdir = Assert.Single(lines, l => l.StartsWith("ssh mkdir -p", StringComparison.Ordinal));
        HashSet<string> uploaded = new(StringComparer.Ordinal);
        foreach (string[] copy in lines.Where(l => l.StartsWith("scp ", StringComparison.Ordinal)).Select(l => l.TrimEnd('\r').Split(' ')))
        {
            Assert.True(File.Exists(Path.Combine(RepositoryLayout.Root, copy[1])), "uploaded but not in the repository: " + copy[1]);
            Assert.StartsWith("/srv/nx/", copy[2], StringComparison.Ordinal);
            Assert.EndsWith("/", copy[2], StringComparison.Ordinal);
            Assert.Contains($"'{copy[2].TrimEnd('/')}'", mkdir, StringComparison.Ordinal);
            _ = uploaded.Add(copy[2]["/srv/nx/".Length..] + Path.GetFileName(copy[1]));
        }

        string[] read = [.. mounted, .. scripts, "docker-compose.yml", "docker-compose.postgres17.yml", "remote-deploy.sh"];
        AssertNone(read.Where(m => !uploaded.Contains(m)), "files the host reads that 'Upload stack files' does not upload");
    }

    [Fact]
    public void StorageEncryptionStatement_IsForwardedToHostAlone_AndDefaultsToEmpty()
    {
        const string Name = "NX_STORAGE_ENCRYPTED_AT_REST";
        string compose = RepositoryLayout.ReadText("deploy/docker-compose.yml").Replace("\r", string.Empty, StringComparison.Ordinal);
        int start = compose.IndexOf("\n  host:\n", StringComparison.Ordinal);
        Assert.True(start >= 0, "compose has a host service");
        string line = $"      {Name}: ${{{Name}:-}}\n";
        int forwarded = compose.IndexOf(line, StringComparison.Ordinal);
        Assert.True(forwarded > start, "Host gets the statement, empty unless the operator writes it");
        Assert.DoesNotMatch(@"\n  [a-z][a-z0-9-]*:\n", compose[(start + 1)..forwarded].Replace("\n  host:\n", "\n", StringComparison.Ordinal));
        Assert.Equal(forwarded, compose.LastIndexOf(line, StringComparison.Ordinal));
        Assert.Equal(2, compose.Split(Name).Length - 1);

        string[] envExample = RepositoryLayout.ReadText("deploy/.env.example").Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n');
        Assert.Contains(Name + "=", envExample);
    }

    [Theory]
    [InlineData("NX_ZALO_HISTORY_LOAD")]
    [InlineData("NX_ZALO_CONVERSATION_MARKER_SYNC")]
    [InlineData("NX_ZALO_LOG_CONTENT_SHAPES")]
    public void ZaloSwitch_IsForwardedToConnector_EmptyUnlessWritten(string name)
    {
        string compose = RepositoryLayout.ReadText("deploy/docker-compose.yml").Replace("\r", string.Empty, StringComparison.Ordinal);
        int start = compose.IndexOf("\n  connector-zalo:\n", StringComparison.Ordinal);
        int end = compose.IndexOf("\n  connector-messenger:\n", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "connector-zalo must precede connector-messenger in compose");
        Assert.Contains($"{name}: ${{{name}:-}}\n", compose[start..end], StringComparison.Ordinal);

        string[] envExample = RepositoryLayout.ReadText("deploy/.env.example").Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n');
        Assert.Contains(name + "=", envExample);
    }

    [Fact]
    public void ChannelPollReadSwitch_IsForwardedToHost_EmptyUnlessWritten()
    {
        string compose = RepositoryLayout.ReadText("deploy/docker-compose.yml").Replace("\r", string.Empty, StringComparison.Ordinal);
        int start = compose.IndexOf("\n  host:\n", StringComparison.Ordinal);
        int line = compose.IndexOf("NX_CHANNEL_POLL_READ_ENABLED: ${NX_CHANNEL_POLL_READ_ENABLED:-}\n", StringComparison.Ordinal);
        Assert.True(start >= 0 && line > start, "Host gets the switch, empty unless the operator writes it");
        Assert.DoesNotMatch(@"\n  [a-z][a-z0-9-]*:\n", compose[(start + 1)..line].Replace("\n  host:\n", "\n", StringComparison.Ordinal));

        string[] envExample = RepositoryLayout.ReadText("deploy/.env.example").Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n');
        Assert.Contains("NX_CHANNEL_POLL_READ_ENABLED=", envExample);
    }

    [Fact]
    public void ChannelPollActionSwitch_IsForwardedToHost_EmptyUnlessWritten()
    {
        string compose = RepositoryLayout.ReadText("deploy/docker-compose.yml").Replace("\r", string.Empty, StringComparison.Ordinal);
        int start = compose.IndexOf("\n  host:\n", StringComparison.Ordinal);
        int line = compose.IndexOf("NX_CHANNEL_POLL_ACTIONS_ENABLED: ${NX_CHANNEL_POLL_ACTIONS_ENABLED:-}\n", StringComparison.Ordinal);
        Assert.True(start >= 0 && line > start, "Host gets the switch, empty unless the operator writes it");
        Assert.DoesNotMatch(@"\n  [a-z][a-z0-9-]*:\n", compose[(start + 1)..line].Replace("\n  host:\n", "\n", StringComparison.Ordinal));

        string[] envExample = RepositoryLayout.ReadText("deploy/.env.example").Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n');
        Assert.Contains("NX_CHANNEL_POLL_ACTIONS_ENABLED=", envExample);
    }
}
