// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Guards that a missing optional secret switches off only its own feature, never the whole deploy.</summary>
public sealed partial class OptionalFeatureDeploymentTests
{
    private static readonly string[] s_coreKeys =
    [
        "DEPLOY_HOST", "DEPLOY_USER", "DEPLOY_SSH_KEY", "DEPLOY_PATH", "DEPLOY_SSH_KNOWN_HOSTS",
        "POSTGRES_PASSWORD", "NX_DB_RUNTIME_PASSWORD",
    ];

    // Every key of the feature table of deploy/resolve-features.sh.
    private static readonly string[] s_featureKeys =
    [
        "NX_STORAGE_TICKET_SECRET", "NX_SIDECAR_PUBLIC_URL", "NX_S3_ENDPOINT", "NX_S3_BUCKET", "NX_S3_ACCESS_KEY", "NX_S3_SECRET_KEY",
        "NX_SELF_HOST_STORAGE", "NX_OMNICHANNEL_CONNECTORS", "NX_OMNI_SECRET_KEY", "NX_PAGE_TOKEN_KEY",
        "FACEBOOK_APP_SECRET", "FACEBOOK_APP_SECRET_PREVIOUS", "FACEBOOK_VERIFY_TOKEN",
        "FCM_PROJECT_ID", "FCM_SERVICE_ACCOUNT_JSON_B64",
        "APNS_AUTH_KEY_P8_B64", "APNS_KEY_ID", "APNS_TEAM_ID", "APNS_BUNDLE_ID",
        "WNS_CLIENT_ID", "WNS_CLIENT_SECRET",
        "CLOUDFLARE_TUNNEL_TOKEN",
    ];

    [GeneratedRegex(@"for name in (?<names>[^;]+); do", RegexOptions.CultureInvariant)]
    private static partial Regex RequiredList();

    [GeneratedRegex(@"^  \S", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex NextServiceLine();

    private static string Read(string relative)
        => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative)).Replace("\r", string.Empty, StringComparison.Ordinal);

    private static string Service(string name)
    {
        string compose = Read("deploy/docker-compose.yml");
        int start = compose.IndexOf("\n  " + name + ":", StringComparison.Ordinal);
        Assert.True(start >= 0, "service not found: " + name);
        start++;
        Match next = NextServiceLine().Match(compose, start + 3);
        return next.Success ? compose[start..next.Index] : compose[start..];
    }

    [Fact]
    public void DeployWorkflow_RequiresExactlyTheSevenCoreKeys()
    {
        string workflow = Read(".github/workflows/deploy.yml").Replace("\\\n", " ", StringComparison.Ordinal);
        Match list = Assert.Single(RequiredList().Matches(workflow));
        string[] required = list.Groups["names"].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(s_coreKeys.Order(StringComparer.Ordinal), required.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void DeployWorkflow_AppliesTheFeatureOverrides_WhileWritingTheFragment()
    {
        string workflow = Read(".github/workflows/deploy.yml");
        int upload = workflow.IndexOf("- name: Upload configuration", StringComparison.Ordinal);
        int script = workflow.IndexOf("sh deploy/resolve-features.sh", StringComparison.Ordinal);
        int write = workflow.IndexOf(">> \"$fragment\"", StringComparison.Ordinal);
        Assert.True(upload >= 0 && script > upload && write > script);
    }

    [Fact]
    public void EveryFeatureKey_IsForwardedByWorkflow_AndNamedByTheScript()
    {
        string workflow = Read(".github/workflows/deploy.yml");
        string envExample = Read("deploy/.env.example");
        string script = Read("deploy/resolve-features.sh");
        foreach (string key in s_featureKeys)
        {
            Assert.Matches($@"\n      {key}: \$\{{\{{ (secrets|vars)\.{key} \}}\}}\n", workflow);
            Assert.Contains("\n" + key + "=", envExample, StringComparison.Ordinal);
            Assert.Contains(key, script, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("cloudflared", "tunnel")]
    [InlineData("fcm", "push")]
    public void OptionalService_HasItsProfile_AndRemoteDeployActivatesIt(string service, string profile)
    {
        Assert.Contains($"profiles: [\"{profile}\"]", Service(service), StringComparison.Ordinal);
        string script = Read("deploy/remote-deploy.sh");
        Assert.Contains($"profile_args+=(--profile {profile})", script, StringComparison.Ordinal);
        Assert.Contains($"--profile {profile} rm -sf {service}", script, StringComparison.Ordinal);
    }

    [Fact]
    public void Compose_OptionalVariablesOfHostAndSidecar_DoNotRequireAValue()
    {
        foreach (string block in new[] { Service("host"), Service("sidecar") })
        {
            foreach (string key in s_featureKeys)
            {
                Assert.DoesNotContain("${" + key + "?", block, StringComparison.Ordinal);
            }

            Assert.Contains("${NX_DB_RUNTIME_PASSWORD?}", block, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void CiRunsFeatureResolutionTests()
        => Assert.Contains("run: bash deploy/resolve-features.test.sh", Read(".github/workflows/ci.yml"), StringComparison.Ordinal);
}
