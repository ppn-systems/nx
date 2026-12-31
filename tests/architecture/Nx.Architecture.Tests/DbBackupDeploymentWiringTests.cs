// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Deterministic text guards for the encrypted off-site backup service and its deploy wiring.</summary>
public sealed partial class DbBackupDeploymentWiringTests
{
    private static readonly string[] s_backupKeys =
    [
        "NX_BACKUP_AGE_RECIPIENT", "NX_BACKUP_S3_ENDPOINT", "NX_BACKUP_S3_BUCKET", "NX_BACKUP_S3_ACCESS_KEY", "NX_BACKUP_S3_SECRET_KEY",
        "NX_BACKUP_S3_REGION", "NX_BACKUP_S3_PREFIX", "NX_BACKUP_AT_UTC", "NX_BACKUP_KEEP_DAILY", "NX_BACKUP_KEEP_WEEKLY",
        "NX_BACKUP_KEEP_MONTHLY", "NX_BACKUP_KEEP_PREDEPLOY",
    ];

    private static readonly string[] s_secretBackupKeys = ["NX_BACKUP_AGE_RECIPIENT", "NX_BACKUP_S3_ACCESS_KEY", "NX_BACKUP_S3_SECRET_KEY"];

    [GeneratedRegex(@"^  \S", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex NextServiceLine();

    [GeneratedRegex(@"(echo|printf).*(NX_BACKUP_|POSTGRES_PASSWORD)", RegexOptions.CultureInvariant)]
    private static partial Regex EchoOfBackupSecret();

    [GeneratedRegex(@"postgres:(\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex PostgresMajor();

    [GeneratedRegex(@"^COPY --from=build --chown=(?<owner>\d+:\d+) /identity /var/lib/nx/identity$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex IdentityVolumeOwner();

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

    [Fact]
    public void Compose_HasDbBackupServiceInBackupProfileOnly()
    {
        string block = Service("db-backup");
        Assert.Contains("profiles: [\"backup\"]", block, StringComparison.Ordinal);
        Assert.Equal(1, block.Split("profiles:", StringSplitOptions.None).Length - 1);
    }

    [Fact]
    public void DbBackup_UsesOwnerCredentialNotRuntimeRole()
    {
        string block = Service("db-backup");
        Assert.Contains("POSTGRES_PASSWORD", EnvironmentKeys(block));
        Assert.DoesNotContain("nx_runtime", block, StringComparison.Ordinal);
        Assert.DoesNotContain("NX_DB_RUNTIME_PASSWORD", block, StringComparison.Ordinal);
    }

    [Fact]
    public void DbBackup_IsHardenedAndPublishesNoPorts()
    {
        string block = Service("db-backup");
        Assert.Contains("read_only: true", block, StringComparison.Ordinal);
        Assert.Contains("cap_drop: [ALL]", block, StringComparison.Ordinal);
        Assert.Contains("no-new-privileges:true", block, StringComparison.Ordinal);
        Assert.DoesNotContain("ports:", block, StringComparison.Ordinal);
        Assert.DoesNotContain("privileged", block, StringComparison.Ordinal);
    }

    [Fact]
    public void DbBackup_MountsIdentityReadOnly_AndSpoolVolume()
    {
        string block = Service("db-backup");
        Assert.Contains("nx_host_identity:/identity:ro", block, StringComparison.Ordinal);
        Assert.Contains("nx_db_backup_spool:/spool", block, StringComparison.Ordinal);
        string compose = Read("deploy/docker-compose.yml");
        string volumes = compose[compose.LastIndexOf("\nvolumes:", StringComparison.Ordinal)..];
        Assert.Contains("  nx_db_backup_spool:", volumes, StringComparison.Ordinal);
        Assert.Contains("  nx_host_identity:", volumes, StringComparison.Ordinal);
    }

    [Fact]
    public void DbBackup_SecretEnvironmentKeys_HaveNoDefaultValue()
    {
        string block = Service("db-backup");
        foreach (string key in s_secretBackupKeys)
        {
            Assert.Contains($"{key}: ${{{key}:-}}", block, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void DbBackup_EnvironmentKeysAreExactlyTheExpectedSet()
    {
        HashSet<string> expected = ["POSTGRES_PASSWORD", .. s_backupKeys];
        Assert.Equal(13, expected.Count);
        HashSet<string> actual = EnvironmentKeys(Service("db-backup"));
        Assert.True(actual.SetEquals(expected), "db-backup environment: " + string.Join(", ", actual.OrderBy(k => k, StringComparer.Ordinal)));
    }

    [Fact]
    public void Dockerfile_BaseMajorMatchesComposePostgresMajor()
    {
        string dockerfile = Read("deploy/docker/db-backup.Dockerfile");
        string fromLine = dockerfile.Split('\n').Single(l => l.StartsWith("FROM ", StringComparison.Ordinal));
        string composeMajor = PostgresMajor().Match(Service("postgres")).Groups[1].Value;
        Assert.Equal(composeMajor, PostgresMajor().Match(fromLine).Groups[1].Value);
    }

    // The roles are written and the database is copied by the tools of the server's own major; only the override goes back.
    [Fact]
    public void Compose_UsesOneServerMajor_AndTheOverrideThePreviousOne()
    {
        string[] majors = [.. PostgresMajor().Matches(Read("deploy/docker-compose.yml")).Select(m => m.Groups[1].Value)];
        Assert.Equal(3, majors.Length);
        string major = Assert.Single(majors.Distinct(StringComparer.Ordinal));
        string previous = Assert.Single(PostgresMajor().Matches(Read("deploy/docker-compose.postgres17.yml"))).Groups[1].Value;
        Assert.Equal(int.Parse(major, CultureInfo.InvariantCulture) - 1, int.Parse(previous, CultureInfo.InvariantCulture));
        Assert.Equal(major, PostgresMajor().Match(Read("deploy/docker-compose.dev.yml")).Groups[1].Value);
    }

    [Fact]
    public void Dockerfile_InstallsEncryptionAndUploadTools()
    {
        string dockerfile = Read("deploy/docker/db-backup.Dockerfile");
        string apk = dockerfile.Split('\n').Single(l => l.Contains("apk add", StringComparison.Ordinal));
        foreach (string pkg in new[] { "age", "aws-cli", "bash" })
        {
            Assert.Contains(" " + pkg, apk, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("ADD http", dockerfile, StringComparison.Ordinal);
    }

    // The Host writes host.cert with mode 600: only its own uid can archive the identity volume.
    [Fact]
    public void DbBackup_RunsAsTheUidThatOwnsTheIdentityVolume()
    {
        Match owner = IdentityVolumeOwner().Match(Read("deploy/docker/host.Dockerfile"));
        Assert.True(owner.Success, "host.Dockerfile must give the identity directory a numeric owner");
        string uid = owner.Groups["owner"].Value;
        Assert.NotEqual("0:0", uid);

        string dockerfile = Read("deploy/docker/db-backup.Dockerfile");
        string user = Assert.Single(dockerfile.Split('\n'), l => l.StartsWith("USER ", StringComparison.Ordinal));
        Assert.Equal("USER " + uid, user);

        // Docker seeds an empty named volume from the image directory, so both directories need the same owner.
        Assert.Contains($"mkdir -p /spool /identity && chown {uid} /spool /identity", dockerfile, StringComparison.Ordinal);
        Assert.DoesNotContain("\n    user:", Service("db-backup"), StringComparison.Ordinal);
    }

    [Fact]
    public void RemoteDeploy_ChecksBackupConfigAndBoundsThePredeployBackup()
    {
        string script = Read("deploy/remote-deploy.sh");
        Assert.Contains("TARGET=\"$target\" sh ./backup/check-config.sh", script, StringComparison.Ordinal);
        Assert.Contains("timeout 600 \"${compose_base[@]}\"", script, StringComparison.Ordinal);
    }

    [Fact]
    public void RemoteDeploy_NeverEchoesBackupKeys()
    {
        string script = Read("deploy/remote-deploy.sh");
        Assert.DoesNotMatch(EchoOfBackupSecret(), script);
        Assert.DoesNotContain("set -x", script, StringComparison.Ordinal);
        Assert.DoesNotContain("set -x", Read("deploy/backup/backup.sh"), StringComparison.Ordinal);
        Assert.DoesNotContain("set -x", Read("deploy/backup/check-config.sh"), StringComparison.Ordinal);
    }

    [Fact]
    public void DeployWorkflow_GuardsBackupConfigBeforeSshAndPassesTarget()
    {
        string workflow = Read(".github/workflows/deploy.yml");
        int guard = workflow.IndexOf("run: bash deploy/backup/check-config.sh", StringComparison.Ordinal);
        int ssh = workflow.IndexOf("- name: Configure SSH", StringComparison.Ordinal);
        Assert.True(guard > 0 && ssh > guard, "the guard must run before the SSH configuration");
        Assert.Contains("deploy/backup/check-config.sh \"nx-deploy:", workflow, StringComparison.Ordinal);
        Assert.Contains("rm -rf ~/.ssh/deploy_key ~/.ssh/config ~/.ssh/known_hosts", workflow, StringComparison.Ordinal);
    }

    [Fact]
    public void BackupScript_NeverWritesAPlaintextDump()
    {
        string script = Read("deploy/backup/backup.sh");
        string[] dumpLines = [.. script.Split('\n').Where(l => l.Contains("pg_dump -Fc", StringComparison.Ordinal) && !l.TrimStart().StartsWith('#'))];
        string dumpLine = Assert.Single(dumpLines);
        Assert.Contains("| age", dumpLine, StringComparison.Ordinal);
        Assert.DoesNotContain("AGE-SECRET-KEY-", Read("deploy/.env.example"), StringComparison.Ordinal);
    }
}
