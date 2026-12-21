// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;

namespace Nx.Web.ViewModels.Screens;

/// <summary>Phase of the Facebook Page connect dialog.</summary>
public enum FacebookPagePhase
{
    /// <summary>No dialog.</summary>
    Closed,

    /// <summary>The form is open.</summary>
    Editing,

    /// <summary>The request is in flight.</summary>
    Sending,

    /// <summary>The Page was connected or its token replaced.</summary>
    Done,
}

/// <summary>The form field a local validation failure points at.</summary>
public enum FacebookPageField
{
    /// <summary>No field.</summary>
    None,

    /// <summary>The Page id.</summary>
    PageId,

    /// <summary>The display name.</summary>
    DisplayName,

    /// <summary>The Page access token.</summary>
    Token,
}

/// <summary>
/// State machine of the Facebook Page connect / token-update dialog. The Page access token is a write-only
/// credential: it appears only as the argument of <see cref="SubmitAsync"/> and is never kept by this class.
/// </summary>
public sealed class FacebookPageConnectFlow : IDisposable
{
    /// <summary>Maximum length of a Page id.</summary>
    public const int MaxPageIdLength = 32;

    /// <summary>Maximum length of a display name.</summary>
    public const int MaxNameLength = 100;

    /// <summary>Maximum length of a Page access token.</summary>
    public const int MaxTokenLength = 512;

    private readonly Func<IOmnichannelSocketClient?> _client;
    private readonly Func<Task> _reload;

    /// <summary>Initializes the flow.</summary>
    /// <param name="client">Accessor of the live omnichannel client.</param>
    /// <param name="reload">Reloads the account list after a successful submit.</param>
    public FacebookPageConnectFlow(Func<IOmnichannelSocketClient?> client, Func<Task> reload)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(reload);
        _client = client;
        _reload = reload;
    }

    /// <summary>Raised after any observable state change.</summary>
    public event Action? Changed;

    /// <summary>Gets the current phase.</summary>
    public FacebookPagePhase Phase { get; private set; }

    /// <summary>Gets a value indicating whether the dialog is open.</summary>
    public bool IsOpen => this.Phase != FacebookPagePhase.Closed;

    /// <summary>Gets the account whose token is replaced, or <see cref="Guid.Empty"/> for a new Page.</summary>
    public Guid TargetAccountId { get; private set; }

    /// <summary>Gets the display name of the target account (dialog title only).</summary>
    public string TargetDisplayName { get; private set; } = string.Empty;

    /// <summary>Gets the localization key of the dialog-level error, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets the localization key of the first invalid field, or null.</summary>
    public string? FieldErrorKey { get; private set; }

    /// <summary>Gets the first invalid field.</summary>
    public FacebookPageField FieldInError { get; private set; }

    /// <summary>Opens the dialog to connect a new Page.</summary>
    public void OpenNew()
    {
        this.TargetAccountId = Guid.Empty;
        this.TargetDisplayName = string.Empty;
        this.BeginEditing();
    }

    /// <summary>Opens the dialog to replace the token of an account linked by access token; other rows are ignored.</summary>
    /// <param name="row">The account row.</param>
    public void OpenUpdate(ChannelAccountSnapshot row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (ChannelAccountsScreen.LinkingOf(row) != AccountLinking.AccessToken)
        {
            return;
        }

        this.TargetAccountId = row.ChannelAccountId;
        this.TargetDisplayName = row.DisplayName ?? string.Empty;
        this.BeginEditing();
    }

    /// <summary>Validates and sends the form. This is the only place the token appears.</summary>
    /// <param name="pageId">The Page id (new Page only).</param>
    /// <param name="displayName">The display name.</param>
    /// <param name="pageAccessToken">The Page access token.</param>
    /// <returns>True when the Host accepted the request.</returns>
    public async Task<bool> SubmitAsync(string pageId, string displayName, string pageAccessToken)
    {
        if (this.Phase != FacebookPagePhase.Editing)
        {
            return false;
        }

        bool update = this.TargetAccountId != Guid.Empty;
        string id = (pageId ?? string.Empty).Trim();
        string name = (displayName ?? string.Empty).Trim();
        string token = (pageAccessToken ?? string.Empty).Trim();

        this.ErrorKey = null;
        this.FieldErrorKey = null;
        this.FieldInError = FacebookPageField.None;

        // Mirrors server/Nx.Domain/Omnichannel/FacebookPageCredentials.cs (wasm/ may not reference server/*).
        if (update ? id.Length != 0 : !IsValidPageId(id))
        {
            return this.Invalid(FacebookPageField.PageId, "Channels_Fb_Err_PageId");
        }

        if (!IsValidName(name, required: !update))
        {
            return this.Invalid(FacebookPageField.DisplayName, "Channels_Fb_Err_Name");
        }

        if (!IsValidToken(token))
        {
            return this.Invalid(FacebookPageField.Token, "Channels_Fb_Err_Token");
        }

        this.Phase = FacebookPagePhase.Sending;
        this.Raise();

        IOmnichannelSocketClient? client = _client();
        if (client is null)
        {
            return this.Fail(ScreenErrors.Network);
        }

        OpStatus status;
        try
        {
            status = await client.ConnectFacebookPageAsync(this.TargetAccountId, id, name, token, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            return this.Fail(ScreenErrors.Network);
        }

        if (status == OpStatus.Ok)
        {
            // The list must reload whatever happened to the dialog while the request ran.
            if (this.Phase == FacebookPagePhase.Sending)
            {
                this.Phase = FacebookPagePhase.Done;
                this.Raise();
            }

            try
            {
                await _reload().ConfigureAwait(false);
            }
            catch (Exception ex) when (ScreenErrors.IsTransport(ex) || ex is OperationCanceledException)
            {
                // The list keeps its previous rows; the next poll retries.
            }

            return true;
        }

        if (this.Phase != FacebookPagePhase.Sending)
        {
            // The dialog was closed or the connection replaced while the request ran.
            return false;
        }

        return this.Fail(KeyFor(status));
    }

    /// <summary>Closes the dialog and clears its errors.</summary>
    public void Close()
    {
        this.Phase = FacebookPagePhase.Closed;
        this.ErrorKey = null;
        this.FieldErrorKey = null;
        this.FieldInError = FacebookPageField.None;
        this.Raise();
    }

    /// <summary>Called when the socket connection was replaced: a request in flight can never be answered.</summary>
    public void OnConnectionReplaced()
    {
        if (this.Phase == FacebookPagePhase.Sending)
        {
            this.ErrorKey = ScreenErrors.Network;
            this.Phase = FacebookPagePhase.Editing;
            this.Raise();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
    }

    private static string KeyFor(OpStatus status)
        => status switch
        {
            OpStatus.Invalid => "Channels_Fb_Err_Invalid",
            OpStatus.Conflict => "Channels_Fb_Err_Conflict",
            OpStatus.Unavailable => "Channels_Fb_Err_NotConfigured",
            OpStatus.Forbidden or OpStatus.Unauthorized => "Channels_Fb_Err_NoPermission",
            OpStatus.NotFound => "Channels_Fb_Err_NotFound",
            OpStatus.RateLimited => "Error_RateLimited",
            OpStatus.Ok or OpStatus.Fault => "Error_Generic",
            _ => "Error_Generic",
        };

    private static bool IsValidPageId(string value)
    {
        if (value.Length is < 1 or > MaxPageIdLength)
        {
            return false;
        }

        foreach (char c in value)
        {
            if (c is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsValidName(string value, bool required)
    {
        if (value.Length == 0)
        {
            return !required;
        }

        if (value.Length > MaxNameLength)
        {
            return false;
        }

        foreach (char c in value)
        {
            if (char.IsControl(c))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsValidToken(string value)
    {
        if (value.Length is < 1 or > MaxTokenLength)
        {
            return false;
        }

        foreach (char c in value)
        {
            bool ok = c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '.' or '_' or '~' or '-';
            if (!ok)
            {
                return false;
            }
        }

        return true;
    }

    private void BeginEditing()
    {
        this.ErrorKey = null;
        this.FieldErrorKey = null;
        this.FieldInError = FacebookPageField.None;
        this.Phase = FacebookPagePhase.Editing;
        this.Raise();
    }

    private bool Invalid(FacebookPageField field, string key)
    {
        this.FieldInError = field;
        this.FieldErrorKey = key;
        this.Raise();
        return false;
    }

    private bool Fail(string key)
    {
        this.ErrorKey = key;
        this.Phase = FacebookPagePhase.Editing;
        this.Raise();
        return false;
    }

    private void Raise() => this.Changed?.Invoke();
}
