// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Nx.Connector.Messenger.Configuration;

/// <summary>Thrown when a required environment variable is missing or malformed; names the variable, never its value.</summary>
internal sealed class MessengerConfigurationException : Exception
{
    public MessengerConfigurationException(string message)
        : base(message)
    {
    }
}

/// <summary>Runtime settings of the Messenger connector, read from environment variables.</summary>
internal sealed partial class MessengerConnectorOptions
{
    public const string PostgresVariable = "NX_POSTGRES_CONNECTION_STRING";
    public const string PageTokenVariablePrefix = "NX_MESSENGER_PAGE_TOKEN_";
    public const string PageTokensVariable = "NX_MESSENGER_PAGE_TOKENS";
    public const string PageTokenKeyVariable = "NX_PAGE_TOKEN_KEY";

    private const int MaxCallTimeoutSeconds = 40;
    private const int MaxPageIdLength = 32;
    private const int MaxTokenLength = 512;

    private readonly Func<string, string?> _lookup;

    private MessengerConnectorOptions(Func<string, string?> lookup, string connectionString)
    {
        _lookup = lookup;
        this.ConnectionString = connectionString;
    }

    public string ConnectionString { get; }

    public string Environment { get; private init; } = "production";

    /// <summary>Base64 master key of the Page token store; <see langword="null"/> means environment-token-only mode. Never printed.</summary>
    public string? PageTokenKey { get; private init; }

    public TimeSpan SweepInterval { get; private init; } = TimeSpan.FromSeconds(30);

    /// <summary>Deadline of one Graph call; a timed-out call is an unknown outcome and is never retried.</summary>
    public TimeSpan CallTimeout { get; private init; } = TimeSpan.FromSeconds(30);

    public string GraphVersion { get; private init; } = "v21.0";

    public string GraphBaseUrl { get; private init; } = "https://graph.facebook.com/";

    /// <summary>Reads the options through <paramref name="lookup"/> (the process environment in production).</summary>
    public static MessengerConnectorOptions Load(Func<string, string?> lookup)
    {
        ArgumentNullException.ThrowIfNull(lookup);

        string connectionString = lookup(PostgresVariable) is { Length: > 0 } cs
            ? cs
            : throw new MessengerConfigurationException($"Required environment variable {PostgresVariable} is not set.");

        if (lookup(PageTokensVariable) is { Length: > 0 } tokenList && !IsValidPageTokenList(tokenList))
        {
            throw new MessengerConfigurationException($"Environment variable {PageTokensVariable} must be a comma-separated list of <pageId>=<token>.");
        }

        string? pageTokenKey = null;
        if (lookup(PageTokenKeyVariable) is { Length: > 0 } keyText)
        {
            Span<byte> probe = stackalloc byte[33];
            if (!Convert.TryFromBase64String(keyText.Trim(), probe, out int keyBytes) || keyBytes != 32)
            {
                throw new MessengerConfigurationException($"{PageTokenKeyVariable} must be the base64 encoding of exactly 32 bytes.");
            }

            pageTokenKey = keyText;
        }

        string environment = lookup("NX_ENVIRONMENT") is { Length: > 0 } env ? env : "production";

        int callTimeoutSeconds = ReadInt(lookup, "NX_MESSENGER_CALL_TIMEOUT_SECONDS", 30, 1);
        if (callTimeoutSeconds > MaxCallTimeoutSeconds)
        {
            throw new MessengerConfigurationException("Environment variable NX_MESSENGER_CALL_TIMEOUT_SECONDS must be an integer between 1 and 40.");
        }

        string version = lookup("NX_MESSENGER_GRAPH_VERSION") is { Length: > 0 } v ? v : "v21.0";
        if (!GraphVersionPattern().IsMatch(version))
        {
            throw new MessengerConfigurationException("Environment variable NX_MESSENGER_GRAPH_VERSION must look like v21.0.");
        }

        string baseUrl = lookup("NX_MESSENGER_GRAPH_BASE_URL") is { Length: > 0 } b ? b : "https://graph.facebook.com/";
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out Uri? uri)
            || !(uri.Scheme == Uri.UriSchemeHttps
                || (uri.Scheme == Uri.UriSchemeHttp && string.Equals(environment, "Development", StringComparison.OrdinalIgnoreCase))))
        {
            throw new MessengerConfigurationException("Environment variable NX_MESSENGER_GRAPH_BASE_URL must be an absolute https URL (http only when NX_ENVIRONMENT is Development).");
        }

        if (!baseUrl.EndsWith('/'))
        {
            baseUrl += "/";
        }

        return new MessengerConnectorOptions(lookup, connectionString)
        {
            Environment = environment,
            SweepInterval = TimeSpan.FromSeconds(ReadInt(lookup, "NX_MESSENGER_SWEEP_SECONDS", 30, 1)),
            CallTimeout = TimeSpan.FromSeconds(callTimeoutSeconds),
            GraphVersion = version,
            PageTokenKey = pageTokenKey,
            GraphBaseUrl = baseUrl,
        };
    }

    /// <summary>
    /// Reads the Page access token of one Page on demand. The value is never stored, printed or logged by this type.
    /// Returns <see langword="null"/> for a malformed page id or an unset variable.
    /// </summary>
    public string? PageAccessToken(string pageId)
    {
        if (!IsPageId(pageId))
        {
            return null;
        }

        if (_lookup(PageTokenVariablePrefix + pageId) is { Length: > 0 } token)
        {
            return token;
        }

        return _lookup(PageTokensVariable) is { Length: > 0 } list ? FindInList(list, pageId) : null;
    }

    public override string ToString() => nameof(MessengerConnectorOptions);

    private static string? FindInList(string list, string pageId)
    {
        ReadOnlySpan<char> rest = list;
        while (!rest.IsEmpty)
        {
            int comma = rest.IndexOf(',');
            ReadOnlySpan<char> entry = comma < 0 ? rest : rest[..comma];
            rest = comma < 0 ? default : rest[(comma + 1)..];

            int eq = entry.IndexOf('=');
            if (eq > 0 && entry[..eq].SequenceEqual(pageId))
            {
                return entry[(eq + 1)..].ToString();
            }
        }

        return null;
    }

    private static bool IsValidPageTokenList(string list)
    {
        System.Collections.Generic.HashSet<string> seen = new(StringComparer.Ordinal);
        ReadOnlySpan<char> rest = list;
        while (true)
        {
            int comma = rest.IndexOf(',');
            ReadOnlySpan<char> entry = comma < 0 ? rest : rest[..comma];

            int eq = entry.IndexOf('=');
            if (eq <= 0)
            {
                return false;
            }

            string id = entry[..eq].ToString();
            ReadOnlySpan<char> token = entry[(eq + 1)..];
            if (!IsPageId(id) || !seen.Add(id) || token.Length is 0 or > MaxTokenLength)
            {
                return false;
            }

            foreach (char c in token)
            {
                if (!(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '~' or '-'))
                {
                    return false;
                }
            }

            if (comma < 0)
            {
                return true;
            }

            rest = rest[(comma + 1)..];
        }
    }

    private static bool IsPageId(string? pageId)
    {
        if (pageId is not { Length: > 0 and <= MaxPageIdLength })
        {
            return false;
        }

        foreach (char c in pageId)
        {
            if (c is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }

    private static int ReadInt(Func<string, string?> lookup, string name, int fallback, int minimum)
    {
        if (lookup(name) is not { Length: > 0 } text)
        {
            return fallback;
        }

        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value >= minimum
            ? value
            : throw new MessengerConfigurationException($"Environment variable {name} must be an integer >= {minimum}.");
    }

    [GeneratedRegex("^v[0-9]{1,2}\\.[0-9]{1,2}$", RegexOptions.CultureInvariant)]
    private static partial Regex GraphVersionPattern();
}
