// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading.Tasks;
using Microsoft.JSInterop;
using Nx.Web.ViewModels.Abstractions;

namespace Nx.Web.Services;

/// <summary>
/// <see cref="IServerKeyStore"/> over <c>wwwroot/js/session.js</c>: the confirmed 64-hex public key in <c>localStorage</c>.
/// Nothing else (no password, no message text) is stored.
/// </summary>
internal sealed class BrowserServerKeyStore(IJSRuntime js) : IServerKeyStore
{
    public async ValueTask<string?> GetAsync(string serverKey)
    {
        try
        {
            return await js.InvokeAsync<string?>("nxSession.getServerKey", serverKey).ConfigureAwait(false);
        }
        catch (JSException)
        {
            return null;
        }
    }

    public async ValueTask<bool> SaveAsync(string serverKey, string publicKeyHex)
    {
        try
        {
            return await js.InvokeAsync<bool>("nxSession.setServerKey", serverKey, publicKeyHex).ConfigureAwait(false);
        }
        catch (JSException)
        {
            return false;
        }
    }

    public async ValueTask ForgetAsync(string serverKey)
    {
        try
        {
            await js.InvokeVoidAsync("nxSession.removeServerKey", serverKey).ConfigureAwait(false);
        }
        catch (JSException)
        {
            // Storage blocked: nothing to forget.
        }
    }
}
