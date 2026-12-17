using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nx.Contracts.Common;
using Nx.Contracts.Common.C2S;
using Nx.Contracts.Common.S2C;
using Xunit;

namespace Nx.Contracts.Tests;

/// <summary>
/// Mechanical wire-protocol guards across all <c>Nx.Contracts.*</c> assemblies.
/// </summary>
public sealed class ProtocolContractGuardTests
{
    private const ushort NalixReservedMax = 0x00FF;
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

    [Fact]
    public void BaselineCommonPackets_RoundTrip_PreservesPayloads()
    {
        using MutationResult mutation = new()
        {
            Status = OpStatus.RateLimited,
            RequestOpCode = SharedOpCode.WireHello,
        };
        using MutationResult mutationCopy = MutationResult.Deserialize(mutation.Serialize());
        Assert.Equal(OpStatus.RateLimited, mutationCopy.Status);
        Assert.Equal(SharedOpCode.WireHello, mutationCopy.RequestOpCode);

        using WireHello hello = new()
        {
            ProtocolVersion = WireProtocol.Version,
            Platform = ClientPlatform.Windows,
            Build = "0.1.0-dev+abc1234",
        };
        using WireHello helloCopy = WireHello.Deserialize(hello.Serialize());
        Assert.Equal(WireProtocol.Version, helloCopy.ProtocolVersion);
        Assert.Equal(ClientPlatform.Windows, helloCopy.Platform);
        Assert.Equal("0.1.0-dev+abc1234", helloCopy.Build);

        using WireHelloReply reply = new()
        {
            Status = WireHelloStatus.VersionMismatch,
            RequiredVersion = WireProtocol.Version,
        };
        using WireHelloReply replyCopy = WireHelloReply.Deserialize(reply.Serialize());
        Assert.Equal(WireHelloStatus.VersionMismatch, replyCopy.Status);
        Assert.Equal(WireProtocol.Version, replyCopy.RequiredVersion);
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
