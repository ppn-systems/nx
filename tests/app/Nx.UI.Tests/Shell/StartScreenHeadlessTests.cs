// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Components.Views.Onboarding;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Xunit;

namespace Nx.UI.Tests.Shell;

/// <summary>While a stored account is brought back, the start screen stands: no sign-in form in between.</summary>
[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "The shell disposes the sessions it attaches.")]
public sealed class StartScreenHeadlessTests
{
    [Theory]
    [InlineData(360)]
    [InlineData(1320)]
    public Task ASignedInStart_NeverBuildsTheForm(int width)
        => RunAsync(width, ["first"], async (view, shell, restores) =>
        {
            Assert.True(Shown<StartScreenView>(view));
            Assert.Empty(view.GetLogicalDescendants().OfType<ChooseServerView>());

            restores["first"].SetResult(new AccountRestore(AccountRestoreStatus.Restored, new FakeWorkspaceSession()));
            await UntilAsync(() => shell.ActiveWorkspace is not null).ConfigureAwait(true);

            Assert.True(shell.IsShowingWorkspace);
            Assert.False(Shown<StartScreenView>(view));
            Assert.Empty(view.GetLogicalDescendants().OfType<ChooseServerView>());
        });

    [Fact]
    public Task NoStoredAccount_ShowsTheForm()
        => RunAsync(1320, [], async (view, shell, _) =>
        {
            await UntilAsync(() => !shell.IsStarting).ConfigureAwait(true);

            Assert.True(Shown<ChooseServerView>(view));
            Assert.False(Shown<StartScreenView>(view));
        });

    [Fact]
    public Task AFirstAccountThatNeedsASignIn_ShowsTheForm_WithoutWaitingForTheSecond()
        => RunAsync(1320, ["first", "second"], async (view, shell, restores) =>
        {
            Assert.True(Shown<StartScreenView>(view));

            restores["first"].SetResult(new AccountRestore(AccountRestoreStatus.NoStoredSignIn));
            await UntilAsync(() => !shell.IsStarting).ConfigureAwait(true);

            Assert.False(restores["second"].Task.IsCompleted);
            Assert.True(Shown<ChooseServerView>(view));
            restores["second"].SetResult(new AccountRestore(AccountRestoreStatus.NoStoredSignIn));
        });

    [Fact]
    public Task AnActOfTheMember_EndsTheStartScreen()
        => RunAsync(1320, ["first"], (view, shell, restores) =>
        {
            shell.ShowAddServerCommand.Execute(null);
            Pump();

            Assert.True(Shown<ChooseServerView>(view));
            Assert.False(Shown<StartScreenView>(view));
            restores["first"].SetResult(new AccountRestore(AccountRestoreStatus.NoStoredSignIn));
            return Task.CompletedTask;
        });

    private static bool Shown<TView>(AppShellView view)
        where TView : Control
    {
        Pump();
        return view.GetLogicalDescendants().OfType<TView>().Any(static found => found.IsEffectivelyVisible);
    }

    private static void Pump()
    {
        for (int i = 0; i < 4; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        Stopwatch waited = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(10), "The app did not get there.");
            await Task.Delay(5).ConfigureAwait(true);
        }
    }

    // The window is shown after the restore has started, as ShellApplication does.
    private static async Task RunAsync(
        int width,
        string[] accounts,
        Func<AppShellView, AppShellViewModel, Dictionary<string, TaskCompletionSource<AccountRestore>>, Task> body)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                Dictionary<string, TaskCompletionSource<AccountRestore>> restores = accounts.ToDictionary(
                    static key => key,
                    static _ => new TaskCompletionSource<AccountRestore>(TaskCreationOptions.RunContinuationsAsynchronously));
                IServerConnectionGateway gateway = Substitute.For<IServerConnectionGateway, ISessionRestoreGateway>();
                ISessionRestoreGateway restore = (ISessionRestoreGateway)gateway;
                _ = restore.ListStoredAccountsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<string>>(accounts));
                _ = restore.RestoreAccountAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call => restores[call.ArgAt<string>(0)].Task);
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 17, 13, 30, 0, TimeSpan.Zero));
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), time, startInWorkspace: false, connectionGateway: gateway);
                await using (shell.ConfigureAwait(true))
                {
                    Task restoring = shell.RestoreLastSessionAsync();
                    AppShellView view = new() { DataContext = shell };
                    Window window = HeadlessWindows.Track(new Window { Width = width, Height = 720, Content = view });
                    window.Show();
                    try
                    {
                        Pump();
                        await body(view, shell, restores).ConfigureAwait(true);
                        await restoring.ConfigureAwait(true);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
}
