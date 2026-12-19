// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Abstractions;
using Nx.Web.ViewModels.Session;

namespace Nx.Web.ViewModels.Screens;

/// <summary>State of the <c>/settings</c> page: the organization-wide typing indicator and read receipt switch.</summary>
public sealed class OrganizationSettingsScreen
{
    private readonly LoadSequence _loads = new();
    private readonly Func<IOrganizationSettingsSocketClient?> _client;
    private readonly Func<string, bool> _can;

    /// <summary>Initializes the screen.</summary>
    public OrganizationSettingsScreen(Func<IOrganizationSettingsSocketClient?> client, Func<string, bool> can)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(can);
        _client = client;
        _can = can;
    }

    /// <summary>Gets a value indicating whether the switch may be changed.</summary>
    public bool CanManage => _can(AdminPermissions.SettingsManage);

    /// <summary>Gets the last known server value of the switch (default <see langword="true"/> until loaded).</summary>
    public bool ChatReceiptsEnabled { get; private set; } = true;

    /// <summary>Gets a value indicating whether the server value has been loaded.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Gets a value indicating whether the settings are loading.</summary>
    public bool IsLoading { get; private set; }

    /// <summary>Gets a value indicating whether a save request is in flight.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>Gets the localization key of the last load error, or null.</summary>
    public string? LoadErrorKey { get; private set; }

    /// <summary>Gets the localization key of the last save error, or null.</summary>
    public string? SaveErrorKey { get; private set; }

    /// <summary>Gets a value indicating whether a dialog with typed input is open (this page has none).</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "Same instance shape as the other portal screens, which the pages read uniformly.")]
    public bool HasOpenDialog => false;

    /// <summary>Loads the settings from the server.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        IOrganizationSettingsSocketClient? client = _client();
        if (client is null)
        {
            return;
        }

        long ticket = _loads.Begin();
        this.IsLoading = true;
        this.LoadErrorKey = null;
        try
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
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            if (_loads.IsCurrent(ticket))
            {
                this.LoadErrorKey = ScreenErrors.Network;
            }
        }
        finally
        {
            if (_loads.IsCurrent(ticket))
            {
                this.IsLoading = false;
            }
        }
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

        this.IsBusy = true;
        try
        {
            OpStatus status = await client.SetChatReceiptsEnabledAsync(enabled, ct).ConfigureAwait(false);
            if (status == OpStatus.Ok)
            {
                this.ChatReceiptsEnabled = enabled;
                return true;
            }

            this.SaveErrorKey = ScreenErrors.ForStatus(status);
            return false;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            this.SaveErrorKey = ScreenErrors.Network;
            return false;
        }
        finally
        {
            this.IsBusy = false;
        }
    }
}
