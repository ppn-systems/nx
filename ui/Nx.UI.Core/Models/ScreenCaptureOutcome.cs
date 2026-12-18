// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.Core.Models;

/// <summary>
/// Result of a workspace screen capture operation.
/// </summary>
public sealed record ScreenCaptureOutcome(bool Succeeded, string SavedFilePath, long ByteLength);
