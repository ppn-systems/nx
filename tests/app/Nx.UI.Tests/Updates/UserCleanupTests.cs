// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using Nx.Install.Application;
using Nx.Install.Domain;
using Xunit;

namespace Nx.UI.Tests.Updates;

public sealed class UserCleanupTests : IDisposable
{
    private readonly InstallerMachine _machine = new();

    public void Dispose() => _machine.Dispose();

    [Fact]
    public void AfterInstall_RemovesThePerUserInstallationAndPointsStartupAtTheNewPlace()
    {
        _machine.Installed();
        _ = _machine.Write(Path.Combine(_machine.Locations.EarlierUserDirectory, "Nx.exe"), "earlier");
        _machine.UserEntry = true;
        string staged = _machine.Write("lad/updates/a.zip", "zip");
        string data = _machine.Write(Path.Combine(_machine.Locations.UserDataDirectory, "chat.db"), "data");
        string self = _machine.Write(Path.Combine(_machine.Locations.EarlierUserDirectory, $"setup-{Guid.NewGuid():N}.exe"), "self");

        this.Cleanup(self).AfterInstall(new InstallCommand(InstallOperation.ApplyStaged) { StagedZipPath = staged });

        Assert.False(Directory.Exists(_machine.Locations.EarlierUserDirectory));
        Assert.False(File.Exists(staged));
        Assert.True(File.Exists(data));
        Assert.Contains($"remove user entry {_machine.Brand.Slug}", _machine.Calls);
        Assert.Contains("remove shortcuts allUsers=False", _machine.Calls);
        Assert.Contains($"startup {_machine.Brand.StartupWindowsFile} {_machine.Locations.ApplicationPath}", _machine.Calls);

        // The running installer was moved out before its folder was deleted.
        string moved = Assert.Single(Directory.GetFiles(Path.GetTempPath(), "*-" + Path.GetFileName(self)));
        File.Delete(moved);
    }

    [Fact]
    public void AfterInstall_WithoutAnEarlierInstallation_LeavesTheUsersShortcutsAlone()
    {
        _machine.Installed();

        this.Cleanup().AfterInstall(new InstallCommand(InstallOperation.Install));

        Assert.DoesNotContain("remove shortcuts allUsers=False", _machine.Calls);
    }

    [Fact]
    public void AfterInstall_ThatDidNotPlaceTheApp_RemovesNothing()
    {
        string earlier = _machine.Write(Path.Combine(_machine.Locations.EarlierUserDirectory, "Nx.exe"), "earlier");

        this.Cleanup().AfterInstall(new InstallCommand(InstallOperation.Install));

        Assert.True(File.Exists(earlier));
        Assert.Empty(_machine.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AfterUninstall_DeletesTheDataOnlyWhenAsked(bool deleteData)
    {
        string data = _machine.Write(Path.Combine(_machine.Locations.UserDataDirectory, "chat.db"), "data");

        this.Cleanup().AfterUninstall(deleteData);

        Assert.Equal(!deleteData, File.Exists(data));
        Assert.Contains($"startup removed {_machine.Brand.StartupWindowsFile}", _machine.Calls);
        Assert.Contains("setup language forgotten", _machine.Calls);
    }

    private UserCleanup Cleanup(string? self = null) =>
        new(_machine.Brand, _machine.Locations, _machine, _machine, _machine, _machine, self);
}
