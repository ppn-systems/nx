// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Identity.Audit;
using Nx.Domain.Identity.Audit;

namespace Nx.Application.Identity.DataSubjects;

/// <summary>The detail of the audit rows of data-subject requests.</summary>
internal static class DataSubjectAuditDetail
{
    /// <summary>Data-subject request detail: the request kind as an integer only.</summary>
    public static string DataSubjectKind(int kind)
        => AuditDetailJson.Write(w => w.WriteNumber(AuditDetailKeys.Kind, kind));

    /// <summary>Erasure-request detail: the request kind and the request identifier only.</summary>
    public static string DataSubjectErasureRequest(int kind, System.Guid requestId)
        => AuditDetailJson.Write(w =>
        {
            w.WriteNumber(AuditDetailKeys.Kind, kind);
            w.WriteString(AuditDetailKeys.RequestId, requestId);
        });

    /// <summary>Data-subject completion detail: the request identifier only.</summary>
    public static string DataSubjectRequestId(System.Guid requestId)
        => AuditDetailJson.Write(w => w.WriteString(AuditDetailKeys.RequestId, requestId));
}
