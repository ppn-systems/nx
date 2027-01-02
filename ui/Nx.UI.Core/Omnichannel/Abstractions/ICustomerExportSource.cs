// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;

namespace Nx.UI.Core.Omnichannel.Abstractions;

/// <summary>The port of a workspace session that asks the server for the export of one customer's personal data.</summary>
public interface ICustomerExportSource
{
    /// <summary>Asks for the file; the server makes it in the background. Sent once, never retried.</summary>
    Task<OpStatus> RequestCustomerExportAsync(Guid contactId, CancellationToken ct = default);
}
