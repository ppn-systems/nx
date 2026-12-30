// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Nx.Install.Application;
using Nx.Install.Domain;

namespace Nx.Install.Presentation;

/// <summary>A start without a console: a window that cannot be shown is said in a message, never nothing.</summary>
internal static class WindowStartup
{
    /// <summary>
    /// A second setup window: the open one is shown. An update that arrives here has already had the app shut down, so
    /// it says why nothing happens and starts the app again, once the closing one has ended.
    /// </summary>
    internal static async Task<int> SecondAsync(
        InstallCommand command,
        SetupStrings strings,
        Action<string> tell,
        Action showOpenWindow,
        Func<int, Task> waitForExit,
        Func<Task> startApp)
    {
        showOpenWindow();
        if (command.Operation != InstallOperation.ApplyStaged)
        {
            return WorkerChannel.Succeeded;
        }

        return await TellAndStartAgainAsync(command, strings.SetupAlreadyOpen, tell, waitForExit, startApp).ConfigureAwait(false);
    }

    /// <summary>
    /// A setup that does nothing says why. An update has already had the app shut down, so the app is started again,
    /// once the closing one has ended.
    /// </summary>
    internal static async Task<int> TellAndStartAgainAsync(
        InstallCommand command,
        string message,
        Action<string> tell,
        Func<int, Task> waitForExit,
        Func<Task> startApp)
    {
        tell(message);
        if (command.Operation != InstallOperation.ApplyStaged)
        {
            return WorkerChannel.Failed;
        }

        if (command.WaitPid > 0)
        {
            await waitForExit(command.WaitPid).ConfigureAwait(false);
        }

        await startApp().ConfigureAwait(false);
        return WorkerChannel.Failed;
    }

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Every failure of the start is told to the user.")]
    internal static int Run(Func<int> open, SetupStrings strings, Action<string> tell)
    {
        try
        {
            return open();
        }
        catch (Exception ex)
        {
            tell(strings.CannotOpen(ex.Message));
            return WorkerChannel.Failed;
        }
    }
}
