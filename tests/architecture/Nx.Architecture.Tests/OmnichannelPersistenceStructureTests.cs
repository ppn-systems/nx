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
/// Enforces the segregated omnichannel persistence layout: one port per PostgreSQL store, small ports, small files, and no composite store.
/// </summary>
public sealed class OmnichannelPersistenceStructureTests
{
    private const string AbstractionsOmnichannelNamespace = "Nx.Abstractions.Persistence.Omnichannel";
    private const string InfrastructureOmnichannelNamespace = "Nx.Infrastructure.Persistence.Omnichannel";
    private const string RemovedStoreName = "Postgres" + "Omnichannel" + "Store";
    private const string RemovedPortName = "I" + "Omnichannel" + "Store";

    // Known oversized pair (14 members, 740 lines): a follow-up prompt splits the routing port and store, then removes this list.
    private static readonly string[] s_splitPending = ["IRoutingStore", "PostgresRoutingStore"];

    [Fact]
    public void OmnichannelPersistenceStores_ImplementExactlyOnePersistencePort()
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
                || !string.Equals(type.Namespace, InfrastructureOmnichannelNamespace, StringComparison.Ordinal)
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

        Assert.True(checkedCount >= 13, $"Expected at least 13 omnichannel stores, found {checkedCount}.");
        Assert.DoesNotContain(infrastructure.GetTypes(), static t => t.Name == RemovedStoreName);
        Assert.DoesNotContain(abstractions.GetTypes(), static t => t.Name == RemovedPortName);
        Assert.True(
            violations.Count == 0,
            $"Each omnichannel store must implement exactly one persistence port:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void OmnichannelPersistencePorts_StaySegregated()
    {
        Assembly abstractions = AssemblyNamed("Nx.Abstractions");

        List<string> violations = [];
        int checkedCount = 0;
        foreach (Type type in abstractions.GetTypes())
        {
            if (!IsCounted(type)
                || !type.IsInterface
                || !string.Equals(type.Namespace, AbstractionsOmnichannelNamespace, StringComparison.Ordinal))
            {
                continue;
            }

            checkedCount++;
            int methods = type.GetMethods().Length;
            if (methods > 8 && !s_splitPending.Contains(type.Name))
            {
                violations.Add($"{type.FullName} declares {methods} methods (max 8).");
            }

            if (type.GetInterfaces().Length != 0)
            {
                violations.Add($"{type.FullName} extends other interfaces; omnichannel ports must not be composites.");
            }
        }

        Assert.True(checkedCount >= 13, $"Expected at least 13 omnichannel ports, found {checkedCount}.");
        Assert.True(
            violations.Count == 0,
            $"Omnichannel persistence ports must stay small and non-composite:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void OmnichannelPersistenceFiles_StaySmall()
    {
        string serverRoot = Path.Combine(RepositoryLayout.Root, "server");
        List<string> violations = [];
        int portFiles = 0;
        int storeFiles = 0;

        foreach (string file in Directory.EnumerateFiles(Path.Combine(serverRoot, "Nx.Abstractions", "Persistence", "Omnichannel"), "*.cs", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(serverRoot, file).Replace('\\', '/');
            if (IsBuildOutput(relative))
            {
                continue;
            }

            portFiles++;
            int lines = File.ReadLines(file).Count();
            if (lines > 200)
            {
                violations.Add($"{relative} has {lines} lines (max 200).");
            }
        }

        foreach (string file in Directory.EnumerateFiles(Path.Combine(serverRoot, "Nx.Infrastructure", "Persistence", "Omnichannel"), "*.cs", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(serverRoot, file).Replace('\\', '/');
            if (IsBuildOutput(relative))
            {
                continue;
            }

            storeFiles++;
            int lines = File.ReadLines(file).Count();
            if (lines > 900)
            {
                violations.Add($"{relative} has {lines} lines (max 900).");
            }

            string name = Path.GetFileName(file);
            if (name.StartsWith("Postgres", StringComparison.Ordinal) && name.EndsWith("Store.cs", StringComparison.Ordinal) && lines > 500
                && !s_splitPending.Contains(Path.GetFileNameWithoutExtension(file)))
            {
                violations.Add($"{relative} has {lines} lines (max 500 for a store).");
            }
        }

        Assert.True(portFiles >= 13, $"Expected at least 13 port files, scanned {portFiles}.");
        Assert.True(storeFiles >= 16, $"Expected at least 16 store files, scanned {storeFiles}.");
        Assert.True(
            violations.Count == 0,
            $"Omnichannel persistence files must stay small:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void RemovedOmnichannelCompositeStore_IsNotReferenced()
    {
        string self = nameof(OmnichannelPersistenceStructureTests) + ".cs";
        List<string> violations = [];
        int scanned = 0;

        foreach (string top in new[] { "server", "satellites", "tests" })
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(RepositoryLayout.Root, top), "*.cs", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(RepositoryLayout.Root, file).Replace('\\', '/');
                if (IsBuildOutput(relative) || string.Equals(Path.GetFileName(file), self, StringComparison.Ordinal))
                {
                    continue;
                }

                scanned++;
                string text = File.ReadAllText(file);
                if (ContainsWholeWord(text, RemovedPortName) || ContainsWholeWord(text, RemovedStoreName))
                {
                    violations.Add(relative);
                }
            }
        }

        Assert.True(scanned >= 200, $"Expected to scan at least 200 files, scanned {scanned}.");
        Assert.True(
            violations.Count == 0,
            $"The removed omnichannel composite store must not be referenced:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    private static Assembly AssemblyNamed(string name)
        => RepositoryLayout.Assemblies.Single(pair => pair.Project.AssemblyName == name).Assembly;

    private static bool IsCounted(Type type)
        => !type.IsNested && !type.Name.StartsWith('<');

    private static bool ContainsWholeWord(string text, string word)
    {
        int index = text.IndexOf(word, StringComparison.Ordinal);
        while (index >= 0)
        {
            int end = index + word.Length;
            bool startsWord = index == 0 || !IsIdentifierChar(text[index - 1]);
            bool endsWord = end >= text.Length || !IsIdentifierChar(text[end]);
            if (startsWord && endsWord)
            {
                return true;
            }

            index = text.IndexOf(word, end, StringComparison.Ordinal);
        }

        return false;
    }

    private static bool IsIdentifierChar(char c)
        => char.IsLetterOrDigit(c) || c == '_';

    private static bool IsBuildOutput(string relativePath)
        => relativePath.Contains("/bin/", StringComparison.Ordinal) || relativePath.Contains("/obj/", StringComparison.Ordinal);
}
