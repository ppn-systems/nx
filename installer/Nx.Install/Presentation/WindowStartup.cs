// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nx.Install.Application;

namespace Nx.Install.Presentation;

/// <summary>A start without a console: a window that cannot be shown is said in a message, never nothing.</summary>
internal static class WindowStartup
{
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
