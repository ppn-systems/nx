// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Serialization;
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
        ["socket"] = ["contracts", "socket"],
        ["ui"] = ["contracts", "socket", "ui"],
        ["app"] = ["contracts", "socket", "ui", "app"],
        ["installer"] = ["contracts", "ui", "installer"],
        ["wasm"] = ["contracts", "socket", "wasm"],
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
        ["Nx.FCM"] = ["Nx.Domain", "Nx.Abstractions", "Nx.Infrastructure", "Nx.Satellites.Runtime"],
        ["Nx.Satellites.Http"] = [],
        ["Nx.Satellites.Media"] = ["Nx.Abstractions", "Nx.Satellites.Http"],
        ["Nx.Satellites.Runtime"] = ["Nx.Domain", "Nx.Abstractions"],
    };

    private static readonly Dictionary<string, string[]> s_allowedClientReferences = new(StringComparer.Ordinal)
    {
        ["Nx.Socket"] = [],
        ["Nx.Socket.Sessions"] = [],
        ["Nx.Releases"] = [],
        ["Nx.UI.Core"] = ["Nx.Releases"],
        ["Nx.UI.Storage"] = ["Nx.UI.Core"],
        ["Nx.UI.ViewModels"] = ["Nx.UI.Core"],
        ["Nx.UI.Components"] = ["Nx.UI.Core", "Nx.UI.ViewModels"],
        ["Nx.Shell"] = ["Nx.Socket", "Nx.Socket.Sessions", "Nx.UI.Core", "Nx.UI.Storage", "Nx.UI.ViewModels", "Nx.UI.Components"],
        ["Nx.Desktop"] = ["Nx.Shell"],
        ["Nx.Install"] = ["Nx.Releases"],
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
        ("Nalix.Database", ["Nx.UI.Storage"]),
        ("System.Security.Cryptography.ProtectedData", ["Nx.Shell"]),
        ("Avalonia", ["Nx.UI.Components", "Nx.Shell", "Nx.Desktop", "Nx.Android", "Nx.iOS"]),
    ];

    private static readonly string[] s_bannedPackages =
    [
        "Microsoft.EntityFrameworkCore",
        "Newtonsoft.Json",
        "FluentAssertions",
        "Dapper",
        // The local store is Nalix.Database; no project goes back to SQLite.
        "Microsoft.Data.Sqlite",
        "SQLitePCLRaw",
        "SQLite3MC",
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
        List<string> violations = DagViolations(
            "server", static p => p.Layer == "server", s_allowedServerReferences, static p => p.AssemblyName, static layer => layer == "server");

        Assert.True(violations.Count == 0, $"Server DAG violations:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void SatelliteProjects_StayIsolatedFromHostHandlersAndEachOther()
    {
        List<string> violations = DagViolations(
            "satellite", static p => p.Layer == "satellites", s_allowedSatelliteReferences, static p => p.AssemblyName, static layer => layer != "contracts");

        Assert.True(violations.Count == 0, $"Satellite isolation violations:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Theory]
    [InlineData("Nx.Satellites.Http", "", "")]
    [InlineData("Nx.Satellites.Runtime", "Nx.Abstractions Nx.Domain", "Microsoft.Extensions.Logging.Abstractions")]
    [InlineData("Nx.Satellites.Media", "Nx.Abstractions Nx.Satellites.Http", "AWSSDK.S3 Microsoft.Extensions.Logging.Abstractions")]
    public void SatelliteLibraries_ReferenceOnlyWhatTheyAreAllowed(string library, string projects, string packages)
    {
        ArgumentNullException.ThrowIfNull(projects);
        ArgumentNullException.ThrowIfNull(packages);
        ProductionProject project = Assert.Single(RepositoryLayout.Projects, p => p.AssemblyName == library);

        Assert.Equal(projects.Split(' ', StringSplitOptions.RemoveEmptyEntries), project.ProjectReferences.Select(Path.GetFileNameWithoutExtension).Order(StringComparer.Ordinal));
        Assert.Equal(packages.Split(' ', StringSplitOptions.RemoveEmptyEntries), project.PackageReferences.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ClientProjects_RespectMvvmAndHeadDag()
    {
        List<string> violations = DagViolations(
            "client", static p => p.Layer is "socket" or "ui" or "app" or "installer" or "wasm", s_allowedClientReferences, static p => p.ProjectName, static layer => layer != "contracts");

        Assert.True(violations.Count == 0, $"Client DAG violations:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    // The references of each project of "of" into a layer that "checks" accepts, which the table does not allow.
    private static List<string> DagViolations(
        string kind,
        Func<ProductionProject, bool> of,
        Dictionary<string, string[]> allowedReferences,
        Func<ProductionProject, string> nameOf,
        Func<string?, bool> checks)
    {
        Dictionary<string, string> nameByPath = RepositoryLayout.Projects
            .ToDictionary(static p => Path.GetFullPath(p.ProjectPath), nameOf, StringComparer.OrdinalIgnoreCase);
        List<string> violations = [];

        foreach (ProductionProject project in RepositoryLayout.Projects.Where(of))
        {
            if (!allowedReferences.TryGetValue(nameOf(project), out string[]? allowed))
            {
                violations.Add($"Unregistered {kind} project: {nameOf(project)}");
                continue;
            }

            violations.AddRange(project.ProjectReferences
                .Where(reference => checks(RepositoryLayout.LayerOf(reference)))
                .Select(reference => nameByPath[Path.GetFullPath(reference)])
                .Where(target => !allowed.Contains(target, StringComparer.Ordinal))
                .Select(target => $"{nameOf(project)} -> {target}"));
        }

        return violations;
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
    public void AllCSharpSourceFiles_StartWithRequiredLicenseHeader()
    {
        const string line1 = "// Copyright (c) 2026 PPN Systems. All rights reserved.";
        const string line2 = "// Licensed under the Business Source License 1.1. See LICENSE in the repository root.";

        string[] roots = ["contracts", "server", "satellites", "socket", "ui", "app", "installer", "wasm", "tests"];
        List<string> violations = [];

        foreach (string root in roots)
        {
            string dir = Path.Combine(RepositoryLayout.Root, root);
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (string file in RepositoryLayout.SourceFiles(dir)
                .Order(StringComparer.Ordinal))
            {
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
            $"Missing required 2-line PPN Systems license header in:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void StorageImplementations_AreNotNamedByCoreViewModelsOrComponents()
    {
        string[] roots = ["ui/Nx.Releases", "ui/Nx.UI.Core", "ui/Nx.UI.ViewModels", "ui/Nx.UI.Components"];
        string[] forbidden = ["Nx.UI.Storage", "Nalix.Database"];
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

    // The session services stand below the view models: a limit of the wire comes from the contracts.
    [Fact]
    public void ShellServices_DoNotUseViewModels()
    {
        string shell = Path.Combine(RepositoryLayout.Root, "app", "Nx.Shell");
        List<string> users = [.. Directory.EnumerateFiles(shell, "*.cs", SearchOption.AllDirectories)
            .Where(static file => File.ReadAllText(file).Contains("Nx.UI.ViewModels", StringComparison.Ordinal))
            .Select(RepositoryLayout.Relative)];

        // The shell itself composes the view models, which shows the search finds a use.
        Assert.Contains("app/Nx.Shell/ShellApplication.cs", users);
        Assert.DoesNotContain(users, static file => file.StartsWith("app/Nx.Shell/Services/", StringComparison.Ordinal));
    }

    [Fact]
    public void NoSourceOrSchemaFiles_ContainLegacyCustomerIdentifier()
    {
        string token = string.Concat("e", "y", "c");
        Regex pattern = new(
            $@"(?<![A-Za-z])(?:{token.ToUpperInvariant()}|{char.ToUpperInvariant(token[0])}{token[1..]}(?=[A-Z0-9_]|$)|{token}(?=[A-Z0-9_\-]|$))",
            RegexOptions.CultureInvariant);

        string[] roots = ["contracts", "server", "satellites", "socket", "ui", "app", "installer", "wasm", "tests"];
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

            // Generated JSON of the records two processes exchange through a table: metadata, no behaviour of its own.
            if (type.IsSubclassOf(typeof(JsonSerializerContext)))
            {
                continue;
            }

            // A static class of constants only: words two processes exchange.
            if (type is { IsAbstract: true, IsSealed: true }
                && type.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                    .All(static member => member is FieldInfo { IsLiteral: true }))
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
            if (project.Layer is not ("socket" or "ui" or "app" or "installer" or "wasm"))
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

        foreach (string file in RepositoryLayout.SourceFiles(serverRoot))
        {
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
        ProductionProject sessions = RepositoryLayout.Projects.Single(static p => p.ProjectName == "Nx.Socket.Sessions");
        XDocument doc = XDocument.Load(sessions.ProjectPath);

        Assert.Empty(doc.Descendants("PackageReference"));

        string[] references = [.. doc.Descendants("ProjectReference")
            .Select(static r => Path.GetFileNameWithoutExtension(r.Attribute("Include")!.Value.Replace('\\', '/')))
            .Order(StringComparer.Ordinal)];
        Assert.Equal(["Nx.Contracts.Common", "Nx.Contracts.Identity"], references);

        string root = Path.GetDirectoryName(sessions.ProjectPath)!;
        string[] banned = ["Nalix", "Avalonia", "Microsoft.JSInterop", "ILogger"];
        List<string> violations = [];
        foreach (string file in RepositoryLayout.SourceFiles(root))
        {
            string content = File.ReadAllText(file);
            foreach (string word in banned)
            {
                if (content.Contains(word, StringComparison.Ordinal))
                {
                    violations.Add($"{Path.GetRelativePath(RepositoryLayout.Root, file)}: {word}");
                }
            }
        }

        Assert.True(violations.Count == 0, $"Nx.Socket.Sessions must stay free of transport and UI:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void AllLoggerMessageDeclarations_LiveStrictlyInCentralizedInternalLoggingFiles()
    {
        string[] roots = ["contracts", "server", "satellites", "socket", "ui", "app", "installer", "wasm"];
        List<string> locationViolations = [];
        List<string> eventIdViolations = [];
        Dictionary<int, string> seenEventIds = [];
        int definedEventIds = 0;

        void Claim(int eventId, string relative)
        {
            if (!seenEventIds.TryAdd(eventId, relative))
            {
                eventIdViolations.Add($"Duplicate log EventId={eventId} in {relative} (already used in {seenEventIds[eventId]}).");
            }
        }

        foreach (string root in roots)
        {
            string dir = Path.Combine(RepositoryLayout.Root, root);
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (string file in RepositoryLayout.SourceFiles(dir)
                .Order(StringComparer.Ordinal))
            {
                string content = File.ReadAllText(file);
                string relative = RepositoryLayout.Relative(file).Replace('\\', '/');

                // LoggerMessage.Define takes its id as new EventId(n, ...); ids of both forms share one space.
                foreach (Match match in LoggerDefineEventIdRegex().Matches(content))
                {
                    definedEventIds++;
                    Claim(int.Parse(match.Groups["id"].Value, System.Globalization.CultureInfo.InvariantCulture), relative);
                }

                if (!content.Contains("[LoggerMessage", StringComparison.Ordinal))
                {
                    continue;
                }

                // The shared connector runtime library keeps its messages in Internal/RuntimeLog.cs so they stay distinct from each connector's own Logging.
                bool isRuntimeLog = relative.EndsWith("/Nx.Satellites.Runtime/Internal/RuntimeLog.cs", StringComparison.Ordinal);
                if (!isRuntimeLog && !relative.EndsWith("/Internal/Logging.cs", StringComparison.Ordinal))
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
                    Claim(eventId, relative);
                }
            }
        }

        // The scan of the Define form must find something, or it would pass on an empty tree.
        Assert.NotEqual(0, definedEventIds);
        Assert.True(
            locationViolations.Count == 0,
            $"[LoggerMessage] declarations must live strictly in <Project>/Internal/Logging.cs:{Environment.NewLine}{string.Join(Environment.NewLine, locationViolations)}");
        Assert.True(
            eventIdViolations.Count == 0,
            $"Log EventId violations:{Environment.NewLine}{string.Join(Environment.NewLine, eventIdViolations)}");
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

    [GeneratedRegex(@"\bnew\s+EventId\s*\(\s*(?<id>\d+)\b", RegexOptions.CultureInvariant)]
    private static partial Regex LoggerDefineEventIdRegex();
}
