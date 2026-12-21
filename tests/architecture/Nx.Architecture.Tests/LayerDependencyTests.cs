// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Enforces repository layer boundaries, intra-layer DAGs, and NuGet package quarantine rules.
/// </summary>
public sealed partial class LayerDependencyTests
{
    private static readonly Regex s_lowercaseUiRegex = MyRegex();

    private static readonly Dictionary<string, string[]> s_allowedLayerReferences = new(StringComparer.Ordinal)
    {
        ["contracts"] = ["contracts"],
        ["server"] = ["contracts", "server"],
        ["satellites"] = ["contracts", "server", "satellites"],
        ["client"] = ["contracts", "client"],
        ["ui"] = ["contracts", "client", "ui"],
        ["app"] = ["contracts", "client", "ui", "app"],
        ["wasm"] = ["contracts", "client", "wasm"],
    };

    private static readonly Dictionary<string, string[]> s_allowedServerReferences = new(StringComparer.Ordinal)
    {
        ["Nx.Domain"] = [],
        ["Nx.Abstractions"] = ["Nx.Domain"],
        ["Nx.Application"] = ["Nx.Domain", "Nx.Abstractions"],
        ["Nx.Infrastructure"] = ["Nx.Domain", "Nx.Abstractions"],
        ["Nx.Handlers"] = ["Nx.Domain", "Nx.Abstractions"],
        ["Nx.Host"] = ["Nx.Domain", "Nx.Abstractions", "Nx.Application", "Nx.Infrastructure", "Nx.Handlers"],
    };

    private static readonly Dictionary<string, string[]> s_allowedSatelliteReferences = new(StringComparer.Ordinal)
    {
        ["Nx.Sidecar"] = ["Nx.Domain", "Nx.Abstractions", "Nx.Infrastructure"],
        ["Nx.Connector.Zalo"] = ["Nx.Domain", "Nx.Abstractions", "Nx.Infrastructure", "Nx.Satellites.Http", "Nx.Satellites.Media", "Nx.Satellites.Runtime"],
        ["Nx.Connector.Messenger"] = ["Nx.Domain", "Nx.Abstractions", "Nx.Infrastructure", "Nx.Satellites.Http", "Nx.Satellites.Media", "Nx.Satellites.Runtime"],
        ["Nx.FCM"] = ["Nx.Domain", "Nx.Abstractions", "Nx.Infrastructure"],
        ["Nx.Satellites.Http"] = [],
        ["Nx.Satellites.Media"] = [],
        ["Nx.Satellites.Runtime"] = ["Nx.Domain", "Nx.Abstractions"],
    };

    private static readonly Dictionary<string, string[]> s_allowedClientReferences = new(StringComparer.Ordinal)
    {
        ["Nx.Socket"] = [],
        ["Nx.Client.Sessions"] = [],
        ["Nx.UI.Core"] = [],
        ["Nx.UI.Storage"] = ["Nx.UI.Core"],
        ["Nx.UI.Showcase"] = ["Nx.UI.Core", "Nx.UI.Storage"],
        ["Nx.UI.ViewModels"] = ["Nx.UI.Core"],
        ["Nx.UI.Components"] = ["Nx.UI.Core", "Nx.UI.ViewModels"],
        ["Nx.Shell"] = ["Nx.Socket", "Nx.Client.Sessions", "Nx.UI.Core", "Nx.UI.Storage", "Nx.UI.ViewModels", "Nx.UI.Components"],
        ["Nx.Desktop"] = ["Nx.Shell", "Nx.UI.Showcase"],
        ["Nx.Android"] = ["Nx.Shell"],
        ["Nx.iOS"] = ["Nx.Shell"],
        ["Nx.Web.ViewModels"] = ["Nx.Socket"],
        ["Nx.Web"] = ["Nx.Web.ViewModels"],
    };

    private static readonly (string PackagePrefix, string[] AllowedProjects)[] s_quarantinedPackages =
    [
        ("Nalix.Hosting", ["Nx.Host"]),
        ("Nalix.Network", ["Nx.Handlers", "Nx.Host"]),
        ("Nalix.Runtime", ["Nx.Handlers", "Nx.Host"]),
        ("Nalix.SDK", ["Nx.Socket"]),
        ("Npgsql", ["Nx.Infrastructure"]),
        ("Zalo.Net", ["Nx.Connector.Zalo"]),
        ("Microsoft.Data.Sqlite", ["Nx.UI.Storage"]),
        ("SQLitePCLRaw", ["Nx.UI.Storage"]),
        ("SQLite3MC", ["Nx.UI.Storage"]),
        ("System.Security.Cryptography.ProtectedData", ["Nx.Shell"]),
        ("Avalonia", ["Nx.UI.Components", "Nx.Shell", "Nx.Desktop", "Nx.Android", "Nx.iOS"]),
    ];

    private static readonly string[] s_bannedPackages =
    [
        "Microsoft.EntityFrameworkCore",
        "Newtonsoft.Json",
        "FluentAssertions",
        "Dapper",
    ];

    [Fact]
    public void AllProductionProjects_AreDiscoveredAndNonMobileNet10ProjectsAreReferenced()
    {
        Assert.NotEmpty(RepositoryLayout.Projects);

        foreach (string layer in RepositoryLayout.Layers)
        {
            Assert.Contains(RepositoryLayout.Projects, p => p.Layer == layer);
        }

        string testProjectPath = Path.Combine(
            RepositoryLayout.Root,
            "tests",
            "architecture",
            "Nx.Architecture.Tests",
            "Nx.Architecture.Tests.csproj");
        string content = File.ReadAllText(testProjectPath).Replace('\\', '/');

        List<string> missing = [];
        foreach (ProductionProject project in RepositoryLayout.Projects)
        {
            if (RepositoryLayout.NonReferencedProjects.Contains(project.ProjectName))
            {
                continue;
            }

            string rel = "../../../" + RepositoryLayout.Relative(project.ProjectPath);
            if (!content.Contains(rel, StringComparison.Ordinal))
            {
                missing.Add(RepositoryLayout.Relative(project.ProjectPath));
            }
        }

        Assert.True(missing.Count == 0, $"Missing project references in Nx.Architecture.Tests.csproj: {string.Join(", ", missing)}");
    }

    [Fact]
    public void CrossLayerReferences_RespectBoundaries()
    {
        List<string> violations = [];

        foreach (ProductionProject project in RepositoryLayout.Projects)
        {
            string[] allowed = s_allowedLayerReferences[project.Layer];
            foreach (string reference in project.ProjectReferences)
            {
                string? targetLayer = RepositoryLayout.LayerOf(reference);
                if (targetLayer is null || !allowed.Contains(targetLayer, StringComparer.Ordinal))
                {
                    violations.Add($"{RepositoryLayout.Relative(project.ProjectPath)} ({project.Layer}) -> {RepositoryLayout.Relative(reference)} ({targetLayer ?? "outside"})");
                }
            }
        }

        Dictionary<string, string> layerByAssembly = RepositoryLayout.Projects
            .ToDictionary(static p => p.AssemblyName, static p => p.Layer, StringComparer.Ordinal);

        foreach ((ProductionProject project, Assembly assembly) in RepositoryLayout.Assemblies)
        {
            string[] allowed = s_allowedLayerReferences[project.Layer];
            foreach (AssemblyName reference in assembly.GetReferencedAssemblies())
            {
                if (reference.Name is { } name
                    && layerByAssembly.TryGetValue(name, out string? targetLayer)
                    && !allowed.Contains(targetLayer, StringComparer.Ordinal))
                {
                    violations.Add($"[Assembly] {project.AssemblyName} ({project.Layer}) -> {name} ({targetLayer})");
                }
            }
        }

        Assert.True(violations.Count == 0, $"Layer boundary violations:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void ServerProjects_RespectCleanArchitectureDag()
    {
        Dictionary<string, string> assemblyByPath = RepositoryLayout.Projects
            .ToDictionary(static p => Path.GetFullPath(p.ProjectPath), static p => p.AssemblyName, StringComparer.OrdinalIgnoreCase);

        List<string> violations = [];

        foreach (ProductionProject project in RepositoryLayout.Projects.Where(static p => p.Layer == "server"))
        {
            if (!s_allowedServerReferences.TryGetValue(project.AssemblyName, out string[]? allowed))
            {
                violations.Add($"Unregistered server project: {project.AssemblyName}");
                continue;
            }

            foreach (string reference in project.ProjectReferences)
            {
                if (RepositoryLayout.LayerOf(reference) != "server")
                {
                    continue;
                }

                string targetName = assemblyByPath[Path.GetFullPath(reference)];
                if (!allowed.Contains(targetName, StringComparer.Ordinal))
                {
                    violations.Add($"{project.AssemblyName} -> {targetName}");
                }
            }
        }

        Assert.True(violations.Count == 0, $"Server DAG violations:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void SatelliteProjects_StayIsolatedFromHostHandlersAndEachOther()
    {
        Dictionary<string, string> assemblyByPath = RepositoryLayout.Projects
            .ToDictionary(static p => Path.GetFullPath(p.ProjectPath), static p => p.AssemblyName, StringComparer.OrdinalIgnoreCase);

        List<string> violations = [];

        foreach (ProductionProject project in RepositoryLayout.Projects.Where(static p => p.Layer == "satellites"))
        {
            if (!s_allowedSatelliteReferences.TryGetValue(project.AssemblyName, out string[]? allowed))
            {
                violations.Add($"Unregistered satellite project: {project.AssemblyName}");
                continue;
            }

            foreach (string reference in project.ProjectReferences)
            {
                string? targetLayer = RepositoryLayout.LayerOf(reference);
                if (targetLayer == "contracts")
                {
                    continue;
                }

                string targetName = assemblyByPath[Path.GetFullPath(reference)];
                if (!allowed.Contains(targetName, StringComparer.Ordinal))
                {
                    violations.Add($"{project.AssemblyName} -> {targetName}");
                }
            }
        }

        Assert.True(violations.Count == 0, $"Satellite isolation violations:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void SatelliteHttpLibrary_ReferencesNoProjectsOrPackages()
    {
        ProductionProject project = Assert.Single(RepositoryLayout.Projects, static p => p.AssemblyName == "Nx.Satellites.Http");

        Assert.Empty(project.ProjectReferences);
        Assert.Empty(project.PackageReferences);
    }

    [Fact]
    public void SatelliteRuntimeLibrary_ReferencesOnlyDomainAbstractionsAndLoggingAbstractions()
    {
        ProductionProject project = Assert.Single(RepositoryLayout.Projects, static p => p.AssemblyName == "Nx.Satellites.Runtime");

        Assert.Equal(["Nx.Abstractions", "Nx.Domain"], project.ProjectReferences.Select(Path.GetFileNameWithoutExtension).Order(StringComparer.Ordinal));
        Assert.Equal(["Microsoft.Extensions.Logging.Abstractions"], project.PackageReferences);
    }

    [Fact]
    public void SatelliteMediaLibrary_ReferencesOnlyTheS3Package()
    {
        ProductionProject project = Assert.Single(RepositoryLayout.Projects, static p => p.AssemblyName == "Nx.Satellites.Media");

        Assert.Empty(project.ProjectReferences);
        Assert.Equal(["AWSSDK.S3"], project.PackageReferences);
    }

    [Fact]
    public void ClientProjects_RespectMvvmAndHeadDag()
    {
        Dictionary<string, string> assemblyByPath = RepositoryLayout.Projects
            .ToDictionary(static p => Path.GetFullPath(p.ProjectPath), static p => p.ProjectName, StringComparer.OrdinalIgnoreCase);

        List<string> violations = [];

        foreach (ProductionProject project in RepositoryLayout.Projects.Where(static p => p.Layer is "client" or "ui" or "app" or "wasm"))
        {
            if (!s_allowedClientReferences.TryGetValue(project.ProjectName, out string[]? allowed))
            {
                violations.Add($"Unregistered client project: {project.ProjectName}");
                continue;
            }

            foreach (string reference in project.ProjectReferences)
            {
                string? targetLayer = RepositoryLayout.LayerOf(reference);
                if (targetLayer == "contracts")
                {
                    continue;
                }

                string targetName = assemblyByPath[Path.GetFullPath(reference)];
                if (!allowed.Contains(targetName, StringComparer.Ordinal))
                {
                    violations.Add($"{project.ProjectName} -> {targetName}");
                }
            }
        }

        Assert.True(violations.Count == 0, $"Client DAG violations:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void PackageReferences_StayQuarantinedAndBanForbiddenPackages()
    {
        List<string> violations = [];

        foreach (ProductionProject project in RepositoryLayout.Projects)
        {
            foreach (string package in project.PackageReferences)
            {
                foreach (string banned in s_bannedPackages)
                {
                    if (package.StartsWith(banned, StringComparison.OrdinalIgnoreCase))
                    {
                        violations.Add($"{project.AssemblyName} references banned package {package}");
                    }
                }

                foreach ((string prefix, string[] allowedProjects) in s_quarantinedPackages)
                {
                    bool matches = package.Equals(prefix, StringComparison.OrdinalIgnoreCase)
                        || package.StartsWith(prefix + ".", StringComparison.OrdinalIgnoreCase);

                    if (matches && !allowedProjects.Contains(project.ProjectName, StringComparer.Ordinal))
                    {
                        violations.Add($"{project.ProjectName} references quarantined package {package}");
                    }
                }
            }
        }

        Assert.True(violations.Count == 0, $"Package quarantine violations:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void AllCSharpSourceFiles_StartWithRequiredApacheLicenseHeader()
    {
        const string line1 = "// Copyright (c) 2026 PPN Systems. All rights reserved.";
        const string line2 = "// Licensed under the Apache License, Version 2.0.";

        string[] roots = ["contracts", "server", "satellites", "client", "ui", "app", "wasm", "tests"];
        List<string> violations = [];

        foreach (string root in roots)
        {
            string dir = Path.Combine(RepositoryLayout.Root, root);
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)
                .OrderBy(static p => p, StringComparer.Ordinal))
            {
                string normalizedPath = file.Replace('\\', '/');
                if (normalizedPath.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || normalizedPath.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                using StreamReader reader = new(file);
                string? first = reader.ReadLine();
                string? second = reader.ReadLine();
                if (!string.Equals(first, line1, StringComparison.Ordinal)
                    || !string.Equals(second, line2, StringComparison.Ordinal))
                {
                    violations.Add(RepositoryLayout.Relative(file));
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            $"Missing required 2-line PPN Systems Apache-2.0 header in:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void ShowcaseNamespace_IsNamedOnlyByDesktopEntryPoint()
    {
        string[] roots = ["client", "ui", "app"];
        List<string> offenders = [];

        foreach (string root in roots)
        {
            string dir = Path.Combine(RepositoryLayout.Root, root);
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                string normalizedPath = file.Replace('\\', '/');
                if (normalizedPath.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || normalizedPath.Contains("/obj/", StringComparison.OrdinalIgnoreCase)
                    || normalizedPath.Contains("/ui/Nx.UI.Showcase/", StringComparison.Ordinal))
                {
                    continue;
                }

                if (File.ReadAllText(file).Contains("Nx.UI.Showcase", StringComparison.Ordinal))
                {
                    offenders.Add(RepositoryLayout.Relative(file));
                }
            }
        }

        offenders.Sort(StringComparer.Ordinal);
        Assert.Equal(["app/Nx.Desktop/Program.cs"], offenders);
    }

    [Fact]
    public void StorageImplementations_AreNotNamedByCoreViewModelsOrComponents()
    {
        string[] roots = ["ui/Nx.UI.Core", "ui/Nx.UI.ViewModels", "ui/Nx.UI.Components"];
        string[] forbidden = ["Nx.UI.Storage", "Microsoft.Data.Sqlite", "SQLitePCL"];
        List<string> violations = [];

        foreach (string root in roots)
        {
            string dir = Path.Combine(RepositoryLayout.Root, root);
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories))
            {
                if (!file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                    && !file.EndsWith(".axaml", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string normalizedPath = file.Replace('\\', '/');
                if (normalizedPath.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || normalizedPath.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string text = File.ReadAllText(file);
                if (forbidden.Any(token => text.Contains(token, StringComparison.Ordinal)))
                {
                    violations.Add(RepositoryLayout.Relative(file));
                }
            }
        }

        Assert.True(violations.Count == 0, $"Storage implementations referenced from Core/ViewModels/Components:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void NoSourceOrSchemaFiles_ContainLegacyCustomerIdentifier()
    {
        string token = string.Concat("e", "y", "c");
        Regex pattern = new(
            $@"(?<![A-Za-z])(?:{token.ToUpperInvariant()}|{char.ToUpperInvariant(token[0])}{token[1..]}(?=[A-Z0-9_]|$)|{token}(?=[A-Z0-9_\-]|$))",
            RegexOptions.CultureInvariant);

        string[] roots = ["contracts", "server", "satellites", "client", "ui", "app", "wasm", "tests"];
        List<string> violations = [];

        foreach (string root in roots)
        {
            string dir = Path.Combine(RepositoryLayout.Root, root);
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories)
                .Where(static f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                    || f.EndsWith(".sql", StringComparison.OrdinalIgnoreCase))
                .OrderBy(static p => p, StringComparer.Ordinal))
            {
                string normalizedPath = file.Replace('\\', '/');
                if (normalizedPath.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || normalizedPath.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string content = File.ReadAllText(file);
                if (pattern.IsMatch(content))
                {
                    violations.Add(RepositoryLayout.Relative(file));
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            $"Found customer-specific identifier in:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void AllServerInterfaces_LiveStrictlyInNxAbstractions()
    {
        HashSet<string> otherServerAssemblies = new(StringComparer.Ordinal)
        {
            "Nx.Domain",
            "Nx.Application",
            "Nx.Infrastructure",
            "Nx.Handlers",
            "Nx.Host",
        };

        List<string> violations = [];
        foreach ((ProductionProject project, Assembly assembly) in RepositoryLayout.Assemblies)
        {
            if (!otherServerAssemblies.Contains(project.AssemblyName))
            {
                continue;
            }

            foreach (Type type in assembly.GetTypes())
            {
                if (IsUserDeclaredType(type) && type.IsInterface)
                {
                    violations.Add($"{project.AssemblyName}: {type.FullName}");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            $"Server interfaces must live in Nx.Abstractions:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void NxAbstractions_ContainsZeroConcreteServiceClasses()
    {
        (ProductionProject _, Assembly abstractionsAssembly) = RepositoryLayout.Assemblies
            .Single(static pair => pair.Project.AssemblyName == "Nx.Abstractions");

        List<string> violations = [];
        foreach (Type type in abstractionsAssembly.GetTypes())
        {
            if (!IsUserDeclaredType(type))
            {
                continue;
            }

            if (type.IsInterface || type.IsEnum || type.IsValueType)
            {
                continue;
            }

            if (type.GetMethod("<Clone>$") is null)
            {
                violations.Add(type.FullName ?? type.Name);
            }
        }

        Assert.True(
            violations.Count == 0,
            $"Nx.Abstractions must contain only interfaces, enums, value objects, and data records:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void AllClientInterfaces_LiveStrictlyInAbstractionsNamespaces()
    {
        List<string> violations = [];

        foreach ((ProductionProject project, Assembly assembly) in RepositoryLayout.Assemblies)
        {
            if (project.Layer is not ("client" or "ui" or "app" or "wasm"))
            {
                continue;
            }

            foreach (Type type in assembly.GetTypes())
            {
                if (!IsUserDeclaredType(type) || !type.IsInterface)
                {
                    continue;
                }

                if (type.Namespace is null || !type.Namespace.EndsWith(".Abstractions", StringComparison.Ordinal))
                {
                    violations.Add($"{project.AssemblyName}: {type.FullName}");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            $"Client interfaces must live in *.Abstractions namespaces:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void NoDeclaredTypes_UseForbiddenPrefixesOrLowercaseUiAcronym()
    {
        List<string> violations = [];

        foreach ((ProductionProject project, Assembly assembly) in RepositoryLayout.Assemblies)
        {
            foreach (Type type in assembly.GetTypes())
            {
                if (!IsUserDeclaredType(type))
                {
                    continue;
                }

                if (type.Name.StartsWith("Nx", StringComparison.Ordinal)
                    || type.Name.Contains("Nalix", StringComparison.OrdinalIgnoreCase)
                    || type.Name.Contains("Avalonia", StringComparison.OrdinalIgnoreCase)
                    || s_lowercaseUiRegex.IsMatch(type.Name))
                {
                    violations.Add($"{project.AssemblyName}: {type.FullName}");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            $"Type names must not use 'Nx'/'Nalix'/'Avalonia' prefixes or lowercase 'Ui' acronym:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void NoServerSourceFiles_UseSystemSecurityCryptography()
    {
        string serverRoot = Path.Combine(RepositoryLayout.Root, "server");
        List<string> violations = [];

        foreach (string file in Directory.EnumerateFiles(serverRoot, "*.cs", SearchOption.AllDirectories))
        {
            string normalized = file.Replace('\\', '/');
            if (normalized.Contains("/obj/", StringComparison.Ordinal)
                || normalized.Contains("/bin/", StringComparison.Ordinal))
            {
                continue;
            }

            string content = File.ReadAllText(file);
            if (content.Contains("System.Security.Cryptography", StringComparison.Ordinal))
            {
                violations.Add(Path.GetRelativePath(RepositoryLayout.Root, file));
            }
        }

        Assert.True(
            violations.Count == 0,
            $"server/ projects must use Nalix cryptography instead of System.Security.Cryptography:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void SessionsProject_StaysFreeOfTransportAndUi()
    {
        ProductionProject sessions = RepositoryLayout.Projects.Single(static p => p.ProjectName == "Nx.Client.Sessions");
        XDocument doc = XDocument.Load(sessions.ProjectPath);

        Assert.Empty(doc.Descendants("PackageReference"));

        string[] references = [.. doc.Descendants("ProjectReference")
            .Select(static r => Path.GetFileNameWithoutExtension(r.Attribute("Include")!.Value.Replace('\\', '/')))
            .Order(StringComparer.Ordinal)];
        Assert.Equal(["Nx.Contracts.Common", "Nx.Contracts.Identity"], references);

        string root = Path.GetDirectoryName(sessions.ProjectPath)!;
        string[] banned = ["Nalix", "Avalonia", "Microsoft.JSInterop", "ILogger"];
        List<string> violations = [];
        foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            string normalized = file.Replace('\\', '/');
            if (normalized.Contains("/obj/", StringComparison.Ordinal) || normalized.Contains("/bin/", StringComparison.Ordinal))
            {
                continue;
            }

            string content = File.ReadAllText(file);
            foreach (string word in banned)
            {
                if (content.Contains(word, StringComparison.Ordinal))
                {
                    violations.Add($"{Path.GetRelativePath(RepositoryLayout.Root, file)}: {word}");
                }
            }
        }

        Assert.True(violations.Count == 0, $"Nx.Client.Sessions must stay free of transport and UI:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void DesktopHead_OutputsNxExecutableWithEmbeddedApplicationIcon()
    {
        ProductionProject desktop = RepositoryLayout.Projects.Single(static p => p.ProjectName == "Nx.Desktop");
        Assert.Equal("Nx", desktop.AssemblyName);

        XDocument doc = XDocument.Load(desktop.ProjectPath);
        string? iconRel = doc.Descendants("ApplicationIcon").FirstOrDefault()?.Value.Trim();
        Assert.False(string.IsNullOrWhiteSpace(iconRel));

        string iconFullPath = Path.GetFullPath(Path.Combine(
            Path.GetDirectoryName(desktop.ProjectPath)!,
            iconRel!.Replace('\\', Path.DirectorySeparatorChar)));
        Assert.True(File.Exists(iconFullPath), $"ApplicationIcon does not exist at '{iconFullPath}'.");
        Assert.Equal(".ico", Path.GetExtension(iconFullPath), ignoreCase: true);
    }

    [Fact]
    public void AllLoggerMessageDeclarations_LiveStrictlyInCentralizedInternalLoggingFiles()
    {
        string[] roots = ["contracts", "server", "satellites", "client", "ui", "app", "wasm"];
        List<string> locationViolations = [];
        List<string> eventIdViolations = [];
        Dictionary<int, string> seenEventIds = [];

        foreach (string root in roots)
        {
            string dir = Path.Combine(RepositoryLayout.Root, root);
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (string file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)
                .OrderBy(static p => p, StringComparer.Ordinal))
            {
                string normalizedPath = file.Replace('\\', '/');
                if (normalizedPath.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || normalizedPath.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string content = File.ReadAllText(file);
                if (!content.Contains("[LoggerMessage", StringComparison.Ordinal))
                {
                    continue;
                }

                string relative = RepositoryLayout.Relative(file).Replace('\\', '/');
                // The shared connector runtime library keeps its messages in Internal/RuntimeLog.cs so they stay distinct from each connector's own Logging.
                bool isRuntimeLog = normalizedPath.EndsWith("/Nx.Satellites.Runtime/Internal/RuntimeLog.cs", StringComparison.Ordinal);
                if (!isRuntimeLog && !normalizedPath.EndsWith("/Internal/Logging.cs", StringComparison.Ordinal))
                {
                    locationViolations.Add(relative);
                    continue;
                }

                string expectedClass = isRuntimeLog ? "internal static partial class RuntimeLog" : "internal static partial class Logging";
                if (!content.Contains(expectedClass, StringComparison.Ordinal))
                {
                    locationViolations.Add($"{relative} (must declare {expectedClass})");
                }

                MatchCollection attributeMatches = LoggerMessageAttributeRegex().Matches(content);
                MatchCollection eventIdMatches = LoggerEventIdRegex().Matches(content);
                if (attributeMatches.Count != eventIdMatches.Count)
                {
                    eventIdViolations.Add($"{relative}: every [LoggerMessage] must specify an explicit EventId.");
                }

                foreach (Match match in eventIdMatches)
                {
                    int eventId = int.Parse(match.Groups["id"].Value, System.Globalization.CultureInfo.InvariantCulture);
                    if (!seenEventIds.TryAdd(eventId, relative))
                    {
                        eventIdViolations.Add(
                            $"Duplicate LoggerMessage EventId={eventId} in {relative} (already used in {seenEventIds[eventId]}).");
                    }
                }
            }
        }

        Assert.True(
            locationViolations.Count == 0,
            $"[LoggerMessage] declarations must live strictly in <Project>/Internal/Logging.cs:{Environment.NewLine}{string.Join(Environment.NewLine, locationViolations)}");
        Assert.True(
            eventIdViolations.Count == 0,
            $"LoggerMessage EventId violations:{Environment.NewLine}{string.Join(Environment.NewLine, eventIdViolations)}");
    }

    [Fact]
    public void Satellites_UseOnlySourceGeneratedLogging_NoDirectLogCallsOrCa1873Pragma()
    {
        string dir = Path.Combine(RepositoryLayout.Root, "satellites");
        List<string> violations = [];
        if (Directory.Exists(dir))
        {
            foreach (string file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories)
                .OrderBy(static p => p, StringComparer.Ordinal))
            {
                string normalizedPath = file.Replace('\\', '/');
                if (normalizedPath.Contains("/bin/", StringComparison.OrdinalIgnoreCase)
                    || normalizedPath.Contains("/obj/", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string content = File.ReadAllText(file);
                string relative = RepositoryLayout.Relative(file).Replace('\\', '/');
                if (DirectLogCallRegex().IsMatch(content))
                {
                    violations.Add($"{relative} (direct ILogger.Log<Level> call; use a [LoggerMessage] method in Internal/Logging.cs)");
                }

                if (content.Contains("CA1873", StringComparison.Ordinal))
                {
                    violations.Add($"{relative} (CA1873 suppression)");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            $"Satellites must log only through source-generated [LoggerMessage] methods:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    private static bool IsUserDeclaredType(Type type)
        => !type.IsNested
           && !type.Name.StartsWith('<')
           && (type.Namespace is null
               || (!type.Namespace.Contains(".AutoGenerated.", StringComparison.Ordinal)
                   && !type.Namespace.StartsWith("CompiledAvaloniaXaml", StringComparison.Ordinal)));

    [GeneratedRegex("(^|[A-Za-z])Ui([A-Z]|$)", RegexOptions.CultureInvariant)]
    private static partial Regex MyRegex();

    [GeneratedRegex(@"\[LoggerMessage\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex LoggerMessageAttributeRegex();

    [GeneratedRegex(@"\bEventId\s*=\s*(?<id>\d+)\b", RegexOptions.CultureInvariant)]
    private static partial Regex LoggerEventIdRegex();

    [GeneratedRegex(@"\.Log(Trace|Debug|Information|Warning|Error|Critical)\s*\(", RegexOptions.CultureInvariant)]
    private static partial Regex DirectLogCallRegex();
}
