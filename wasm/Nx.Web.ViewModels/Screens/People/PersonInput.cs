// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Web.ViewModels.Screens.People;

/// <summary>What the forms that add a person or give a sign-in refuse before anything is sent.</summary>
public static class PersonInput
{
    /// <summary>The longest name an account takes.</summary>
    public const int MaxAccountName = 80;

    /// <summary>Returns whether <paramref name="email"/> has something on both sides of exactly one <c>@</c>.</summary>
    public static bool IsEmail(string email)
    {
        ArgumentNullException.ThrowIfNull(email);
        int at = email.IndexOf('@', StringComparison.Ordinal);
        return at > 0 && at == email.LastIndexOf('@') && at < email.Length - 1;
    }

    // What a sign-in needs, or why it cannot be asked for. The password is never trimmed.
    internal static (string? Key, FormField Field) RefusalOfSignIn(string name, string email, string password)
        => name.Length == 0 ? ("Staff_Error_Name", FormField.Name)
            : password.Length == 0 ? ("Person_Error_NoPassword", FormField.Password)
            : string.IsNullOrWhiteSpace(password) ? ("Person_Error_BlankPassword", FormField.Password)
            : email.Length == 0 ? ("Person_Error_EmailNeeded", FormField.Email)
            : !IsEmail(email) ? ("Person_Error_Email", FormField.Email)
            : name.Length > MaxAccountName ? ("Person_Error_NameLong", FormField.Name)
            : (null, FormField.None);
}
