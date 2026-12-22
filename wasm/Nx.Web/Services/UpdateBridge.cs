// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.JSInterop;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.Services;

/// <summary>
/// Bridge to <c>wwwroot/js/update.js</c>: reports busy flags (so a silent reload waits) and wire-version mismatches.
/// </summary>
internal sealed class UpdateBridge
{
    private readonly IJSRuntime _js;
    private readonly Dictionary<string, bool> _busy = new(StringComparer.Ordinal);

    public UpdateBridge(IJSRuntime js, AdminSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _js = js;
        session.UpdateRequired += () => _ = _js.InvokeVoidAsync("nxUpdate.updateNow", "wire").AsTask();
    }

    /// <summary>Reports whether <paramref name="key"/> currently has typed input or a request in flight.</summary>
    public async Task SetBusyAsync(string key, bool busy)
    {
        if (_busy.TryGetValue(key, out bool previous) && previous == busy)
        {
            return;
        }

        _busy[key] = busy;
        await _js.InvokeVoidAsync("nxUpdate.setBusy", key, busy).ConfigureAwait(false);
    }
}
