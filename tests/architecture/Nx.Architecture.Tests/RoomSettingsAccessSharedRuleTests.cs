// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Nx.Contracts.Common;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins that room-settings authorization is one shared rule and the organization flag is never derived on the client.</summary>
public sealed class RoomSettingsAccessSharedRuleTests
{
    private static string Source(params string[] parts)
        => File.ReadAllText(Path.Combine([RepositoryLayout.Root, .. parts]));

    [Fact]
    public void OrganizationAdminChanged_IsAbstractSessionEvent_RaisedAndSubscribed()
    {
        string port = Source("ui", "Nx.UI.Core", "Abstractions", "IAccountWorkspaceSession.cs");
        Assert.Contains("event Action<bool>? OrganizationAdminChanged;", port, StringComparison.Ordinal);
        Assert.DoesNotContain("OrganizationAdminChanged =>", port, StringComparison.Ordinal);
        Assert.DoesNotContain("OrganizationAdminChanged {", port, StringComparison.Ordinal);

        string session = Source("app", "Nx.Shell", "Services", "SocketWorkspaceSession.Connection.cs");
        string pushBody = Body(session, "private void OnOrganizationAdminPush(");
        Assert.Contains("OrganizationAdminChanged?.Invoke(", pushBody, StringComparison.Ordinal);

        string workspace = Source("ui", "Nx.UI.ViewModels", "Workspace", "WorkspaceViewModel.cs");
        Assert.Contains("_session.OrganizationAdminChanged +=", workspace, StringComparison.Ordinal);
        Assert.Contains("_session.OrganizationAdminChanged -=", workspace, StringComparison.Ordinal);
        string handler = Body(workspace, "private void OnSessionOrganizationAdminChanged(");
        Assert.Contains("SharingBlocked.Refresh()", handler, StringComparison.Ordinal);

        string omnichannel = Source("ui", "Nx.UI.ViewModels", "Workspace", "WorkspaceViewModel.Omnichannel.cs");
        Assert.DoesNotContain("SharingBlocked", omnichannel, StringComparison.Ordinal);
    }

    private static string Body(string source, string signature)
    {
        int start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature);
        int next = source.IndexOf("\n    private ", start + signature.Length, StringComparison.Ordinal);
        int nextPublic = source.IndexOf("\n    public ", start + signature.Length, StringComparison.Ordinal);
        int end = new[] { next, nextPublic, source.Length }.Where(i => i >= 0).Min();
        return source[start..end];
    }

    [Fact]
    public void RoomAuthorizer_DelegatesToSharedRule()
    {
        string source = Source("server", "Nx.Domain", "Chat", "RoomAuthorizer.cs");
        int start = source.IndexOf("public static bool CanManageRoomSettings(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        int end = source.IndexOf("/// <summary>", start, StringComparison.Ordinal);
        string body = source[start..end];

        Assert.Contains("RoomSettingsAccess.CanManage(", body, StringComparison.Ordinal);
        Assert.DoesNotContain("return membership", body, StringComparison.Ordinal);
        Assert.DoesNotContain("||", body, StringComparison.Ordinal);
        Assert.DoesNotContain("if (room.Kind", body, StringComparison.Ordinal);
    }

    [Fact]
    public void RoomSharingBlockedViewModel_UsesSharedRule()
    {
        string source = Source("ui", "Nx.UI.ViewModels", "Workspace", "RoomSharingBlockedViewModel.cs");
        Assert.Contains("RoomSettingsAccess.CanManage(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ConversationKind.Direct || _canManage()", source, StringComparison.Ordinal);
    }

    [Fact]
    public void RoomSettingsAccess_IsStaticWithSingleFourBoolMethod()
    {
        Type type = typeof(RoomSettingsAccess);
        Assert.Equal("Nx.Contracts.Common", type.Assembly.GetName().Name);
        Assert.True(type.IsAbstract && type.IsSealed);

        MethodInfo method = Assert.Single(type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly));
        Assert.Equal(typeof(bool), method.ReturnType);
        Assert.Equal(4, method.GetParameters().Length);
        Assert.All(method.GetParameters(), p => Assert.Equal(typeof(bool), p.ParameterType));
    }

    [Fact]
    public void ClientNeverDerivesOrganizationAdminFromRoleSlugs_ServerComputesFlag()
    {
        string[][] files =
        [
            ["ui", "Nx.UI.Core", "Models", "ServerAccountDescriptor.cs"],
            ["ui", "Nx.UI.ViewModels", "Workspace", "RoomSharingBlockedViewModel.cs"],
            ["ui", "Nx.UI.ViewModels", "Workspace", "RoomActionsViewModel.cs"],
        ];
        foreach (string[] file in files)
        {
            string source = Source(file);
            Assert.DoesNotContain("\"owner\"", source, StringComparison.Ordinal);
            Assert.DoesNotContain("\"admin\"", source, StringComparison.Ordinal);
            Assert.DoesNotContain("RoleSlugs", source, StringComparison.Ordinal);
        }

        Assert.Contains("IsOrganizationAdminOrOwner", Source("server", "Nx.Handlers", "Internal", "IdentityWireMapper.cs"), StringComparison.Ordinal);
        Assert.Contains("IsOrganizationAdmin =", Source("server", "Nx.Handlers", "Realtime", "SessionRealtimeControl.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void WorkspaceViewModel_PartialSetIsUnchanged()
    {
        string[] expected =
        [
            "WorkspaceViewModel.Avatars.cs",
            "WorkspaceViewModel.Composer.cs",
            "WorkspaceViewModel.Connection.cs",
            "WorkspaceViewModel.Contacts.cs",
            "WorkspaceViewModel.Details.cs",
            "WorkspaceViewModel.Modals.cs",
            "WorkspaceViewModel.Omnichannel.cs",
            "WorkspaceViewModel.RoomModals.cs",
            "WorkspaceViewModel.Sidebar.cs",
            "WorkspaceViewModel.Timeline.cs",
            "WorkspaceViewModel.cs",
        ];
        string[] actual = [.. Directory
            .GetFiles(Path.Combine(RepositoryLayout.Root, "ui", "Nx.UI.ViewModels", "Workspace"), "WorkspaceViewModel*.cs")
            .Select(Path.GetFileName)
            .OfType<string>()
            .Order(StringComparer.Ordinal)];

        Assert.Equal(expected, actual);
    }
}
