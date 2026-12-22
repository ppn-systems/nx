// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.UI.Core.Text;

namespace Nx.UI.ViewModels.Workspace.SharedMedia;

/// <summary>One entry of the Files tab Type filter.</summary>
/// <param name="Kind">Kind to keep; <see langword="null"/> means all types.</param>
/// <param name="Label">Localized label.</param>
public sealed record SharedMediaTypeOption(SharedMediaKind? Kind, string Label);
