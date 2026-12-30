// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;

namespace Nx.UI.ViewModels.Workspace.Customers;

/// <summary>
/// The server's rules for a typed phone and e-mail, so that a refused value is said at its field: its answer names none.
/// </summary>
internal static class CustomerInputRules
{
    /// <summary>Empty, a Vietnamese number with <c>0</c> or <c>84</c>, or an international one with <c>+</c>.</summary>
    public static bool IsPhone(string text)
    {
        string typed = text.Trim();
        if (typed.Length == 0)
        {
            return true;
        }

        bool plus = typed[0] == '+';
        string rest = plus ? typed[1..] : typed;
        if (!rest.All(static c => char.IsAsciiDigit(c) || c is ' ' or '.' or '-' or '(' or ')' or '\t'))
        {
            return false;
        }

        string digits = Digits(rest);
        return plus ? digits.Length is >= 8 and <= 15 && digits[0] != '0'
            : digits.StartsWith('0') ? digits.Length is 10 or 11
            : digits.StartsWith("84", StringComparison.Ordinal) && digits.Length is 11 or 12;
    }

    /// <summary>Empty, or one <c>@</c> with something on both sides.</summary>
    public static bool IsEmail(string text)
    {
        string typed = text.Trim();
        int at = typed.IndexOf('@', StringComparison.Ordinal);
        return typed.Length == 0 || (at > 0 && at < typed.Length - 1 && typed.LastIndexOf('@') == at);
    }

    /// <summary>What the search finds a number by: numbers are stored with <c>0</c> where <c>84</c> may be typed.</summary>
    public static string SearchedPhone(string text)
    {
        string digits = Digits(text);
        return digits.StartsWith("84", StringComparison.Ordinal) && digits.Length is 11 or 12 ? "0" + digits[2..] : text;
    }

    private static string Digits(string text) => new([.. text.Where(char.IsAsciiDigit)]);
}
