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
/// Enforces the segregated data-subject persistence layout: one small port per PostgreSQL store and bounded store and SQL files.
/// </summary>
public sealed class DataSubjectPersistenceStructureTests
{
    private const string AbstractionsNamespace = "Nx.Abstractions.Persistence.DataSubjects";
    private const string InfrastructureNamespace = "Nx.Infrastructure.Persistence.DataSubjects";
    private const string HolderName = "PostgresDataSubjectStores";
    private const string RemovedStoreName = "Postgres" + "DataSubject" + "Store";
    private const string RemovedPortName = "I" + "DataSubject" + "Store";

    [Fact]
    public void DataSubjectStores_ImplementExactlyOneDataSubjectPort()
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
                || !type.IsPublic
                || !string.Equals(type.Namespace, InfrastructureNamespace, StringComparison.Ordinal)
                || !type.Name.StartsWith("Postgres", StringComparison.Ordinal)
                || string.Equals(type.Name, HolderName, StringComparison.Ordinal))
            {
                continue;
            }

            checkedCount++;
            List<string> ports = [.. type.GetInterfaces()
                .Where(static i => string.Equals(i.Namespace, AbstractionsNamespace, StringComparison.Ordinal))
                .Select(static i => i.Name)];
            if (ports.Count != 1)
            {
                violations.Add($"{type.FullName} implements {ports.Count} data-subject ports ({string.Join(", ", ports)}).");
            }
        }

        Assert.True(checkedCount >= 4, $"Expected at least 4 data-subject stores, found {checkedCount}.");
        Assert.DoesNotContain(infrastructure.GetTypes(), static t => t.Name == RemovedStoreName);
        Assert.DoesNotContain(abstractions.GetTypes(), static t => t.Name == RemovedPortName);
        Assert.True(
            violations.Count == 0,
            $"Each data-subject store must implement exactly one data-subject port:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void DataSubjectPorts_StaySegregated()
    {
        Assembly abstractions = AssemblyNamed("Nx.Abstractions");

        List<string> violations = [];
        int checkedCount = 0;
        foreach (Type type in abstractions.GetTypes())
        {
            if (!IsCounted(type)
                || !type.IsInterface
                || !string.Equals(type.Namespace, AbstractionsNamespace, StringComparison.Ordinal))
            {
                continue;
            }

            checkedCount++;
            int methods = type.GetMethods().Length;
            if (methods > 9)
            {
                violations.Add($"{type.FullName} declares {methods} methods (max 9).");
            }
        }

        Assert.True(checkedCount >= 4, $"Expected at least 4 data-subject ports, found {checkedCount}.");
        Assert.True(
            violations.Count == 0,
            $"Data-subject persistence ports must stay small:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    [Fact]
    public void DataSubjectStoreFiles_StayWithinMeasuredBudget()
    {
        string folder = Path.Combine(RepositoryLayout.Root, "server", "Nx.Infrastructure", "Persistence", "DataSubjects");
        (string File, int MaxLines)[] budgets =
        [
            ("PostgresDataSubjectRequestStore.cs", 330),
            ("PostgresDataSubjectStateReader.cs", 90),
            ("PostgresDataSubjectExportReader.cs", 190),
            ("PostgresDataSubjectErasureStore.cs", 230),
            ("DataSubjectSql.cs", 140),
            ("DataSubjectSql.Export.cs", 80),
            ("DataSubjectSql.Erasure.cs", 260),
        ];

        List<string> violations = [];
        foreach ((string file, int maxLines) in budgets)
        {
            int lines = File.ReadLines(Path.Combine(folder, file)).Count();
            if (lines > maxLines)
            {
                violations.Add($"{file} has {lines} lines (budget {maxLines}).");
            }
        }

        Assert.Equal(7, budgets.Length);
        Assert.True(
            violations.Count == 0,
            $"Data-subject store files must stay within their measured budgets:{Environment.NewLine}{string.Join(Environment.NewLine, violations)}");
    }

    private static Assembly AssemblyNamed(string name)
        => RepositoryLayout.Assemblies.Single(pair => pair.Project.AssemblyName == name).Assembly;

    private static bool IsCounted(Type type)
        => !type.IsNested && !type.Name.StartsWith('<');
}
