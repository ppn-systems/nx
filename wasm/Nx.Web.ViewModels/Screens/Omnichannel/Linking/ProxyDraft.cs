// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Text;
using Nx.Contracts.Omnichannel.Proxies;
using Nx.Socket.Omnichannel.Accounts;

namespace Nx.Web.ViewModels.Screens.Omnichannel.Linking;

/// <summary>What happens to the user name and password of the proxy being edited.</summary>
public enum ProxyCredentialMode
{
    /// <summary>The stored ones stay.</summary>
    Keep,

    /// <summary>New ones are typed.</summary>
    Change,

    /// <summary>The stored ones are removed.</summary>
    Remove,
}

/// <summary>
/// What is typed into the proxy form. The password lives here and nowhere else; <see cref="ClearSecrets"/> drops it
/// when the form is sent, closed or its connection is replaced.
/// </summary>
public sealed class ProxyDraft
{
    /// <summary>Longest name.</summary>
    public const int MaxNameLength = 80;

    /// <summary>Longest host.</summary>
    public const int MaxHostLength = 253;

    /// <summary>Longest user name or password in UTF-8 bytes.</summary>
    public const int MaxCredentialBytes = 255;

    /// <summary>Longest line that can be pasted into the host box.</summary>
    public const int MaxPasteLength = 800;

    // A change of at least this many characters at once is a paste, not a key.
    private const int PasteStep = 4;

    /// <summary>Initializes a form for a new proxy, or for <paramref name="original"/>.</summary>
    public ProxyDraft(EgressProxySnapshot? original, bool canStoreCredentials)
    {
        this.Original = original;
        this.CanStoreCredentials = canStoreCredentials;
        if (original is not null)
        {
            this.Name = original.Name;
            this.Kind = original.Kind;
            this.Host = original.Host;
            this.Port = original.Port.ToString(CultureInfo.InvariantCulture);
        }
    }

    /// <summary>Gets the proxy as it was opened, or null for a new one.</summary>
    public EgressProxySnapshot? Original { get; }

    /// <summary>Gets a value indicating whether the server can store a user name and password.</summary>
    public bool CanStoreCredentials { get; }

    private bool _pasting;

    /// <summary>Gets or sets the display name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the protocol.</summary>
    public EgressProxyKind Kind { get; set; } = EgressProxyKind.Http;

    /// <summary>Gets the text of the host box.</summary>
    public string Host { get; private set; } = string.Empty;

    /// <summary>Gets or sets the text of the port box.</summary>
    public string Port { get; set; } = string.Empty;

    /// <summary>Gets or sets the typed user name.</summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>Gets or sets the typed password.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Gets what was asked about stored credentials; see <see cref="ShowsCredentialFields"/>.</summary>
    public ProxyCredentialMode Mode { get; private set; }

    /// <summary>Gets the localization key of what the last paste could not do, or null.</summary>
    public string? PasteNoteKey { get; private set; }

    /// <summary>Gets a value indicating whether a typed password was dropped and has to be typed again.</summary>
    public bool PasswordDropped { get; private set; }

    /// <summary>Gets a value indicating whether the proxy has a stored user name and password.</summary>
    public bool HasStored => this.Original is { HasCredentials: true };

    /// <summary>Gets a value indicating whether protocol, host or port differ from the stored ones.</summary>
    public bool IsMoved
        => this.Original is { } original
            && (this.Kind != original.Kind
                || !string.Equals(this.Host.Trim(), original.Host, StringComparison.OrdinalIgnoreCase)
                || this.ParsedPort != original.Port);

    /// <summary>Gets a value indicating whether the stored password must be typed again because the address changed.</summary>
    public bool MustRetype => this.HasStored && this.Mode == ProxyCredentialMode.Keep && this.IsMoved;

    /// <summary>Gets a value indicating whether the user name and password boxes are shown.</summary>
    public bool ShowsCredentialFields => !this.HasStored || this.Mode == ProxyCredentialMode.Change || this.MustRetype;

    private int ParsedPort
        => int.TryParse(this.Port.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int port) ? port : 0;

    /// <summary>Notes that the next change of the host box is a paste, however short it is.</summary>
    public void MarkPaste() => _pasting = true;

    /// <summary>Takes a change of the host box while typing; a pasted line is taken apart at once.</summary>
    public void TypeHost(string? value)
    {
        string text = value ?? string.Empty;
        bool pasted = _pasting || text.Length - this.Host.Length >= PasteStep;
        _pasting = false;
        this.Host = text;
        this.PasteNoteKey = null;
        if (pasted)
        {
            this.CommitHost();
        }
    }

    /// <summary>Takes the host box apart when it holds more than a host.</summary>
    public void CommitHost()
    {
        ProxyPaste paste = ProxyPaste.Parse(this.Host);
        switch (paste.Status)
        {
            case ProxyPasteStatus.Plain:
                this.Host = paste.Host;
                return;
            case ProxyPasteStatus.Invalid:
                this.Reject("Proxy_Paste_Invalid", "Proxy_Paste_Invalid_Cleared");
                return;
            case ProxyPasteStatus.UnknownProtocol:
                this.Reject("Proxy_Paste_Protocol", "Proxy_Paste_Protocol_Cleared");
                return;
            case ProxyPasteStatus.Ambiguous:
                this.Reject("Proxy_Paste_Ambiguous", "Proxy_Paste_Ambiguous");
                return;
            case ProxyPasteStatus.Parsed:
            default:
                break;
        }

        this.Host = paste.Host;
        this.Kind = paste.Kind ?? this.Kind;
        this.PasteNoteKey = null;
        if (paste.Port is { } port)
        {
            this.Port = port.ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            this.PasteNoteKey = "Proxy_Paste_NoPort";
        }

        if (paste.UserName.Length == 0)
        {
            return;
        }

        if (!this.CanStoreCredentials)
        {
            this.PasteNoteKey = "Proxy_Paste_NoKey";
            return;
        }

        this.UserName = paste.UserName;
        this.Password = paste.Password;
        this.PasswordDropped = false;
        if (this.HasStored)
        {
            this.Mode = ProxyCredentialMode.Change;
        }
    }

    // A line that was not read must not stay readable with a password in it.
    private void Reject(string keptKey, string clearedKey)
    {
        bool secret = ProxyPaste.CanCarryCredentials(this.Host);
        if (secret)
        {
            this.Host = string.Empty;
        }

        this.PasteNoteKey = secret ? clearedKey : keptKey;
    }

    /// <summary>Asks to type new credentials, to remove the stored ones or to keep them.</summary>
    public void SetMode(ProxyCredentialMode mode)
    {
        this.Mode = mode;
        this.UserName = string.Empty;
        this.Password = string.Empty;
        this.PasswordDropped = false;
    }

    /// <summary>Drops the password, and a host box that still holds a whole pasted line with one in it.</summary>
    public void ClearSecrets()
    {
        if (this.Password.Length > 0)
        {
            this.Password = string.Empty;
            this.PasswordDropped = true;
        }

        if (ProxyPaste.Parse(this.Host).Status != ProxyPasteStatus.Plain)
        {
            this.Host = string.Empty;
        }
    }

    /// <summary>Returns the localization key of what keeps the form from being sent, or null, and the field it is about.</summary>
    public (string? Key, FormField Field) Problem()
    {
        // In the order the fields stand in, so that the first wrong field is the first one on the form.
        string host = this.Host.Trim();
        if (host.Length is < 1 or > MaxHostLength || ProxyPaste.Parse(host).Status != ProxyPasteStatus.Plain)
        {
            return ("Proxy_Error_Host", FormField.Host);
        }

        if (this.ParsedPort is < 1 or > 65535)
        {
            return ("Proxy_Error_Port", FormField.Port);
        }

        if (this.Name.Trim().Length is < 1 or > MaxNameLength)
        {
            return ("Proxy_Error_Name", FormField.Name);
        }

        if (!this.ShowsCredentialFields)
        {
            return (null, FormField.None);
        }

        bool hasUser = this.UserName.Length > 0;
        bool hasPassword = this.Password.Length > 0;
        if (!hasUser && !hasPassword)
        {
            // A form that changes stored credentials, or moves a proxy that has them, cannot leave them out.
            return this.HasStored ? ("Proxy_Error_Retype", FormField.Credentials) : (null, FormField.None);
        }

        if (!this.CanStoreCredentials)
        {
            return ("Proxy_Error_NoKey", FormField.None);
        }

        if (!hasUser || !hasPassword
            || Encoding.UTF8.GetByteCount(this.UserName) > MaxCredentialBytes
            || Encoding.UTF8.GetByteCount(this.Password) > MaxCredentialBytes
            || (this.Kind == EgressProxyKind.Http && this.UserName.Contains(':', StringComparison.Ordinal)))
        {
            return ("Proxy_Error_Credentials", FormField.Credentials);
        }

        return (null, FormField.None);
    }

    /// <summary>What to send; credentials go only when their boxes are shown.</summary>
    public EgressProxyDraft ToRequest()
        => new(
            this.Original?.ProxyId ?? Guid.Empty,
            this.Name.Trim(),
            this.Kind,
            this.Host.Trim(),
            this.ParsedPort,
            this.ShowsCredentialFields ? this.UserName : string.Empty,
            this.ShowsCredentialFields ? this.Password : string.Empty,
            this.Mode == ProxyCredentialMode.Remove);
}
