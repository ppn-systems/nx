// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.Core.Omnichannel.Abstractions;

/// <summary>
/// Whether the server's latest permission set leaves the member without the right to read customer conversations.
/// Until the server has sent a set nothing is withheld, so that an app that starts offline shows what it holds.
/// </summary>
public interface ICustomerAccessWorkspaceSession
{
    /// <summary>Gets a value indicating whether customer conversations are withheld.</summary>
    bool IsCustomerAccessWithheld { get; }

    /// <summary>Raised when that changes: <see langword="true"/> when the right was lost, <see langword="false"/> when it is back.</summary>
    event Action<bool>? CustomerAccessChanged;
}
