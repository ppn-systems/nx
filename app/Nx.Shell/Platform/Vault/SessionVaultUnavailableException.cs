// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;

namespace Nx.Shell.Platform.Vault;

/// <summary>
/// The session vault file exists but cannot be used right now. Callers treat it as "retry later", never as "signed out".
/// The message never contains tokens or file contents.
/// </summary>
public sealed class SessionVaultUnavailableException : IOException
{
    /// <summary>Initializes a new <see cref="SessionVaultUnavailableException"/>.</summary>
    /// <param name="message">Description without secrets.</param>
    /// <param name="inner">Underlying failure, if any.</param>
    public SessionVaultUnavailableException(string message, Exception? inner)
        : base(message, inner)
    {
    }

    /// <summary>Initializes a new <see cref="SessionVaultUnavailableException"/> with an explicit permanence flag.</summary>
    /// <param name="message">Description without secrets.</param>
    /// <param name="inner">Underlying failure, if any.</param>
    /// <param name="isPermanent"><see langword="true"/> when the bytes are readable but unusable.</param>
    public SessionVaultUnavailableException(string message, Exception? inner, bool isPermanent)
        : base(message, inner) => this.IsPermanent = isPermanent;

    /// <summary>Gets a value indicating whether the file is readable but unusable (<see langword="true"/>) or an IO/permission failure persisted after the retries (<see langword="false"/>).</summary>
    public bool IsPermanent { get; }
}
