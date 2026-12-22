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
/// Keeps the chat handler layer split into narrow handler classes that depend only on the collaborator
/// interfaces they call, and keeps the deleted <c>ChatRoomService</c> facade deleted.
/// </summary>
public sealed class ChatHandlerStructureTests
{
    [Fact]
    public void ChatHandlers_ConstructorsTakeOnlyNarrowInterfaces()
    {
        Assembly handlers = RepositoryLayout.Assemblies.Single(a => a.Project.AssemblyName == "Nx.Handlers").Assembly;
        Type[] handlerTypes =
        [
            .. handlers.GetTypes().Where(static t =>
                t.IsPublic
                && t.Namespace == "Nx.Handlers.Chat"
                && t.CustomAttributes.Any(static a => a.AttributeType.Name == "PacketHandlerAttribute")),
        ];

        Assert.NotEmpty(handlerTypes);

        List<string> violations = [];
        foreach (Type type in handlerTypes)
        {
            ConstructorInfo[] constructors = type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            foreach (ConstructorInfo constructor in constructors)
            {
                ParameterInfo[] parameters = constructor.GetParameters();
                if (parameters.Length > 4)
                {
                    violations.Add($"{type.Name}: constructor takes {parameters.Length} parameters (max 3 services + registry).");
                }

                foreach (ParameterInfo parameter in parameters.Where(static p => p.ParameterType.Name == "IChatRoomService"))
                {
                    violations.Add($"{type.Name}: parameter {parameter.Name} is the deleted IChatRoomService facade.");
                }
            }
        }

        Assembly abstractions = RepositoryLayout.Assemblies.Single(a => a.Project.AssemblyName == "Nx.Abstractions").Assembly;
        foreach (Type type in abstractions.GetTypes().Where(static t => t.IsInterface && t.Namespace == "Nx.Abstractions.Chat"))
        {
            if (type.GetInterfaces().Length >= 2)
            {
                violations.Add($"{type.Name}: composite interface with {type.GetInterfaces().Length} base interfaces.");
            }
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void ChatFacade_IsDeleted()
    {
        string[] deleted =
        [
            Path.Combine("server", "Nx.Application", "Chat", "ChatRoomService.cs"),
            Path.Combine("server", "Nx.Abstractions", "Chat", "IChatRoomService.cs"),
            Path.Combine("server", "Nx.Abstractions", "Chat", "IRoomManagementService.cs"),
        ];

        foreach (string relative in deleted)
        {
            Assert.False(File.Exists(Path.Combine(RepositoryLayout.Root, relative)), $"{relative} must stay deleted.");
        }
    }
}
