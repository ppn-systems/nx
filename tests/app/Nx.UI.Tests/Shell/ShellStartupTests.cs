// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading.Tasks;
using Nx.UI.Core.Localization;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Xunit;

namespace Nx.UI.Tests.Shell;

public sealed class ShellStartupTests
{
    private static AppShellViewModel CreateShell()
        => new(
            new FakeSynchronousUIDispatcher(),
            new FakeServerConnectionGateway(),
            new LocalizationService(),
            new FakeUserPreferencesStore(),
            new FakeStorageUsageService(null),
            new FakeStartupRegistrationService(),
            new FakeNotificationSoundPlayer(),
            new FakeScreenCaptureService(),
            new FakeClipboardService(),
            new FakeFilePickerService());

    [Fact]
    public async Task NewShell_StartsOnChooseServerWithNoWorkspace()
    {
        AppShellViewModel shell = CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            Assert.True(shell.IsShowingChooseServer);
            Assert.Null(shell.ActiveWorkspace);
            Assert.Empty(shell.Servers);
        }
    }
}
