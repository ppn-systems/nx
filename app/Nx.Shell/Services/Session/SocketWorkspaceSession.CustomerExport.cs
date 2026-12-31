// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.DataSubjects;
using Nx.UI.Core.Omnichannel.Abstractions;

namespace Nx.Shell.Services.Session;

public sealed partial class SocketWorkspaceSession : ICustomerExportSource
{
    /// <inheritdoc />
    public async Task<OpStatus> RequestCustomerExportAsync(Guid contactId, CancellationToken ct = default)
    {
        (OpStatus status, _) = await _socket.Compliance
            .CreateDataSubjectRequestAsync(DataSubjectRequestKind.ContactExport, Guid.Empty, contactId, string.Empty, ct)
            .ConfigureAwait(false);
        return status;
    }
}
