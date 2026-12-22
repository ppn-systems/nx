// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading.Tasks;
using Nx.Shell.Platform;
using Nx.UI.Core.Localization;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Shell;
using Xunit;

namespace Nx.UI.Tests.Shell;

public sealed class ShellStartupTests
{
    private static AppShellViewModel CreateShell(bool withShowcase)
        => new(
            new SynchronousUIDispatcher(),
            new ShowcaseServerConnectionGateway(),
            new LocalizationService(),
            new InMemoryUserPreferencesStore(),
            new SimulatedStorageUsageService(null),
            new InMemoryStartupRegistrationService(),
            new InMemoryNotificationService(),
            new InMemoryScreenCaptureService(),
            new InMemoryClipboardService(),
            new InMemoryFilePickerService(),
            showcaseSessionFactory: withShowcase ? static () => new ShowcaseWorkspaceSession() : null);

    [Fact]
    public async Task NewShell_WithoutShowcaseFactory_StartsOnChooseServerWithNoWorkspace()
    {
        AppShellViewModel shell = CreateShell(withShowcase: false);
        await using (shell.ConfigureAwait(true))
        {
            Assert.True(shell.IsShowingChooseServer);
            Assert.Null(shell.ActiveWorkspace);
            Assert.Empty(shell.Servers);
        }
    }

    [Fact]
    public async Task NewShell_WithoutShowcaseFactory_EnterShowcaseIsUnavailableAndDoesNothing()
    {
        AppShellViewModel shell = CreateShell(withShowcase: false);
        await using (shell.ConfigureAwait(true))
        {
            Assert.False(shell.ChooseServer.IsShowcaseAvailable);
            await shell.ChooseServer.EnterShowcaseCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.Null(shell.ActiveWorkspace);
        }
    }

    [Fact]
    public async Task NewShell_WithShowcaseFactory_EnterShowcaseAttachesWorkspace()
    {
        AppShellViewModel shell = CreateShell(withShowcase: true);
        await using (shell.ConfigureAwait(true))
        {
            Assert.True(shell.ChooseServer.IsShowcaseAvailable);
            await shell.ChooseServer.EnterShowcaseCommand.ExecuteAsync(null).ConfigureAwait(true);
            Assert.NotNull(shell.ActiveWorkspace);
            Assert.False(shell.IsShowingChooseServer);
        }
    }

    [Fact]
    public void ShowcaseHost_SessionFactory_DefaultsToNull() => Assert.Null(ShowcaseHost.SessionFactory);
}
