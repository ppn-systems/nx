// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins the gate, scoping and wire shape of the per-room "block sharing" write.</summary>
public sealed class RoomSharingBlockedStructureTests
{
    private static string Read(params string[] parts)
        => File.ReadAllText(Path.Combine([RepositoryLayout.Root, .. parts]));

    private static string BodyOf(string source, string methodName)
    {
        int start = source.IndexOf(" " + methodName + "(", StringComparison.Ordinal);
        Assert.True(start >= 0, methodName + " not found");
        int next = source.IndexOf("/// <inheritdoc />", start, StringComparison.Ordinal);
        return next < 0 ? source[start..] : source[start..next];
    }

    private static string AttributeBlock(string source, string handlerName)
    {
        int handler = source.IndexOf(" " + handlerName + "(", StringComparison.Ordinal);
        Assert.True(handler >= 0, handlerName + " not found");
        int begin = source.LastIndexOf("/// <summary>", handler, StringComparison.Ordinal);
        string block = source[begin..handler];
        return string.Join("\n", block.Split('\n')
            .Select(static l => l.Trim())
            .Where(static l => l.StartsWith("[Packet", StringComparison.Ordinal) || l.StartsWith("[RequirePermission", StringComparison.Ordinal))
            .Where(static l => !l.StartsWith("[PacketOpcode", StringComparison.Ordinal)));
    }

    [Fact]
    public void Handler_HasTheSameGateAsTheUpdateRoomManagementHandler()
    {
        string source = Read("server", "Nx.Handlers", "Chat", "ChatManagementHandlers.cs");

        string sharing = AttributeBlock(source, "HandleSetRoomBlockSharingAsync");
        string management = AttributeBlock(source, "HandleUpdateRoomManagementAsync");

        Assert.Contains("[RequirePermission(", sharing, StringComparison.Ordinal);
        Assert.Contains("[PacketPermission(", sharing, StringComparison.Ordinal);
        Assert.Equal(management, sharing);
    }

    [Fact]
    public void Service_GatesOnCanManageRoomSettingsThroughTheSharedActorGuard()
    {
        string body = BodyOf(Read("server", "Nx.Application", "Chat", "RoomModerationService.cs"), "SetRoomSharingBlockedAsync");

        Assert.Contains("RoomAuthorizer.CanManageRoomSettings(", body, StringComparison.Ordinal);
        Assert.Contains("ResolveActorAsync(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("CanDeleteRoom", body, StringComparison.Ordinal);
    }

    [Fact]
    public void Sql_IsScopedByOrganization()
    {
        string source = Read("server", "Nx.Infrastructure", "Persistence", "Chat", "ChatSql.cs");
        int start = source.IndexOf("SetRoomSharingBlocked = ", StringComparison.Ordinal);
        Assert.True(start >= 0);
        int end = source.IndexOf("\"\"\";", start, StringComparison.Ordinal);

        Assert.Contains("organization_id = $1", source[start..end], StringComparison.Ordinal);
    }

    [Fact]
    public void Packet_CarriesNoOrganizationIdOnTheWire()
    {
        string source = Read("contracts", "Nx.Contracts.Chat", "Rooms", "C2S", "SetRoomBlockSharing.cs");

        string[] properties =
        [
            .. source.Split('\n')
                .Select(static l => l.Trim())
                .Where(static l => l.StartsWith("public ", StringComparison.Ordinal) && l.EndsWith("{ get; set; }", StringComparison.Ordinal))
                .Select(static l => l.Split(' ')[2]),
        ];

        Assert.Equal(["RoomId", "IsBlocked"], properties);
    }
}
