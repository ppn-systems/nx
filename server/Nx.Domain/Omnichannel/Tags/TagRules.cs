// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Domain.Omnichannel.Tags;

/// <summary>Pure validation rules for omnichannel tag names.</summary>
public static class TagRules
{
    /// <summary>Minimum tag name length.</summary>
    public const int NameMinLength = 1;

    /// <summary>Maximum tag name length.</summary>
    public const int NameMaxLength = 40;

    /// <summary>Checks that an already trimmed tag name is within the allowed length.</summary>
    /// <param name="trimmedName">Trimmed tag name.</param>
    /// <returns><see langword="true"/> when valid.</returns>
    public static bool IsValidName(string trimmedName)
    {
        ArgumentNullException.ThrowIfNull(trimmedName);

        return trimmedName.Length is >= NameMinLength and <= NameMaxLength;
    }
}
