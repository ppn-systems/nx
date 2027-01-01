// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Identity.StaffRecords;

/// <summary>
/// Encrypts the protected values of staff records. A value is bound to the organization, the record, the pay row and the
/// field, so it does not open anywhere else.
/// </summary>
public interface IStaffValueProtector
{
    /// <summary>Encrypts a value; <paramref name="rowId"/> is empty for a value of the record itself.</summary>
    byte[] Protect(OrganizationId organizationId, Guid recordId, Guid rowId, StaffProtectedField field, string value);

    /// <summary>Decrypts; <see langword="null"/> for a wrong key, another binding or a damaged value.</summary>
    string? Unprotect(OrganizationId organizationId, Guid recordId, Guid rowId, StaffProtectedField field, byte[] blob);

    /// <summary>Makes the organization's check value.</summary>
    byte[] CreateCheck(OrganizationId organizationId);

    /// <summary>Whether this key opens the organization's check value.</summary>
    bool CanOpenCheck(OrganizationId organizationId, byte[] check);
}
