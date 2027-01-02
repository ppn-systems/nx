// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Microsoft.Extensions.Time.Testing;
using Nx.Shell.Platform.ContentProtection;
using Nx.Shell.Platform.ContentProtection.Abstractions;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Platform;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "The fixture owns and disposes the shell and the fake session.")]
[Collection("Headless")]
public sealed class ContentProtectionTests
{
    private const nint Handle = 42;

    private sealed class RecordingService : IContentProtectionService
    {
        public List<(bool IsProtected, string Cover)> Calls { get; } = [];

        public ContentProtectionLevel Level => ContentProtectionLevel.Enforced;

        public void SetProtected(bool isProtected, string coverText) => this.Calls.Add((isProtected, coverText));
    }

    private sealed class FakeExclusion : IWindowCaptureExclusion
    {
        public List<(nint Handle, bool Exclude)> Calls { get; } = [];

        public ContentProtectionLevel Level => ContentProtectionLevel.Enforced;

        public bool TrySet(nint nativeHandle, bool exclude)
        {
            this.Calls.Add((nativeHandle, exclude));
            return true;
        }
    }

    [Fact]
    public void Host_SetServiceAfterApply_ReappliesStoredState()
    {
        IContentProtectionService original = ContentProtectionHost.Service;
        try
        {
            ContentProtectionHost.Apply(true, "cover");
            RecordingService late = new();

            ContentProtectionHost.Service = late;

            Assert.Equal([(true, "cover")], late.Calls);
        }
        finally
        {
            ContentProtectionHost.Apply(false, string.Empty);
            ContentProtectionHost.Service = original;
        }
    }

    [Fact]
    public void Host_ApplyFalse_RestoresUnprotected()
    {
        IContentProtectionService original = ContentProtectionHost.Service;
        try
        {
            RecordingService service = new();
            ContentProtectionHost.Service = service;

            ContentProtectionHost.Apply(true, "cover");
            ContentProtectionHost.Apply(false, "cover");

            Assert.Equal((false, "cover"), service.Calls[^1]);
        }
        finally
        {
            ContentProtectionHost.Apply(false, string.Empty);
            ContentProtectionHost.Service = original;
        }
    }

    [Fact]
    public async Task Binder_ProtectedRoomOpen_AppliesTrueWithCoverText()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        await using (f.ConfigureAwait(true))
        {
            await f.Workspace.SelectRoomAsync(f.BlockedRoomId).ConfigureAwait(true);

            Assert.Equal((true, f.Shell.L.SharingBlockedCoverText), f.Calls[^1]);
            Assert.False(string.IsNullOrEmpty(f.Calls[^1].Cover));
        }
    }

    [Fact]
    public async Task Binder_SwitchToUnprotectedRoom_AppliesFalse()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        await using (f.ConfigureAwait(true))
        {
            await f.Workspace.SelectRoomAsync(f.BlockedRoomId).ConfigureAwait(true);

            await f.Workspace.SelectRoomAsync(f.OpenRoomId).ConfigureAwait(true);

            Assert.False(f.Calls[^1].IsProtected);
        }
    }

    [Fact]
    public async Task Binder_ActiveWorkspaceCleared_AppliesFalse()
    {
        Fixture f = await Fixture.CreateAsync().ConfigureAwait(true);
        await using (f.ConfigureAwait(true))
        {
            await f.Workspace.SelectRoomAsync(f.BlockedRoomId).ConfigureAwait(true);
            Assert.True(f.Calls[^1].IsProtected);

            f.Shell.ActiveWorkspace = null;

            Assert.False(f.Calls[^1].IsProtected);
        }
    }

    [Fact]
    public async Task DesktopService_WindowHandleDescriptorNotHwndOrNsWindow_DoesNotCallExclusion()
    {
        bool applied = await SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                FakeExclusion exclusion = new();
                static Window? None() => null;
                DesktopContentProtectionService noWindow = new(None, exclusion);
                DesktopContentProtectionService x11 = new(static () => ("XID", Handle), exclusion, static a => a());

                noWindow.SetProtected(true, "cover");
                x11.SetProtected(true, "cover");

                Assert.Empty(exclusion.Calls);
                return true;
            },
            CancellationToken.None);

        Assert.True(applied);
    }

    [Fact]
    public void DesktopService_HwndDescriptor_CallsExclusionWithHandleAndFlag()
    {
        FakeExclusion exclusion = new();
        DesktopContentProtectionService service = new(static () => ("HWND", Handle), exclusion, static a => a());

        service.SetProtected(true, "cover");
        service.SetProtected(false, "cover");

        Assert.Equal([(Handle, true), (Handle, false)], exclusion.Calls);
    }

    [Fact]
    public void DesktopService_NSWindowDescriptor_CallsExclusion()
    {
        FakeExclusion exclusion = new();
        DesktopContentProtectionService service = new(static () => ("NSWindow", Handle), exclusion, static a => a());

        service.SetProtected(true, "cover");

        Assert.Equal([(Handle, true)], exclusion.Calls);
    }

    [Fact]
    public void WindowsCaptureExclusion_OnNonWindows_ReportsUnsupported()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        WindowsCaptureExclusion exclusion = new();

        Assert.Equal(ContentProtectionLevel.Unsupported, exclusion.Level);
        Assert.False(exclusion.TrySet(Handle, true));
    }

    [Fact]
    public void MacCaptureExclusion_OnNonMac_ReportsUnsupported()
    {
        if (OperatingSystem.IsMacOS())
        {
            return;
        }

        Assert.Equal(ContentProtectionLevel.Unsupported, new MacCaptureExclusion().Level);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly FakeWorkspaceSession _session;

        private Fixture(AppShellViewModel shell, FakeWorkspaceSession session, Guid blocked, Guid open)
        {
            this.Shell = shell;
            _session = session;
            this.BlockedRoomId = blocked;
            this.OpenRoomId = open;
        }

        public AppShellViewModel Shell { get; }

        public WorkspaceViewModel Workspace => this.Shell.ActiveWorkspace!;

        public Guid BlockedRoomId { get; }

        public Guid OpenRoomId { get; }

        public List<(bool IsProtected, string Cover)> Calls { get; } = [];

        public static async Task<Fixture> CreateAsync()
        {
            FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
            AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time, startInWorkspace: false);
            FakeWorkspaceSession session = new(time);
            IReadOnlyList<ConversationRoomItem> rooms = await session.LoadRoomsAsync().ConfigureAwait(true);
            List<ConversationRoomItem> internalRooms = [.. rooms.Where(static r => r.Section == WorkspaceSection.InternalChat)];
            Guid blocked = internalRooms[0].RoomId;
            Guid open = internalRooms[1].RoomId;
            _ = await session.RoomManagement.SetRoomSharingBlockedAsync(blocked, true).ConfigureAwait(true);
            await shell.AttachSessionAsync(session).ConfigureAwait(true);
            Fixture f = new(shell, session, blocked, open);
            _ = new ContentProtectionBinder(shell, (p, c) => f.Calls.Add((p, c)));
            return f;
        }

        public async ValueTask DisposeAsync()
        {
            await this.Shell.DisposeAsync().ConfigureAwait(true);
            await _session.DisposeAsync().ConfigureAwait(true);
        }
    }
}
