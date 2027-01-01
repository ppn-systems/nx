// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Text;
using Nalix.Codec.Security.Primitives;
using Nx.Abstractions.Identity.StaffRecords;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Security;

/// <summary>
/// Encrypts the protected values of staff records with <see cref="ChaChaSecretBox"/> under <c>NX_STAFF_RECORD_KEY</c>,
/// which only the Host holds.
/// </summary>
public sealed class ChaChaStaffValueProtector : IStaffValueProtector, IDisposable
{
    private const string Label = "nx:staff-record-values:v1";
    private const string CheckText = "nx-staff-record-key-check";

    private readonly ChaChaSecretBox _box;

    private ChaChaStaffValueProtector(ChaChaSecretBox box) => _box = box;

    /// <summary>Creates a protector from the base64 master key; returns <see langword="false"/> unless it decodes to exactly 32 bytes.</summary>
    public static bool TryCreate(string? base64MasterKey, out ChaChaStaffValueProtector? protector)
    {
        protector = null;
        ChaChaSecretBox? box = null;
        try
        {
            if (ChaChaSecretBox.TryCreate(base64MasterKey, Label, out box))
            {
                protector = new ChaChaStaffValueProtector(box!);
                box = null; // Ownership moved to the protector.
            }
        }
        finally
        {
            box?.Dispose();
        }

        return protector is not null;
    }

    /// <inheritdoc />
    public byte[] Protect(OrganizationId organizationId, Guid recordId, Guid rowId, StaffProtectedField field, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return this.Seal(value, AssociatedData(organizationId, recordId, rowId, field));
    }

    /// <inheritdoc />
    public string? Unprotect(OrganizationId organizationId, Guid recordId, Guid rowId, StaffProtectedField field, byte[] blob)
    {
        ArgumentNullException.ThrowIfNull(blob);
        return this.Open(blob, AssociatedData(organizationId, recordId, rowId, field));
    }

    /// <inheritdoc />
    public byte[] CreateCheck(OrganizationId organizationId) => this.Seal(CheckText, CheckData(organizationId));

    /// <inheritdoc />
    public bool CanOpenCheck(OrganizationId organizationId, byte[] check)
    {
        ArgumentNullException.ThrowIfNull(check);
        return string.Equals(this.Open(check, CheckData(organizationId)), CheckText, StringComparison.Ordinal);
    }

    /// <inheritdoc />
    public void Dispose() => _box.Dispose();

    private static byte[] AssociatedData(OrganizationId organizationId, Guid recordId, Guid rowId, StaffProtectedField field)
        => Encoding.UTF8.GetBytes(string.Create(
            CultureInfo.InvariantCulture,
            $"nx-staff-value:v1:{organizationId.Value:D}:{recordId:D}:{rowId:D}:{(int)field}"));

    private static byte[] CheckData(OrganizationId organizationId)
        => Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"nx-staff-check:v1:{organizationId.Value:D}"));

    private byte[] Seal(string value, byte[] associatedData)
    {
        byte[] plaintext = Encoding.UTF8.GetBytes(value);
        try
        {
            return _box.Protect(plaintext, associatedData);
        }
        finally
        {
            MemorySecurity.ZeroMemory(plaintext);
        }
    }

    private string? Open(byte[] blob, byte[] associatedData)
    {
        byte[]? plaintext = _box.Unprotect(blob, associatedData);
        if (plaintext is null)
        {
            return null;
        }

        try
        {
            return Encoding.UTF8.GetString(plaintext);
        }
        finally
        {
            MemorySecurity.ZeroMemory(plaintext);
        }
    }
}
