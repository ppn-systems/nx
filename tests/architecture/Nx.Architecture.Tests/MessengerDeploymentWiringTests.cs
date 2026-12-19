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
        ["FACEBOOK_APP_SECRET", "FACEBOOK_APP_SECRET_PREVIOUS", "FACEBOOK_VERIFY_TOKEN", "NX_PAGE_TOKEN_KEY"];

    [GeneratedRegex(@"^  \S", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex NextServiceLine();

    [GeneratedRegex(@"echo.*\$\{?(FACEBOOK_|NX_PAGE_TOKEN_KEY|NX_DB_RUNTIME_PASSWORD)", RegexOptions.CultureInvariant)]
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
    public void ConnectorMessenger_ReceivesOnlyPageTokenKeyDatabaseAndMediaStorage()
    {
        HashSet<string> keys = EnvironmentKeys(Service("connector-messenger"));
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
        HashSet<string> host = EnvironmentKeys(Service("host"));
        Assert.Contains("NX_PAGE_TOKEN_KEY", host);
        Assert.Contains("NX_PAGE_TOKEN_KEY", EnvironmentKeys(Service("connector-messenger")));
        Assert.DoesNotContain("NX_OMNI_SECRET_KEY", host);
        foreach (string name in new[] { "sidecar", "connector-zalo", "migrate-init", "fcm" })
        {
            Assert.DoesNotContain("NX_PAGE_TOKEN_KEY", EnvironmentKeys(Service(name)));
        }
    }

    [Fact]
    public void PageTokenKey_IsOptionalInComposeAndRequiredByWorkflowWhenMessengerIsEnabled()
    {
        string compose = Read("deploy/docker-compose.yml");
        Assert.Equal(2, compose.Split("NX_PAGE_TOKEN_KEY: ${NX_PAGE_TOKEN_KEY:-}", StringSplitOptions.None).Length - 1);
        Assert.DoesNotContain("${NX_PAGE_TOKEN_KEY?", compose, StringComparison.Ordinal);

        string workflow = Read(".github/workflows/deploy.yml");
        int start = workflow.IndexOf("Validate omnichannel configuration", StringComparison.Ordinal);
        Assert.True(start >= 0);
        string step = workflow[start..];
        int elif = step.IndexOf("elif [ \"$messenger\" = true ]", StringComparison.Ordinal);
        int missing = step.IndexOf("NX_PAGE_TOKEN_KEY is missing", StringComparison.Ordinal);
        Assert.True(elif >= 0);
        Assert.True(missing > elif);
        Assert.Contains("NX_PAGE_TOKEN_KEY is invalid", step, StringComparison.Ordinal);
        Assert.Contains("NX_PAGE_TOKEN_KEY must differ from NX_OMNI_SECRET_KEY", step, StringComparison.Ordinal);
    }

    [Fact]
    public void PageTokenFallbackVariable_IsGoneFromTheConnector()
    {
        string connector = Path.Combine(RepositoryLayout.Root, "satellites", "Nx.Connector.Messenger");
        foreach (string file in Directory.EnumerateFiles(connector, "*.cs", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain("NX_MESSENGER_PAGE_TOKEN_", File.ReadAllText(file), StringComparison.Ordinal);
        }

        foreach (string file in new[]
        {
            ".github/workflows/deploy.yml", "deploy/docker-compose.yml", "deploy/.env.example",
        })
        {
            Assert.DoesNotContain("NX_MESSENGER_PAGE_TOKEN_", Read(file), StringComparison.Ordinal);
        }

        foreach (string file in Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, "docs", "deploy"), "*.md", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain("NX_MESSENGER_PAGE_TOKEN_", File.ReadAllText(file), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void LegacyPageTokensList_IsGoneEverywhere()
    {
        foreach (string file in new[]
        {
            ".github/workflows/deploy.yml", "deploy/docker-compose.yml", "deploy/.env.example",
            "scripts/gh-bootstrap-environments.sh", "docs/deploy/secrets-and-variables.md",
        })
        {
            Assert.DoesNotContain("NX_MESSENGER_PAGE_TOKENS", Read(file), StringComparison.Ordinal);
        }

        // The runbook keeps exactly one migration sentence naming the removed secret.
        Assert.Equal(1, Read("docs/deploy/messenger-webhook.md").Split("NX_MESSENGER_PAGE_TOKENS", StringSplitOptions.None).Length - 1);
        Assert.DoesNotContain(
            "PageTokensVariable",
            Read("satellites/Nx.Connector.Messenger/Configuration/MessengerConnectorOptions.cs"),
            StringComparison.Ordinal);
    }

    [Fact]
    public void ConnectorProfiles_AreSelectablePerConnector()
    {
        string zalo = Service("connector-zalo");
        string messenger = Service("connector-messenger");
        Assert.Contains("profiles: [\"omnichannel\", \"connector-zalo\"]", zalo, StringComparison.Ordinal);
        Assert.Contains("profiles: [\"omnichannel\", \"connector-messenger\"]", messenger, StringComparison.Ordinal);
        string script = Read("deploy/remote-deploy.sh");
        Assert.Contains("zalo|messenger)", script, StringComparison.Ordinal);
        Assert.Contains("--profile \"connector-$item\"", script, StringComparison.Ordinal);
        string unknownArm = script[script.IndexOf("*) echo", StringComparison.Ordinal)..];
        unknownArm = unknownArm[..unknownArm.IndexOf('\n', StringComparison.Ordinal)];
        Assert.Contains("exit 1", unknownArm, StringComparison.Ordinal);
        Assert.DoesNotContain("$item", unknownArm, StringComparison.Ordinal);
        Assert.DoesNotContain("$connectors", unknownArm, StringComparison.Ordinal);
    }

    [Fact]
    public void ConnectorSelection_IsParsedBeforeFirstComposePull()
    {
        string script = Read("deploy/remote-deploy.sh");
        int unknownExit = script.IndexOf("Unknown NX_OMNICHANNEL_CONNECTORS item\" >&2; exit 1", StringComparison.Ordinal);
        int firstPull = script.IndexOf("compose pull", StringComparison.Ordinal);
        Assert.True(unknownExit >= 0 && firstPull >= 0 && unknownExit < firstPull);

        string[] lines = Script().Split('\n');
        int firstResolveCall = Array.FindIndex(lines, l => l.Trim() == "resolve_profiles");
        int firstDeployCall = Array.FindIndex(lines, l => l.StartsWith("if deploy_stack", StringComparison.Ordinal));
        Assert.True(firstResolveCall >= 0 && firstDeployCall >= 0 && firstResolveCall < firstDeployCall);
        int pullDefinition = Array.FindIndex(lines, l => l.Contains("compose pull", StringComparison.Ordinal));
        Assert.True(Array.FindIndex(lines, l => l == "resolve_profiles") < pullDefinition);
    }

    [Fact]
    public void DeselectedConnectors_AreStoppedAndRemoved()
    {
        string script = Script();
        Assert.Contains("all_connectors=(zalo messenger)", script, StringComparison.Ordinal);
        string stop = FunctionBody(script, "stop_deselected_connectors");
        Assert.Contains("rm -sf", stop, StringComparison.Ordinal);
        Assert.Contains("--profile connector-zalo", stop, StringComparison.Ordinal);
        Assert.Contains("--profile connector-messenger", stop, StringComparison.Ordinal);
        string deploy = FunctionBody(script, "deploy_stack");
        int pull = deploy.IndexOf("compose pull", StringComparison.Ordinal);
        int call = deploy.IndexOf("stop_deselected_connectors || return 1", StringComparison.Ordinal);
        int up = deploy.IndexOf("up -d", StringComparison.Ordinal);
        Assert.True(pull >= 0 && pull < call && call < up);
    }

    [Fact]
    public void Rollback_RecomputesProfilesFromRestoredEnv()
    {
        string script = Script();
        string resolve = FunctionBody(script, "resolve_profiles");
        Assert.Contains("profile_args=()", resolve, StringComparison.Ordinal);
        Assert.Contains("selected_connectors=()", resolve, StringComparison.Ordinal);
        Assert.True(resolve.IndexOf("profile_args=()", StringComparison.Ordinal) < resolve.IndexOf("grep", StringComparison.Ordinal));
        Assert.True(resolve.IndexOf("selected_connectors=()", StringComparison.Ordinal) < resolve.IndexOf("grep", StringComparison.Ordinal));

        int rolling = script.IndexOf("Rolling back to", StringComparison.Ordinal);
        int restore = script.IndexOf("\n  cp .env.previous .env\n", rolling, StringComparison.Ordinal);
        int recompute = script.IndexOf("\n  resolve_profiles\n", restore, StringComparison.Ordinal);
        int redeploy = script.IndexOf("deploy_stack && gate", restore, StringComparison.Ordinal);
        Assert.True(rolling >= 0 && restore > rolling && recompute > restore && recompute < redeploy);
        int calls = script.Split('\n').Count(l => l.Trim() == "resolve_profiles");
        Assert.True(calls >= 2);
    }

    [Fact]
    public void DeployScript_KeepsStrictModeAndAvoidsWordSplitting()
    {
        string script = Script();
        Assert.Equal("set -euo pipefail", script.Split('\n')[4]);
        Assert.DoesNotMatch(ForInCommandSubstitution(), script);
        int raw = Regex.Count(script, Regex.Escape("profile_args[@]"));
        int safe = IdiomProfileArgs().Count(script);
        Assert.True(raw > 0);
        Assert.Equal(raw, safe * 2);
        Assert.Contains("${1:?", script, StringComparison.Ordinal);
        Assert.Contains("${2:?", script, StringComparison.Ordinal);
    }

    private static string Script() => Read("deploy/remote-deploy.sh").Replace("\r", string.Empty, StringComparison.Ordinal);

    private static string FunctionBody(string script, string name)
    {
        int start = script.IndexOf(name + "() {", StringComparison.Ordinal);
        Assert.True(start >= 0, name + " is not defined");
        int end = script.IndexOf("\n}", start, StringComparison.Ordinal);
        Assert.True(end > start);
        return script[start..end];
    }

    [GeneratedRegex(@"for\s+\w+\s+in\s+\$\(", RegexOptions.CultureInvariant)]
    private static partial Regex ForInCommandSubstitution();

    [GeneratedRegex(@"\$\{profile_args\[@\]\+""\$\{profile_args\[@\]\}""\}", RegexOptions.CultureInvariant)]
    private static partial Regex IdiomProfileArgs();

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
        Assert.Contains("NX_PAGE_TOKEN_KEY", runbook, StringComparison.Ordinal);
        Assert.Contains("NX_OMNICHANNEL_CONNECTORS", runbook, StringComparison.Ordinal);
    }
}
