// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;

namespace Nx.UI.Storage.LocalStore.ScopeKeys;

/// <summary>
/// An existing database key file cannot be read or is unusable. No new key is created and the file is left untouched.
/// The message never contains key material.
/// </summary>
public sealed class ScopeKeyUnavailableException : IOException
{
    /// <summary>Initializes a new <see cref="ScopeKeyUnavailableException"/>.</summary>
    /// <param name="message">Description without secrets.</param>
    /// <param name="inner">Underlying failure, if any.</param>
    /// <param name="isPermanent"><see langword="true"/> when the bytes are readable but unusable.</param>
    public ScopeKeyUnavailableException(string message, Exception? inner, bool isPermanent)
        : base(message, inner) => this.IsPermanent = isPermanent;

    /// <summary>Gets a value indicating whether the key file is readable but unusable (<see langword="true"/>) or an IO/permission failure persisted after the retries (<see langword="false"/>).</summary>
    public bool IsPermanent { get; }
}
