// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using Xunit;

namespace Nx.Architecture.Tests;

/// <summary>Pins that the organization-admin flag is computed by the server and never derived on the client.</summary>
public sealed class RoomSettingsAccessSharedRuleTests
{
    private static string Source(params string[] parts)
        => File.ReadAllText(Path.Combine([RepositoryLayout.Root, .. parts]));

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
}
