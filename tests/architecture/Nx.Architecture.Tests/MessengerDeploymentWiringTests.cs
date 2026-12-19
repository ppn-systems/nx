// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Deterministic text guards for the Messenger webhook and connector deploy wiring.</summary>
public sealed partial class MessengerDeploymentWiringTests
{
    private const string RuntimeConnection = "Username=nx_runtime;Password=${NX_DB_RUNTIME_PASSWORD?}";

    private static readonly string[] s_secretKeys =
        ["FACEBOOK_APP_SECRET", "FACEBOOK_APP_SECRET_PREVIOUS", "FACEBOOK_VERIFY_TOKEN", "NX_MESSENGER_PAGE_TOKENS"];

    [GeneratedRegex(@"^  \S", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex NextServiceLine();

    [GeneratedRegex(@"echo.*\$\{?(FACEBOOK_|NX_MESSENGER_PAGE_TOKENS|NX_DB_RUNTIME_PASSWORD)", RegexOptions.CultureInvariant)]
    private static partial Regex EchoOfSecret();

    private static string Read(string relative) => File.ReadAllText(Path.Combine(RepositoryLayout.Root, relative));

    private static string Service(string name)
    {
        string compose = Read("deploy/docker-compose.yml");
        int start = compose.IndexOf("\n  " + name + ":", StringComparison.Ordinal);
        Assert.True(start >= 0, "service not found: " + name);
        start++;
        Match next = NextServiceLine().Match(compose, start + 3);
        return next.Success ? compose[start..next.Index] : compose[start..];
    }

    private static HashSet<string> EnvironmentKeys(string block)
    {
        string[] lines = block.Split('\n');
        int env = Array.FindIndex(lines, l => l.TrimEnd() == "    environment:");
        Assert.True(env >= 0, "no environment block");
        HashSet<string> keys = new(StringComparer.Ordinal);
        for (int i = env + 1; i < lines.Length && (lines[i].StartsWith("      ", StringComparison.Ordinal) || lines[i].Trim().Length == 0); i++)
        {
            string line = lines[i];
            if (line.StartsWith("      ", StringComparison.Ordinal) && !line.TrimStart().StartsWith('#') && line.Contains(':', StringComparison.Ordinal))
            {
                _ = keys.Add(line.Trim().Split(':')[0]);
            }
        }

        return keys;
    }

    private static void AssertRuntimeRoleAndMigrations(string service)
    {
        string block = Service(service);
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
        HashSet<string> keys = EnvironmentKeys(Service("sidecar"));
        Assert.Contains("FACEBOOK_APP_SECRET", keys);
        Assert.Contains("FACEBOOK_APP_SECRET_PREVIOUS", keys);
        Assert.Contains("FACEBOOK_VERIFY_TOKEN", keys);
    }

    [Fact]
    public void ConnectorMessenger_ReceivesOnlyPageTokensAndDatabase()
    {
        HashSet<string> keys = EnvironmentKeys(Service("connector-messenger"));
        Assert.True(
            keys.SetEquals(["NX_ENVIRONMENT", "NX_POSTGRES_CONNECTION_STRING", "NX_MESSENGER_PAGE_TOKENS"]),
            "connector-messenger environment: " + string.Join(", ", keys.OrderBy(k => k, StringComparer.Ordinal)));
    }

    [Fact]
    public void ConnectorProfiles_AreSelectablePerConnector()
    {
        string zalo = Service("connector-zalo");
        string messenger = Service("connector-messenger");
        Assert.Contains("profiles: [\"omnichannel\", \"connector-zalo\"]", zalo, StringComparison.Ordinal);
        Assert.Contains("profiles: [\"omnichannel\", \"connector-messenger\"]", messenger, StringComparison.Ordinal);
        string script = Read("deploy/remote-deploy.sh");
        Assert.Contains("--profile", script, StringComparison.Ordinal);
        Assert.Contains("connector-", script, StringComparison.Ordinal);
    }

    [Fact]
    public void Compose_PublishesNoHostPorts()
        => Assert.DoesNotContain("ports:", Read("deploy/docker-compose.yml"), StringComparison.Ordinal);

    [Fact]
    public void FacebookAndPageTokenKeys_AreSecretsEverywhere()
    {
        string workflow = Read(".github/workflows/deploy.yml");
        string catalog = Read("scripts/gh-bootstrap-environments.sh");
        string[] docRows = Read("docs/deploy/secrets-and-variables.md").Split('\n');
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
    public void OmnichannelConnectorsKey_IsAVariableEverywhere()
    {
        const string key = "NX_OMNICHANNEL_CONNECTORS";
        Assert.Contains($"{key}: ${{{{ vars.{key} }}}}", Read(".github/workflows/deploy.yml"), StringComparison.Ordinal);
        Assert.Contains($"\"variable|{key}|", Read("scripts/gh-bootstrap-environments.sh"), StringComparison.Ordinal);
        string[] rows = [.. Read("docs/deploy/secrets-and-variables.md").Split('\n').Where(r => r.StartsWith($"| `{key}`", StringComparison.Ordinal))];
        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.Contains("| Variable |", r, StringComparison.Ordinal));
    }

    [Fact]
    public void EnvExample_SecretKeys_HaveNoValue()
    {
        string[] lines = [.. Read("deploy/.env.example").Split('\n').Select(l => l.TrimEnd('\r'))];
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
            string text = Read(file);
            Assert.DoesNotContain("set -x", text, StringComparison.Ordinal);
            Assert.DoesNotContain("xtrace", text, StringComparison.Ordinal);
            Assert.DoesNotContain("bash -x", text, StringComparison.Ordinal);
            Assert.DoesNotContain(text.Split('\n'), l => EchoOfSecret().IsMatch(l));
        }
    }

    [Fact]
    public void CloudflareDoc_DocumentsWebhookRouteWithoutAccess()
    {
        string tunnel = Read("docs/deploy/cloudflare-tunnel.md");
        Assert.Contains("/webhooks/facebook", tunnel, StringComparison.Ordinal);
        Assert.Contains("files.<domain>", tunnel, StringComparison.Ordinal);
        string runbook = Read("docs/deploy/messenger-webhook.md");
        Assert.Contains("NX_MESSENGER_PAGE_TOKENS", runbook, StringComparison.Ordinal);
        Assert.Contains("NX_OMNICHANNEL_CONNECTORS", runbook, StringComparison.Ordinal);
    }
}
