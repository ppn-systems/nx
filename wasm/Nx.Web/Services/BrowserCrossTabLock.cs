// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.JSInterop;
using Nx.Web.ViewModels.Abstractions;

namespace Nx.Web.Services;

/// <summary>
/// <see cref="ICrossTabLock"/> over <c>navigator.locks</c>; runs the body unlocked when the Web Locks API is missing.
/// </summary>
internal sealed class BrowserCrossTabLock(IJSRuntime js) : ICrossTabLock
{
    public async Task<T> RunExclusiveAsync<T>(string name, Func<Task<T>> body, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(body);
        Runner<T> runner = new(body);
        using DotNetObjectReference<Runner<T>> reference = DotNetObjectReference.Create(runner);
        await js.InvokeVoidAsync("nxSession.withLock", ct, name, reference).ConfigureAwait(false);
        return runner.Result!;
    }

    internal sealed class Runner<T>(Func<Task<T>> body)
    {
        public T? Result { get; private set; }

        [JSInvokable]
        public async Task Run() => this.Result = await body().ConfigureAwait(false);
    }
}
