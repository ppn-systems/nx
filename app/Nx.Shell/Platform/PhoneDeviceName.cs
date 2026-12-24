// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Identity.Sessions.C2S;

namespace Nx.Shell.Platform;

/// <summary>
/// The name a phone's sign-in is listed under. A head passes only hardware and system values, never a name the
/// owner typed: those can hold the owner's own name.
/// </summary>
public static class PhoneDeviceName
{
    private const int MaxLength = SignInWithPassword.MaxDeviceName - WireBounds.TextSlack;

    /// <summary>Maker and model, the maker once when the model already begins with it.</summary>
    /// <param name="maker">The manufacturer the system reports.</param>
    /// <param name="model">The model the system reports.</param>
    /// <returns>The name, or <see langword="null"/> when both are blank.</returns>
    public static string? ForAndroid(string? maker, string? model)
    {
        string by = maker?.Trim() ?? string.Empty;
        string device = model?.Trim() ?? string.Empty;
        string? name = Finish(device.StartsWith(by, StringComparison.OrdinalIgnoreCase) ? device : $"{by} {device}");
        return name is null ? null : char.ToUpperInvariant(name[0]) + name[1..];
    }

    /// <summary>Model with the system and its version, as in "iPhone (iOS 18.1)".</summary>
    /// <param name="model">The kind of device, not the name the owner gave it.</param>
    /// <param name="system">The system's name.</param>
    /// <param name="version">The system's version.</param>
    /// <returns>The name, or <see langword="null"/> when the model is blank.</returns>
    public static string? ForIos(string? model, string? system, string? version)
    {
        if (string.IsNullOrWhiteSpace(model))
        {
            return null;
        }

        string running = $"{system?.Trim()} {version?.Trim()}".Trim();
        return Finish(running.Length == 0 ? model : $"{model.Trim()} ({running})");
    }

    // The server keeps no more than this, and refuses a sign-in whose name is far longer.
    private static string? Finish(string name)
    {
        string text = name.Trim();
        if (text.Length == 0)
        {
            return null;
        }

        if (text.Length > MaxLength)
        {
            int length = char.IsHighSurrogate(text[MaxLength - 1]) ? MaxLength - 1 : MaxLength;
            text = text[..length].TrimEnd();
        }

        return text;
    }
}
