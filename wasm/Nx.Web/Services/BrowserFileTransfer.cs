// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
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

    public async Task<TransferResult> UploadAsync(
        string inputId,
        string url,
        string contentType,
        IReadOnlyDictionary<string, string> headers,
        CancellationToken ct = default)
        => ToResult(await _js
            .InvokeAsync<string>("nxTransfer.upload", ct, inputId, url, _options.Origin, contentType, headers)
            .ConfigureAwait(false));

    public async Task<(TransferResult Result, string? DataUrl)> ReadImageAsync(string url, CancellationToken ct = default)
    {
        string answer = await _js.InvokeAsync<string>("nxTransfer.image", ct, url, _options.Origin).ConfigureAwait(false);
        return answer.StartsWith("data:", StringComparison.Ordinal) ? (TransferResult.Done, answer) : (ToResult(answer), null);
    }

    public Task StopAsync(CancellationToken ct = default) => _js.InvokeVoidAsync("nxTransfer.stop", ct).AsTask();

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
