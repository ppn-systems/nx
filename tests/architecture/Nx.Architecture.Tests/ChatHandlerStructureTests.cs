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
    // Measured after prompt 198 (lines counted as '\n'); lower these when you extract more, never raise them.
    // Measured sum 1,860 = the 1,682 pre-split lines plus 178 lines of per-class usings, summary, attribute and constructor boilerplate.
    private static readonly Dictionary<string, int> s_fileLines = new(StringComparer.Ordinal)
    {
        ["ChatContactHandlers.cs"] = 259,
        ["ChatHandlers.cs"] = 290,
        ["ChatLabelHandlers.cs"] = 175,
        ["ChatManagementHandlers.cs"] = 525,
        ["ChatMessageActionHandlers.cs"] = 73,
        ["ChatOverseeHandlers.cs"] = 175,
        ["ChatPresenceHandlers.cs"] = 110,
        ["ChatReactionHandlers.cs"] = 73,
        ["ChatRoomHandlers.cs"] = 180,
    };

    private static string HandlersFolder
        => Path.Combine(RepositoryLayout.Root, "server", "Nx.Handlers", "Chat");

    [Fact]
    public void ChatHandlers_EachFileStaysWithinMeasuredBudget()
    {
        List<string> violations = [];
        string[] onDisk = [.. Directory.GetFiles(HandlersFolder, "*.cs")
            .Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];

        foreach (string name in s_fileLines.Keys.Except(onDisk, StringComparer.Ordinal))
        {
            violations.Add($"{name}: pinned file is missing.");
        }

        int total = 0;
        foreach (string name in onDisk)
        {
            if (!s_fileLines.TryGetValue(name, out int cap))
            {
                violations.Add($"{name}: not a pinned chat handler file.");
                continue;
            }

            int lines = File.ReadAllText(Path.Combine(HandlersFolder, name)).Count(static c => c == '\n');
            total += lines;
            if (lines > cap)
            {
                violations.Add($"{name}: {lines} lines exceeds the pinned {cap}.");
            }
        }

        if (total > s_fileLines.Values.Sum())
        {
            violations.Add($"Total {total} exceeds the pinned sum {s_fileLines.Values.Sum()}.");
        }

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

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

        Assert.Equal(s_fileLines.Count, handlerTypes.Length);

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
