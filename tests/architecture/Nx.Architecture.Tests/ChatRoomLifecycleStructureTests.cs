// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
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
    private static string ApplicationFolder
        => Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Chat");

    private static Assembly Application
        => RepositoryLayout.Assemblies.Single(a => a.Project.AssemblyName == "Nx.Application").Assembly;

    [Fact]
    public void RoomLifecycleServices_EachInItsOwnFile()
    {
        string[] files = ["RoomCreationService.cs", "RoomMembershipService.cs", "ConnectionRoomBinder.cs"];
        foreach (string name in files)
        {
            Assert.True(File.Exists(Path.Combine(ApplicationFolder, name)), $"{name}: required room lifecycle file is missing.");
        }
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
