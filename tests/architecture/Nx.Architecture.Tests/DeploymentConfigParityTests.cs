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

    private static readonly string[] s_deployOnlyKeys =
    [
        "DEPLOY_SSH_PRIVATE_KEY", "CF_ACCESS_CLIENT_ID", "CF_ACCESS_CLIENT_SECRET", "GHCR_PULL_TOKEN",
        "DEPLOY_SSH_HOST", "DEPLOY_SSH_USER", "DEPLOY_PATH",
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

    [Fact]
    public void DeployWorkflowSecretsAndVariables_AreAllInEnvExampleOrKnowns_deployOnlyKeys()
    {
        HashSet<string> envExample = EnvExampleKeys();
        HashSet<string> workflow = Keys(WorkflowKey(), Read(".github/workflows/deploy.yml"));
        AssertNone(workflow.Where(k => !envExample.Contains(k) && !s_deployOnlyKeys.Contains(k)),
            "deploy.yml env keys that are neither in deploy/.env.example nor deploy-only keys");
    }
}
