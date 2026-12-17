// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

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
using Nx.Contracts.Identity;
using Nx.Contracts.Identity.C2S;
using Nx.Contracts.Identity.S2C;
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
    public void IdentityPackets_RoundTrip_PreservesPayloads()
    {
        Guid orgId = Guid.Parse("01930000-0000-7000-8000-000000000001");
        Guid memberId = Guid.Parse("01930000-0000-7000-8000-000000000002");
        Guid sessionId = Guid.Parse("01930000-0000-7000-8000-000000000003");
        Guid deviceId = Guid.Parse("01930000-0000-7000-8000-000000000004");

        using BeginOidcSignIn begin = new() { Provider = OidcProvider.MicrosoftEntra };
        using BeginOidcSignIn beginCopy = BeginOidcSignIn.Deserialize(begin.Serialize());
        Assert.Equal(OidcProvider.MicrosoftEntra, beginCopy.Provider);

        using BeginOidcSignInReply beginReply = new()
        {
            Status = OpStatus.Ok,
            Failure = IdentityAuthFailure.None,
            Nonce = "nonce-123",
            ExpiresAtUnixMs = 1_797_000_000_000L,
        };
        using BeginOidcSignInReply beginReplyCopy = BeginOidcSignInReply.Deserialize(beginReply.Serialize());
        Assert.Equal(OpStatus.Ok, beginReplyCopy.Status);
        Assert.Equal("nonce-123", beginReplyCopy.Nonce);
        Assert.Equal(1_797_000_000_000L, beginReplyCopy.ExpiresAtUnixMs);

        using CompleteOidcSignIn complete = new()
        {
            Provider = OidcProvider.Google,
            IdToken = "id.tok.val",
            AuthorizationCode = "code-1",
            CodeVerifier = "ver-1",
            RedirectUri = "http://127.0.0.1:9999/cb",
            DeviceId = deviceId,
            DeviceName = "WinDesktop",
            OrganizationSlugHint = "eyc-school",
        };
        using CompleteOidcSignIn completeCopy = CompleteOidcSignIn.Deserialize(complete.Serialize());
        Assert.Equal(OidcProvider.Google, completeCopy.Provider);
        Assert.Equal("id.tok.val", completeCopy.IdToken);
        Assert.Equal(deviceId, completeCopy.DeviceId);
        Assert.Equal("eyc-school", completeCopy.OrganizationSlugHint);

        using CompleteOidcSignInReply completeReply = new()
        {
            Status = OpStatus.Ok,
            Failure = IdentityAuthFailure.None,
            SessionToken = "nxs_token123",
            OrganizationId = orgId,
            MemberId = memberId,
            DeviceSessionId = sessionId,
            DisplayName = "Nguyen Van Dat",
            Role = OrganizationRoleWire.Admin,
            Capabilities = OrganizationCapabilitiesWire.Oversee | OrganizationCapabilitiesWire.OmniSupervisor,
            HomeNodeWebSocketUrl = "wss://node1.nx.local/ws/",
        };
        using CompleteOidcSignInReply completeReplyCopy = CompleteOidcSignInReply.Deserialize(completeReply.Serialize());
        Assert.Equal("nxs_token123", completeReplyCopy.SessionToken);
        Assert.Equal(orgId, completeReplyCopy.OrganizationId);
        Assert.Equal(memberId, completeReplyCopy.MemberId);
        Assert.Equal(sessionId, completeReplyCopy.DeviceSessionId);
        Assert.Equal(OrganizationRoleWire.Admin, completeReplyCopy.Role);
        Assert.Equal(OrganizationCapabilitiesWire.Oversee | OrganizationCapabilitiesWire.OmniSupervisor, completeReplyCopy.Capabilities);

        using AuthenticateSession auth = new() { SessionToken = "nxs_old", DeviceId = deviceId };
        using AuthenticateSession authCopy = AuthenticateSession.Deserialize(auth.Serialize());
        Assert.Equal("nxs_old", authCopy.SessionToken);
        Assert.Equal(deviceId, authCopy.DeviceId);

        using AuthenticateSessionReply authReply = new()
        {
            Status = OpStatus.Ok,
            Failure = IdentityAuthFailure.None,
            RotatedSessionToken = "nxs_new",
            OrganizationId = orgId,
            MemberId = memberId,
            DeviceSessionId = sessionId,
            DisplayName = "Nguyen Van Dat",
            Role = OrganizationRoleWire.Member,
            Capabilities = OrganizationCapabilitiesWire.OmniAgent,
        };
        using AuthenticateSessionReply authReplyCopy = AuthenticateSessionReply.Deserialize(authReply.Serialize());
        Assert.Equal("nxs_new", authReplyCopy.RotatedSessionToken);
        Assert.Equal(OrganizationRoleWire.Member, authReplyCopy.Role);

        using SignOutSession signOut = new() { AllDevices = true };
        using SignOutSession signOutCopy = SignOutSession.Deserialize(signOut.Serialize());
        Assert.True(signOutCopy.AllDevices);

        using RevokeDeviceSession revoke = new() { TargetMemberId = memberId, TargetDeviceSessionId = sessionId };
        using RevokeDeviceSession revokeCopy = RevokeDeviceSession.Deserialize(revoke.Serialize());
        Assert.Equal(memberId, revokeCopy.TargetMemberId);
        Assert.Equal(sessionId, revokeCopy.TargetDeviceSessionId);

        using SessionRevoked revoked = new() { DeviceSessionId = sessionId, Reason = SessionRevokeReasonWire.TokenReuseDetected };
        using SessionRevoked revokedCopy = SessionRevoked.Deserialize(revoked.Serialize());
        Assert.Equal(sessionId, revokedCopy.DeviceSessionId);
        Assert.Equal(SessionRevokeReasonWire.TokenReuseDetected, revokedCopy.Reason);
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
