// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Threading.Tasks;
using Microsoft.JSInterop;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;

namespace Nx.Web.Services;

/// <summary>Watches, draws and saves the files of the library through <c>wwwroot/js/library.js</c>.</summary>
internal sealed class BrowserLibrary : ILibraryScript, IDisposable
{
    private readonly IJSRuntime _js;
    private readonly StorageOptions _options;
    private DotNetObjectReference<Listener>? _listener;

    public BrowserLibrary(IJSRuntime js, StorageOptions options)
    {
        ArgumentNullException.ThrowIfNull(js);
        ArgumentNullException.ThrowIfNull(options);
        _js = js;
        _options = options;
    }

    public Task WatchAsync(string containerId, Action<IReadOnlyList<LibrarySighting>> seen, Action more)
    {
        _listener?.Dispose();
        _listener = DotNetObjectReference.Create(new Listener(seen, more));
        return _js.InvokeVoidAsync("nxLibrary.watch", containerId, _listener).AsTask();
    }

    public async Task UnwatchAsync()
    {
        // Taken before the await: a watch that starts meanwhile has a listener of its own.
        DotNetObjectReference<Listener>? old = _listener;
        _listener = null;
        await _js.InvokeVoidAsync("nxLibrary.unwatch").ConfigureAwait(false);
        old?.Dispose();
    }

    public async Task<bool> PaintAsync(int key, Guid file)
        => await _js.InvokeAsync<bool>("nxLibrary.paint", key, file).ConfigureAwait(false);

    public async Task<(LibraryPicture Result, long Bytes)> LoadAsync(int key, Guid file, string url)
    {
        string[] answer = await _js.InvokeAsync<string[]>("nxLibrary.load", key, file, url, _options.Origin).ConfigureAwait(false);
        return (ToPicture(answer[0]), long.Parse(answer[1], CultureInfo.InvariantCulture));
    }

    public async Task<LibraryPicture> OpenAsync(string elementId, Guid file, string url)
        => ToPicture(await _js.InvokeAsync<string>("nxLibrary.open", elementId, file, url, _options.Origin).ConfigureAwait(false));

    public Task CloseAsync() => _js.InvokeVoidAsync("nxLibrary.close").AsTask();

    public async Task<TransferResult> SaveAsync(string url, string name, string contentType, string fallbackName)
        => await _js.InvokeAsync<string>("nxLibrary.save", url, _options.Origin, name, contentType, fallbackName).ConfigureAwait(false) switch
        {
            "ok" => TransferResult.Done,
            "foreign" => TransferResult.ForeignOrigin,
            "too-large" => TransferResult.TooLarge,
            "stopped" => TransferResult.Stopped,
            _ => TransferResult.Failed,
        };

    public Task ClearAsync() => _js.InvokeVoidAsync("nxLibrary.clear").AsTask();

    public void Dispose()
    {
        _listener?.Dispose();
        _listener = null;
    }

    private static LibraryPicture ToPicture(string answer)
        => answer switch
        {
            "ok" => LibraryPicture.Drawn,
            "unreadable" or "too-large" => LibraryPicture.Unreadable,
            "foreign" => LibraryPicture.ForeignOrigin,
            "stopped" => LibraryPicture.Stopped,
            _ => LibraryPicture.Failed,
        };

    /// <summary>What the script calls when cards come into view or leave it, and at the end of the cards.</summary>
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods)]
    internal sealed class Listener
    {
        private readonly Action<IReadOnlyList<LibrarySighting>> _seen;
        private readonly Action _more;

        public Listener(Action<IReadOnlyList<LibrarySighting>> seen, Action more)
        {
            _seen = seen;
            _more = more;
        }

        // [key, file, "1" for on screen] each.
        [JSInvokable]
        public void OnTiles(string[][] rows)
        {
            List<LibrarySighting> sightings = [];
            foreach (string[] row in rows)
            {
                sightings.Add(new LibrarySighting(
                    int.Parse(row[0], CultureInfo.InvariantCulture),
                    Guid.TryParse(row[1], out Guid file) ? file : Guid.Empty,
                    row[2] == "1"));
            }

            _seen(sightings);
        }

        [JSInvokable]
        public void OnMore() => _more();
    }
}
