// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;

namespace Nx.Contracts.Tests;

/// <summary>Reflection helpers shared by the data-driven wire guard tests.</summary>
internal static class ContractReflection
{
    internal static IReadOnlyList<Assembly> LoadContractAssemblies()
    {
        string[] dlls = Directory.GetFiles(AppContext.BaseDirectory, "Nx.Contracts.*.dll");
        List<Assembly> assemblies = new(dlls.Length);

        foreach (string dll in dlls)
        {
            assemblies.Add(Assembly.LoadFrom(dll));
        }

        return assemblies;
    }

    internal static bool IsPacket(Type type)
        => type.IsClass && !type.IsAbstract && typeof(IPacket).IsAssignableFrom(type);

    internal static bool IsWireDto(Type type)
        => type.IsClass
        && !type.IsAbstract
        && !typeof(IPacket).IsAssignableFrom(type)
        && type.GetCustomAttribute<SerializePackableAttribute>() is not null;

    internal static IReadOnlyList<Type> GetPackets()
        => [.. LoadContractAssemblies().SelectMany(static a => a.GetTypes()).Where(IsPacket).OrderBy(static t => t.FullName, StringComparer.Ordinal)];

    internal static IReadOnlyList<Type> GetC2SPackets()
        => [.. GetPackets().Where(static t => t.Namespace is not null && t.Namespace.Contains(".C2S", StringComparison.Ordinal))];

    internal static IReadOnlyList<Type> GetWireDtos()
        => [.. LoadContractAssemblies().SelectMany(static a => a.GetTypes()).Where(IsWireDto).OrderBy(static t => t.FullName, StringComparer.Ordinal)];

    internal static IReadOnlyList<Type> GetWireEnums()
        => [.. LoadContractAssemblies().SelectMany(static a => a.GetTypes()).Where(static t => t.IsEnum && t.IsPublic).OrderBy(static t => t.FullName, StringComparer.Ordinal)];

    internal static string DescribeEnum(Type type)
        => string.Join(
            " | ",
            Enum.GetNames(type)
                .Select(n => (Name: n, Value: Convert.ToInt64(Enum.Parse(type, n), System.Globalization.CultureInfo.InvariantCulture)))
                .OrderBy(static m => m.Value)
                .ThenBy(static m => m.Name, StringComparer.Ordinal)
                .Select(static m => $"{m.Name}={m.Value}"));

    internal static string DescribeFields(Type type)
    {
        List<(int Order, string Entry)> fields = [];
        foreach (PropertyInfo prop in type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            SerializeOrderAttribute? orderAttr = prop.GetCustomAttribute<SerializeOrderAttribute>();
            if (orderAttr is not null)
            {
                fields.Add((orderAttr.Order, $"{orderAttr.Order}:{prop.Name}:{prop.PropertyType.Name}"));
            }
        }

        return string.Join(" | ", fields.OrderBy(static f => f.Order).Select(static f => f.Entry));
    }

    internal static string FindContractsTestDir()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string candidate = Path.Combine(dir.FullName, "tests", "contracts", "Nx.Contracts.Tests");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate tests/contracts/Nx.Contracts.Tests.");
    }
}
