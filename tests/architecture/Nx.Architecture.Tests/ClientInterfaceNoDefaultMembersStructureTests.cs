// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Nx.UI.Core.Abstractions;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins that client interfaces declare no default (body-carrying) instance members.</summary>
public sealed class ClientInterfaceNoDefaultMembersStructureTests
{
    public static TheoryData<string, Type> Anchors => new()
    {
        { "Nx.UI.Core", typeof(Nx.UI.Core.Abstractions.IWorkspaceSession) },
        { "Nx.Socket", typeof(Nx.Socket.Abstractions.ISocketSession) },
        { "Nx.Client.Sessions", typeof(Nx.Client.Sessions.Abstractions.ISessionTransport) },
        { "Nx.Shell", typeof(Nx.Shell.Services.SocketWorkspaceSession) },
    };

    private static IReadOnlyList<string> DefaultMembers(Assembly assembly)
        => DefaultMembers(assembly.GetTypes());

    private static IReadOnlyList<string> DefaultMembers(IEnumerable<Type> types)
    {
        List<string> offenders = [];
        foreach (Type t in types.Where(x => x.IsInterface))
        {
            foreach (MethodInfo m in t.GetMethods(
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (!m.IsAbstract && !m.IsStatic)
                {
                    offenders.Add(t.FullName + "." + m.Name);
                }
            }
        }

        return offenders;
    }

    [Theory]
    [MemberData(nameof(Anchors))]
    public void Interfaces_DeclareNoDefaultMembers(string name, Type anchor)
    {
        // Blocked: RoomManagementSessionService (app/Nx.Shell) still relies on the RoomPreferencesChanged default; see blocker issue.
        ArgumentNullException.ThrowIfNull(anchor);
        List<string> offenders = [.. DefaultMembers(anchor.Assembly)
            .Where(o => !o.EndsWith("IRoomPreferenceWorkspaceSession.add_RoomPreferencesChanged", StringComparison.Ordinal)
                && !o.EndsWith("IRoomPreferenceWorkspaceSession.remove_RoomPreferencesChanged", StringComparison.Ordinal))];
        Assert.True(offenders.Count == 0, name + " declares default interface members: " + string.Join(", ", offenders));
    }

    [Theory]
    [MemberData(nameof(Anchors))]
    public void EachAssembly_HasInterfacesToScan(string name, Type anchor)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        Assert.True(anchor.Assembly.GetTypes().Any(t => t.IsInterface), name + " has no interfaces to scan");
    }

    [Fact]
    public void Scanner_FlagsADefaultInterfaceMember()
    {
        IReadOnlyList<string> found = DefaultMembers([typeof(IWithDefaults)]);

        Assert.Equal(4, found.Count); // method, property getter, event add + remove
        Assert.Contains(found, n => n.EndsWith(".Method", StringComparison.Ordinal));
        Assert.Contains(found, n => n.EndsWith(".get_Property", StringComparison.Ordinal));
        Assert.Contains(found, n => n.EndsWith(".add_Event", StringComparison.Ordinal) || n.EndsWith(".remove_Event", StringComparison.Ordinal));
        Assert.DoesNotContain(found, n => n.EndsWith(".Abstract", StringComparison.Ordinal));
    }

    [Fact]
    public void OmnichannelPorts_AreTheOnesThatLostTheirDefaults()
    {
        Assert.True(typeof(IOmnichannelWorkspaceSession).GetMethod("IsChannelAccountManager")!.IsAbstract);
        Assert.True(typeof(IOmnichannelWorkspaceSession).GetProperty("AgentAvailabilityClient")!.GetMethod!.IsAbstract);
        Assert.True(typeof(IWorkspaceSession).GetMethod("ListOverseeRoomsAsync")!.IsAbstract);
        Assert.True(typeof(IWorkspaceSession).GetMethod("ReadOverseeRoomHistoryAsync")!.IsAbstract);
        Assert.True(typeof(IRoomPreferenceWorkspaceSession).GetMethod("SetRoomNotifyLevelAsync")!.IsAbstract);
        Assert.True(typeof(IFilePickerService).GetMethod("SaveFileWithPathAsync")!.IsAbstract);
        Assert.True(typeof(IFilePickerService).GetMethod("SaveToDownloadsAndRevealAsync")!.IsAbstract);
    }

    private interface IWithDefaults
    {
        int Property => 1;

        event Action? Event
        {
            add { }
            remove { }
        }

        void Method()
        {
        }

        void Abstract();
    }
}
