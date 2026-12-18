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
/// Enforces the segregated chat persistence layout: one port per PostgreSQL store, small ports, and folder-matching namespaces.
/// </summary>
public sealed class ChatPersistenceStructureTests
{
    private const string AbstractionsChatNamespace = "Nx.Abstractions.Persistence.Chat";
    private const string InfrastructureChatNamespace = "Nx.Infrastructure.Persistence.Chat";
    private const string RemovedStoreName = "Postgres" + "Chat" + "Store";
    private const string RemovedPortName = "I" + "Chat" + "Store";

    [Fact]
    public void ChatPersistenceStores_ImplementExactlyOnePersistencePort()
    {
        Assembly infrastructure = AssemblyNamed("Nx.Infrastructure");
        Assembly abstractions = AssemblyNamed("Nx.Abstractions");

        List<string> violations = [];
        int checkedCount = 0;
        foreach (Type type in infrastructure.GetTypes())
        {
            if (!IsCounted(type)
                || type.IsInterface
                || (type.IsAbstract && type.IsSealed)
                || !string.Equals(type.Namespace, InfrastructureChatNamespace, StringComparison.Ordinal)
                || !type.Name.StartsWith("Postgres", StringComparison.Ordinal))
            {
                continue;
            }

            checkedCount++;
            List<string> ports = [.. type.GetInterfaces()
                .Where(static i => i.Namespace is not null && i.Namespace.StartsWith("Nx.Abstractions.Persistence", StringComparison.Ordinal))
                .Select(static i => i.Name)];
            if (ports.Count != 1)
            {
                violations.Add($"{type.FullName} implements {ports.Count} persistence ports ({string.Join(", ", ports)}).");
            }
        }

        Assert.True(checkedCount >= 12, $"Expected at least 12 chat stores, found {checkedCount}.");
        Assert.DoesNotContain(infrastructure.GetTypes(), static t => t.Name == RemovedStoreName);
        Assert.DoesNotContain(abstractions.GetTypes(), static t => t.Name == RemovedPortName);
        Assert.True(
            violations.Count == 0,
            $"Each chat store must implement exactly one persistence port:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void ChatPersistencePorts_StaySegregated()
    {
        Assembly abstractions = AssemblyNamed("Nx.Abstractions");

        List<string> violations = [];
        int checkedCount = 0;
        foreach (Type type in abstractions.GetTypes())
        {
            if (!IsCounted(type)
                || !type.IsInterface
                || !string.Equals(type.Namespace, AbstractionsChatNamespace, StringComparison.Ordinal))
            {
                continue;
            }

            checkedCount++;
            int methods = type.GetMethods().Length;
            if (methods > 9)
            {
                violations.Add($"{type.FullName} declares {methods} methods (max 9).");
            }

            if (type.GetInterfaces().Length != 0)
            {
                violations.Add($"{type.FullName} extends other interfaces; chat ports must not be composites.");
            }
        }

        Assert.True(checkedCount >= 11, $"Expected at least 11 chat ports, found {checkedCount}.");
        Assert.True(
            violations.Count == 0,
            $"Chat persistence ports must stay small and non-composite:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void ServerAbstractionsAndInfrastructure_NamespacesMatchFolders()
    {
        string serverRoot = Path.Combine(RepositoryLayout.Root, "server");
        List<string> violations = [];
        int scanned = 0;
        bool sawAbstractionsChat = false;
        bool sawInfrastructureChat = false;

        foreach (string project in new[] { "Nx.Abstractions", "Nx.Infrastructure" })
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(serverRoot, project), "*.cs", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(serverRoot, file).Replace('\\', '/');
                if (relative.Contains("/bin/", StringComparison.Ordinal) || relative.Contains("/obj/", StringComparison.Ordinal))
                {
                    continue;
                }

                scanned++;
                sawAbstractionsChat |= relative.StartsWith("Nx.Abstractions/Persistence/Chat/", StringComparison.Ordinal);
                sawInfrastructureChat |= relative.StartsWith("Nx.Infrastructure/Persistence/Chat/", StringComparison.Ordinal);

                string? declared = File.ReadLines(file).FirstOrDefault(static l => l.StartsWith("namespace ", StringComparison.Ordinal));
                string folder = Path.GetDirectoryName(relative)!.Replace('\\', '/').Replace('/', '.');
                string expected = $"namespace {folder};";
                if (!string.Equals(declared, expected, StringComparison.Ordinal))
                {
                    violations.Add($"{relative}: expected '{expected}' but found '{declared}'.");
                }
            }
        }

        Assert.True(scanned >= 100, $"Expected to scan at least 100 files, scanned {scanned}.");
        Assert.True(sawAbstractionsChat, "No file scanned under server/Nx.Abstractions/Persistence/Chat/.");
        Assert.True(sawInfrastructureChat, "No file scanned under server/Nx.Infrastructure/Persistence/Chat/.");
        Assert.True(
            violations.Count == 0,
            $"Namespaces must equal folder paths:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    private static Assembly AssemblyNamed(string name)
        => RepositoryLayout.Assemblies.Single(pair => pair.Project.AssemblyName == name).Assembly;

    private static bool IsCounted(Type type)
        => !type.IsNested && !type.Name.StartsWith('<');
}
