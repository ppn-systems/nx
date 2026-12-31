// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml.Linq;

namespace Nx.Architecture.Tests;

internal sealed record ProductionProject(
    string Layer,
    string ProjectPath,
    string ProjectName,
    string AssemblyName,
    IReadOnlyList<string> ProjectReferences,
    IReadOnlyList<string> PackageReferences);

internal static class RepositoryLayout
{
    public static readonly IReadOnlyList<string> Layers = ["contracts", "server", "satellites", "socket", "ui", "app", "installer", "wasm"];

    public static readonly IReadOnlySet<string> NonReferencedProjects = new HashSet<string>(StringComparer.Ordinal)
    {
        "Nx.Sidecar",
        "Nx.Android",
        "Nx.iOS",
    };

    private static readonly Lazy<string> s_root = new(FindRoot);
    private static readonly Lazy<IReadOnlyList<ProductionProject>> s_projects = new(DiscoverProjects);
    private static readonly Lazy<IReadOnlyList<(ProductionProject Project, Assembly Assembly)>> s_assemblies = new(LoadAssemblies);

    public static string Root => s_root.Value;

    public static IReadOnlyList<ProductionProject> Projects => s_projects.Value;

    public static IReadOnlyList<(ProductionProject Project, Assembly Assembly)> Assemblies => s_assemblies.Value;

    public static string Relative(string fullPath)
        => Path.GetRelativePath(Root, fullPath).Replace('\\', '/');

    /// <summary>The C# files under the folders, repository-relative or full, build output left out.</summary>
    public static string[] SourceFiles(params string[] folders) => Files("*.cs", folders);

    /// <summary>The files matching the pattern under the folders, build output left out. None at all means a folder moved, and fails.</summary>
    public static string[] Files(string searchPattern, params string[] folders)
    {
        List<string> files = [];
        foreach (string folder in folders)
        {
            string root = Path.GetFullPath(folder, Root);
            files.AddRange(Directory.EnumerateFiles(root, searchPattern, SearchOption.AllDirectories)
                .Where(file => !Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar).Any(static part => part is "bin" or "obj")));
        }

        return files.Count > 0
            ? [.. files]
            : throw new InvalidOperationException($"No {searchPattern} file under {string.Join(", ", folders)}.");
    }

    /// <summary>The text of a repository file, with Unix line ends.</summary>
    public static string ReadText(string relative)
        => File.ReadAllText(Path.Combine(Root, relative)).Replace("\r", string.Empty, StringComparison.Ordinal);

    public static string? LayerOf(string projectPath)
    {
        string rel = Relative(projectPath);
        int slash = rel.IndexOf('/', StringComparison.Ordinal);
        if (slash <= 0)
        {
            return null;
        }

        string top = rel[..slash];
        return Layers.Contains(top, StringComparer.Ordinal) ? top : null;
    }

    private static string FindRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "contracts")) && File.Exists(Path.Combine(dir.FullName, "AGENTS.md")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root from test base directory.");
    }

    private static IReadOnlyList<ProductionProject> DiscoverProjects()
    {
        List<ProductionProject> list = [];

        foreach (string layer in Layers)
        {
            string layerDir = Path.Combine(Root, layer);
            if (!Directory.Exists(layerDir))
            {
                continue;
            }

            foreach (string csproj in Directory.EnumerateFiles(layerDir, "*.csproj", SearchOption.AllDirectories)
                .OrderBy(static p => p, StringComparer.Ordinal))
            {
                XDocument doc = XDocument.Load(csproj);
                string projectDir = Path.GetDirectoryName(csproj)!;
                string projectName = Path.GetFileNameWithoutExtension(csproj);
                string assemblyName = doc.Descendants("AssemblyName").FirstOrDefault()?.Value.Trim()
                    ?? projectName;

                List<string> projectRefs =
                [
                    .. doc.Descendants("ProjectReference")
                        .Select(static el => el.Attribute("Include")?.Value)
                        .Where(static v => !string.IsNullOrWhiteSpace(v))
                        .Select(v => Path.GetFullPath(Path.Combine(projectDir, v!.Replace('\\', Path.DirectorySeparatorChar)))),
                ];

                List<string> packageRefs =
                [
                    .. doc.Descendants("PackageReference")
                        .Select(static el => el.Attribute("Include")?.Value)
                        .Where(static v => !string.IsNullOrWhiteSpace(v))
                        .Select(static v => v!),
                ];

                list.Add(new ProductionProject(layer, csproj, projectName, assemblyName, projectRefs, packageRefs));
            }
        }

        return list;
    }

    private static IReadOnlyList<(ProductionProject Project, Assembly Assembly)> LoadAssemblies()
    {
        List<(ProductionProject Project, Assembly Assembly)> loaded = [];

        foreach (ProductionProject project in Projects)
        {
            if (NonReferencedProjects.Contains(project.ProjectName))
            {
                continue;
            }

            string candidate = Path.Combine(AppContext.BaseDirectory, project.AssemblyName + ".dll");
            if (File.Exists(candidate))
            {
                loaded.Add((project, Assembly.LoadFrom(candidate)));
            }
        }

        return loaded;
    }
}
