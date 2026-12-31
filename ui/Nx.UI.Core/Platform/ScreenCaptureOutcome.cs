// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.UI.Core.Platform;

/// <summary>
/// Result of a workspace screen capture operation.
/// </summary>
public sealed record ScreenCaptureOutcome(bool Succeeded, string SavedFilePath, long ByteLength);
