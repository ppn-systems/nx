// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Abstractions.Omnichannel.Commands;

/// <summary>
/// The proxy a queued connector command refers to: the check of one proxy, or a QR login for a new account. It holds
/// an id only, never an address or a credential.
/// </summary>
/// <param name="ProxyId">The egress proxy, or <see langword="null"/> when the command uses none.</param>
public sealed record EgressProxyCommandRequest(System.Guid? ProxyId);
