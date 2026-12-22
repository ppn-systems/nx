// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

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

    private static readonly string[] s_backupVariableKeys =
    [
        "NX_BACKUP_S3_ENDPOINT", "NX_BACKUP_S3_BUCKET", "NX_BACKUP_S3_REGION", "NX_BACKUP_S3_PREFIX", "NX_BACKUP_AT_UTC",
        "NX_BACKUP_KEEP_DAILY", "NX_BACKUP_KEEP_WEEKLY", "NX_BACKUP_KEEP_MONTHLY", "NX_BACKUP_KEEP_PREDEPLOY",
    ];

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

    private static string Read(string relative) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative));

    private static HashSet<string> Keys(Regex regex, string text) =>
        regex.Matches(text).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);

    private static HashSet<string> EnvExampleKeys() => Keys(EnvKey(), Read("deploy/.env.example"));

    private static void AssertNone(IEnumerable<string> offending, string what)
    {
        List<string> list = [.. offending.OrderBy(k => k, StringComparer.Ordinal)];
        Assert.True(list.Count == 0, what + ": " + string.Join(", ", list));
    }

    [Fact]
    public void EnvExample_EveryKeyExceptImageTag_IsForwardedByDeployWorkflow()
    {
        HashSet<string> workflow = Keys(WorkflowKey(), Read(".github/workflows/deploy.yml"));
        AssertNone(EnvExampleKeys().Where(k => k != ImageTag && !workflow.Contains(k)),
            "deploy/.env.example keys missing from the deploy.yml env block (they would be written as empty values)");
    }

    [Fact]
    public void EnvExample_EveryKeyExceptScriptOnlyKeys_IsReferencedByCompose()
    {
        HashSet<string> compose = Keys(ComposeRef(), Read("deploy/docker-compose.yml"));
        AssertNone(EnvExampleKeys().Where(k => !s_scriptOnlyKeys.Contains(k) && !compose.Contains(k)),
            "deploy/.env.example keys never referenced by deploy/docker-compose.yml");
    }

    [Fact]
    public void SelfHostStorageSwitch_IsReadByRemoteDeployScript()
        => Assert.Contains(SelfHostStorage, Read("deploy/remote-deploy.sh"), StringComparison.Ordinal);

    [Fact]
    public void OmnichannelConnectorsSwitch_IsReadByRemoteDeployScript()
        => Assert.Contains(OmnichannelConnectors, Read("deploy/remote-deploy.sh"), StringComparison.Ordinal);

    [Fact]
    public void EnvExample_EveryKey_IsDocumentedInSecretsAndVariables()
    {
        HashSet<string> docs = Keys(DocKey(), Read("docs/deploy/secrets-and-variables.md"));
        AssertNone(EnvExampleKeys().Where(k => !docs.Contains(k)),
            "deploy/.env.example keys missing from docs/deploy/secrets-and-variables.md");
    }

    [Fact]
    public void EnvExample_EveryKeyExceptImageTag_IsInBootstrapCatalog()
    {
        HashSet<string> catalog = Keys(CatalogKey(), Read("scripts/gh-bootstrap-environments.sh"));
        AssertNone(EnvExampleKeys().Where(k => k != ImageTag && !catalog.Contains(k)),
            "deploy/.env.example keys missing from scripts/gh-bootstrap-environments.sh CATALOG");
    }

    [GeneratedRegex(@"\b(?:vars|secrets)\.([A-Z][A-Z0-9_]*)", RegexOptions.CultureInvariant)]
    private static partial Regex WorkflowReference();

    [Fact]
    public void AdminDeployWorkflow_EveryVarsAndSecretsKey_IsInBootstrapCatalog()
    {
        HashSet<string> referenced = Keys(WorkflowReference(), Read(".github/workflows/deploy-admin.yml"));
        _ = referenced.Remove("GITHUB_TOKEN"); // provided by GitHub, never set per environment
        Assert.NotEmpty(referenced);
        Assert.Contains("ADMIN_LEGAL_CONTACT_EMAIL", referenced);

        HashSet<string> catalog = Keys(CatalogKey(), Read("scripts/gh-bootstrap-environments.sh"));
        AssertNone(referenced.Where(k => !catalog.Contains(k)),
            "deploy-admin.yml vars/secrets keys missing from scripts/gh-bootstrap-environments.sh CATALOG");
    }

    [Fact]
    public void DeployWorkflowSecretsAndVariables_AreAllInEnvExampleOrKnowns_deployOnlyKeys()
    {
        HashSet<string> envExample = EnvExampleKeys();
        HashSet<string> workflow = Keys(WorkflowKey(), Read(".github/workflows/deploy.yml"));
        AssertNone(workflow.Where(k => !envExample.Contains(k) && !s_deployOnlyKeys.Contains(k)),
            "deploy.yml env keys that are neither in deploy/.env.example nor deploy-only keys");
    }

    [Fact]
    public void BackupSecretKeys_AreSecretsInDeployWorkflow()
    {
        string workflow = Read(".github/workflows/deploy.yml");
        foreach (string key in s_backupSecretKeys)
        {
            Assert.Contains($"{key}: ${{{{ secrets.{key} }}}}", workflow, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void BackupVariableKeys_AreVariablesInDeployWorkflow()
    {
        string workflow = Read(".github/workflows/deploy.yml");
        foreach (string key in s_backupVariableKeys)
        {
            Assert.Contains($"{key}: ${{{{ vars.{key} }}}}", workflow, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void BackupKeys_AreExactlyTheTwelveInEnvExample()
    {
        HashSet<string> actual = EnvExampleKeys().Where(k => k.StartsWith("NX_BACKUP_", StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
        HashSet<string> expected = [.. s_backupSecretKeys, .. s_backupVariableKeys];
        Assert.Equal(12, expected.Count);
        Assert.True(actual.SetEquals(expected), "NX_BACKUP_ keys in .env.example: " + string.Join(", ", actual.OrderBy(k => k, StringComparer.Ordinal)));
    }

    [Fact]
    public void BackupKeys_AreDocumentedInBothEnvironmentSections()
    {
        string docs = Read("docs/deploy/secrets-and-variables.md");
        foreach (string key in s_backupSecretKeys.Concat(s_backupVariableKeys))
        {
            int rows = DocKey().Matches(docs).Count(m => m.Groups[1].Value == key);
            Assert.True(rows >= 2, key + " must have a row in the staging and the production section");
        }
    }

    [Fact]
    public void BackupSecretKeys_AreSecretTypeInDocs()
    {
        string[] lines = Read("docs/deploy/secrets-and-variables.md").Split('\n');
        foreach (string key in s_backupSecretKeys)
        {
            foreach (string row in lines.Where(l => l.StartsWith($"| `{key}` |", StringComparison.Ordinal)))
            {
                Assert.Contains("| Secret |", row, StringComparison.Ordinal);
            }
        }

        foreach (string key in s_backupVariableKeys)
        {
            foreach (string row in lines.Where(l => l.StartsWith($"| `{key}` |", StringComparison.Ordinal)))
            {
                Assert.Contains("| Variable |", row, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void BackupKeys_HaveEmptyValuesInEnvExample()
    {
        string[] lines = Read("deploy/.env.example").Split('\n');
        foreach (string key in s_backupSecretKeys.Concat(s_backupVariableKeys))
        {
            string line = lines.Single(l => l.StartsWith(key + "=", StringComparison.Ordinal)).TrimEnd('\r');
            Assert.Equal(key + "=", line);
        }
    }

    [Theory]
    [InlineData("NX_ZALO_HISTORY_LOAD")]
    [InlineData("NX_ZALO_CONVERSATION_MARKER_SYNC")]
    public void ZaloFeatureSwitch_IsForwardedToConnector_AndDefaultsToOff(string name)
    {
        string options = Read("satellites/Nx.Connector.Zalo/Configuration/ZaloConnectorOptions.cs");
        Assert.Contains($"\"{name}\"", options, StringComparison.Ordinal);

        string compose = Read("deploy/docker-compose.yml").Replace("\r", string.Empty, StringComparison.Ordinal);
        int start = compose.IndexOf("\n  connector-zalo:\n", StringComparison.Ordinal);
        int end = compose.IndexOf("\n  connector-messenger:\n", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "connector-zalo must precede connector-messenger in compose");
        Assert.Contains($"{name}: ${{{name}:-}}\n", compose[start..end], StringComparison.Ordinal);

        string[] envExample = Read("deploy/.env.example").Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n');
        Assert.Contains(name + "=", envExample);

        string docs = Read("docs/deploy/secrets-and-variables.md").Replace("\r", string.Empty, StringComparison.Ordinal);
        int rows = DocKey().Matches(docs).Count(m => m.Groups[1].Value == name);
        Assert.True(rows >= 2, name + " must have a row in the staging and the production section");
    }
}
