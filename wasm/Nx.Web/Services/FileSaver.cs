// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.JSInterop;
using Nx.Web.ViewModels.Text;

namespace Nx.Web.Services;

/// <summary>
/// Saves rows the page made as a CSV file of the user's computer. It is the one thing a page of customers asks of a
/// script, and it keeps nothing in the browser.
/// </summary>
public sealed class FileSaver
{
    private readonly IJSRuntime _js;

    /// <summary>Initializes the saver.</summary>
    public FileSaver(IJSRuntime js)
    {
        ArgumentNullException.ThrowIfNull(js);
        _js = js;
    }

    /// <summary>Saves <paramref name="rows"/> under <paramref name="name"/>, as UTF-8 a spreadsheet reads.</summary>
    public Task SaveCsvAsync(string name, IReadOnlyList<IReadOnlyList<string>> rows, CancellationToken ct = default)
        => _js.InvokeVoidAsync("nxFile.save", ct, name, "\uFEFF" + CsvText.Write(rows, ',')).AsTask();
}
