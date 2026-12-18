// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Models;

namespace Nx.UI.Core.Abstractions;

/// <summary>
/// Segregated workspace session port for omnichannel agent inbox capabilities.
/// </summary>
public interface IOmnichannelWorkspaceSession
{
    /// <summary>Loads omnichannel quick replies triggered by <c>/</c>.</summary>
    Task<IReadOnlyList<QuickReplyTemplate>> LoadQuickRepliesAsync(CancellationToken ct = default);
}
