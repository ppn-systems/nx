// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Keeps the image Dockerfiles and <c>.dockerignore</c> consistent with the project graph, so a missing restore-layer
/// project or an ignored build input fails at PR time instead of in the manual Packages workflow. Pure text/XML analysis.
/// </summary>
public sealed class DockerBuildContextStructureTests
{
    private static readonly string[] s_requiredDockerfiles = ["host", "sidecar", "fcm", "connector-zalo", "connector-messenger"];

    private static readonly string[] s_backupScripts = ["deploy/backup/backup.sh", "deploy/backup/check-config.sh"];

    private sealed record ContextCopy(int Order, string Source);

    private sealed record ParsedDockerfile(
        IReadOnlyList<ContextCopy> Copies,
        int RestoreOrder,
        string? RestoreTarget,
        string? PublishTarget,
        int PublishOrder);

    [Fact]
    public void EveryDotnetDockerfile_CopiesTheFullProjectReferenceClosureBeforeRestore()
    {
        List<string> checkedNames = [];
        List<string> failures = [];

        foreach (string file in DockerfilePaths())
        {
            ParsedDockerfile parsed = ParseDockerfile(File.ReadAllText(file));
            if (parsed.PublishTarget is null)
            {
                continue;
            }

            string name = Path.GetFileName(file);
            checkedNames.Add(Path.GetFileNameWithoutExtension(name).Replace(".Dockerfile", string.Empty, StringComparison.Ordinal));

            if (!string.Equals(parsed.RestoreTarget, parsed.PublishTarget, StringComparison.Ordinal))
            {
                failures.Add($"{name}: restore target '{parsed.RestoreTarget}' differs from publish target '{parsed.PublishTarget}'.");
                continue;
            }

            foreach (string missing in MissingBeforeRestore(RepositoryLayout.Root, parsed))
            {
                failures.Add($"{name}: '{missing}' is not COPYed before 'dotnet restore'.");
            }
        }

        Assert.True(checkedNames.Count >= 5, "Expected at least five .NET Dockerfiles to be checked.");
        foreach (string required in s_requiredDockerfiles)
        {
            Assert.Contains(required, checkedNames);
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void EveryDockerfileContextCopy_IsNotExcludedByDockerIgnore()
    {
        DockerIgnore ignore = DockerIgnore.Parse(File.ReadAllText(Path.Combine(RepositoryLayout.Root, ".dockerignore")));
        List<string> failures = [];

        foreach (string file in DockerfilePaths())
        {
            string name = Path.GetFileName(file);
            foreach (ContextCopy copy in ParseDockerfile(File.ReadAllText(file)).Copies)
            {
                if (copy.Source.Contains('*', StringComparison.Ordinal) || copy.Source.Contains('?', StringComparison.Ordinal))
                {
                    continue;
                }

                string path = copy.Source.TrimEnd('/');
                string full = Path.Combine(RepositoryLayout.Root, path);
                if (!File.Exists(full) && !Directory.Exists(full))
                {
                    failures.Add($"{name}: COPY source '{copy.Source}' does not exist.");
                }
                else if (ignore.IsExcluded(path))
                {
                    failures.Add($"{name}: COPY source '{copy.Source}' is excluded by .dockerignore.");
                }
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void DockerIgnore_ReIncludesOnlyTheTwoBackupScriptsUnderDeploy()
    {
        string text = File.ReadAllText(Path.Combine(RepositoryLayout.Root, ".dockerignore"));
        List<string> reIncludes =
        [
            .. text.Split('\n')
                .Select(static l => l.Trim())
                .Where(static l => l.StartsWith("!deploy/", StringComparison.Ordinal))
                .Select(static l => l[1..]),
        ];

        foreach (string pattern in reIncludes)
        {
            Assert.Contains(pattern, s_backupScripts);
        }

        Assert.Equal(s_backupScripts.Length, reIncludes.Count);

        DockerIgnore ignore = DockerIgnore.Parse(text);
        Assert.True(ignore.IsExcluded("deploy/.env"));
        Assert.True(ignore.IsExcluded("deploy/.env.example"));
        Assert.True(ignore.IsExcluded("deploy/docker-compose.yml"));
        Assert.True(ignore.IsExcluded("deploy/docker/host.Dockerfile"));
        Assert.False(ignore.IsExcluded("deploy/backup/backup.sh"));
        Assert.False(ignore.IsExcluded("deploy/backup/check-config.sh"));
    }

    [Fact]
    public void DockerIgnoreMatcher_AppliesDirectoryExclusionAndLaterReInclude()
    {
        DockerIgnore ignore = DockerIgnore.Parse("deploy/\n!deploy/backup/backup.sh");

        Assert.True(ignore.IsExcluded("deploy/x.sh"));
        Assert.False(ignore.IsExcluded("deploy/backup/backup.sh"));
        Assert.True(ignore.IsExcluded("deploy/backup/other.sh"));
    }

    [Fact]
    public void DockerIgnoreMatcher_StarGlobDoesNotCrossDirectories()
    {
        DockerIgnore ignore = DockerIgnore.Parse("*.md\n!README.md");

        Assert.True(ignore.IsExcluded("NOTES.md"));
        Assert.False(ignore.IsExcluded("README.md"));
        Assert.False(ignore.IsExcluded("src/a.md"));
    }

    [Fact]
    public void DockerIgnoreMatcher_DoubleStarPrefixMatchesAnyDepth()
    {
        DockerIgnore ignore = DockerIgnore.Parse("**/bin");

        Assert.True(ignore.IsExcluded("a/b/bin/x.dll"));
        Assert.True(ignore.IsExcluded("bin/x.dll"));
        Assert.False(ignore.IsExcluded("a/binary/x.dll"));
    }

    [Fact]
    public void IsCovered_AcceptsExactFileOrDirectoryPrefixOnly()
    {
        Assert.True(IsCovered("contracts/A/A.csproj", ["contracts/"]));
        Assert.True(IsCovered("contracts/A/A.csproj", ["contracts/A/A.csproj"]));
        Assert.False(IsCovered("contracts/A/A.csproj", ["contracts/B/B.csproj"]));
        Assert.False(IsCovered("contracts/B/B.csproj", ["contracts/A/A.csproj"]));
    }

    [Fact]
    public void ParseDockerfile_JoinsContinuationsAndSkipsFromCopies()
    {
        const string Content = """
            # comment
            FROM sdk AS build

            COPY --chown=1:1 a b /d/
            RUN dotnet restore \
                src/App/App.csproj -r linux-x64
            COPY --from=build /out/ ./
            RUN dotnet publish src/App/App.csproj -c Release \
                -o /out
            """;

        ParsedDockerfile parsed = ParseDockerfile(Content);

        Assert.Equal(["a", "b"], [.. parsed.Copies.Select(static c => c.Source)]);
        Assert.Equal("src/App/App.csproj", parsed.RestoreTarget);
        Assert.Equal("src/App/App.csproj", parsed.PublishTarget);
    }

    [Fact]
    public void ClosureCheck_FlagsAMissingProject()
    {
        string root = Path.Combine(Path.GetTempPath(), "nx-docker-ctx-" + Guid.NewGuid().ToString("N"));
        try
        {
            _ = Directory.CreateDirectory(Path.Combine(root, "A"));
            _ = Directory.CreateDirectory(Path.Combine(root, "B"));
            File.WriteAllText(
                Path.Combine(root, "A", "A.csproj"),
                "<Project><ItemGroup><ProjectReference Include=\"..\\B\\B.csproj\" /></ItemGroup></Project>");
            File.WriteAllText(Path.Combine(root, "B", "B.csproj"), "<Project />");

            ParsedDockerfile parsed = ParseDockerfile(
                "COPY A/A.csproj A/\nRUN dotnet restore A/A.csproj\nRUN dotnet publish A/A.csproj\n");

            Assert.Equal(["B/B.csproj"], [.. MissingBeforeRestore(root, parsed)]);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void EveryDotnetDockerfile_CopiesAllAnalyzerConfigBeforePublish()
    {
        List<string> checkedNames = [];
        List<string> failures = [];

        foreach (string file in DockerfilePaths())
        {
            ParsedDockerfile parsed = ParseDockerfile(File.ReadAllText(file));
            if (parsed.PublishTarget is null)
            {
                continue;
            }

            string name = Path.GetFileName(file);
            checkedNames.Add(name);

            Assert.Contains(".editorconfig", AnalyzerConfigFiles(RepositoryLayout.Root, parsed));

            foreach (string missing in MissingBeforePublish(RepositoryLayout.Root, parsed))
            {
                failures.Add($"{name}: analyzer config '{missing}' is not COPYed before 'dotnet publish'.");
            }
        }

        Assert.True(checkedNames.Count >= 5, "Expected at least five .NET Dockerfiles to be checked.");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void EveryDotnetDockerfile_CopiesEachProjectFolderOfTheClosureAndNoOther()
    {
        int checkedCount = 0;
        List<string> failures = [];

        foreach (string file in DockerfilePaths())
        {
            ParsedDockerfile parsed = ParseDockerfile(File.ReadAllText(file));
            if (parsed.PublishTarget is null)
            {
                continue;
            }

            checkedCount++;
            failures.AddRange(WrongSourceFolders(RepositoryLayout.Root, parsed).Select(wrong => $"{Path.GetFileName(file)}: {wrong}"));
        }

        Assert.True(checkedCount >= 5, "Expected at least five .NET Dockerfiles to be checked.");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Theory]
    [InlineData("COPY server/A/ server/A/\nCOPY server/B server/B\n", new string[0])]
    [InlineData("COPY server/A/ server/A/\n", new[] { "'server/B/' is not COPYed before 'dotnet publish'." })]
    [InlineData("COPY server/ server/\n", new[] { "'server/C/' is COPYed although the project does not need it." })]
    public void SourceFolderCheck_WantsTheClosureAndNothingElse(string copies, string[] expected)
    {
        string root = Path.Combine(Path.GetTempPath(), "nx-docker-ctx-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (string name in new[] { "A", "B", "C" })
            {
                _ = Directory.CreateDirectory(Path.Combine(root, "server", name));
                File.WriteAllText(
                    Path.Combine(root, "server", name, name + ".csproj"),
                    name == "A" ? "<Project><ItemGroup><ProjectReference Include=\"..\\B\\B.csproj\" /></ItemGroup></Project>" : "<Project />");
            }

            ParsedDockerfile parsed = ParseDockerfile(
                "COPY server/C/C.csproj server/C/\nRUN dotnet restore server/A/A.csproj\n" + copies + "RUN dotnet publish server/A/A.csproj\n");

            Assert.Equal(expected, WrongSourceFolders(root, parsed));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void AnalyzerConfigFiles_AreNotExcludedByDockerIgnore()
    {
        DockerIgnore ignore = DockerIgnore.Parse(File.ReadAllText(Path.Combine(RepositoryLayout.Root, ".dockerignore")));
        List<string> failures = [];
        int checkedCount = 0;

        foreach (string file in DockerfilePaths())
        {
            ParsedDockerfile parsed = ParseDockerfile(File.ReadAllText(file));
            if (parsed.PublishTarget is null)
            {
                continue;
            }

            checkedCount++;
            foreach (string config in AnalyzerConfigFiles(RepositoryLayout.Root, parsed))
            {
                if (ignore.IsExcluded(config))
                {
                    failures.Add($".dockerignore excludes analyzer config '{config}'.");
                }
            }
        }

        Assert.True(checkedCount >= 5, "Expected at least five .NET Dockerfiles to be checked.");
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void AnalyzerConfigCheck_FlagsAMissingEditorConfig()
    {
        string root = Path.Combine(Path.GetTempPath(), "nx-docker-ctx-" + Guid.NewGuid().ToString("N"));
        try
        {
            _ = Directory.CreateDirectory(Path.Combine(root, "A"));
            File.WriteAllText(Path.Combine(root, "A", "A.csproj"), "<Project />");
            File.WriteAllText(Path.Combine(root, ".editorconfig"), "root = true");
            File.WriteAllText(Path.Combine(root, "A", ".globalconfig"), "is_global = true");

            ParsedDockerfile missing = ParseDockerfile(
                "COPY A/A.csproj A/\nRUN dotnet restore A/A.csproj\nRUN dotnet publish A/A.csproj\n");
            Assert.Equal([".editorconfig", "A/.globalconfig"], [.. MissingBeforePublish(root, missing).OrderBy(static p => p, StringComparer.Ordinal)]);

            ParsedDockerfile covered = ParseDockerfile(
                "COPY A/A.csproj A/\nRUN dotnet restore A/A.csproj\nCOPY .editorconfig ./\nCOPY A/ A/\nRUN dotnet publish A/A.csproj\n");
            Assert.Empty(MissingBeforePublish(root, covered));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string[] DockerfilePaths()
        => [.. Directory.GetFiles(Path.Combine(RepositoryLayout.Root, "deploy", "docker"), "*.Dockerfile")
            .OrderBy(static p => p, StringComparer.Ordinal)];

    private static ParsedDockerfile ParseDockerfile(string content)
    {
        List<string> instructions = [];
        string pending = string.Empty;
        foreach (string raw in content.Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n'))
        {
            string text = raw.Trim();
            if (pending.Length == 0 && (text.Length == 0 || text.StartsWith('#')))
            {
                continue;
            }

            if (pending.Length > 0 && text.StartsWith('#'))
            {
                continue;
            }

            if (text.EndsWith('\\'))
            {
                pending += text[..^1] + " ";
                continue;
            }

            instructions.Add((pending + text).Trim());
            pending = string.Empty;
        }

        if (pending.Length > 0)
        {
            instructions.Add(pending.Trim());
        }

        List<ContextCopy> copies = [];
        int restoreOrder = -1;
        string? restoreTarget = null;
        string? publishTarget = null;
        int publishOrder = -1;
        for (int i = 0; i < instructions.Count; i++)
        {
            string[] tokens = instructions[i].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0)
            {
                continue;
            }

            if (string.Equals(tokens[0], "COPY", StringComparison.OrdinalIgnoreCase))
            {
                if (tokens.Any(static t => t.StartsWith("--from=", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                string[] args = [.. tokens.Skip(1).Where(static t => !t.StartsWith("--", StringComparison.Ordinal))];
                foreach (string source in args.Take(Math.Max(0, args.Length - 1)))
                {
                    copies.Add(new ContextCopy(i, source));
                }
            }
            else if (string.Equals(tokens[0], "RUN", StringComparison.OrdinalIgnoreCase)
                && tokens.Length > 2
                && string.Equals(tokens[1], "dotnet", StringComparison.Ordinal))
            {
                string? target = tokens.FirstOrDefault(static t => t.EndsWith(".csproj", StringComparison.Ordinal));
                if (string.Equals(tokens[2], "restore", StringComparison.Ordinal) && restoreTarget is null)
                {
                    restoreOrder = i;
                    restoreTarget = target;
                }
                else if (string.Equals(tokens[2], "publish", StringComparison.Ordinal) && publishTarget is null)
                {
                    publishOrder = i;
                    publishTarget = target;
                }
            }
        }

        return new ParsedDockerfile(copies, restoreOrder, restoreTarget, publishTarget, publishOrder);
    }

    private static IReadOnlyList<string> ProjectClosure(string repoRoot, string csprojRelativePath)
    {
        List<string> result = [];
        Queue<string> queue = new();
        queue.Enqueue(csprojRelativePath);
        while (queue.Count > 0)
        {
            string current = queue.Dequeue();
            if (result.Contains(current, StringComparer.Ordinal))
            {
                continue;
            }

            result.Add(current);
            string full = Path.Combine(repoRoot, current);
            if (!File.Exists(full))
            {
                continue;
            }

            string dir = Path.GetDirectoryName(current)?.Replace('\\', '/') ?? string.Empty;
            XDocument doc = XDocument.Load(full);
            foreach (string include in doc.Descendants("ProjectReference")
                .Select(static e => e.Attribute("Include")?.Value)
                .Where(static v => !string.IsNullOrWhiteSpace(v))
                .Select(static v => v!.Replace('\\', '/')))
            {
                string combined = Path.GetFullPath(Path.Combine(repoRoot, dir, include));
                queue.Enqueue(Path.GetRelativePath(repoRoot, combined).Replace('\\', '/'));
            }
        }

        return result;
    }

    private static bool IsCovered(string path, IReadOnlyList<string> copiedSources)
        => copiedSources.Any(s => string.Equals(s, path, StringComparison.Ordinal)
            || (s.EndsWith('/') && path.StartsWith(s, StringComparison.Ordinal)));

    private static IReadOnlyList<string> MissingBeforeRestore(string repoRoot, ParsedDockerfile parsed)
    {
        List<string> before = [.. parsed.Copies.Where(c => c.Order < parsed.RestoreOrder).Select(static c => c.Source)];
        IReadOnlyList<string> closure = ProjectClosure(repoRoot, parsed.PublishTarget!);

        List<string> required = [.. closure];
        HashSet<string> dirs = new(StringComparer.Ordinal) { string.Empty };
        foreach (string project in closure)
        {
            string dir = Path.GetDirectoryName(project)?.Replace('\\', '/') ?? string.Empty;
            while (dir.Length > 0)
            {
                _ = dirs.Add(dir);
                dir = Path.GetDirectoryName(dir)?.Replace('\\', '/') ?? string.Empty;
            }
        }

        foreach (string dir in dirs.OrderBy(static d => d, StringComparer.Ordinal))
        {
            foreach (string props in new[] { "Directory.Build.props", "Directory.Packages.props" })
            {
                string rel = dir.Length == 0 ? props : dir + "/" + props;
                if (File.Exists(Path.Combine(repoRoot, rel)))
                {
                    required.Add(rel);
                }
            }
        }

        return [.. required.Where(r => !IsCovered(r, before))];
    }

    // A folder of a project outside the closure would publish the image again for a change that cannot reach it.
    private static List<string> WrongSourceFolders(string repoRoot, ParsedDockerfile parsed)
    {
        List<string> sources = [.. parsed.Copies
            .Where(c => c.Order < parsed.PublishOrder)
            .Select(static c => c.Source is "." or "./" ? string.Empty : c.Source.TrimEnd('/') + "/")];
        HashSet<string> needed = [.. ProjectClosure(repoRoot, parsed.PublishTarget!).Select(FolderOf)];
        List<string> wrong = [];
        foreach (string folder in Directory.EnumerateFiles(repoRoot, "*.csproj", SearchOption.AllDirectories)
            .Select(full => FolderOf(Path.GetRelativePath(repoRoot, full).Replace('\\', '/')))
            .Order(StringComparer.Ordinal))
        {
            bool copied = sources.Any(source => folder.StartsWith(source, StringComparison.Ordinal));
            if (needed.Contains(folder) && !copied)
            {
                wrong.Add($"'{folder}' is not COPYed before 'dotnet publish'.");
            }
            else if (!needed.Contains(folder) && copied)
            {
                wrong.Add($"'{folder}' is COPYed although the project does not need it.");
            }
        }

        return wrong;

        static string FolderOf(string project) => project[..(project.LastIndexOf('/') + 1)];
    }

    private static IReadOnlyList<string> AnalyzerConfigFiles(string repoRoot, ParsedDockerfile parsed)
    {
        HashSet<string> governed = new(StringComparer.Ordinal) { string.Empty };
        List<string> projectDirs = [];
        foreach (string project in ProjectClosure(repoRoot, parsed.PublishTarget!))
        {
            string dir = Path.GetDirectoryName(project)?.Replace('\\', '/') ?? string.Empty;
            projectDirs.Add(dir);
            while (dir.Length > 0)
            {
                _ = governed.Add(dir);
                dir = Path.GetDirectoryName(dir)?.Replace('\\', '/') ?? string.Empty;
            }
        }

        string[] skipped = ["bin", "obj", ".git", "node_modules"];
        List<string> result = [];
        foreach (string full in Directory.EnumerateFiles(repoRoot, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(repoRoot, full).Replace('\\', '/');
            string[] segments = rel.Split('/');
            if (segments.Take(segments.Length - 1).Any(s => skipped.Contains(s, StringComparer.Ordinal)))
            {
                continue;
            }

            string fileName = segments[^1];
            bool isConfig = string.Equals(fileName, ".editorconfig", StringComparison.Ordinal)
                || fileName.EndsWith(".globalconfig", StringComparison.Ordinal)
                || fileName.EndsWith(".ruleset", StringComparison.Ordinal);
            if (!isConfig)
            {
                continue;
            }

            string dir = segments.Length == 1 ? string.Empty : string.Join('/', segments.Take(segments.Length - 1));
            if (governed.Contains(dir) || projectDirs.Any(p => dir.StartsWith(p + "/", StringComparison.Ordinal)))
            {
                result.Add(rel);
            }
        }

        return [.. result.OrderBy(static p => p, StringComparer.Ordinal)];
    }

    private static IReadOnlyList<string> MissingBeforePublish(string repoRoot, ParsedDockerfile parsed)
    {
        List<string> before = [.. parsed.Copies.Where(c => c.Order < parsed.PublishOrder).Select(static c => c.Source)];
        return [.. AnalyzerConfigFiles(repoRoot, parsed).Where(f => !IsCovered(f, before))];
    }

    private sealed class DockerIgnore
    {
        private readonly List<(Regex Pattern, bool ReInclude)> _rules = [];

        public static DockerIgnore Parse(string text)
        {
            DockerIgnore result = new();
            foreach (string raw in text.Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n'))
            {
                string entry = raw.Trim();
                if (entry.Length == 0 || entry.StartsWith('#'))
                {
                    continue;
                }

                bool reInclude = entry.StartsWith('!');
                if (reInclude)
                {
                    entry = entry[1..];
                }

                if (entry.EndsWith('/'))
                {
                    entry = entry[..^1];
                }

                result._rules.Add((new Regex("^" + GlobToRegex(entry) + "$", RegexOptions.CultureInvariant), reInclude));
            }

            return result;
        }

        public bool IsExcluded(string path)
        {
            string[] parts = path.Split('/');
            bool excluded = false;
            foreach ((Regex pattern, bool reInclude) in this._rules)
            {
                for (int i = 1; i <= parts.Length; i++)
                {
                    if (pattern.IsMatch(string.Join('/', parts.Take(i))))
                    {
                        excluded = !reInclude;
                        break;
                    }
                }
            }

            return excluded;
        }

        private static string GlobToRegex(string glob)
        {
            System.Text.StringBuilder sb = new();
            for (int i = 0; i < glob.Length; i++)
            {
                char c = glob[i];
                if (c == '*' && i + 1 < glob.Length && glob[i + 1] == '*')
                {
                    if (i + 2 < glob.Length && glob[i + 2] == '/')
                    {
                        _ = sb.Append("(?:.*/)?");
                        i += 2;
                    }
                    else
                    {
                        _ = sb.Append(".*");
                        i++;
                    }
                }
                else if (c == '*')
                {
                    _ = sb.Append("[^/]*");
                }
                else if (c == '?')
                {
                    _ = sb.Append("[^/]");
                }
                else
                {
                    _ = sb.Append(Regex.Escape(c.ToString()));
                }
            }

            return sb.ToString();
        }
    }
}
