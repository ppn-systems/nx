// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using Nx.Satellites.Runtime;
using Nx.Satellites.Runtime.Configuration;

namespace Nx.Connector.Messenger.Configuration;

/// <summary>Runtime settings of the Messenger connector, read from environment variables.</summary>
internal sealed partial record MessengerConnectorOptions : ConnectorSettings
{
    public const string PageTokenKeyVariable = "NX_PAGE_TOKEN_KEY";

    // Meta retires each version about two years after its release; read the changelogs before moving it.
    private const string DefaultGraphVersion = "v27.0";

    [SetsRequiredMembers]
    private MessengerConnectorOptions(ConnectorSettings settings)
        : base(settings)
    {
    }

    /// <summary>Base64 master key of the Page token store; <see langword="null"/> means stored Page tokens cannot be read. Never printed.</summary>
    public string? PageTokenKey { get; private init; }

    public string GraphVersion { get; private init; } = DefaultGraphVersion;

    public string GraphBaseUrl { get; private init; } = "https://graph.facebook.com/";

    /// <summary>Reads the options through <paramref name="lookup"/> (the process environment in production).</summary>
    public static MessengerConnectorOptions Load(Func<string, string?> lookup)
    {
        ArgumentNullException.ThrowIfNull(lookup);

        EnvironmentReader reader = new(lookup, static message => new ConnectorConfigurationException(message));
        ConnectorSettings settings = ConnectorSettings.Load(reader, "NX_MESSENGER_SWEEP_SECONDS", "NX_MESSENGER_CALL_TIMEOUT_SECONDS");

        string? pageTokenKey = null;
        if (lookup(PageTokenKeyVariable) is { Length: > 0 } keyText)
        {
            Span<byte> probe = stackalloc byte[33];
            if (!Convert.TryFromBase64String(keyText.Trim(), probe, out int keyBytes) || keyBytes != 32)
            {
                throw new ConnectorConfigurationException($"{PageTokenKeyVariable} must be the base64 encoding of exactly 32 bytes.");
            }

            pageTokenKey = keyText;
        }

        string version = lookup("NX_MESSENGER_GRAPH_VERSION") is { Length: > 0 } v ? v : DefaultGraphVersion;
        if (!GraphVersionPattern().IsMatch(version))
        {
            throw new ConnectorConfigurationException($"Environment variable NX_MESSENGER_GRAPH_VERSION must look like {DefaultGraphVersion}.");
        }

        string baseUrl = lookup("NX_MESSENGER_GRAPH_BASE_URL") is { Length: > 0 } b ? b : "https://graph.facebook.com/";
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out Uri? uri)
            || !(uri.Scheme == Uri.UriSchemeHttps
                || (uri.Scheme == Uri.UriSchemeHttp && string.Equals(settings.Environment, "Development", StringComparison.OrdinalIgnoreCase))))
        {
            throw new ConnectorConfigurationException("Environment variable NX_MESSENGER_GRAPH_BASE_URL must be an absolute https URL (http only when NX_ENVIRONMENT is Development).");
        }

        if (!baseUrl.EndsWith('/'))
        {
            baseUrl += "/";
        }

        return new MessengerConnectorOptions(settings)
        {
            GraphVersion = version,
            PageTokenKey = pageTokenKey,
            GraphBaseUrl = baseUrl,
        };
    }

    [GeneratedRegex("^v[0-9]{1,2}\\.[0-9]{1,2}$", RegexOptions.CultureInvariant)]
    private static partial Regex GraphVersionPattern();
}
