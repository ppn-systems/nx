// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Enforces the Identity / Push bounded-context split inside the server projects: one persistence class per
/// identity port, narrow segregated ports, and a one-way dependency from Identity to Push through a single port.
/// </summary>
public sealed class IdentityAndPushBoundaryTests
{
    private const string IdentityPersistenceNamespace = "Nx.Infrastructure.Persistence.Identity";
    private const string IdentityPortNamespace = "Nx.Abstractions.Persistence.Identity";

    // Built by concatenation so repository-wide greps for the removed type names stay empty.
    private const string RemovedStoreName = "PostgresIdentity" + "Store";
    private const string RemovedPortName = "IIdentity" + "Store";

    [Fact]
    public void IdentityPersistenceClasses_ImplementAtMostOnePersistencePort()
    {
        Assembly abstractions = ServerAssembly("Nx.Abstractions");
        Assembly infrastructure = ServerAssembly("Nx.Infrastructure");

        Dictionary<string, int> portCounts = infrastructure.GetTypes()
            .Where(static t => t.IsClass && !t.IsNested && string.Equals(t.Namespace, IdentityPersistenceNamespace, StringComparison.Ordinal))
            .ToDictionary(
                static t => t.Name,
                t => t.GetInterfaces().Count(i => i.Assembly == abstractions),
                StringComparer.Ordinal);

        List<string> tooMany = [.. portCounts.Where(static kv => kv.Value > 1).Select(static kv => kv.Key)];
        Assert.True(
            tooMany.Count == 0,
            $"Identity persistence classes must implement at most one Nx.Abstractions port:{Environment.NewLine}{string.Join(Environment.NewLine, tooMany)}");

        string[] singlePort = [.. portCounts.Where(static kv => kv.Value == 1).Select(static kv => kv.Key).Order(StringComparer.Ordinal)];
        Assert.Equal(
            [
                "PostgresDeviceSessionStore",
                "PostgresIdentityAuditReader",
                "PostgresIdentityAuditWriter",
                "PostgresMemberAdministrationStore",
                "PostgresMemberCredentialStore",
                "PostgresMemberDirectory",
                "PostgresMemberRoleBatchStore",
                "PostgresOrganizationRoleStore",
                "PostgresOrganizationStore",
                "PostgresPrivacyNoticeStore",
            ],
            singlePort);

        List<string> removed = [];
        foreach ((ProductionProject project, Assembly assembly) in RepositoryLayout.Assemblies.Where(static a => a.Project.Layer == "server"))
        {
            removed.AddRange(assembly.GetTypes()
                .Where(static t => t.Name is RemovedStoreName or RemovedPortName)
                .Select(t => $"{project.AssemblyName}: {t.FullName}"));
        }

        Assert.True(removed.Count == 0, $"Composite identity store types must not exist:{Environment.NewLine}{string.Join(Environment.NewLine, removed)}");
    }

    [Fact]
    public void IdentityPersistencePorts_AreSegregatedAndNarrow()
    {
        Assembly abstractions = ServerAssembly("Nx.Abstractions");

        Type[] ports = [.. abstractions.GetTypes()
            .Where(static t => t.IsInterface && string.Equals(t.Namespace, IdentityPortNamespace, StringComparison.Ordinal))
            .OrderBy(static t => t.Name, StringComparer.Ordinal)];

        Assert.Equal(
            [
                "IDeviceSessionStore",
                "IIdentityAuditReader",
                "IIdentityAuditWriter",
                "IMemberAdministrationStore",
                "IMemberCredentialStore",
                "IMemberRoleBatchStore",
                "IOrganizationRoleStore",
                "IOrganizationStore",
                "IPrivacyNoticeStore",
            ],
            ports.Select(static t => t.Name));

        foreach (Type port in ports)
        {
            Assert.DoesNotContain(port.GetInterfaces(), i => i.Assembly == abstractions);
            int methodCount = port.GetMethods().Length;
            Assert.True(methodCount <= 9, $"{port.Name} declares {methodCount} methods; the limit is 9.");
        }
    }

    [Fact]
    public void PushContext_DoesNotDependOnIdentityInternals()
    {
        List<string> files = SourceFiles(
            "server/Nx.Domain/Push",
            "server/Nx.Abstractions/Push",
            "server/Nx.Abstractions/Persistence/Push",
            "server/Nx.Application/Push",
            "server/Nx.Infrastructure/Persistence/Push",
            "server/Nx.Handlers/Push");

        Assert.NotEmpty(files);
        Assert.Contains(files, f => f.Replace('\\', '/').EndsWith("server/Nx.Domain/Push/PushDeliveryPolicy.cs", StringComparison.Ordinal));

        string[] forbidden =
        [
            "Nx.Abstractions.Identity",
            "Nx.Abstractions.Persistence.Identity",
            "Nx.Application.Identity",
            "Nx.Infrastructure.Persistence.Identity",
            "Nx.Handlers.Identity",
        ];

        List<string> offenders = [.. files.Where(f => ContainsAny(f, forbidden))];
        Assert.True(
            offenders.Count == 0,
            $"Push files must not reference Identity internals:{Environment.NewLine}{string.Join(Environment.NewLine, offenders)}");

        Assert.Equal(
            ["server/Nx.Handlers/Push/PushDeviceHandlers.cs"],
            files.Where(static f => ContainsAny(f, ["Nx.Domain.Identity"])).Select(RepositoryLayout.Relative).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void IdentityContext_ReachesPushOnlyThroughDeviceRegistryPort()
    {
        List<string> files = SourceFiles(
            "server/Nx.Abstractions/Identity",
            "server/Nx.Abstractions/Persistence/Identity",
            "server/Nx.Application/Identity",
            "server/Nx.Infrastructure/Persistence/Identity",
            "server/Nx.Handlers/Identity");

        string[] forbidden =
        [
            "Nx.Abstractions.Push",
            "Nx.Application.Push",
            "Nx.Handlers.Push",
            "Nx.Infrastructure.Persistence.Push",
            "IPushDeliveryStore",
        ];

        List<string> offenders = [.. files.Where(f => ContainsAny(f, forbidden)).Select(RepositoryLayout.Relative)];
        Assert.True(
            offenders.Count == 0,
            $"Identity files must not reference Push beyond the device registry port:{Environment.NewLine}{string.Join(Environment.NewLine, offenders)}");

        Assert.Equal(
            [
                "server/Nx.Application/Identity/IdentitySessionService.cs",
                "server/Nx.Application/Identity/MemberAccountService.cs",
                "server/Nx.Application/Identity/MemberAdminService.cs",
                "server/Nx.Application/Identity/SessionRevoker.cs",
            ],
            files.Where(static f => ContainsAny(f, ["Nx.Abstractions.Persistence.Push"])).Select(RepositoryLayout.Relative).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void SharedPersistenceRoot_DoesNotNameIdentityOrPushPersistence()
    {
        List<string> offenders = [];
        foreach (string dir in new[] { "server/Nx.Infrastructure/Persistence", "server/Nx.Abstractions/Persistence" })
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, dir), "*.cs", SearchOption.TopDirectoryOnly))
            {
                if (ContainsAny(file, ["Persistence.Identity", "Persistence.Push"]))
                {
                    offenders.Add(RepositoryLayout.Relative(file));
                }
            }
        }

        Assert.True(
            offenders.Count == 0,
            $"Shared persistence root files must not name Identity or Push persistence:{Environment.NewLine}{string.Join(Environment.NewLine, offenders)}");

        string session = File.ReadAllText(Path.Combine(RepositoryLayout.Root, "server/Nx.Infrastructure/Persistence/OrganizationDbSession.cs"));
        Assert.Contains("TenancySql.SetTenantOrganizationContext", session, StringComparison.Ordinal);
        Assert.DoesNotContain("IdentitySql", session, StringComparison.Ordinal);
    }

    private static Assembly ServerAssembly(string assemblyName)
        => RepositoryLayout.Assemblies.Single(a => string.Equals(a.Project.AssemblyName, assemblyName, StringComparison.Ordinal)).Assembly;

    private static bool ContainsAny(string file, string[] needles)
    {
        string content = File.ReadAllText(file);
        return needles.Any(n => content.Contains(n, StringComparison.Ordinal));
    }

    private static List<string> SourceFiles(params string[] relativeDirectories)
    {
        List<string> files = [];
        foreach (string dir in relativeDirectories)
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, dir), "*.cs", SearchOption.AllDirectories))
            {
                string normalized = file.Replace('\\', '/');
                if (normalized.Contains("/obj/", StringComparison.Ordinal) || normalized.Contains("/bin/", StringComparison.Ordinal))
                {
                    continue;
                }

                files.Add(file);
            }
        }

        return files;
    }
}
