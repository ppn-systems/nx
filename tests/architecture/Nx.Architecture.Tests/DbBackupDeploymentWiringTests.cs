// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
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

    [GeneratedRegex(@"(echo|printf)[^\n]*""\$\{?(NX_BACKUP_|NX_S3_)", RegexOptions.CultureInvariant)]
    private static partial Regex EchoOfExpansion();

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
    public void DbBackup_ReceivesNoMediaStorageKeys()
    {
        HashSet<string> keys = EnvironmentKeys(Service("db-backup"));
        Assert.DoesNotContain(keys, k => k.StartsWith("NX_S3_", StringComparison.Ordinal));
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
    public void DbBackup_HasNoHealthcheck()
    {
        string block = Service("db-backup");
        Assert.DoesNotContain("healthcheck", block, StringComparison.Ordinal);
        string compose = Read("deploy/docker-compose.yml");
        foreach (string service in new[] { "host", "sidecar" })
        {
            Assert.DoesNotContain("db-backup", Service(service), StringComparison.Ordinal);
        }

        Assert.DoesNotContain("      db-backup:", compose, StringComparison.Ordinal);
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
    public void PackagesWorkflow_BuildsDbBackupImage()
    {
        Assert.Contains("\"db-backup\"", Read(".github/workflows/packages.yml"), StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(RepositoryLayout.Root, "deploy/docker/db-backup.Dockerfile")));
    }

    [Fact]
    public void Dockerfile_BaseMajorMatchesComposePostgresMajor()
    {
        string dockerfile = Read("deploy/docker/db-backup.Dockerfile");
        string fromLine = dockerfile.Split('\n').Single(l => l.StartsWith("FROM ", StringComparison.Ordinal));
        string composeMajor = PostgresMajor().Match(Service("postgres")).Groups[1].Value;
        Assert.Equal(composeMajor, PostgresMajor().Match(fromLine).Groups[1].Value);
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

        Assert.Contains("USER 70:70", dockerfile, StringComparison.Ordinal);
        int chown = dockerfile.IndexOf("chown 70:70 /spool", StringComparison.Ordinal);
        Assert.True(chown >= 0 && chown < dockerfile.IndexOf("USER 70:70", StringComparison.Ordinal), "/spool must be owned by uid 70 before USER");
        Assert.Contains("mkdir -p /spool /identity", dockerfile, StringComparison.Ordinal);
        Assert.DoesNotContain("ADD http", dockerfile, StringComparison.Ordinal);
    }

    [Fact]
    public void RemoteDeploy_TakesTargetAndRunsPredeployBackupBeforeDeployStack()
    {
        string script = Read("deploy/remote-deploy.sh");
        Assert.Contains("predeploy_backup", script, StringComparison.Ordinal);
        Assert.Contains("check-config.sh", script, StringComparison.Ordinal);
        Assert.Contains("--profile backup", script, StringComparison.Ordinal);
        Assert.Contains("timeout 600", script, StringComparison.Ordinal);
        Assert.Contains("staging|production", script, StringComparison.Ordinal);
        string[] lines = script.Split('\n');
        int hookCall = Array.FindIndex(lines, l => l.StartsWith("  pre_deploy_backup_hook", StringComparison.Ordinal));
        int checks = Array.FindIndex(lines, l => l.StartsWith("pre_deploy_checks ", StringComparison.Ordinal));
        int deploy = Array.FindIndex(lines, l => l.StartsWith("if deploy_stack", StringComparison.Ordinal));
        Assert.True(hookCall >= 0 && checks > hookCall && deploy > checks, "backup hook must run via pre_deploy_checks before the first deploy_stack");
        string hook = lines.Single(l => l.StartsWith("pre_deploy_backup_hook()", StringComparison.Ordinal));
        Assert.Contains("predeploy_backup", hook, StringComparison.Ordinal);
        int stackStart = script.IndexOf("deploy_stack() {", StringComparison.Ordinal);
        string stack = script[stackStart..script.IndexOf("\n}", stackStart, StringComparison.Ordinal)];
        Assert.DoesNotContain("predeploy_backup", stack, StringComparison.Ordinal);
        Assert.DoesNotContain("pre_deploy_backup_hook", stack, StringComparison.Ordinal);
        string afterFailure = script[script.IndexOf("Deploy or health gate failed", StringComparison.Ordinal)..];
        Assert.DoesNotContain("predeploy_backup", afterFailure, StringComparison.Ordinal);
        Assert.DoesNotContain("pre_deploy_backup_hook", afterFailure, StringComparison.Ordinal);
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
        Assert.Contains("TARGET: ${{ inputs.target }}", workflow, StringComparison.Ordinal);
        Assert.Contains("remote-deploy.sh' '${DEPLOY_PATH}' '${VERSION}' '${TARGET}'", workflow, StringComparison.Ordinal);
        Assert.Contains("deploy/backup/check-config.sh \"nx-deploy:", workflow, StringComparison.Ordinal);
        Assert.Contains("rm -rf ~/.ssh/deploy_key ~/.ssh/config ~/.ssh/known_hosts", workflow, StringComparison.Ordinal);
    }

    [Fact]
    public void CheckConfigScript_ComparesAppStorageNamesSilently()
    {
        string script = Read("deploy/backup/check-config.sh");
        foreach (string name in new[] { "NX_S3_BUCKET", "NX_S3_ACCESS_KEY", "NX_S3_SECRET_KEY" })
        {
            Assert.Contains(name, script, StringComparison.Ordinal);
        }

        Assert.DoesNotMatch(EchoOfExpansion(), script);
        foreach (string line in script.Split('\n').Where(l => l.Contains("err \"", StringComparison.Ordinal)))
        {
            string message = line[line.IndexOf("err \"", StringComparison.Ordinal)..];
            Assert.DoesNotContain("$bucket", message, StringComparison.Ordinal);
            Assert.DoesNotContain("$access_key", message, StringComparison.Ordinal);
            Assert.DoesNotContain("$secret_key", message, StringComparison.Ordinal);
            Assert.DoesNotContain("$recipient", message, StringComparison.Ordinal);
            Assert.DoesNotContain("$endpoint", message, StringComparison.Ordinal);
            Assert.DoesNotContain("$app_", message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ShellTests_AreWiredIntoCi()
        => Assert.Contains("bash tests/deploy/run.sh", Read(".github/workflows/ci.yml"), StringComparison.Ordinal);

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
