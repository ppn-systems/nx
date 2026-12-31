// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;

namespace Nx.Abstractions.Omnichannel.Accounts;

/// <summary>Result of starting a QR login.</summary>
/// <param name="Status">Operation status.</param>
/// <param name="LoginId">The login identifier (connector command id) when <paramref name="Status"/> is <see cref="OpStatus.Ok"/>.</param>
public readonly record struct StartQrLoginResult(OpStatus Status, Guid LoginId);
