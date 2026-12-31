// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests.Deployment;

/// <summary>Deterministic text guards for the Messenger webhook and connector deploy wiring.</summary>
public sealed partial class MessengerDeploymentWiringTests
{
    private const string RuntimeConnection = "Username=nx_runtime;Password=${NX_DB_RUNTIME_PASSWORD?}";

    private static readonly string[] s_secretKeys =
        ["FACEBOOK_APP_SECRET", "FACEBOOK_APP_SECRET_PREVIOUS", "FACEBOOK_VERIFY_TOKEN", "NX_PAGE_TOKEN_KEY"];

    [GeneratedRegex(@"echo.*\$\{?(FACEBOOK_|NX_PAGE_TOKEN_KEY|NX_DB_RUNTIME_PASSWORD)", RegexOptions.CultureInvariant)]
    private static partial Regex EchoOfSecret();

    private static void AssertRuntimeRoleAndMigrations(string service)
    {
        string block = ComposeFile.Service(service);
        Assert.Contains(RuntimeConnection, block, StringComparison.Ordinal);
        Assert.DoesNotContain("Username=nx;", block, StringComparison.Ordinal);
        Assert.DoesNotContain("POSTGRES_PASSWORD", block, StringComparison.Ordinal);
        Assert.Contains("migrate-init:", block, StringComparison.Ordinal);
        Assert.Contains("service_completed_successfully", block, StringComparison.Ordinal);
        Assert.Contains("service_healthy", block, StringComparison.Ordinal);
    }

    [Fact]
    public void Sidecar_ReceivesRuntimeRoleConnectionString_AndWaitsForMigrations()
        => AssertRuntimeRoleAndMigrations("sidecar");

    [Fact]
    public void ConnectorMessenger_ReceivesRuntimeRoleConnectionString_AndWaitsForMigrations()
        => AssertRuntimeRoleAndMigrations("connector-messenger");

    [Fact]
    public void Sidecar_ReceivesAllThreeFacebookKeys()
    {
        HashSet<string> keys = ComposeFile.EnvironmentKeys(ComposeFile.Service("sidecar"));
        Assert.Contains("FACEBOOK_APP_SECRET", keys);
        Assert.Contains("FACEBOOK_APP_SECRET_PREVIOUS", keys);
        Assert.Contains("FACEBOOK_VERIFY_TOKEN", keys);
    }

    [Fact]
    public void ConnectorMessenger_ReceivesOnlyPageTokenKeyDatabaseAndMediaStorage()
    {
        HashSet<string> keys = ComposeFile.EnvironmentKeys(ComposeFile.Service("connector-messenger"));
        Assert.True(
            keys.SetEquals(
            [
                "NX_ENVIRONMENT",
                "NX_POSTGRES_CONNECTION_STRING",
                "NX_PAGE_TOKEN_KEY",
                "NX_S3_ENDPOINT",
                "NX_S3_BUCKET",
                "NX_S3_REGION",
                "NX_S3_ACCESS_KEY",
                "NX_S3_SECRET_KEY",
                "NX_S3_FORCE_PATH_STYLE",
                "NX_S3_SSE",
                "NX_MESSENGER_MEDIA_MAX_BYTES",
                "NX_MESSENGER_MEDIA_HOST_SUFFIXES",
                "NX_MESSENGER_MEDIA_TIMEOUT_SECONDS",
                "NX_MESSENGER_MEDIA_CONCURRENCY",
            ]),
            "connector-messenger environment: " + string.Join(", ", keys.OrderBy(k => k, StringComparer.Ordinal)));
    }

    [Fact]
    public void PageTokenKey_ReachesOnlyHostAndConnectorMessenger()
    {
        HashSet<string> host = ComposeFile.EnvironmentKeys(ComposeFile.Service("host"));
        Assert.Contains("NX_PAGE_TOKEN_KEY", host);
        Assert.Contains("NX_PAGE_TOKEN_KEY", ComposeFile.EnvironmentKeys(ComposeFile.Service("connector-messenger")));
        Assert.DoesNotContain("NX_OMNI_SECRET_KEY", host);
        foreach (string name in new[] { "sidecar", "connector-zalo", "migrate-init", "fcm" })
        {
            Assert.DoesNotContain("NX_PAGE_TOKEN_KEY", ComposeFile.EnvironmentKeys(ComposeFile.Service(name)));
        }
    }

    [Fact]
    public void PageTokenKey_IsOptional_ButStillValidatedByWorkflow()
    {
        string compose = RepositoryLayout.ReadText("deploy/docker-compose.yml");
        Assert.Equal(2, compose.Split("NX_PAGE_TOKEN_KEY: ${NX_PAGE_TOKEN_KEY:-}", StringSplitOptions.None).Length - 1);
        Assert.DoesNotContain("${NX_PAGE_TOKEN_KEY?", compose, StringComparison.Ordinal);

        string workflow = RepositoryLayout.ReadText(".github/workflows/deploy.yml");
        int start = workflow.IndexOf("Validate omnichannel configuration", StringComparison.Ordinal);
        Assert.True(start >= 0);
        string step = workflow[start..];
        // A missing key switches the connector off (deploy/resolve-features.sh); a malformed one still fails.
        Assert.DoesNotContain("NX_PAGE_TOKEN_KEY is missing", step, StringComparison.Ordinal);
        Assert.Contains("NX_PAGE_TOKEN_KEY is invalid", step, StringComparison.Ordinal);
        Assert.Contains("NX_PAGE_TOKEN_KEY must differ from NX_OMNI_SECRET_KEY", step, StringComparison.Ordinal);
    }

    [Fact]
    public void Compose_EachConnector_HasItsOwnProfile()
    {
        string zalo = ComposeFile.Service("connector-zalo");
        string messenger = ComposeFile.Service("connector-messenger");
        Assert.Contains("profiles: [\"omnichannel\", \"connector-zalo\"]", zalo, StringComparison.Ordinal);
        Assert.Contains("profiles: [\"omnichannel\", \"connector-messenger\"]", messenger, StringComparison.Ordinal);
    }

    [Fact]
    public void Compose_PublishesNoHostPorts()
        => Assert.DoesNotContain("ports:", RepositoryLayout.ReadText("deploy/docker-compose.yml"), StringComparison.Ordinal);

    [Fact]
    public void FacebookAndPageTokenKeys_AreSecretsEverywhere()
    {
        string workflow = RepositoryLayout.ReadText(".github/workflows/deploy.yml");
        string catalog = RepositoryLayout.ReadText("scripts/gh-bootstrap-environments.sh");
        string[] docRows = RepositoryLayout.ReadText("docs/deploy/secrets-and-variables.md").Split('\n');
        foreach (string key in s_secretKeys)
        {
            Assert.Contains($"{key}: ${{{{ secrets.{key} }}}}", workflow, StringComparison.Ordinal);
            Assert.DoesNotContain($"vars.{key} ", workflow, StringComparison.Ordinal);
            Assert.Contains($"\"secret|{key}|", catalog, StringComparison.Ordinal);
            string[] rows = [.. docRows.Where(r => r.StartsWith($"| `{key}`", StringComparison.Ordinal))];
            Assert.NotEmpty(rows);
            Assert.All(rows, r => Assert.Contains("| Secret |", r, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void EnvExample_SecretKeys_HaveNoValue()
    {
        string[] lines = [.. RepositoryLayout.ReadText("deploy/.env.example").Split('\n').Select(l => l.TrimEnd('\r'))];
        string[] keys =
        [
            .. s_secretKeys, "NX_DB_RUNTIME_PASSWORD", "POSTGRES_PASSWORD", "NX_STORAGE_TICKET_SECRET",
            "NX_S3_SECRET_KEY", "NX_OMNI_SECRET_KEY",
        ];
        foreach (string key in keys)
        {
            Assert.Contains(key + "=", lines);
        }
    }

    [Fact]
    public void DeployScripts_NeverTraceOrEchoConfiguration()
    {
        foreach (string file in new[] { "deploy/remote-deploy.sh", ".github/workflows/deploy.yml" })
        {
            string text = RepositoryLayout.ReadText(file);
            Assert.DoesNotContain("set -x", text, StringComparison.Ordinal);
            Assert.DoesNotContain("xtrace", text, StringComparison.Ordinal);
            Assert.DoesNotContain("bash -x", text, StringComparison.Ordinal);
            Assert.DoesNotContain(text.Split('\n'), l => EchoOfSecret().IsMatch(l));
        }
    }
}
