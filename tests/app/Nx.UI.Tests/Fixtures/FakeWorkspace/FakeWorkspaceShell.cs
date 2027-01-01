// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Reflection;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Updates;
using Nx.UI.Core.Updates.Abstractions;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.ViewModels.Shell;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

/// <summary>Builds <see cref="AppShellViewModel"/> instances backed by the in-memory doubles.</summary>
internal static class FakeWorkspaceShell
{
    /// <summary>Creates a ready-to-use shell with an optional pre-loaded workspace.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "Ownership of FakeWorkspaceSession transfers to AttachSessionAsync and WorkspaceViewModel.DisposeAsync.")]
    public static AppShellViewModel Create(
        IUIDispatcher dispatcher,
        TimeProvider? time = null,
        bool startInWorkspace = true,
        IServerConnectionGateway? connectionGateway = null,
        LocalizationService? localization = null,
        IUserPreferencesStore? preferencesStore = null,
        IStorageUsageService? storageService = null,
        IStartupRegistrationService? startupService = null,
        INotificationSoundPlayer? notificationService = null,
        IScreenCaptureService? screenCaptureService = null,
        IClipboardService? clipboardService = null,
        TimeSpan? idleLockTimeout = null,
        IFilePickerService? filePickerService = null,
        IVideoPlaybackFactory? videoPlayback = null,
        Func<TimeSpan>? sinceBoot = null,
        IPrivacyNoticeClientSource? privacyNoticeClients = null,
        IPrivacyAckStore? privacyAckStore = null,
        IAppUpdateService? appUpdateService = null,
        string? deviceName = null,
        string? operatingSystem = null)
    {
        LetGoOfEarlierShells();
        AppShellViewModel shell = new(
            dispatcher,
            connectionGateway ?? new FakeServerConnectionGateway(),
            localization ?? new(),
            preferencesStore ?? new FakeUserPreferencesStore(),
            storageService ?? new FakeStorageUsageService(time),
            startupService ?? new FakeStartupRegistrationService(),
            notificationService ?? new FakeNotificationSoundPlayer(),
            screenCaptureService ?? new FakeScreenCaptureService(),
            clipboardService ?? new FakeClipboardService(),
            filePickerService ?? new FakeFilePickerService(),
            time,
            idleLockTimeout,
            videoPlayback: videoPlayback,
            sinceBoot: sinceBoot,
            privacyNoticeClients: privacyNoticeClients,
            privacyAckStore: privacyAckStore,
            appUpdateService: appUpdateService,
            deviceName: deviceName,
            operatingSystem: operatingSystem);

        if (startInWorkspace)
        {
            IWorkspaceSession fake = new FakeWorkspaceSession(time);
            _ = shell.AttachSessionAsync(fake);
        }

        return shell;
    }

    // NullAppUpdateService.Instance lives as long as the process and holds every shell that no test disposed, with its
    // workspaces and views. Dropping its subscribers lets the garbage collector take the shells of finished tests.
    private static void LetGoOfEarlierShells()
        => (typeof(NullAppUpdateService).GetField(nameof(NullAppUpdateService.SnapshotChanged), BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new InvalidOperationException("NullAppUpdateService no longer holds its subscribers in a field."))
            .SetValue(NullAppUpdateService.Instance, null);
}
