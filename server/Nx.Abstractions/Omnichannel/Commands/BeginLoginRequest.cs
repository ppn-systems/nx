// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Abstractions.Omnichannel.Commands;

/// <summary>Request of a <c>BeginLogin</c> connector command.</summary>
/// <param name="TosWarningVersion">Version of the terms-of-service warning the administrator was shown.</param>
/// <param name="ProxyId">The egress proxy of an account that does not exist yet, or <see langword="null"/>.</param>
public sealed record BeginLoginRequest(int TosWarningVersion, Guid? ProxyId = null);
