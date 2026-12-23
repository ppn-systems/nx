// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Nx.Contracts.Omnichannel.Proxies;

namespace Nx.Web.ViewModels.Screens;

/// <summary>What the text of the host box turned out to be.</summary>
public enum ProxyPasteStatus
{
    /// <summary>A plain host name or address: nothing to take apart.</summary>
    Plain,

    /// <summary>A line with more than the host in it, taken apart.</summary>
    Parsed,

    /// <summary>A line that looks like an address and cannot be read.</summary>
    Invalid,

    /// <summary>An address with a protocol the server does not offer.</summary>
    UnknownProtocol,
}

/// <summary>
/// One line as a proxy seller sends it: <c>host:port</c>, <c>host:port:user:password</c> or
/// <c>[protocol://][user:password@]host[:port]</c>. An IPv6 address is in brackets whenever anything follows it.
/// User name and password are taken as they stand, without percent-decoding: sellers send them raw.
/// </summary>
public sealed record ProxyPaste(
    ProxyPasteStatus Status,
    string Host = "",
    int? Port = null,
    EgressProxyKind? Kind = null,
    string UserName = "",
    string Password = "")
{
    /// <summary>Keeps the credentials out of any text made from this value.</summary>
    public override string ToString() => $"{nameof(ProxyPaste)} {this.Status}";

    /// <summary>Takes <paramref name="text"/> apart; surrounding spaces are ignored.</summary>
    public static ProxyPaste Parse(string? text)
    {
        string line = (text ?? string.Empty).Trim();
        if (line.Length == 0 || IsIpv6(line))
        {
            return new ProxyPaste(ProxyPasteStatus.Plain, line);
        }

        int scheme = line.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0)
        {
            EgressProxyKind? kind = line[..scheme].ToUpperInvariant() switch
            {
                "HTTP" => EgressProxyKind.Http,
                "SOCKS5" => EgressProxyKind.Socks5,
                _ => null,
            };
            if (kind is null)
            {
                return new ProxyPaste(ProxyPasteStatus.UnknownProtocol);
            }

            string rest = line[(scheme + 3)..];
            if (rest.EndsWith('/'))
            {
                rest = rest[..^1];
            }

            return ParseAuthority(rest, kind) ?? new ProxyPaste(ProxyPasteStatus.Invalid);
        }

        // host:port and host:port:user:password come first: a password may hold '@'.
        if (ParseColonForm(line) is { } colon)
        {
            return colon;
        }

        if (line.Contains('@', StringComparison.Ordinal))
        {
            return ParseAuthority(line, null) ?? new ProxyPaste(ProxyPasteStatus.Invalid);
        }

        if (line.StartsWith('['))
        {
            return ParseAuthority(line, null) ?? new ProxyPaste(ProxyPasteStatus.Invalid);
        }

        return line.Contains(':', StringComparison.Ordinal) || !IsHost(line)
            ? new ProxyPaste(ProxyPasteStatus.Invalid)
            : new ProxyPaste(ProxyPasteStatus.Plain, line);
    }

    // "host:port" or "host:port:user:password"; null when the line is not of this shape.
    private static ProxyPaste? ParseColonForm(string line)
    {
        if (!TrySplitHost(line, out string host, out string rest) || rest.Length == 0)
        {
            return null;
        }

        string[] parts = rest.Split(':', 3);
        if (!TryPort(parts[0], out int port))
        {
            return null;
        }

        return parts.Length switch
        {
            1 => new ProxyPaste(ProxyPasteStatus.Parsed, host, port),
            3 when parts[1].Length > 0 && parts[2].Length > 0
                => new ProxyPaste(ProxyPasteStatus.Parsed, host, port, null, parts[1], parts[2]),
            _ => null,
        };
    }

    // "[user:password@]host[:port]"; the last '@' ends the user part, the first ':' in it ends the user name.
    private static ProxyPaste? ParseAuthority(string text, EgressProxyKind? kind)
    {
        string userName = string.Empty;
        string password = string.Empty;
        int at = text.LastIndexOf('@');
        if (at >= 0)
        {
            string user = text[..at];
            int colon = user.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0 || colon == user.Length - 1)
            {
                return null;
            }

            userName = user[..colon];
            password = user[(colon + 1)..];
        }

        if (!TrySplitHost(text[(at + 1)..].Trim(), out string host, out string rest))
        {
            return null;
        }

        int? port = null;
        if (rest.Length > 0)
        {
            if (!TryPort(rest, out int value))
            {
                return null;
            }

            port = value;
        }

        return new ProxyPaste(ProxyPasteStatus.Parsed, host, port, kind, userName, password);
    }

    // Splits "host:rest" and "[ipv6]:rest"; the host comes back without brackets.
    private static bool TrySplitHost(string text, out string host, out string rest)
    {
        rest = string.Empty;
        if (text.StartsWith('['))
        {
            int close = text.IndexOf(']', StringComparison.Ordinal);
            host = close > 0 ? text[1..close].Trim() : string.Empty;
            if (close < 0 || !IsIpv6(host))
            {
                return false;
            }

            string after = text[(close + 1)..].Trim();
            if (after.Length > 0 && !after.StartsWith(':'))
            {
                return false;
            }

            rest = after.Length > 0 ? after[1..].TrimStart() : string.Empty;
            return after.Length != 1;
        }

        int colon = text.IndexOf(':', StringComparison.Ordinal);
        host = (colon < 0 ? text : text[..colon]).Trim();
        rest = colon < 0 ? string.Empty : text[(colon + 1)..].TrimStart();
        return IsHost(host) && (colon < 0 || rest.Length > 0);
    }

    private static bool TryPort(string text, out int port)
        => int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is >= 1 and <= 65535;

    private static bool IsIpv6(string text)
        => IPAddress.TryParse(text, out IPAddress? address) && address.AddressFamily == AddressFamily.InterNetworkV6
            && !text.Contains('[', StringComparison.Ordinal) && !text.Contains('%', StringComparison.Ordinal);

    private static bool IsHost(string text)
    {
        if (text.Length == 0)
        {
            return false;
        }

        foreach (char c in text)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c) || "/\\@[]%?#:".Contains(c, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}
