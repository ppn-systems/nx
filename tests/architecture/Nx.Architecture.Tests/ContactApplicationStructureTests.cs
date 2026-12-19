// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>
/// Enforces the contacts application split: room invitations live in their own service, and the
/// add-members access rule lives only in the domain <c>RoomAuthorizer</c>.
/// </summary>
public sealed class ContactApplicationStructureTests
{
    private static string ChatFile(string name) => Path.Combine(RepositoryLayout.Root, "server", "Nx.Application", "Chat", name);

    [Fact]
    public void ContactRelationshipService_HasNoRoomMembershipDependencies()
    {
        string path = ChatFile("ContactRelationshipService.cs");
        int lines = File.ReadLines(path).Count();
        Assert.True(lines <= 360, $"ContactRelationshipService.cs has {lines} lines (max 360).");

        string text = File.ReadAllText(path);
        foreach (string word in new[] { "IRoomStore", "IRoomPreferenceStore", "IRealtimeGroupManager", "AddRoomMembersAsync", "ClearRoomHistoryAsync", "RoomAuthorizer" })
        {
            Assert.DoesNotContain(word, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void RoomInvitationService_HasNoFriendshipOrPrivacyDependencies()
    {
        string path = ChatFile("RoomInvitationService.cs");
        int lines = File.ReadLines(path).Count();
        Assert.True(lines <= 230, $"RoomInvitationService.cs has {lines} lines (max 230).");

        string text = File.ReadAllText(path);
        foreach (string word in new[] { "IFriendshipStore", "IDirectMessagePolicyStore", "ContactsChangeKind.Friend", "ContactsChangeKind.Privacy" })
        {
            Assert.DoesNotContain(word, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void RoomInvitationService_ImplementsOnlyItsInterface()
    {
        Assembly abstractions = RepositoryLayout.Assemblies.Single(pair => pair.Project.AssemblyName == "Nx.Abstractions").Assembly;
        Assembly application = RepositoryLayout.Assemblies.Single(pair => pair.Project.AssemblyName == "Nx.Application").Assembly;

        Type invitations = abstractions.GetTypes().Single(t => t.IsInterface && t.Name == "IRoomInvitationService" && t.Namespace == "Nx.Abstractions.Chat");
        Assert.Equal(2, invitations.GetMethods().Length);
        Assert.Empty(invitations.GetInterfaces());

        Type service = application.GetTypes().Single(t => t.Name == "RoomInvitationService" && t.Namespace == "Nx.Application.Chat");
        Assert.True(service.IsPublic && service.IsSealed);
        Type[] chatInterfaces = [.. service.GetInterfaces().Where(i => i.Namespace == "Nx.Abstractions.Chat")];
        Assert.Equal(invitations, Assert.Single(chatInterfaces));

        Type contactsInterface = abstractions.GetTypes().Single(t => t.IsInterface && t.Name == "IContactRelationshipService");
        Assert.Equal(8, contactsInterface.GetMethods().Length);
        Type contacts = application.GetTypes().Single(t => t.Name == "ContactRelationshipService" && t.Namespace == "Nx.Application.Chat");
        Assert.Contains(contactsInterface, contacts.GetInterfaces());
    }

    [Fact]
    public void AddMembersAccessRule_LivesOnlyInRoomAuthorizer()
    {
        string folder = Path.Combine(RepositoryLayout.Root, "server", "Nx.Application");
        string sep = Path.DirectorySeparatorChar.ToString();
        string[] files =
        [
            .. Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains(sep + "obj" + sep, StringComparison.Ordinal) && !f.Contains(sep + "bin" + sep, StringComparison.Ordinal)),
        ];

        Assert.DoesNotContain(files, f => File.ReadAllText(f).Contains("CanAddMembers(", StringComparison.Ordinal));
        Assert.Contains("ResolveAddMembersAccess(", File.ReadAllText(ChatFile("RoomMembershipService.cs")), StringComparison.Ordinal);
        Assert.Contains("ResolveAddMembersAccess(", File.ReadAllText(ChatFile("RoomInvitationService.cs")), StringComparison.Ordinal);
    }
}
