// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests.Deployment;

/// <summary>Guards the deployment file layout: compose files live under <c>deploy/</c>, never at the repository root.</summary>
public sealed partial class DeploymentLayoutTests
{
    private const string ProdFile = "docker-compose.yml";
    private const string DevFile = "docker-compose.dev.yml";

    [GeneratedRegex(@"^(docker-)?compose(\..+)?\.ya?ml$|^docker-compose.*\.ya?ml$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ComposeFileName();

    [GeneratedRegex(@"^\s*-\s+(\.{1,2}/[^:\s]+):", RegexOptions.CultureInvariant)]
    private static partial Regex RelativeBindMount();

    [GeneratedRegex(@"^name:\s*nx\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex ProjectNameNx();

    private static string DeployDir => Path.Combine(RepositoryLayout.Root, "deploy");

    [Fact]
    public void RepositoryRoot_HasNoComposeFiles()
    {
        List<string> found = [];
        foreach (string file in Directory.EnumerateFiles(RepositoryLayout.Root, "*", SearchOption.TopDirectoryOnly))
        {
            if (ComposeFileName().IsMatch(Path.GetFileName(file)))
            {
                found.Add(RepositoryLayout.Relative(file));
            }
        }

        Assert.True(found.Count == 0, "Compose files found at repository root (move deployment files to deploy/): " + string.Join(", ", found));
    }

    [Fact]
    public void ComposeFiles_BindMountSources_ResolveToExistingFiles()
    {
        List<string> missing = [];
        foreach (string name in new[] { ProdFile, DevFile })
        {
            int count = 0;
            foreach (string line in File.ReadAllLines(Path.Combine(DeployDir, name)))
            {
                Match m = RelativeBindMount().Match(line);
                if (!m.Success)
                {
                    continue;
                }

                count++;
                string source = m.Groups[1].Value;
                string full = Path.GetFullPath(Path.Combine(DeployDir, source));
                if (!File.Exists(full) && !Directory.Exists(full))
                {
                    missing.Add(name + " -> " + source);
                }
            }

            Assert.True(count > 0, "deploy/" + name + " yields no relative bind mount; the regex may be stale.");
        }

        Assert.True(missing.Count == 0, "Bind mount sources not found: " + string.Join(", ", missing));
    }

    // A missing script mounted the short way becomes an empty directory, and postgres would start without its guard.
    [Fact]
    public void ComposeFiles_MountTheUpgradeScriptSoThatAMissingFileFails()
    {
        string compose = File.ReadAllText(Path.Combine(DeployDir, ProdFile)).Replace("\r", string.Empty, System.StringComparison.Ordinal);
        Assert.DoesNotMatch(@"-\s+\./postgres/upgrade\.sh:", compose);
        Assert.Matches(@"source: \./postgres/upgrade\.sh\n(\s+[^\n]*\n){1,4}?\s+create_host_path: false", compose);
        Assert.True(File.Exists(Path.Combine(DeployDir, "postgres", "upgrade.sh")), "deploy/postgres/upgrade.sh");
    }

    [Fact]
    public void ComposeFiles_DeclareProjectNameNx()
    {
        foreach (string name in new[] { ProdFile, DevFile })
        {
            bool has = File.ReadAllLines(Path.Combine(DeployDir, name)).Any(l => ProjectNameNx().IsMatch(l));
            Assert.True(has, "deploy/" + name + " must declare 'name: nx'; changing it orphans developers' nx_nx_* volumes.");
        }
    }
}
