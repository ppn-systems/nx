// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.UI.ViewModels.Workspace;

/// <summary>One entry of the shared-media Sender filter dropdown.</summary>
/// <param name="SenderId">Sender identifier; <see langword="null"/> means all senders.</param>
/// <param name="Label">Localized label or sender display name.</param>
/// <param name="IsMine">True when the option stands for the signed-in user.</param>
public sealed record SharedMediaSenderOption(Guid? SenderId, string Label, bool IsMine);
