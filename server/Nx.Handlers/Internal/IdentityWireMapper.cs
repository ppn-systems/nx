// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;

namespace Nx.Handlers.Internal;

internal static class IdentityWireMapper
{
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
