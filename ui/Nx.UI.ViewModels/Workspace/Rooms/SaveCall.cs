// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;

namespace Nx.UI.ViewModels.Workspace.Rooms;

/// <summary>
/// Runs a call that stores something on the server. A call that does not answer or throws counts as refused, so the
/// view model shows the saved value and says so instead of ending the client.
/// </summary>
internal static class SaveCall
{
    [SuppressMessage("Design", "CA1031", Justification = "Every failure has the same answer on screen; the exception has no other reader.")]
    internal static async Task<T> RunAsync<T>(Func<Task<T>> call, T onFailure)
    {
        try
        {
            return await call().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return onFailure;
        }
    }
}
