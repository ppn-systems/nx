// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Socket.Identity.Abstractions;
using Nx.UI.Core.Omnichannel.Abstractions;

namespace Nx.Shell.Services.Omnichannel;

/// <summary>Asks the server for the export of one customer's personal data.</summary>
internal sealed class CustomerExportSessionService : ICustomerExportSource
{
    private readonly IComplianceSocketClient _compliance;

    public CustomerExportSessionService(IComplianceSocketClient compliance)
    {
        ArgumentNullException.ThrowIfNull(compliance);
        _compliance = compliance;
    }

    public async Task<OpStatus> RequestCustomerExportAsync(Guid contactId, CancellationToken ct = default)
    {
        (OpStatus status, _) = await _compliance
            .CreateDataSubjectRequestAsync(DataSubjectRequestKind.ContactExport, Guid.Empty, contactId, string.Empty, ct)
            .ConfigureAwait(false);
        return status;
    }
}
