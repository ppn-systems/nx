// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Identity.Abstractions;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens.Organization;

/// <summary>State of the <c>/settings</c> page: the organization's name and the typing indicator and read receipt switch.</summary>
public sealed class OrganizationSettingsScreen
{
    /// <summary>The longest name the server accepts.</summary>
    public const int MaxNameLength = 120;

    private readonly LoadSequence _loads = new();
    private readonly ScreenCommand _command = new();
    private readonly ScreenCommand _rename = new();
    private readonly Action<string>? _renamed;
    private readonly Func<IOrganizationSettingsSocketClient?> _client;
    private readonly Func<string, bool> _can;

    /// <summary>Initializes the screen.</summary>
    /// <param name="client">The settings client of the current session.</param>
    /// <param name="can">Whether the signed-in member holds a permission.</param>
    /// <param name="renamed">Receives the new name once the server has accepted it.</param>
    public OrganizationSettingsScreen(
        Func<IOrganizationSettingsSocketClient?> client,
        Func<string, bool> can,
        Action<string>? renamed = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        _client = client;
        _can = can;
        _renamed = renamed;
    }

    /// <summary>Gets a value indicating whether the switch may be changed.</summary>
    public bool CanManage => _can(AdminPermissions.SettingsManage);

    /// <summary>Gets the last known server value of the switch (default <see langword="true"/> until loaded).</summary>
    public bool ChatReceiptsEnabled { get; private set; } = true;

    /// <summary>Gets a value indicating whether the server value has been loaded.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Gets a value indicating whether a save request is in flight.</summary>
    public bool IsBusy => _command.IsBusy;

    /// <summary>Gets the localization key of the last load error, or null.</summary>
    public string? LoadErrorKey { get; private set; }

    /// <summary>Gets the localization key of the last save error, or null.</summary>
    public string? SaveErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether a rename is in flight.</summary>
    public bool IsRenaming => _rename.IsBusy;

    /// <summary>Gets the localization key of why the last rename did not happen, or null.</summary>
    public string? NameErrorKey { get; private set; }

    /// <summary>Forgets why the last rename did not happen.</summary>
    public void ClearNameError() => this.NameErrorKey = null;

    /// <summary>
    /// Renames the organization. The name is trimmed and checked first, so an unusable one is explained without asking
    /// the server. Returns <see langword="true"/> when the server now holds it.
    /// </summary>
    public async Task<bool> RenameAsync(string? typed, CancellationToken ct = default)
    {
        if (this.IsRenaming)
        {
            return false;
        }

        string name = typed?.Trim() ?? string.Empty;
        this.NameErrorKey = CheckName(name);
        if (this.NameErrorKey is not null)
        {
            return false;
        }

        IOrganizationSettingsSocketClient? client = _client();
        if (client is null)
        {
            this.NameErrorKey = ScreenErrors.Network;
            return false;
        }

        bool saved = await _rename.RunAsync(
            () => client.SetOrganizationNameAsync(name, ct),
            k => this.NameErrorKey = k,
            ct,
            status => status == OpStatus.Invalid ? "Settings_Name_Invalid" : ScreenErrors.ForStatus(status)).ConfigureAwait(false);
        if (saved)
        {
            _renamed?.Invoke(name);
        }

        return saved;
    }

    /// <summary>Loads the settings from the server.</summary>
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
                (OpStatus status, bool enabled) = await client.GetOrganizationChatSettingsAsync(ct).ConfigureAwait(false);
                if (!_loads.IsCurrent(ticket))
                {
                    return;
                }

                if (status == OpStatus.Ok)
                {
                    this.ChatReceiptsEnabled = enabled;
                    this.IsLoaded = true;
                }
                else
                {
                    this.LoadErrorKey = ScreenErrors.ForStatus(status);
                }
            },
            ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Saves the switch. Returns <see langword="true"/> when the server now holds <paramref name="enabled"/>; on any failure the
    /// last known value is kept and <see cref="SaveErrorKey"/> is set.
    /// </summary>
    public async Task<bool> SetChatReceiptsAsync(bool enabled, CancellationToken ct = default)
    {
        if (this.IsBusy)
        {
            return false;
        }

        this.SaveErrorKey = null;
        if (enabled == this.ChatReceiptsEnabled)
        {
            return true;
        }

        IOrganizationSettingsSocketClient? client = _client();
        if (client is null)
        {
            this.SaveErrorKey = ScreenErrors.Network;
            return false;
        }

        bool saved = await _command.RunAsync(
            () => client.SetChatReceiptsEnabledAsync(enabled, ct),
            k => this.SaveErrorKey = k,
            ct).ConfigureAwait(false);
        if (saved)
        {
            this.ChatReceiptsEnabled = enabled;
        }

        return saved;
    }

    /// <summary>The localization key saying why <paramref name="typed"/> cannot be the name, or null.</summary>
    public static string? NameFault(string typed)
    {
        ArgumentNullException.ThrowIfNull(typed);
        return CheckName(typed.Trim());
    }

    private static string? CheckName(string name)
    {
        if (name.Length == 0)
        {
            return "Settings_Name_Required";
        }

        if (name.Length > MaxNameLength)
        {
            return "Settings_Name_TooLong";
        }

        // The same rule as the server's: nothing that hides or reorders text, and something to see.
        bool visible = false;
        for (int i = 0; i < name.Length;)
        {
            if (!Rune.TryGetRuneAt(name, i, out Rune rune)
                || Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control
                    or UnicodeCategory.Format
                    or UnicodeCategory.LineSeparator
                    or UnicodeCategory.ParagraphSeparator)
            {
                return "Settings_Name_Invalid";
            }

            visible |= Rune.IsLetterOrDigit(rune) || Rune.IsNumber(rune) || Rune.IsPunctuation(rune) || Rune.IsSymbol(rune);
            i += rune.Utf16SequenceLength;
        }

        return visible ? null : "Settings_Name_Invalid";
    }
}
