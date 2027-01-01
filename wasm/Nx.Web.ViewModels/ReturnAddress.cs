// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Web.ViewModels;

/// <summary>
/// Keeps, in memory only, a filtered link of the audit log or of the member list, or the page of a role, that was opened before sign-in, so that signing in shows it. A link is
/// kept only until the first sign-in of this tab: a later sign-out never carries a view to the next user.
/// </summary>
public sealed class ReturnAddress
{
    private string? _pending;
    private bool _wasSignedIn;

    /// <summary>Remembers <paramref name="relative"/>, an address the signed-out visitor is about to be taken away from.</summary>
    public void Remember(string relative)
    {
        ArgumentNullException.ThrowIfNull(relative);
        if (!_wasSignedIn && (relative.StartsWith("audit?", StringComparison.Ordinal) || relative.StartsWith("members?check=", StringComparison.Ordinal)
            || relative.StartsWith("roles/", StringComparison.Ordinal)))
        {
            _pending = relative;
        }
    }

    /// <summary>Records a signed-in state and returns the remembered link once, or null.</summary>
    public string? TakeAfterSignIn()
    {
        _wasSignedIn = true;
        string? pending = _pending;
        _pending = null;
        return pending;
    }
}
