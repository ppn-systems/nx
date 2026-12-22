// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading.Tasks;
using Microsoft.JSInterop;
using Nx.Web.ViewModels.Abstractions;

namespace Nx.Web.Services;

/// <summary>
/// <see cref="IServerChoiceStore"/> over <c>wwwroot/js/session.js</c>: the typed server URL in <c>localStorage</c>.
/// It is an address, not a secret; nothing else is stored.
/// </summary>
internal sealed class BrowserServerChoiceStore(IJSRuntime js) : IServerChoiceStore
{
    public async ValueTask<string?> GetAsync()
    {
        try
        {
            return await js.InvokeAsync<string?>("nxSession.getServer").ConfigureAwait(false);
        }
        catch (JSException)
        {
            return null;
        }
    }

    public async ValueTask<bool> SaveAsync(string webSocketUrl)
    {
        try
        {
            return await js.InvokeAsync<bool>("nxSession.setServer", webSocketUrl).ConfigureAwait(false);
        }
        catch (JSException)
        {
            return false;
        }
    }

    public async ValueTask ClearAsync()
    {
        try
        {
            await js.InvokeVoidAsync("nxSession.removeServer").ConfigureAwait(false);
        }
        catch (JSException)
        {
            // Storage blocked: nothing to clear.
        }
    }
}
