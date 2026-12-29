// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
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

    [Theory]
    [InlineData("cloudflared", "tunnel")]
    [InlineData("fcm", "push")]
    public void OptionalService_IsBehindItsOwnProfile(string service, string profile)
        => Assert.Contains($"profiles: [\"{profile}\"]", Service(service), StringComparison.Ordinal);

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

    // Synthetic values: 32 bytes each, so a printed one is recognisable and none is a real secret.
    private static readonly string s_omniKey = Convert.ToBase64String([.. Enumerable.Repeat((byte)0xFB, 32)]);
    private static readonly string s_pageKey = Convert.ToBase64String([.. Enumerable.Repeat((byte)0x5A, 32)]);

    // Everything outside the connectors is configured, so any output comes from the connector rules.
    private static readonly Dictionary<string, string> s_otherFeatures = new(StringComparer.Ordinal)
    {
        ["NX_STORAGE_TICKET_SECRET"] = "x",
        ["NX_SIDECAR_PUBLIC_URL"] = "x",
        ["NX_S3_ENDPOINT"] = "x",
        ["NX_S3_BUCKET"] = "x",
        ["NX_S3_ACCESS_KEY"] = "x",
        ["NX_S3_SECRET_KEY"] = "x",
        ["FACEBOOK_APP_SECRET"] = "x",
        ["FACEBOOK_VERIFY_TOKEN"] = "x",
        ["WNS_CLIENT_ID"] = "x",
        ["WNS_CLIENT_SECRET"] = "x",
        ["CLOUDFLARE_TUNNEL_TOKEN"] = "x",
    };

    private const string ZaloUnlisted =
        "::warning::Zalo connector is off; NX_OMNI_SECRET_KEY is set but NX_OMNICHANNEL_CONNECTORS does not list it; add: zalo";

    private const string MessengerUnlisted =
        "::warning::Messenger connector is off; NX_PAGE_TOKEN_KEY is set but NX_OMNICHANNEL_CONNECTORS does not list it; add: messenger";

    private const string ZaloWithoutKey = "::warning::Zalo connector is off; missing: NX_OMNI_SECRET_KEY";

    private const string MessengerWithoutKey = "::warning::Messenger connector is off; missing: NX_PAGE_TOKEN_KEY";

    public static TheoryData<string?, bool, bool, string[], string[]> ConnectorCases => new()
    {
        { null, true, false, [], [ZaloUnlisted] },
        { "", false, true, [], [MessengerUnlisted] },
        { null, true, true, [], [ZaloUnlisted, MessengerUnlisted] },
        { "zalo", true, true, [], [MessengerUnlisted] },
        { "messenger", true, true, [], [ZaloUnlisted] },
        { "zalo,messenger", true, true, [], [] },
        { " zalo , messenger ", true, true, [], [] },
        { null, false, false, [], [] },
        { "zalo,messenger", false, false, ["NX_OMNICHANNEL_CONNECTORS="], [ZaloWithoutKey, MessengerWithoutKey] },
        { " zalo ", false, true, ["NX_OMNICHANNEL_CONNECTORS="], [ZaloWithoutKey, MessengerUnlisted] },
    };

    [Theory]
    [MemberData(nameof(ConnectorCases))]
    public void FeatureScript_NamesAConnectorWhoseKeyIsSetButIsNotListed(
        string? list, bool zaloKey, bool messengerKey, string[] overrides, string[] warnings)
    {
        Dictionary<string, string> environment = new(s_otherFeatures, StringComparer.Ordinal);
        if (list is not null)
        {
            environment["NX_OMNICHANNEL_CONNECTORS"] = list;
        }

        if (zaloKey)
        {
            environment["NX_OMNI_SECRET_KEY"] = s_omniKey;
        }

        if (messengerKey)
        {
            environment["NX_PAGE_TOKEN_KEY"] = s_pageKey;
        }

        (int exit, string output, string error) = RunShell(Read("deploy/resolve-features.sh"), "sh", environment);

        Assert.Equal(0, exit);
        Assert.Equal(overrides, Lines(output));
        Assert.Equal(warnings, Lines(error));
        Assert.DoesNotContain(s_omniKey, output + error, StringComparison.Ordinal);
        Assert.DoesNotContain(s_pageKey, output + error, StringComparison.Ordinal);
    }

    [Fact]
    public void FeatureScript_TreatsABlankKeyAsAbsent()
    {
        Dictionary<string, string> environment = new(s_otherFeatures, StringComparer.Ordinal)
        {
            ["NX_OMNI_SECRET_KEY"] = "  ",
            ["NX_PAGE_TOKEN_KEY"] = " ",
        };

        (int exit, string output, string error) = RunShell(Read("deploy/resolve-features.sh"), "sh", environment);

        Assert.Equal((0, string.Empty, string.Empty), (exit, output, error));
    }

    // Unset, blank, or a key the connector decodes: none of these may stop a deployment.
    public static TheoryData<string?> ValidOmniKeys => new()
    {
        null,
        "",
        "  ",
        s_omniKey,
        s_pageKey,
        Convert.ToBase64String(new byte[32]),
        " " + s_omniKey,
        s_omniKey + " ",
        "\t" + s_omniKey,
        s_omniKey + "\n",
        s_omniKey + "\r",
        s_omniKey + "\r\n",
    };

    [Theory]
    [MemberData(nameof(ValidOmniKeys))]
    public void WorkflowCheck_AcceptsAValidOrAbsentOmniKey(string? key)
    {
        (int exit, string output, string error) = RunOmnichannelCheck(key);

        Assert.Equal((0, string.Empty, string.Empty), (exit, output, error));
    }

    public static TheoryData<string> InvalidOmniKeys => new()
    {
        "not a key",
        s_omniKey[..^1],
        s_omniKey[4..],
        Convert.ToBase64String(new byte[16]),
        Convert.ToBase64String(new byte[33]),
        "!" + s_omniKey[1..],
        s_omniKey + "\n" + s_omniKey,
    };

    [Theory]
    [MemberData(nameof(InvalidOmniKeys))]
    public void WorkflowCheck_RefusesAMalformedOmniKey_NamingOnlyTheVariable(string key)
    {
        (int exit, string output, string error) = RunOmnichannelCheck(key);

        Assert.Equal(1, exit);
        Assert.Equal(["::error::NX_OMNI_SECRET_KEY is invalid"], Lines(output));
        Assert.Equal(string.Empty, error);
    }

    // The run block of the workflow step, executed as the runner would.
    private static (int Exit, string Output, string Error) RunOmnichannelCheck(string? omniKey)
    {
        string script = RunBlock("Validate omnichannel configuration");
        Dictionary<string, string> environment = new(StringComparer.Ordinal);
        if (omniKey is not null)
        {
            environment["NX_OMNI_SECRET_KEY"] = omniKey;
        }

        return RunShell(script, "bash", environment);
    }

    // The script of a step of deploy.yml, given by the step's name as the file writes it.
    internal static string RunBlock(string step)
    {
        string header = "- name: " + step + "\n        run: |\n";
        string workflow = Read(".github/workflows/deploy.yml");
        int start = workflow.IndexOf(header, StringComparison.Ordinal);
        Assert.True(start >= 0, "step not found: " + step);
        return string.Join('\n', workflow[(start + header.Length)..]
            .Split('\n')
            .TakeWhile(static line => line.Length == 0 || line.StartsWith("          ", StringComparison.Ordinal))
            .Select(static line => line.Length == 0 ? line : line[10..]));
    }

    private static string[] Lines(string text) => text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

    internal static (int Exit, string Output, string Error) RunShell(string script, string shell, Dictionary<string, string> environment)
    {
        // Read() has already dropped CR, so a CRLF checkout does not break the shell.
        string file = Path.Combine(Path.GetTempPath(), "nx-deploy-" + Guid.NewGuid().ToString("N") + ".sh");
        File.WriteAllText(file, script);
        try
        {
            ProcessStartInfo start = new(FindShell(shell))
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            start.ArgumentList.Add(file.Replace('\\', '/'));
            foreach (string name in s_featureKeys.Concat(s_otherFeatures.Keys).Append("NX_CHANNEL_PROXY_KEY"))
            {
                _ = start.Environment.Remove(name);
            }

            foreach (KeyValuePair<string, string> pair in environment)
            {
                start.Environment[pair.Key] = pair.Value;
            }

            using Process process = Process.Start(start)!;
            Task<string> output = process.StandardOutput.ReadToEndAsync();
            Task<string> error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(30_000))
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("the shell script did not finish in 30 s");
            }

            return (process.ExitCode, output.GetAwaiter().GetResult(), error.GetAwaiter().GetResult());
        }
        finally
        {
            File.Delete(file);
        }
    }

    private static string FindShell(string shell)
    {
        if (!OperatingSystem.IsWindows())
        {
            return shell;
        }

        // On Windows System32\bash.exe is the WSL launcher; use the Git for Windows bash instead.
        string programFiles = Environment.GetEnvironmentVariable("ProgramFiles") ?? @"C:\Program Files";
        string git = Path.Combine(programFiles, "Git", "bin", "bash.exe");
        return File.Exists(git) ? git : "bash";
    }

    [Fact]
    public void CiRunsFeatureResolutionTests()
        => Assert.Contains("run: bash deploy/resolve-features.test.sh", Read(".github/workflows/ci.yml"), StringComparison.Ordinal);
}
