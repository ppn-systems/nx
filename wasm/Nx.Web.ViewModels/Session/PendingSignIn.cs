// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Session;

/// <summary>
/// The token waiting for the password and privacy-notice gates. It lives in memory only, never leaves the process
/// and is never serialised.
/// </summary>
internal sealed class PendingSignIn
{
    /// <summary>Gets the token to store once the gates are passed.</summary>
    internal string Token { get; private set; } = string.Empty;

    /// <summary>Gets a value indicating whether the member asked to be remembered across browser restarts.</summary>
    internal bool Remember { get; private set; } = true;

    /// <summary>Gets a value indicating whether the token is already stored (a restore rotated and wrote it).</summary>
    internal bool Stored { get; private set; }

    /// <summary>Holds a freshly issued token that is not stored yet.</summary>
    internal void Set(string token, bool remember)
    {
        this.Remember = remember;
        this.Token = token;
        this.Stored = false;
    }

    /// <summary>Records that the restore already stored the token; acknowledging the notice only unlocks the UI.</summary>
    internal void MarkStored()
    {
        this.Token = string.Empty;
        this.Stored = true;
    }

    /// <summary>Drops the pending token.</summary>
    internal void Reset()
    {
        this.Token = string.Empty;
        this.Stored = false;
    }
}
