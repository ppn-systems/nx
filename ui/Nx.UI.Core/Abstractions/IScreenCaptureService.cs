// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Captures a workspace snapshot with or without the surrounding application window chrome.
/// </summary>
public interface IScreenCaptureService
{
    /// <summary>Captures a PNG snapshot and saves it locally.</summary>
    Task<ScreenCaptureOutcome> CaptureAsync(bool includeAppWindow, CancellationToken ct = default);
}
