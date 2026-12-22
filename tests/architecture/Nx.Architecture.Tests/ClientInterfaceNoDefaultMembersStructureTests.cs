// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins that client interfaces declare no default (body-carrying) instance members.</summary>
public sealed class ClientInterfaceNoDefaultMembersStructureTests
{
    public static TheoryData<string, Type> Anchors => new()
    {
        { "Nx.UI.Core", typeof(Nx.UI.Core.Abstractions.IWorkspaceSession) },
        { "Nx.Socket", typeof(Nx.Socket.Abstractions.ISocketSession) },
        { "Nx.Socket.Sessions", typeof(Nx.Socket.Sessions.Abstractions.ISessionTransport) },
        { "Nx.Shell", typeof(Nx.Shell.Services.Session.SocketWorkspaceSession) },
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
        ArgumentNullException.ThrowIfNull(anchor);
        IReadOnlyList<string> offenders = DefaultMembers(anchor.Assembly);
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
