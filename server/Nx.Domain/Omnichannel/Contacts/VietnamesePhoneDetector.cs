// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Omnichannel.Contacts;

/// <summary>
/// Pure, allocation-light detection and normalization of Vietnamese mobile numbers (AOT-safe, no regex engine).
/// Detection finds a mobile number in free customer text; normalization validates an agent-entered number.
/// Neither method logs or stores anything: callers must treat the result as personal data.
/// </summary>
public static class VietnamesePhoneDetector
{
    private const int NationalDigits = 9;

    /// <summary>
    /// Finds the first Vietnamese mobile number in <paramref name="text"/>: <c>0</c>, <c>84</c> or <c>+84</c> followed by nine
    /// digits starting with 3, 5, 7, 8 or 9, with optional single spaces, dots or dashes between digits. Digit runs that are
    /// longer than a phone number (order codes) and landlines are ignored. The result is normalized to <c>0xxxxxxxxx</c>.
    /// </summary>
    public static bool TryDetect(ReadOnlySpan<char> text, out string phone)
    {
        phone = string.Empty;
        for (int i = 0; i < text.Length; i++)
        {
            char current = text[i];
            if (current is not ('+' or (>= '0' and <= '9')))
            {
                continue;
            }

            // A candidate starts only at the beginning of a digit run: a number glued to a longer run is an order code.
            if (i > 0 && IsDigit(text[i - 1]))
            {
                continue;
            }

            if (TryMatchAt(text, i, out string normalized))
            {
                phone = normalized;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Validates an agent-entered phone: a Vietnamese number (<c>0xxxxxxxxx</c> / <c>0xxxxxxxxxx</c> / <c>84…</c>, stored as
    /// <c>0…</c>) or an international E.164 number (<c>+</c> then 8–15 digits). Spaces, dots, dashes and parentheses are ignored.
    /// </summary>
    public static bool TryNormalize(ReadOnlySpan<char> input, out string phone)
    {
        phone = string.Empty;
        Span<char> digits = stackalloc char[24];
        int count = 0;
        bool plus = false;
        for (int i = 0; i < input.Length; i++)
        {
            char c = input[i];
            if (IsDigit(c))
            {
                if (count == digits.Length)
                {
                    return false;
                }

                digits[count++] = c;
            }
            else if (c == '+' && count == 0 && !plus)
            {
                plus = true;
            }
            else if (c is not (' ' or '.' or '-' or '(' or ')' or '\t'))
            {
                return false;
            }
        }

        ReadOnlySpan<char> d = digits[..count];
        if (count == 0)
        {
            return false;
        }

        if (plus)
        {
            if (count is < 8 or > 15 || d[0] == '0')
            {
                return false;
            }

            phone = StartsWith84(d) && count == 2 + NationalDigits && IsMobileLead(d[2])
                ? string.Concat("0", d[2..])
                : string.Concat("+", d);
            return true;
        }

        if (d[0] == '0')
        {
            if (count is 10 or 11)
            {
                phone = d.ToString();
                return true;
            }

            return false;
        }

        if (StartsWith84(d) && count is 11 or 12)
        {
            phone = string.Concat("0", d[2..]);
            return true;
        }

        return false;
    }

    private static bool TryMatchAt(ReadOnlySpan<char> text, int start, out string normalized)
    {
        normalized = string.Empty;
        int index = start;
        bool plus = false;
        if (text[index] == '+')
        {
            plus = true;
            index++;
        }

        Span<char> national = stackalloc char[NationalDigits];
        if (index >= text.Length || !IsDigit(text[index]))
        {
            return false;
        }

        if (text[index] == '0' && !plus)
        {
            index++;
        }
        else if (index + 1 < text.Length && text[index] == '8' && text[index + 1] == '4')
        {
            index += 2;
        }
        else
        {
            return false;
        }

        // The country prefix may be followed by a separator ("+84 912 ...").
        if (index < text.Length && IsSeparator(text[index]) && index + 1 < text.Length && IsDigit(text[index + 1]))
        {
            index++;
        }

        int taken = 0;
        while (index < text.Length && taken < NationalDigits)
        {
            char c = text[index];
            if (IsDigit(c))
            {
                national[taken++] = c;
                index++;
            }
            else if (IsSeparator(c) && taken > 0 && index + 1 < text.Length && IsDigit(text[index + 1]))
            {
                index++;
            }
            else
            {
                return false;
            }
        }

        if (taken != NationalDigits || !IsMobileLead(national[0]))
        {
            return false;
        }

        // Directly followed by another digit: part of a longer run (order code).
        if (index < text.Length && IsDigit(text[index]))
        {
            return false;
        }

        normalized = string.Concat("0", national);
        return true;
    }

    private static bool StartsWith84(ReadOnlySpan<char> digits) => digits.Length >= 2 && digits[0] == '8' && digits[1] == '4';

    private static bool IsMobileLead(char c) => c is '3' or '5' or '7' or '8' or '9';

    private static bool IsDigit(char c) => c is >= '0' and <= '9';

    private static bool IsSeparator(char c) => c is ' ' or '.' or '-';
}
