// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;

namespace Nx.Satellites.Runtime;

/// <summary>Reads typed settings through an injected lookup; failures are raised through the caller's own exception type and name the variable, never its value.</summary>
public sealed class EnvironmentReader
{
    private static readonly char[] s_suffixSeparators = [',', ';', ' '];

    private readonly Func<string, string?> _lookup;
    private readonly Func<string, Exception> _fail;

    /// <summary>Creates a reader.</summary>
    /// <param name="lookup">Variable lookup (the process environment in production).</param>
    /// <param name="fail">Builds the exception thrown for a missing or malformed variable.</param>
    public EnvironmentReader(Func<string, string?> lookup, Func<string, Exception> fail)
    {
        ArgumentNullException.ThrowIfNull(lookup);
        ArgumentNullException.ThrowIfNull(fail);
        _lookup = lookup;
        _fail = fail;
    }

    /// <summary>The caller's own exception for a rule the reader does not check.</summary>
    public Exception Failure(string message) => _fail(message);

    /// <summary>Returns the non-empty value of <paramref name="name"/>, or <see langword="null"/>.</summary>
    public string? Optional(string name) => _lookup(name) is { Length: > 0 } value ? value : null;

    /// <summary>Returns the non-empty value of <paramref name="name"/> or throws.</summary>
    public string Require(string name)
        => _lookup(name) is { Length: > 0 } value
            ? value
            : throw _fail($"Required environment variable {name} is not set.");

    /// <summary>Reads a non-negative integer that is at least <paramref name="minimum"/>; <paramref name="fallback"/> when unset.</summary>
    public int ReadInt(string name, int fallback, int minimum)
    {
        if (_lookup(name) is not { Length: > 0 } text)
        {
            return fallback;
        }

        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value >= minimum
            ? value
            : throw _fail($"Environment variable {name} must be an integer >= {minimum}.");
    }

    /// <summary>Reads a non-negative integer between <paramref name="minimum"/> and <paramref name="maximum"/>; <paramref name="fallback"/> when unset.</summary>
    public long ReadLong(string name, long fallback, long minimum, long maximum)
    {
        if (_lookup(name) is not { Length: > 0 } text)
        {
            return fallback;
        }

        return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long value) && value >= minimum && value <= maximum
            ? value
            : throw _fail($"Environment variable {name} must be an integer between {minimum} and {maximum}.");
    }

    /// <summary>Reads a host-suffix list separated by comma, semicolon or space; <paramref name="defaults"/> when unset or blank.</summary>
    public string[] ReadHostSuffixes(string name, string[] defaults)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        string? text = _lookup(name);
        string[] suffixes = string.IsNullOrWhiteSpace(text)
            ? defaults
            : text.Split(s_suffixSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return suffixes.Length == 0
            ? throw _fail($"{name} must list at least one host suffix.")
            : suffixes;
    }
}
