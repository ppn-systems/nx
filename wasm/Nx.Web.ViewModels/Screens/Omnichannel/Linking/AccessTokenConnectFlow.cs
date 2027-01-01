// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Accounts;

namespace Nx.Web.ViewModels.Screens.Omnichannel.Linking;

/// <summary>Phase of the access-token connect dialog.</summary>
public enum AccessTokenConnectPhase
{
    /// <summary>No dialog.</summary>
    Closed,

    /// <summary>The form is open.</summary>
    Editing,

    /// <summary>The request is in flight.</summary>
    Sending,

    /// <summary>The account was connected or its token replaced.</summary>
    Done,
}

/// <summary>The form field a local validation failure points at.</summary>
public enum AccessTokenConnectField
{
    /// <summary>No field.</summary>
    None,

    /// <summary>The external account id.</summary>
    ExternalId,

    /// <summary>The display name.</summary>
    DisplayName,

    /// <summary>The access token.</summary>
    Token,
}

/// <summary>
/// State machine of the connect / token-update dialog of platforms linked by access token. The token is a write-only
/// credential: it appears only as the argument of <see cref="SubmitAsync"/> and is never kept by this class.
/// </summary>
public sealed class AccessTokenConnectFlow : IDisposable
{
    /// <summary>Maximum length of an external account id.</summary>
    public const int MaxExternalIdLength = 32;

    /// <summary>Maximum length of a display name.</summary>
    public const int MaxNameLength = 100;

    /// <summary>Maximum length of an access token.</summary>
    public const int MaxTokenLength = 512;

    private readonly Func<IChannelAccountSocketClient?> _client;
    private readonly Func<Task> _reload;

    /// <summary>Initializes the flow.</summary>
    /// <param name="client">Accessor of the live channel-account client.</param>
    /// <param name="reload">Reloads the account list after a successful submit.</param>
    public AccessTokenConnectFlow(Func<IChannelAccountSocketClient?> client, Func<Task> reload)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(reload);
        _client = client;
        _reload = reload;
    }

    /// <summary>Raised after any observable state change.</summary>
    public event Action? Changed;

    /// <summary>Gets the current phase.</summary>
    public AccessTokenConnectPhase Phase { get; private set; }

    /// <summary>Gets a value indicating whether the dialog is open.</summary>
    public bool IsOpen => this.Phase != AccessTokenConnectPhase.Closed;

    /// <summary>Gets the platform of the open dialog.</summary>
    public ChannelKind Kind { get; private set; }

    /// <summary>Gets which characters the external account id of <see cref="Kind"/> may hold.</summary>
    public ExternalAccountIdFormat IdFormat => ChannelCapabilitiesTable.For(this.Kind).ExternalAccountIdFormat;

    /// <summary>Gets the account whose token is replaced, or <see cref="Guid.Empty"/> for a new account.</summary>
    public Guid TargetAccountId { get; private set; }

    /// <summary>Gets the display name of the target account (dialog title only).</summary>
    public string TargetDisplayName { get; private set; } = string.Empty;

    /// <summary>Gets the localization key of the dialog-level error, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Gets the localization key of the first invalid field, or null.</summary>
    public string? FieldErrorKey { get; private set; }

    /// <summary>Gets the first invalid field.</summary>
    public AccessTokenConnectField FieldInError { get; private set; }

    /// <summary>Opens the dialog to connect a new account; a platform not linked by access token is ignored.</summary>
    /// <param name="kind">The platform.</param>
    public void OpenNew(ChannelKind kind)
    {
        if (!IsTokenLinked(kind))
        {
            return;
        }

        this.Kind = kind;
        this.TargetAccountId = Guid.Empty;
        this.TargetDisplayName = string.Empty;
        this.BeginEditing();
    }

    /// <summary>Opens the dialog to replace the token of an account linked by access token; other rows are ignored.</summary>
    /// <param name="row">The account row.</param>
    public void OpenUpdate(ChannelAccountSnapshot row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!IsTokenLinked(row.Kind))
        {
            return;
        }

        this.Kind = row.Kind;
        this.TargetAccountId = row.ChannelAccountId;
        this.TargetDisplayName = row.DisplayName ?? string.Empty;
        this.BeginEditing();
    }

    /// <summary>Validates and sends the form. This is the only place the token appears.</summary>
    /// <param name="externalAccountId">The external account id (new account only).</param>
    /// <param name="displayName">The display name.</param>
    /// <param name="accessToken">The access token.</param>
    /// <returns>True when the Host accepted the request.</returns>
    public async Task<bool> SubmitAsync(string externalAccountId, string displayName, string accessToken)
    {
        if (this.Phase != AccessTokenConnectPhase.Editing)
        {
            return false;
        }

        AccessTokenTextKeys texts = ChannelPresentationTable.For(this.Kind).AccessToken!;
        bool update = this.TargetAccountId != Guid.Empty;
        string id = (externalAccountId ?? string.Empty).Trim();
        string name = (displayName ?? string.Empty).Trim();
        string token = (accessToken ?? string.Empty).Trim();

        this.ErrorKey = null;
        this.FieldErrorKey = null;
        this.FieldInError = AccessTokenConnectField.None;

        // Mirrors server/Nx.Domain/Omnichannel/Accounts/AccessTokenCredentials.cs (wasm/ may not reference server/*).
        if (update ? id.Length != 0 : !IsValidExternalId(id, this.IdFormat))
        {
            return this.Invalid(AccessTokenConnectField.ExternalId, texts.ExternalIdError);
        }

        if (!IsValidName(name, required: !update))
        {
            return this.Invalid(AccessTokenConnectField.DisplayName, texts.NameError);
        }

        if (!IsValidToken(token))
        {
            return this.Invalid(AccessTokenConnectField.Token, texts.TokenError);
        }

        this.Phase = AccessTokenConnectPhase.Sending;
        this.Raise();

        IChannelAccountSocketClient? client = _client();
        if (client is null)
        {
            return this.Fail(ScreenErrors.Network);
        }

        OpStatus status;
        try
        {
            status = await client.ConnectAccessTokenAccountAsync(this.Kind, this.TargetAccountId, id, name, token, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex, CancellationToken.None))
        {
            return this.Fail(ScreenErrors.ForException(ex));
        }

        if (status == OpStatus.Ok)
        {
            // The list must reload whatever happened to the dialog while the request ran.
            if (this.Phase == AccessTokenConnectPhase.Sending)
            {
                this.Phase = AccessTokenConnectPhase.Done;
                this.Raise();
            }

            try
            {
                await _reload().ConfigureAwait(false);
            }
            catch (Exception ex) when (ScreenErrors.IsTransport(ex, CancellationToken.None))
            {
                // The list keeps its previous rows; the next poll retries.
            }

            return true;
        }

        if (this.Phase != AccessTokenConnectPhase.Sending)
        {
            // The dialog was closed or the connection replaced while the request ran.
            return false;
        }

        return this.Fail(KeyFor(status, texts));
    }

    /// <summary>Closes the dialog and clears its errors.</summary>
    public void Close()
    {
        this.Phase = AccessTokenConnectPhase.Closed;
        this.ErrorKey = null;
        this.FieldErrorKey = null;
        this.FieldInError = AccessTokenConnectField.None;
        this.Raise();
    }

    /// <summary>Called when the socket connection was replaced: a request in flight can never be answered.</summary>
    public void OnConnectionReplaced()
    {
        if (this.Phase == AccessTokenConnectPhase.Sending)
        {
            this.ErrorKey = ScreenErrors.Network;
            this.Phase = AccessTokenConnectPhase.Editing;
            this.Raise();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
    }

    private static string KeyFor(OpStatus status, AccessTokenTextKeys texts)
        => status switch
        {
            OpStatus.Invalid => texts.InvalidError,
            OpStatus.Conflict => texts.ConflictError,
            OpStatus.Unavailable => texts.NotConfiguredError,
            OpStatus.Forbidden or OpStatus.Unauthorized => texts.NoPermissionError,
            OpStatus.NotFound => texts.NotFoundError,
            OpStatus.RateLimited => "Error_RateLimited",
            OpStatus.Ok or OpStatus.Fault or OpStatus.Stale => "Error_Generic",
            _ => "Error_Generic",
        };

    private static bool IsTokenLinked(ChannelKind kind)
        => ChannelCapabilitiesTable.For(kind).Linking == AccountLinking.AccessToken
            && ChannelPresentationTable.For(kind).AccessToken is not null;

    private static bool IsValidExternalId(string value, ExternalAccountIdFormat format)
    {
        if (value.Length is < 1 or > MaxExternalIdLength)
        {
            return false;
        }

        foreach (char c in value)
        {
            bool ok = format switch
            {
                ExternalAccountIdFormat.Any => !char.IsControl(c),
                ExternalAccountIdFormat.Digits => c is >= '0' and <= '9',
                _ => false,
            };
            if (!ok)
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
        this.FieldInError = AccessTokenConnectField.None;
        this.Phase = AccessTokenConnectPhase.Editing;
        this.Raise();
    }

    private bool Invalid(AccessTokenConnectField field, string key)
    {
        this.FieldInError = field;
        this.FieldErrorKey = key;
        this.Raise();
        return false;
    }

    private bool Fail(string key)
    {
        this.ErrorKey = key;
        this.Phase = AccessTokenConnectPhase.Editing;
        this.Raise();
        return false;
    }

    private void Raise() => this.Changed?.Invoke();
}
