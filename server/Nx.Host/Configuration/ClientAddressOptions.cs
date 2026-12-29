// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Nalix.Hosting;
using Nalix.Network.Options;

namespace Nx.Host.Configuration;

/// <summary>
/// Real-client-address settings: which reverse proxies may assert the client IP and through which header.
/// Disabled (the forwarded header is never read) unless <c>NX_TRUSTED_PROXIES</c> lists at least one proxy.
/// </summary>
internal sealed class ClientAddressOptions
{
    internal const string TrustedProxiesVariable = "NX_TRUSTED_PROXIES";
    internal const string HeaderVariable = "NX_CLIENT_IP_HEADER";
    internal const string TrustedProxiesFileName = "nx_trusted_proxies.txt";
    internal const int MaxTrustedProxies = 64;
    internal const int MinIPv4Prefix = 8;
    internal const int MinIPv6Prefix = 16;

    // About two seconds in all: far longer than one read of this small file, short enough not to hide a lasting fault.
    private const int MaxReplaceAttempts = 20;
    private const int ReplaceRetryDelayMilliseconds = 100;

    public IReadOnlyList<IPNetwork> TrustedProxies { get; init; } = [];

    public ForwardedClientIpHeader Header { get; init; } = ForwardedClientIpHeader.CfConnectingIp;

    public bool Enabled => this.TrustedProxies.Count > 0;

    /// <summary>Parses the two environment values; throws naming the variable (and entry index) only, never the entry text.</summary>
    internal static ClientAddressOptions Parse(string? trustedProxies, string? header)
    {
        List<IPNetwork> networks = [];
        if (!string.IsNullOrWhiteSpace(trustedProxies))
        {
            int index = 0;
            foreach (string raw in trustedProxies.Split(','))
            {
                string entry = raw.Trim();
                if (entry.Length == 0)
                {
                    continue;
                }

                index++;
                if (index > MaxTrustedProxies)
                {
                    throw new InvalidOperationException($"{TrustedProxiesVariable} lists more than {MaxTrustedProxies} entries.");
                }

                networks.Add(ParseEntry(entry, index));
            }
        }

        return new ClientAddressOptions
        {
            TrustedProxies = networks,
            Header = ParseHeader(header),
        };
    }

    private static IPNetwork ParseEntry(string entry, int index)
    {
        IPNetwork network;
        bool parsed;
        if (entry.Contains('/', StringComparison.Ordinal))
        {
            parsed = IPNetwork.TryParse(entry, out network);
        }
        else if (IPAddress.TryParse(entry, out IPAddress? address))
        {
            network = new IPNetwork(address, address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128);
            parsed = true;
        }
        else
        {
            network = default;
            parsed = false;
        }

        if (!parsed)
        {
            throw new InvalidOperationException($"{TrustedProxiesVariable} entry {index.ToString(CultureInfo.InvariantCulture)} is not a valid IP or CIDR.");
        }

        int minimumPrefix = network.BaseAddress.AddressFamily == AddressFamily.InterNetwork ? MinIPv4Prefix : MinIPv6Prefix;
        if (network.PrefixLength < minimumPrefix)
        {
            throw new InvalidOperationException($"{TrustedProxiesVariable} entry {index.ToString(CultureInfo.InvariantCulture)} is too broad (minimum prefix length is /{MinIPv4Prefix.ToString(CultureInfo.InvariantCulture)} for IPv4 and /{MinIPv6Prefix.ToString(CultureInfo.InvariantCulture)} for IPv6).");
        }

        return network;
    }

    private static ForwardedClientIpHeader ParseHeader(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return ForwardedClientIpHeader.CfConnectingIp;
        }

        string text = value.Trim();
        if (!char.IsLetter(text[0]) || !Enum.TryParse(text, ignoreCase: true, out ForwardedClientIpHeader parsed) || !Enum.IsDefined(parsed))
        {
            throw new InvalidOperationException($"{HeaderVariable} is not a supported value (CfConnectingIp, XRealIp, XForwardedFor, Auto).");
        }

        return parsed;
    }

    /// <summary>
    /// Writes the trusted list (or an empty file) where Nalix reads it; replaces any different content atomically.
    /// A file that already holds the list is left alone, because Nalix watches it and Windows refuses to replace a file that is open.
    /// </summary>
    /// <param name="directory">The folder Nalix reads the list from.</param>
    /// <param name="betweenAttempts">The wait after a refused replacement; null sleeps for the retry delay.</param>
    internal void WriteTrustedProxiesFile(string directory, Action? betweenAttempts = null)
    {
        _ = Directory.CreateDirectory(directory);
        StringBuilder content = new();
        foreach (IPNetwork network in this.TrustedProxies)
        {
            _ = content.Append(network.BaseAddress.ToString()).Append('/').Append(network.PrefixLength.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        string target = Path.Combine(directory, TrustedProxiesFileName);
        byte[] bytes = Encoding.UTF8.GetBytes(content.ToString());
        if (HoldsExactly(target, bytes))
        {
            return;
        }

        string temp = Path.Combine(directory, TrustedProxiesFileName + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllBytes(temp, bytes);
            Replace(temp, target, betweenAttempts ?? (static () => Thread.Sleep(ReplaceRetryDelayMilliseconds)));
        }
        catch
        {
            DeleteLeftover(temp);
            throw;
        }
    }

    /// <summary>
    /// Moves over the target. On Windows that is refused while Nalix reads the old file (it shares no delete access),
    /// so a refusal is retried a few times; the last one propagates and the start fails.
    /// </summary>
    private static void Replace(string source, string target, Action betweenAttempts)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(source, target, overwrite: true);
                return;
            }
            catch (Exception ex) when (attempt < MaxReplaceAttempts && ex is IOException or UnauthorizedAccessException)
            {
                betweenAttempts();
            }
        }
    }

    private static void DeleteLeftover(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The caller is already throwing the reason the replacement failed; a leftover file must not replace it.
        }
    }

    private static bool HoldsExactly(string path, byte[] expected)
    {
        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length != expected.Length)
            {
                return false;
            }

            byte[] actual = new byte[expected.Length];
            stream.ReadExactly(actual);
            return actual.AsSpan().SequenceEqual(expected);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Points Nalix at the trusted-proxy file and, only when proxies are listed, enables trusted-only forwarded headers.</summary>
    internal INetworkApplicationBuilder Apply(INetworkApplicationBuilder builder)
    {
        _ = builder.Configure<TrustedProxyOptions>(o => o.StoreFileName = TrustedProxiesFileName);
        bool enabled = this.Enabled;
        ForwardedClientIpHeader header = this.Header;
        // Always set explicitly: Nalix option instances are process-wide, so a disabled host must not inherit a previous host's Enabled = true.
        _ = builder.Configure<ForwardedHeadersOptions>(o =>
        {
            o.Enabled = enabled;
            o.RequireTrustedProxy = true;
            o.ClientIpHeader = header;
        });

        return builder;
    }
}
