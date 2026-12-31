// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.JSInterop;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;

namespace Nx.Web.Services;

/// <summary>Moves files through <c>wwwroot/js/transfer.js</c>, the one script that talks to the storage address.</summary>
internal sealed class BrowserFileTransfer : IFileTransfer
{
    private readonly IJSRuntime _js;
    private readonly StorageOptions _options;

    public BrowserFileTransfer(IJSRuntime js, StorageOptions options)
    {
        ArgumentNullException.ThrowIfNull(js);
        ArgumentNullException.ThrowIfNull(options);
        _js = js;
        _options = options;
    }

    public async Task<ChosenFile?> InspectAsync(string inputId, CancellationToken ct = default)
    {
        string[]? file = await _js.InvokeAsync<string[]?>("nxTransfer.inspect", ct, inputId).ConfigureAwait(false);
        return file is [string name, string type, string size]
            ? new ChosenFile(name, type, long.Parse(size, CultureInfo.InvariantCulture))
            : null;
    }

    public async Task<IReadOnlyList<PickedFile>> TakeAsync(string inputId, CancellationToken ct = default)
    {
        string[][] files = await _js.InvokeAsync<string[][]>("nxTransfer.take", ct, inputId).ConfigureAwait(false);
        List<PickedFile> picked = [];
        foreach (string[] file in files)
        {
            picked.Add(new PickedFile(file[0], file[1], file[2], long.Parse(file[3], CultureInfo.InvariantCulture)));
        }

        return picked;
    }

    public Task DropAsync(IReadOnlyList<string> keys, CancellationToken ct = default)
        => _js.InvokeVoidAsync("nxTransfer.drop", ct, keys).AsTask();

    public async Task<TransferResult> UploadAsync(
        string source,
        string url,
        string contentType,
        IReadOnlyDictionary<string, string> headers,
        Action<int>? progress = null,
        CancellationToken ct = default)
    {
        using DotNetObjectReference<ProgressListener>? listener = progress is null ? null : DotNetObjectReference.Create(new ProgressListener(progress));
        return ToResult(await _js
            .InvokeAsync<string>("nxTransfer.upload", ct, source, url, _options.Origin, contentType, headers, listener)
            .ConfigureAwait(false));
    }

    public async Task<(TransferResult Result, string? DataUrl)> ReadImageAsync(string url, CancellationToken ct = default)
    {
        string answer = await _js.InvokeAsync<string>("nxTransfer.image", ct, url, _options.Origin).ConfigureAwait(false);
        return answer.StartsWith("data:", StringComparison.Ordinal) ? (TransferResult.Done, answer) : (ToResult(answer), null);
    }

    public async Task<TransferResult> ShowAsync(string url, string elementId, long maxBytes, CancellationToken ct = default)
        => ToResult(await _js.InvokeAsync<string>("nxTransfer.show", ct, url, _options.Origin, elementId, maxBytes).ConfigureAwait(false));

    public Task ClearAsync(string elementId, CancellationToken ct = default)
        => _js.InvokeVoidAsync("nxTransfer.clear", ct, elementId).AsTask();

    public async Task<TransferResult> SaveAsync(string url, string name, string contentType, string fallbackName, long maxBytes, CancellationToken ct = default)
        => ToResult(await _js
            .InvokeAsync<string>("nxTransfer.save", ct, url, _options.Origin, name, contentType, fallbackName, maxBytes)
            .ConfigureAwait(false));

    public Task ReleaseAsync(CancellationToken ct = default) => _js.InvokeVoidAsync("nxTransfer.release", ct).AsTask();

    public Task StopAsync(TransferGroup group = TransferGroup.All, CancellationToken ct = default)
        => _js.InvokeVoidAsync("nxTransfer.stop", ct, group switch
        {
            TransferGroup.Upload => "upload",
            TransferGroup.Show => "show",
            TransferGroup.Save => "save",
            TransferGroup.All => null,
            _ => null,
        }).AsTask();

    /// <summary>What the script calls while the bytes go up.</summary>
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods)]
    internal sealed class ProgressListener
    {
        private readonly Action<int> _progress;

        public ProgressListener(Action<int> progress) => _progress = progress;

        [JSInvokable]
        public void OnProgress(int percent) => _progress(percent);
    }

    private static TransferResult ToResult(string answer)
        => answer switch
        {
            "ok" => TransferResult.Done,
            "foreign" => TransferResult.ForeignOrigin,
            "too-large" => TransferResult.TooLarge,
            "wrong-type" => TransferResult.WrongType,
            "stopped" => TransferResult.Stopped,
            _ => TransferResult.Failed,
        };
}
