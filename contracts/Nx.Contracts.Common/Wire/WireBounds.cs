// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Text;

namespace Nx.Contracts.Common.Wire;

/// <summary>
/// Allocation-free bound checks shared by every client-to-server packet <c>Validate</c> method.
/// The dispatcher runs <c>IPacketValidatable.Validate</c> before middleware and the handler.
/// </summary>
public static class WireBounds
{
    /// <summary>Extra UTF-16 code units allowed on top of a service limit for text the service trims before checking.</summary>
    public const int TextSlack = 64;

    /// <summary>Returns <see langword="true"/> when <paramref name="value"/> is non-null and at most <paramref name="max"/> UTF-16 code units long.</summary>
    /// <param name="value">Candidate text.</param>
    /// <param name="max">Inclusive maximum length.</param>
    /// <returns>Whether the text is within the bound.</returns>
    public static bool Within(string? value, int max)
        => value is not null && value.Length <= max;

    /// <summary>Returns <see langword="true"/> when <paramref name="values"/> is non-null and has at most <paramref name="max"/> elements.</summary>
    /// <typeparam name="T">Element type.</typeparam>
    /// <param name="values">Candidate array.</param>
    /// <param name="max">Inclusive maximum element count.</param>
    /// <returns>Whether the array is within the bound.</returns>
    public static bool Within<T>(T[]? values, int max)
        => values is not null && values.Length <= max;

    /// <summary>Returns <see langword="true"/> when <paramref name="value"/> is non-null and its UTF-8 encoding is at most <paramref name="maxBytes"/> bytes.</summary>
    /// <param name="value">Candidate text.</param>
    /// <param name="maxBytes">Inclusive maximum UTF-8 byte count.</param>
    /// <returns>Whether the text is within the byte bound.</returns>
    public static bool WithinUtf8Bytes(string? value, int maxBytes)
    {
        if (value is null || value.Length > maxBytes)
        {
            return false;
        }

        return Encoding.UTF8.GetByteCount(value) <= maxBytes;
    }

    /// <summary>Returns <see langword="true"/> when the array is non-null, has at most <paramref name="maxCount"/> elements and every element is non-null and at most <paramref name="maxItemLength"/> code units long.</summary>
    /// <param name="values">Candidate array.</param>
    /// <param name="maxCount">Inclusive maximum element count.</param>
    /// <param name="maxItemLength">Inclusive maximum element length.</param>
    /// <returns>Whether the array and every element are within bounds.</returns>
    public static bool WithinItems(string[]? values, int maxCount, int maxItemLength)
    {
        if (values is null || values.Length > maxCount)
        {
            return false;
        }

        for (int i = 0; i < values.Length; i++)
        {
            string? item = values[i];
            if (item is null || item.Length > maxItemLength)
            {
                return false;
            }
        }

        return true;
    }
}
