// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Shell.Platform.Files;
using Nx.Shell.Platform.Files.Abstractions;
using Nx.Shell.Services.Storage;
using Nx.UI.Core.Platform.Abstractions;
using Xunit;

namespace Nx.UI.Tests.Platform;

/// <summary>The shared part of opening and saving on a phone, over a fake of the head.</summary>
public sealed class PhoneFileHandoffTests : IDisposable
{
    private const string ScopeA = "0123456789abcdef";
    private const string ScopeB = "fedcba9876543210";

    private readonly FakeHandoff _handoff = new(Path.Combine(Path.GetTempPath(), "nx-465-" + Guid.NewGuid().ToString("N")));
    private readonly IFilePickerService _pickers = Substitute.For<IFilePickerService>();

    public void Dispose()
    {
        if (Directory.Exists(_handoff.CopiesDirectory))
        {
            Directory.Delete(_handoff.CopiesDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task Save_WithADownloadsFolder_UsesIt_AndShowsNoDialog()
    {
        PhoneFilePickerService phone = new(_pickers, _handoff);

        Assert.Equal(string.Empty, await phone.SaveFileWithPathAsync("../../a/plan.pdf", [1]).ConfigureAwait(true));
        Assert.True(await phone.SaveFileAsync("plan.pdf", [1]).ConfigureAwait(true));

        Assert.Equal(["plan.pdf", "plan.pdf"], _handoff.Downloads);
        _ = _pickers.DidNotReceiveWithAnyArgs().SaveFileWithPathAsync(default!, default!, default);
    }

    [Theory]
    [InlineData("/picked/plan.pdf", "")]
    [InlineData(null, null)]
    public async Task Save_WithoutADownloadsFolder_AsksWithTheDialog_AndCancelledIsNotSaved(string? answer, string? expected)
    {
        _handoff.HasDownloads = false;
        _ = _pickers.SaveFileWithPathAsync("plan.pdf", Arg.Any<byte[]>(), Arg.Any<CancellationToken>()).Returns(answer);
        PhoneFilePickerService phone = new(_pickers, _handoff);

        Assert.Equal(expected, await phone.SaveFileWithPathAsync("plan.pdf", [1]).ConfigureAwait(true));
        Assert.Equal(expected is not null, await phone.SaveFileAsync("plan.pdf", [1]).ConfigureAwait(true));
    }

    [Fact]
    public async Task Phone_HasNoFileManager_AndStartsNoApp_ForASavedPath()
    {
        PhoneFilePickerService phone = new(_pickers, _handoff);

        Assert.True(phone.IsHandheld);
        Assert.False(await phone.RevealInFileManagerAsync("x").ConfigureAwait(true));
        Assert.False(await phone.OpenInDefaultAppAsync("x").ConfigureAwait(true));
        Assert.False(new DesktopFilePickerService(() => null).IsHandheld);
    }

    [Theory]
    [InlineData("app.apk", false)]
    [InlineData("APP.APK. ", false)]
    [InlineData("report.ap\u212A", false)]
    [InlineData("bundle.ap\u212As", false)]
    [InlineData("bundle.xapk", false)]
    [InlineData("profile.mobileconfig", false)]
    [InlineData("run.sh", false)]
    [InlineData("setup.exe", false)]
    [InlineData("plan.pdf", true)]
    [InlineData("clip.mp4", true)]
    public void MayOpen_RefusesWhatCanInstallOrRun(string fileName, bool expected)
        => Assert.Equal(expected, new PhoneFilePickerService(_pickers, _handoff).MayOpen(fileName));

    [Fact]
    public async Task Copies_AreOneFolderPerAccount_AndAreSweptAtSignOutAndStart()
    {
        VideoPlaybackService copies = VideoPlaybackService.CreateForPhone(_handoff);

        Assert.True(await copies.ForScope(ScopeA).OpenAsync(Guid.NewGuid(), "a.pdf", [1]).ConfigureAwait(true));
        Assert.True(await copies.ForScope(ScopeB).OpenAsync(Guid.NewGuid(), "b.pdf", [2]).ConfigureAwait(true));
        Assert.StartsWith(Path.Combine(_handoff.CopiesDirectory, ScopeA) + Path.DirectorySeparatorChar, _handoff.Opened[0], StringComparison.Ordinal);
        Assert.StartsWith(Path.Combine(_handoff.CopiesDirectory, ScopeB) + Path.DirectorySeparatorChar, _handoff.Opened[1], StringComparison.Ordinal);

        copies.ForScope(ScopeA).SweepTemporaryCopies();

        Assert.False(File.Exists(_handoff.Opened[0]));
        Assert.True(File.Exists(_handoff.Opened[1]));

        VideoPlaybackService.CreateForPhone(_handoff).SweepAllScopes();

        Assert.False(File.Exists(_handoff.Opened[1]));
    }

    [Fact]
    public async Task ASignOutWhileAFileIsOnItsWay_LeavesNoCopy()
    {
        VideoPlaybackService copies = VideoPlaybackService.CreateForPhone(_handoff);
        IVideoPlaybackService before = copies.ForScope(ScopeA);

        copies.ForScope(ScopeA).SweepTemporaryCopies();
        _ = await before.OpenAsync(Guid.NewGuid(), "a.pdf", [1]).ConfigureAwait(true);

        Assert.Empty(_handoff.Opened);
        Assert.False(Directory.Exists(Path.Combine(_handoff.CopiesDirectory, ScopeA)));

        // Signing in again serves files again.
        Assert.True(await copies.ForScope(ScopeA).OpenAsync(Guid.NewGuid(), "a.pdf", [1]).ConfigureAwait(true));
        _ = Assert.Single(_handoff.Opened);
    }

    [Fact]
    public async Task ASignOutOnceTheCopyIsWritten_ShowsNothingAndRemovesIt()
    {
        VideoPlaybackService copies = VideoPlaybackService.CreateForPhone(_handoff);
        copies.CopyWritten = () => copies.ForScope(ScopeA).SweepTemporaryCopies();

        _ = await copies.ForScope(ScopeA).OpenAsync(Guid.NewGuid(), "a.pdf", [1]).ConfigureAwait(true);

        Assert.Empty(_handoff.Opened);
        Assert.False(Directory.Exists(_handoff.CopiesDirectory)
            && Directory.GetFiles(_handoff.CopiesDirectory, "*", SearchOption.AllDirectories).Length > 0);
    }

    [Fact]
    public async Task Choose_WithoutAHandoff_KeepsTheDesktopServices()
    {
        VideoPlaybackService desktop = new(_handoff.CopiesDirectory, (_, _) => Task.FromResult(true));

        (IFilePickerService files, VideoPlaybackService copies) = PhoneFileServices.Choose(_pickers, desktop, null);

        Assert.Same(_pickers, files);
        Assert.Same(desktop, copies);
        await Task.CompletedTask.ConfigureAwait(true);
    }

    [Fact]
    public async Task Choose_WithAHandoff_TakesThePhonesServices_AndSweepsWhatARunLeft()
    {
        _ = await VideoPlaybackService.CreateForPhone(_handoff).ForScope(ScopeA).OpenAsync(Guid.NewGuid(), "a.pdf", [1]).ConfigureAwait(true);
        VideoPlaybackService desktop = new(Path.Combine(_handoff.CopiesDirectory, "desktop"), (_, _) => Task.FromResult(false));

        (IFilePickerService files, VideoPlaybackService copies) = PhoneFileServices.Choose(_pickers, desktop, _handoff);

        Assert.True(files.IsHandheld);
        Assert.False(File.Exists(_handoff.Opened[0]));
        Assert.True(await copies.ForScope(ScopeA).OpenAsync(Guid.NewGuid(), "b.pdf", [1]).ConfigureAwait(true));
        Assert.StartsWith(Path.Combine(_handoff.CopiesDirectory, ScopeA), _handoff.Opened[1], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("tool.apk", true)]
    [InlineData("plan.pdf", false)]
    public async Task ACopyNothingShows_OrAPackage_IsRemovedAtOnce(string fileName, bool appExists)
    {
        _handoff.AppExists = appExists;
        VideoPlaybackService copies = VideoPlaybackService.CreateForPhone(_handoff);

        Assert.False(await copies.ForScope(ScopeA).OpenAsync(Guid.NewGuid(), fileName, [1]).ConfigureAwait(true));

        Assert.Equal(appExists ? 0 : 1, _handoff.Opened.Count);
        Assert.Empty(Directory.GetFiles(_handoff.CopiesDirectory, "*", SearchOption.AllDirectories));
    }

    private sealed class FakeHandoff(string directory) : IPhoneFileHandoff
    {
        public string CopiesDirectory => directory;

        public bool AppExists { get; set; } = true;

        public bool HasDownloads { get; set; } = true;

        public List<string> Opened { get; } = [];

        public List<string> Downloads { get; } = [];

        public Task<bool> OpenAsync(string copyPath, CancellationToken ct)
        {
            this.Opened.Add(copyPath);
            return Task.FromResult(this.AppExists);
        }

        public Task<bool> TrySaveToDownloadsAsync(string fileName, byte[] data, CancellationToken ct)
        {
            if (this.HasDownloads)
            {
                this.Downloads.Add(fileName);
            }

            return Task.FromResult(this.HasDownloads);
        }
    }
}
