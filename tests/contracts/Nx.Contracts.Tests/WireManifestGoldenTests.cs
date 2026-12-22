// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Xunit;

namespace Nx.Contracts.Tests;

public sealed class WireManifestGoldenTests
{
    [Fact]
    public void WireManifest_MatchesCheckedInGoldenFile()
    {
        string goldenPath = Path.Combine(
            FindContractsTestDir(),
            "wire-manifest.v1.txt");

        Assert.True(File.Exists(goldenPath), $"Golden manifest missing: {goldenPath}");

        string expected = File.ReadAllText(goldenPath).Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n');
        string actual = BuildManifest();

        Assert.Equal(expected, actual);
    }

    private static string BuildManifest()
    {
        string[] dlls = Directory.GetFiles(AppContext.BaseDirectory, "Nx.Contracts.*.dll");
        List<(ushort OpCode, string Line)> rows = [];

        foreach (string dll in dlls)
        {
            Assembly assembly = Assembly.LoadFrom(dll);
            foreach (Type type in assembly.GetTypes().Where(static t => t.IsClass && !t.IsAbstract && typeof(IPacket).IsAssignableFrom(t)))
            {
                PropertyInfo? opCodeProp = type.GetProperty(nameof(IPacketStaticOpcode.StaticOpCode), BindingFlags.Public | BindingFlags.Static);
                Assert.NotNull(opCodeProp);
                ushort opCode = (ushort)opCodeProp.GetValue(null)!;

                List<(int Order, string Entry)> fields = [];
                foreach (PropertyInfo prop in type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    SerializeOrderAttribute? orderAttr = prop.GetCustomAttribute<SerializeOrderAttribute>();
                    if (orderAttr is not null)
                    {
                        fields.Add((orderAttr.Order, $"{orderAttr.Order}:{prop.Name}:{prop.PropertyType.Name}"));
                    }
                }

                string fieldList = string.Join(" | ", fields.OrderBy(static f => f.Order).Select(static f => f.Entry));
                rows.Add((opCode, $"0x{opCode:X4} {type.FullName} | {fieldList}"));
            }
        }

        return string.Join("\n", rows.OrderBy(static r => r.OpCode).Select(static r => r.Line));
    }

    private static string FindContractsTestDir()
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
