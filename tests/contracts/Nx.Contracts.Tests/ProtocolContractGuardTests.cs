// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Storage;
using Xunit;

namespace Nx.Contracts.Tests;

/// <summary>
/// Mechanical wire-protocol guards across all <c>Nx.Contracts.*</c> assemblies.
/// </summary>
public sealed class ProtocolContractGuardTests
{
    private const ushort NalixReservedMax = 0x00FF;
    private const ushort IdentityBandStart = 0x1000;
    private const ushort IdentityBandEnd = 0x13FF;
    private const ushort ChatBandStart = 0x2000;
    private const ushort ChatBandEnd = 0x2FFF;
    private const ushort OmnichannelBandStart = 0x4000;
    private const ushort OmnichannelBandEnd = 0x4FFF;
    private const ushort StorageBandStart = 0x6000;
    private const ushort StorageBandEnd = 0x63FF;
    private const ushort SharedBandStart = 0x7F00;
    private const ushort SharedBandEnd = 0x7FFF;

    [Fact]
    public void AllContractsProjects_AreReferencedByContractTests()
    {
        string contractsRoot = Path.Combine(FindRepoRoot(), "contracts");
        string[] projectNames =
        [
            .. Directory.GetDirectories(contractsRoot, "Nx.Contracts.*")
                .Select(static dir => Path.GetFileName(dir))
                .OrderBy(static name => name, StringComparer.Ordinal),
        ];

        Assert.NotEmpty(projectNames);

        foreach (string projectName in projectNames)
        {
            string dllPath = Path.Combine(AppContext.BaseDirectory, projectName + ".dll");
            Assert.True(File.Exists(dllPath), $"Contracts project '{projectName}' must be referenced by Nx.Contracts.Tests.");
        }
    }

    [Fact]
    public void AllOpCodeConstants_AreGloballyUniqueAndOutsideNalixReservedBand()
    {
        List<(string Name, ushort OpCode)> constants = [];

        foreach (Assembly assembly in LoadContractAssemblies())
        {
            IEnumerable<Type> opCodeTypes = assembly.GetTypes()
                .Where(static t => t.IsClass && t.IsAbstract && t.IsSealed && t.Name.EndsWith("OpCode", StringComparison.Ordinal));

            foreach (Type type in opCodeTypes)
            {
                foreach (FieldInfo field in type.GetFields(BindingFlags.Public | BindingFlags.Static))
                {
                    if (field.IsLiteral && field.FieldType == typeof(ushort))
                    {
                        ushort value = (ushort)field.GetValue(null)!;
                        constants.Add(($"{type.Name}.{field.Name}", value));
                    }
                }
            }
        }

        Assert.NotEmpty(constants);

        foreach ((string name, ushort opCode) in constants)
        {
            Assert.True(
                opCode > NalixReservedMax,
                $"{name} uses 0x{opCode:X4}, which is inside Nalix reserved band 0x0000-0x{NalixReservedMax:X4}.");
        }

        string[] duplicates =
        [
            .. constants
                .GroupBy(static c => c.OpCode)
                .Where(static g => g.Count() > 1)
                .Select(static g => $"0x{g.Key:X4}: {string.Join(", ", g.Select(static c => c.Name))}"),
        ];

        Assert.True(duplicates.Length == 0, $"Opcode collision(s): {string.Join("; ", duplicates)}");
    }

    [Fact]
    public void SharedOpCode_StaysWithinSharedBandAndBindsEveryConstant()
    {
        (Type Type, ushort OpCode)[] packets = [.. GetPacketOpCodes(typeof(SharedOpCode).Assembly)];
        Assert.NotEmpty(packets);

        foreach ((Type type, ushort opCode) in packets)
        {
            Assert.True(
                opCode >= SharedBandStart && opCode <= SharedBandEnd,
                $"{type.Name} uses 0x{opCode:X4}, outside 0x{SharedBandStart:X4}-0x{SharedBandEnd:X4}.");
        }

        HashSet<ushort> used = [.. packets.Select(static p => p.OpCode)];
        ushort[] declared =
        [
            .. typeof(SharedOpCode)
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(static f => f.IsLiteral && f.FieldType == typeof(ushort))
                .Select(static f => (ushort)f.GetValue(null)!),
        ];

        Assert.NotEmpty(declared);
        Assert.All(declared, op => Assert.Contains(op, used));
    }

    [Fact]
    public void IdentityOpCode_StaysWithinIdentityBandAndBindsEveryConstant()
    {
        (Type Type, ushort OpCode)[] packets = [.. GetPacketOpCodes(typeof(IdentityOpCode).Assembly)];
        Assert.NotEmpty(packets);

        foreach ((Type type, ushort opCode) in packets)
        {
            Assert.True(
                opCode >= IdentityBandStart && opCode <= IdentityBandEnd,
                $"{type.Name} uses 0x{opCode:X4}, outside 0x{IdentityBandStart:X4}-0x{IdentityBandEnd:X4}.");
        }

        HashSet<ushort> used = [.. packets.Select(static p => p.OpCode)];
        ushort[] declared =
        [
            .. typeof(IdentityOpCode)
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(static f => f.IsLiteral && f.FieldType == typeof(ushort))
                .Select(static f => (ushort)f.GetValue(null)!),
        ];

        Assert.NotEmpty(declared);
        Assert.All(declared, op => Assert.Contains(op, used));
    }

    [Fact]
    public void StorageOpCode_StaysWithinStorageBandAndBindsEveryConstant()
    {
        (Type Type, ushort OpCode)[] packets = [.. GetPacketOpCodes(typeof(StorageOpCode).Assembly)];
        Assert.NotEmpty(packets);

        foreach ((Type type, ushort opCode) in packets)
        {
            Assert.True(
                opCode >= StorageBandStart && opCode <= StorageBandEnd,
                $"{type.Name} uses 0x{opCode:X4}, outside 0x{StorageBandStart:X4}-0x{StorageBandEnd:X4}.");
        }

        HashSet<ushort> used = [.. packets.Select(static p => p.OpCode)];
        ushort[] declared =
        [
            .. typeof(StorageOpCode)
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(static f => f.IsLiteral && f.FieldType == typeof(ushort))
                .Select(static f => (ushort)f.GetValue(null)!),
        ];

        Assert.NotEmpty(declared);
        Assert.All(declared, op => Assert.Contains(op, used));
    }

    [Fact]
    public void ChatOpCode_StaysWithinChatBandAndBindsEveryConstant()
    {
        (Type Type, ushort OpCode)[] packets = [.. GetPacketOpCodes(typeof(ChatOpCode).Assembly)];
        Assert.NotEmpty(packets);

        foreach ((Type type, ushort opCode) in packets)
        {
            Assert.True(
                opCode >= ChatBandStart && opCode <= ChatBandEnd,
                $"{type.Name} uses 0x{opCode:X4}, outside 0x{ChatBandStart:X4}-0x{ChatBandEnd:X4}.");
        }

        HashSet<ushort> used = [.. packets.Select(static p => p.OpCode)];
        ushort[] declared =
        [
            .. typeof(ChatOpCode)
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(static f => f.IsLiteral && f.FieldType == typeof(ushort))
                .Select(static f => (ushort)f.GetValue(null)!),
        ];

        Assert.NotEmpty(declared);
        Assert.All(declared, op => Assert.Contains(op, used));
    }

    [Fact]
    public void OmnichannelOpCode_StaysWithinOmnichannelBandAndBindsEveryConstant()
    {
        (Type Type, ushort OpCode)[] packets = [.. GetPacketOpCodes(typeof(OmnichannelOpCode).Assembly)];
        Assert.NotEmpty(packets);

        foreach ((Type type, ushort opCode) in packets)
        {
            Assert.True(
                opCode >= OmnichannelBandStart && opCode <= OmnichannelBandEnd,
                $"{type.Name} uses 0x{opCode:X4}, outside 0x{OmnichannelBandStart:X4}-0x{OmnichannelBandEnd:X4}.");
        }

        HashSet<ushort> used = [.. packets.Select(static p => p.OpCode)];
        ushort[] declared =
        [
            .. typeof(OmnichannelOpCode)
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(static f => f.IsLiteral && f.FieldType == typeof(ushort))
                .Select(static f => (ushort)f.GetValue(null)!),
        ];

        Assert.NotEmpty(declared);
        Assert.All(declared, op => Assert.Contains(op, used));
    }

    [Fact]
    public void AllPackets_HaveUniqueStaticOpCodesAndContiguousExplicitSerializeOrders()
    {
        List<(Type Type, ushort OpCode)> allPackets = [];

        foreach (Assembly assembly in LoadContractAssemblies())
        {
            foreach (Type packetType in assembly.GetTypes().Where(IsPacketType))
            {
                Assert.True(
                    typeof(IPacketStaticOpcode).IsAssignableFrom(packetType),
                    $"Packet {packetType.Name} must implement {nameof(IPacketStaticOpcode)}.");

                PropertyInfo? opCodeProp = packetType.GetProperty(nameof(IPacketStaticOpcode.StaticOpCode), BindingFlags.Public | BindingFlags.Static);
                Assert.NotNull(opCodeProp);
                ushort opCode = (ushort)opCodeProp.GetValue(null)!;
                allPackets.Add((packetType, opCode));

                List<int> orders = [];
                foreach (PropertyInfo prop in packetType.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                {
                    if (prop.GetMethod?.IsSpecialName == false)
                    {
                        continue;
                    }

                    SerializeOrderAttribute? orderAttr = prop.GetCustomAttribute<SerializeOrderAttribute>();
                    SerializeIgnoreAttribute? ignoreAttr = prop.GetCustomAttribute<SerializeIgnoreAttribute>();

                    Assert.True(
                        orderAttr is not null || ignoreAttr is not null,
                        $"Property {packetType.Name}.{prop.Name} must declare [SerializeOrder] or [SerializeIgnore].");

                    if (orderAttr is not null)
                    {
                        orders.Add(orderAttr.Order);
                    }
                }

                int[] sorted = [.. orders.OrderBy(static o => o)];
                int[] expected = [.. Enumerable.Range(0, sorted.Length)];
                Assert.True(
                    sorted.SequenceEqual(expected),
                    $"Packet {packetType.Name} must have unique contiguous [SerializeOrder] values 0..{Math.Max(0, sorted.Length - 1)}, found [{string.Join(", ", sorted)}].");
            }
        }

        Assert.NotEmpty(allPackets);

        string[] duplicates =
        [
            .. allPackets
                .GroupBy(static p => p.OpCode)
                .Where(static g => g.Count() > 1)
                .Select(static g => $"0x{g.Key:X4}: {string.Join(", ", g.Select(static p => p.Type.Name))}"),
        ];

        Assert.True(duplicates.Length == 0, $"Duplicate packet StaticOpCode(s): {string.Join("; ", duplicates)}");
    }

    private static IReadOnlyList<Assembly> LoadContractAssemblies()
    {
        string[] dlls = Directory.GetFiles(AppContext.BaseDirectory, "Nx.Contracts.*.dll");
        List<Assembly> assemblies = new(dlls.Length);

        foreach (string dll in dlls)
        {
            assemblies.Add(Assembly.LoadFrom(dll));
        }

        return assemblies;
    }

    private static IEnumerable<(Type Type, ushort OpCode)> GetPacketOpCodes(Assembly assembly)
    {
        foreach (Type type in assembly.GetTypes().Where(IsPacketType))
        {
            PropertyInfo? prop = type.GetProperty(nameof(IPacketStaticOpcode.StaticOpCode), BindingFlags.Public | BindingFlags.Static);
            if (prop is not null)
            {
                yield return (type, (ushort)prop.GetValue(null)!);
            }
        }
    }

    private static bool IsPacketType(Type type)
        => type.IsClass && !type.IsAbstract && typeof(IPacket).IsAssignableFrom(type);

    private static string FindRepoRoot()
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
}
