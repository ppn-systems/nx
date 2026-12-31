// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace Nx.Architecture.Tests.DeadCode;

/// <summary>Locks wire packet and field usage: no contract packet or server-to-client field may exist without a production consumer.</summary>
public sealed class ContractUsageStructureTests
{
    private static readonly string[] s_serverRoots = ["server", "satellites"];

    private static readonly string[] s_clientRoots = ["socket", "ui", "app", "wasm"];

    private static readonly string[] s_skippedDirectories = ["bin", "obj"];

    // Packet type name -> mandatory reason. Expected to stay empty.
    private static readonly Dictionary<string, string> s_noClientSide = new(StringComparer.Ordinal)
    {
    };

    private static readonly Dictionary<string, string> s_noServerSide = new(StringComparer.Ordinal);

    // "Type.Property" -> mandatory reason.
    private static readonly Dictionary<string, string> s_unreadByClient = new(StringComparer.Ordinal)
    {
        ["MemberPermissionsChangedEvent.PermissionEpoch"] = "server epoch fencing value; client applies EffectivePermissions only; asserted by StandaloneAuthWebSocketIntegrationTests",
        ["MutationResult.RequestOpCode"] = "echoes the request opcode for correlation; asserted by Host integration tests; not consumed by the client yet",
    };

    private static readonly Dictionary<string, string> s_unreadByServer = new(StringComparer.Ordinal);

    private static readonly Lazy<IReadOnlyList<Type>> s_packets = new(DiscoverPackets);
    private static readonly Lazy<string> s_serverText = new(() => ReadProduction(s_serverRoots));
    private static readonly Lazy<string> s_clientText = new(() => ReadProduction(s_clientRoots));

    [Fact]
    public void EveryContractPacket_IsNamedByProductionCodeOnBothSides()
    {
        Assert.All(s_noClientSide, static kv => Assert.False(string.IsNullOrWhiteSpace(kv.Value), kv.Key));
        Assert.All(s_noServerSide, static kv => Assert.False(string.IsNullOrWhiteSpace(kv.Value), kv.Key));
        Assert.NotEmpty(s_packets.Value);

        List<string> failures = [];
        foreach (Type packet in s_packets.Value)
        {
            Regex word = new($@"\b{Regex.Escape(packet.Name)}\b", RegexOptions.CultureInvariant);
            if (!word.IsMatch(s_serverText.Value) && !s_noServerSide.ContainsKey(packet.Name))
            {
                failures.Add($"{packet.FullName}: not named by server/satellites production code");
            }

            if (!word.IsMatch(s_clientText.Value) && !s_noClientSide.ContainsKey(packet.Name))
            {
                failures.Add($"{packet.FullName}: not named by socket/ui/app/wasm production code");
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void EveryServerToClientField_IsReadByClientProduction()
    {
        Assert.All(s_unreadByClient, static kv => Assert.False(string.IsNullOrWhiteSpace(kv.Value), kv.Key));

        List<(Type Type, PropertyInfo Property)> fields = SerializedFields(
            static t => t.Namespace!.EndsWith(".S2C", StringComparison.Ordinal) || t.Name.EndsWith("Wire", StringComparison.Ordinal) || t.Name == "MutationResult",
            includeNonPackets: true);
        Assert.NotEmpty(fields);

        AssertFieldsRead(fields, s_clientText.Value, s_unreadByClient, "socket/ui/app/wasm");
    }

    [Fact]
    public void EveryClientToServerField_IsReadByServerProduction()
    {
        Assert.All(s_unreadByServer, static kv => Assert.False(string.IsNullOrWhiteSpace(kv.Value), kv.Key));

        List<(Type Type, PropertyInfo Property)> fields = SerializedFields(
            static t => t.Namespace!.EndsWith(".C2S", StringComparison.Ordinal),
            includeNonPackets: false);
        Assert.NotEmpty(fields);

        AssertFieldsRead(fields, s_serverText.Value, s_unreadByServer, "server/satellites");
    }

    private static void AssertFieldsRead(
        List<(Type Type, PropertyInfo Property)> fields,
        string productionText,
        Dictionary<string, string> allowList,
        string side)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        List<string> failures = [];
        foreach ((Type type, PropertyInfo property) in fields)
        {
            string key = $"{type.Name}.{property.Name}";
            _ = seen.Add(key);
            bool read = IsRead(productionText, property.Name);
            if (allowList.ContainsKey(key))
            {
                if (read)
                {
                    failures.Add($"{key}: allow-list entry is stale (now read by {side})");
                }
            }
            else if (!read)
            {
                failures.Add($"{key}: never read by {side} production code");
            }
        }

        foreach (string key in allowList.Keys.Where(k => !seen.Contains(k)))
        {
            failures.Add($"{key}: allow-list entry refers to no existing type/property");
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private static bool IsRead(string text, string property)
        => Regex.IsMatch(text, $@"\.{Regex.Escape(property)}\b(?!\s*=[^=>])", RegexOptions.CultureInvariant);

    private static List<(Type Type, PropertyInfo Property)> SerializedFields(Func<Type, bool> typeFilter, bool includeNonPackets)
    {
        List<(Type Type, PropertyInfo Property)> result = [];
        foreach (Type type in ContractTypes().Where(t => t.IsClass && !t.IsAbstract && t.Namespace is not null && typeFilter(t)))
        {
            if (!includeNonPackets && !IsPacket(type))
            {
                continue;
            }

            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                if (property.GetCustomAttributes(false).Any(static a => a.GetType().Name == "SerializeOrderAttribute"))
                {
                    result.Add((type, property));
                }
            }
        }

        return result;
    }

    private static IEnumerable<Type> ContractTypes()
        => RepositoryLayout.Assemblies
            .Where(static a => a.Assembly.GetName().Name!.StartsWith("Nx.Contracts.", StringComparison.Ordinal))
            .SelectMany(static a => a.Assembly.GetTypes());

    private static bool IsPacket(Type type)
        => type.GetInterfaces().Any(static i => i.Name == "IPacketStaticOpcode");

    private static IReadOnlyList<Type> DiscoverPackets()
        => [.. ContractTypes().Where(static t => t.IsClass && !t.IsAbstract && IsPacket(t))];

    private static string ReadProduction(string[] roots)
    {
        List<string> lines = [];
        foreach (string root in roots)
        {
            string dir = Path.Combine(RepositoryLayout.Root, root);
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (string file in EnumerateSources(dir))
            {
                foreach (string line in File.ReadLines(file))
                {
                    if (!line.TrimStart().StartsWith("//", StringComparison.Ordinal))
                    {
                        lines.Add(line);
                    }
                }
            }
        }

        return string.Join('\n', lines);
    }

    private static IEnumerable<string> EnumerateSources(string dir)
    {
        foreach (string file in Directory.EnumerateFiles(dir))
        {
            if (file.EndsWith(".cs", StringComparison.Ordinal) || file.EndsWith(".razor", StringComparison.Ordinal))
            {
                yield return file;
            }
        }

        foreach (string sub in Directory.EnumerateDirectories(dir))
        {
            if (!s_skippedDirectories.Contains(Path.GetFileName(sub), StringComparer.Ordinal))
            {
                foreach (string file in EnumerateSources(sub))
                {
                    yield return file;
                }
            }
        }
    }
}
