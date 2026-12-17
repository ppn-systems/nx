// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.Core.Models;

/// <summary>
/// Canned omnichannel quick-reply snippet triggered with <c>/</c> in the composer.
/// </summary>
public sealed record QuickReplyTemplate(string Shortcut, string Title, string Content);
