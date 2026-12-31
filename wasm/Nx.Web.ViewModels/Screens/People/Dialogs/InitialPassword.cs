// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Security.Cryptography;

namespace Nx.Web.ViewModels.Screens.People.Dialogs;

/// <summary>Random initial passwords. No character can be taken for another and none can start a spreadsheet formula.</summary>
public static class InitialPassword
{
    /// <summary>Length of a generated password.</summary>
    public const int Length = 16;

    private const string Alphabet = "abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    /// <summary>
    /// Returns a new password from the platform's cryptographic random source, <see cref="Length"/> characters long or
    /// <paramref name="atLeast"/> when that is more.
    /// </summary>
    public static string Create(int atLeast = Length) => RandomNumberGenerator.GetString(Alphabet, Math.Max(Length, atLeast));
}
