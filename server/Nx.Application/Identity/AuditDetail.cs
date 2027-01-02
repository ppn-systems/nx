// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Text.Json;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Sessions;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Sessions;

namespace Nx.Application.Identity;

/// <summary>The detail of the audit rows of members, sign-in, organization settings, customers and availability.</summary>
internal static class AuditDetail
{
    /// <summary>Owner added by the operator's explicit setting: a fixed marker, no values.</summary>
    public static string OwnerAddedByOperator() => AuditDetailJson.Write(static w => w.WriteString(AuditDetailKeys.Via, "operatorAddOwner"));

    /// <summary>How many customers an export holds and which kinds of filter were set; never a name, number or search text.</summary>
    public static string CustomerListExported(int count, IReadOnlyList<string> filterKinds)
        => AuditDetailJson.Write(w =>
        {
            w.WriteNumber(AuditDetailKeys.Count, count);
            AuditDetailJson.WriteWords(w, AuditDetailKeys.Filters, filterKinds);
        });

    /// <summary>How many customers a file added.</summary>
    public static string CustomersImported(int count)
        => AuditDetailJson.Write(w => w.WriteNumber(AuditDetailKeys.Count, count));

    /// <summary>Lists the names (never the values) of the member fields an administrator changed.</summary>
    public static string MemberFields(IReadOnlyList<AuditFieldName> fields)
        => AuditDetailJson.Write(w => AuditDetailJson.WriteWords(w, AuditDetailKeys.Fields, AuditFieldName.NamesOf(fields)));

    /// <summary>Availability change detail: the new receive status as an integer only.</summary>
    public static string AvailabilityState(int state)
        => AuditDetailJson.Write(w => w.WriteNumber(AuditDetailKeys.State, state));

    /// <summary>Why the server ended a session by itself, as an integer only.</summary>
    public static string SessionEnded(int reason)
        => AuditDetailJson.Write(w => w.WriteNumber(AuditDetailKeys.Reason, reason));

    /// <summary>The changed sign-in rules only, each with its old and new number.</summary>
    public static string SignInRules(SignInRules before, SignInRules after)
        => AuditDetailJson.Write(w =>
        {
            WriteChanged(w, AuditDetailKeys.Before, before, after);
            WriteChanged(w, AuditDetailKeys.After, after, before);
        });

    /// <summary>A refused sign-in: why, as an integer only.</summary>
    public static string SignInFailed(IdentityAuthFailure failure)
        => AuditDetailJson.Write(w => w.WriteNumber(AuditDetailKeys.Failure, (int)failure));

    /// <summary>How long sign-in is locked, in whole seconds.</summary>
    public static string SignInLockedOut(TimeSpan lockout)
        => AuditDetailJson.Write(w => w.WriteNumber(AuditDetailKeys.LockoutSeconds, (int)lockout.TotalSeconds));

    private static void WriteChanged(Utf8JsonWriter w, string name, SignInRules values, SignInRules other)
    {
        w.WriteStartObject(name);
        WriteIfChanged(w, AuditDetailKeys.MinPasswordLength, values.MinPasswordLength, other.MinPasswordLength);
        WriteIfChanged(w, AuditDetailKeys.SessionIdleDays, values.SessionIdleDays, other.SessionIdleDays);
        WriteIfChanged(w, AuditDetailKeys.SessionMaxDays, values.SessionMaxDays, other.SessionMaxDays);
        WriteIfChanged(w, AuditDetailKeys.MaxDevices, values.MaxDevices, other.MaxDevices);
        w.WriteEndObject();
    }

    private static void WriteIfChanged(Utf8JsonWriter w, string name, int value, int other)
    {
        if (value != other)
        {
            w.WriteNumber(name, value);
        }
    }
}
