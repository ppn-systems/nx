// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Abstractions.Identity;
using Nx.Contracts.Common;

namespace Nx.Handlers.Internal;

internal static class IdentityWireMapper
{
    public static OpStatus MapRbacStatus(RbacOperationStatus status)
        => status switch
        {
            RbacOperationStatus.Ok => OpStatus.Ok,
            RbacOperationStatus.Invalid => OpStatus.Invalid,
            RbacOperationStatus.NotFound => OpStatus.NotFound,
            RbacOperationStatus.Conflict => OpStatus.Conflict,
            RbacOperationStatus.Forbidden => OpStatus.Forbidden,
            _ => OpStatus.Fault,
        };

    public static bool TryParseRoleExpiries(long[]? unixMsArray, out IReadOnlyList<DateTimeOffset?>? parsed)
    {
        if (unixMsArray is null || unixMsArray.Length == 0)
        {
            parsed = null;
            return true;
        }

        DateTimeOffset?[] result = new DateTimeOffset?[unixMsArray.Length];
        for (int i = 0; i < unixMsArray.Length; i++)
        {
            long ms = unixMsArray[i];
            if (ms < 0)
            {
                parsed = null;
                return false;
            }

            result[i] = ms == 0 ? null : DateTimeOffset.FromUnixTimeMilliseconds(ms);
        }

        parsed = result;
        return true;
    }
}
