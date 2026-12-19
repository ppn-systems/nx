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
/// Keeps the former room lifecycle service split into room creation, room membership and connection room binder
/// services, each with a narrow constructor and exactly one chat interface, and keeps the facade deleted.
/// </summary>
public sealed class ChatRoomLifecycleStructureTests
{
    // Measured after prompt 198 (lines counted as '\n'): RoomCreationService 267, RoomMembershipService 256,
    // ConnectionRoomBinder 65 (sum 588 = the 500-line pre-split file plus 88 lines of per-class usings, summary, constructor and null-check boilerplate); lower these, never raise them.
    private static readonly Dictionary<string, int> s_fileLines = new(StringComparer.Ordinal)
    {
        ["RoomCreationService.cs"] = 267,
        ["RoomMembershipService.cs"] = 256,
        ["ConnectionRoomBinder.cs"] = 65,
    };

    private const int PreSplitLines = 500;
    private const int BoilerplateAllowance = 88;

    private static string ApplicationFolder
        => Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Chat");

    private static Assembly Application
        => RepositoryLayout.Assemblies.Single(a => a.Project.AssemblyName == "Nx.Application").Assembly;

    [Fact]
    public void RoomLifecycleServices_EachFileStaysWithinMeasuredBudget()
    {
        int total = 0;
        foreach ((string name, int cap) in s_fileLines)
        {
            Assert.True(cap < PreSplitLines, $"{name}: pinned budget {cap} must be lower than the pre-split {PreSplitLines}.");
            int lines = File.ReadAllText(Path.Combine(ApplicationFolder, name)).Count(static c => c == '\n');
            total += lines;
            Assert.True(lines <= cap, $"{name}: {lines} lines exceeds the pinned {cap}.");
        }

        Assert.True(total <= PreSplitLines + BoilerplateAllowance, $"Total {total} exceeds {PreSplitLines + BoilerplateAllowance}.");
    }

    [Fact]
    public void RoomLifecycleServices_ConstructorsStayNarrow()
    {
        AssertConstructor("RoomCreationService", 6, "IRoomPreferenceStore");
        AssertConstructor("RoomMembershipService", 6, "ILogger");
        AssertConstructor("ConnectionRoomBinder", 3, "TimeProvider", "IChatRealtimeNotifier", "ILogger", "IRoomPreferenceStore");
    }

    [Fact]
    public void RoomLifecycleServices_ImplementExactlyOneChatInterface()
    {
        AssertSingleInterface("RoomCreationService", "IRoomCreationService", 2);
        AssertSingleInterface("RoomMembershipService", "IRoomMembershipService", 3);
        AssertSingleInterface("ConnectionRoomBinder", "IConnectionRoomBinder", 1);
    }

    [Fact]
    public void RoomLifecycleFacade_IsDeleted()
    {
        Assert.False(File.Exists(Path.Combine(ApplicationFolder, "RoomLifecycleService.cs")));
        Assert.False(File.Exists(Path.Combine(RepositoryLayout.Root, "server", "Nx.Abstractions", "Chat", "IRoomLifecycleService.cs")));
    }

    private static Type GetApplicationType(string name)
        => Application.GetTypes().Single(t => t.Name == name && t.Namespace == "Nx.Application.Chat");

    private static void AssertConstructor(string typeName, int parameterCount, params string[] forbidden)
    {
        ConstructorInfo[] constructors = GetApplicationType(typeName).GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        ConstructorInfo constructor = Assert.Single(constructors);
        ParameterInfo[] parameters = constructor.GetParameters();
        Assert.Equal(parameterCount, parameters.Length);
        foreach (string name in forbidden)
        {
            Assert.DoesNotContain(parameters, p => p.ParameterType.Name == name);
        }
    }

    private static void AssertSingleInterface(string typeName, string interfaceName, int methodCount)
    {
        Type[] chatInterfaces =
        [
            .. GetApplicationType(typeName).GetInterfaces().Where(static i => i.Namespace == "Nx.Abstractions.Chat"),
        ];
        Type chatInterface = Assert.Single(chatInterfaces);
        Assert.Equal(interfaceName, chatInterface.Name);
        Assert.Equal(methodCount, chatInterface.GetMethods().Length);
        Assert.Empty(chatInterface.GetInterfaces());
    }
}
