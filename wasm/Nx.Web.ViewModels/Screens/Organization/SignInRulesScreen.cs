// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Organizations;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens.Organization;

/// <summary>A sentence that says who a stricter rule makes sign in again, with the new number.</summary>
/// <param name="Key">Localization key; <c>{0}</c> is <paramref name="Value"/>.</param>
/// <param name="Value">The new value of the rule.</param>
public readonly record struct SignInRuleWarning(string Key, int Value);

/// <summary>State of the sign-in rules card of the <c>/settings</c> page.</summary>
public sealed class SignInRulesScreen
{
    /// <summary>Lowest minimum password length. These ranges are the ones the server accepts.</summary>
    public const int LowestPasswordLength = 8;

    /// <summary>Highest minimum password length.</summary>
    public const int HighestPasswordLength = 64;

    /// <summary>Longest idle time, in days.</summary>
    public const int HighestIdleDays = 30;

    /// <summary>Longest session, in days.</summary>
    public const int HighestMaxDays = 90;

    /// <summary>Highest device limit.</summary>
    public const int HighestDevices = 20;

    private readonly LoadSequence _loads = new();
    private readonly ScreenCommand _command = new();
    private readonly Func<IOrganizationSettingsSocketClient?> _client;
    private readonly Func<string, bool> _can;
    private readonly List<SignInRuleWarning> _warnings = [];
    private SignInRulesSnapshot _stored;
    private int _version;

    /// <summary>Initializes the card.</summary>
    public SignInRulesScreen(Func<IOrganizationSettingsSocketClient?> client, Func<string, bool> can)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        _client = client;
        _can = can;
    }

    /// <summary>Gets a value indicating whether the rules may be changed.</summary>
    public bool CanManage => _can(AdminPermissions.SettingsManage);

    /// <summary>Gets or sets the typed minimum password length.</summary>
    public int MinPasswordLength { get; set; }

    /// <summary>Gets or sets the typed idle days.</summary>
    public int SessionIdleDays { get; set; }

    /// <summary>Gets or sets the typed latest session end, in days.</summary>
    public int SessionMaxDays { get; set; }

    /// <summary>Gets or sets the chosen device limit; <c>0</c> is no limit.</summary>
    public int MaxDevices { get; set; }

    /// <summary>Gets a value indicating whether the server values have been loaded.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Gets a value indicating whether a save request is in flight.</summary>
    public bool IsBusy => _command.IsBusy;

    /// <summary>Gets a value indicating whether the typed values differ from the stored ones.</summary>
    public bool IsChanged => this.IsLoaded && this.Typed != _stored;

    /// <summary>Gets the localization key of the last load error, or null.</summary>
    public string? LoadErrorKey { get; private set; }

    /// <summary>Gets the localization key of the last save error, or null.</summary>
    public string? SaveErrorKey { get; private set; }

    /// <summary>Gets what the open confirmation says; empty when none is open.</summary>
    public IReadOnlyList<SignInRuleWarning> Warnings => _warnings;

    /// <summary>Gets a value indicating whether the confirmation is open.</summary>
    public bool IsConfirming => _warnings.Count > 0;

    /// <summary>Gets a value indicating whether the typed password length is outside what the server accepts.</summary>
    public bool IsPasswordFaulty => this.MinPasswordLength is < LowestPasswordLength or > HighestPasswordLength;

    /// <summary>Gets a value indicating whether the typed idle days are outside what the server accepts.</summary>
    public bool IsIdleFaulty => this.SessionIdleDays is < 1 or > HighestIdleDays;

    /// <summary>
    /// Gets the localization key of what is wrong with the typed latest session end, or null: outside what the server
    /// accepts, or sooner than the idle time.
    /// </summary>
    public string? MaxFaultKey
        => this.SessionMaxDays is < 1 or > HighestMaxDays ? "SignInRules_Error_Between"
            : this.IsMaxBelowIdle ? "SignInRules_Error_MaxBelowIdle"
            : null;

    /// <summary>Gets a value indicating whether the latest session end is allowed by itself but comes before the idle time.</summary>
    public bool IsMaxBelowIdle
        => this.SessionMaxDays is >= 1 and <= HighestMaxDays && !this.IsIdleFaulty && this.SessionMaxDays < this.SessionIdleDays;

    private SignInRulesSnapshot Typed => new(this.MinPasswordLength, this.SessionIdleDays, this.SessionMaxDays, this.MaxDevices);

    /// <summary>Loads the rules from the server, replacing what was typed.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        IOrganizationSettingsSocketClient? client = _client();
        if (client is null)
        {
            return;
        }

        await _loads.RunAsync(
            static _ => { },
            k => this.LoadErrorKey = k,
            async ticket =>
            {
                (OpStatus status, SignInRulesSnapshot rules, int version) = await client.GetSignInRulesAsync(ct).ConfigureAwait(false);
                if (!_loads.IsCurrent(ticket))
                {
                    return;
                }

                if (status != OpStatus.Ok)
                {
                    this.LoadErrorKey = ScreenErrors.ForStatus(status);
                    return;
                }

                _stored = rules;
                _version = version;
                this.MinPasswordLength = rules.MinPasswordLength;
                this.SessionIdleDays = rules.SessionIdleDays;
                this.SessionMaxDays = rules.SessionMaxDays;
                this.MaxDevices = rules.MaxDevices;
                _warnings.Clear();
                this.IsLoaded = true;
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Saves the typed rules. When they end sessions sooner or allow fewer devices, the first call only opens the
    /// confirmation. Returns <see langword="true"/> when the server stored them.
    /// </summary>
    public async Task<bool> SubmitAsync(CancellationToken ct = default)
    {
        if (!this.IsChanged || this.IsBusy || !this.Prepare())
        {
            return false;
        }

        return _warnings.Count == 0 && await this.SaveAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Checks the typed rules before anything is sent. False when they are out of range; true otherwise, with the
    /// confirmation open when they are stricter than the stored ones.
    /// </summary>
    public bool Prepare()
    {
        this.SaveErrorKey = null;
        _warnings.Clear();
        if (!this.IsInRange())
        {
            this.SaveErrorKey = "SignInRules_Error_Range";
            return false;
        }

        if (this.SessionIdleDays < _stored.SessionIdleDays)
        {
            _warnings.Add(new("SignInRules_Warn_Idle", this.SessionIdleDays));
        }

        if (this.SessionMaxDays < _stored.SessionMaxDays)
        {
            _warnings.Add(new("SignInRules_Warn_Max", this.SessionMaxDays));
        }

        if (this.MaxDevices != 0 && (_stored.MaxDevices == 0 || this.MaxDevices < _stored.MaxDevices))
        {
            _warnings.Add(new("SignInRules_Warn_Devices", this.MaxDevices));
        }

        return true;
    }

    /// <summary>Puts the stored values back and forgets why a save did not happen.</summary>
    public void Revert()
    {
        this.MinPasswordLength = _stored.MinPasswordLength;
        this.SessionIdleDays = _stored.SessionIdleDays;
        this.SessionMaxDays = _stored.SessionMaxDays;
        this.MaxDevices = _stored.MaxDevices;
        this.SaveErrorKey = null;
        _warnings.Clear();
    }

    /// <summary>Saves after the confirmation.</summary>
    public async Task<bool> ConfirmAsync(CancellationToken ct = default)
    {
        bool saved = await this.SaveAsync(ct).ConfigureAwait(false);
        _warnings.Clear();
        return saved;
    }

    /// <summary>Closes the confirmation without saving.</summary>
    public void Cancel() => _warnings.Clear();

    private bool IsInRange()
        => !this.IsPasswordFaulty && !this.IsIdleFaulty && this.MaxFaultKey is null
            && this.MaxDevices is >= 0 and <= HighestDevices;

    private async Task<bool> SaveAsync(CancellationToken ct)
    {
        IOrganizationSettingsSocketClient? client = _client();
        if (client is null)
        {
            this.SaveErrorKey = ScreenErrors.Network;
            return false;
        }

        SignInRulesSnapshot typed = this.Typed;
        bool stale = false;
        bool saved = await _command.RunAsync(
            () => client.SetSignInRulesAsync(typed, _version, ct),
            k => this.SaveErrorKey = k,
            ct,
            status =>
            {
                stale = status == OpStatus.Stale;
                return stale ? "SignInRules_Error_Stale" : ScreenErrors.ForStatus(status);
            }).ConfigureAwait(false);

        // After a save the version has moved on; after a refusal the card shows what the other administrator stored.
        if (saved || stale)
        {
            await this.LoadAsync(ct).ConfigureAwait(false);
        }

        return saved;
    }
}
