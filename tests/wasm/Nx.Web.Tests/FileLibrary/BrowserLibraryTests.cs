// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Microsoft.JSInterop;
using Nx.Web.Services;
using Nx.Web.ViewModels.Configuration;
using Xunit;

namespace Nx.Web.Tests.FileLibrary;

/// <summary>The listener that the script of the library calls back into.</summary>
public sealed class BrowserLibraryTests
{
    [Fact]
    public async Task AnUnwatchThatEndsLate_LeavesTheListenerOfAWatchStartedMeanwhile()
    {
        HeldJs js = new();
        using BrowserLibrary library = new(js, new StorageOptions());
        await library.WatchAsync("files-page", static _ => { }, static () => { }).ConfigureAwait(true);

        Task unwatching = library.UnwatchAsync();
        await library.WatchAsync("files-page", static _ => { }, static () => { }).ConfigureAwait(true);
        js.Unwatched.SetResult();
        await unwatching.ConfigureAwait(true);

        // A disposed reference throws here.
        Assert.NotNull(js.Listener!.Value);
    }

    private sealed class HeldJs : IJSRuntime
    {
        public TaskCompletionSource Unwatched { get; } = new();

        public DotNetObjectReference<BrowserLibrary.Listener>? Listener { get; private set; }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            if (identifier == "nxLibrary.watch")
            {
                this.Listener = (DotNetObjectReference<BrowserLibrary.Listener>)args![1]!;
            }

            return identifier == "nxLibrary.unwatch" ? this.HoldAsync<TValue>() : ValueTask.FromResult(default(TValue)!);
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
            => this.InvokeAsync<TValue>(identifier, args);

        private async ValueTask<TValue> HoldAsync<TValue>()
        {
            await this.Unwatched.Task.ConfigureAwait(false);
            return default!;
        }
    }
}
