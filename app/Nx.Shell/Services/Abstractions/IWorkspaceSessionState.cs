// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.SignIn;

namespace Nx.Shell.Services.Abstractions;

/// <summary>
/// Live, read-mostly view of the session state the collaborators need. Every read goes to the owner,
/// so callers must never cache a value.
/// </summary>
internal interface IWorkspaceSessionState
{
    /// <summary>Gets or sets the signed-in account (a plain, non-atomic property on the owner).</summary>
    ServerAccountDescriptor Account { get; set; }

    /// <summary>Gets the caller's current omnichannel permissions (a volatile read on the owner).</summary>
    OmnichannelPermissionSet OmnichannelPermissions { get; }

    /// <summary>Gets a value indicating whether the owner was disposed (a plain read on the owner).</summary>
    bool IsDisposed { get; }

    /// <summary>The author a stored quote carries instead of a looked-up name.</summary>
    string QuoteAuthorFallback { get; }
}
