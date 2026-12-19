// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Socket.Abstractions;

namespace Nx.Web.ViewModels.Screens;

/// <summary>Provisioning dialog of the members page.</summary>
public sealed class MemberProvisionDialog
{
    private readonly MemberDialogGate _gate;
    private readonly Func<CancellationToken, Task> _reload;

    /// <summary>Initializes the dialog.</summary>
    /// <param name="gate">Shared busy flag.</param>
    /// <param name="reload">Reloads the member list after a successful provision.</param>
    public MemberProvisionDialog(MemberDialogGate gate, Func<CancellationToken, Task> reload)
    {
        _gate = gate;
        _reload = reload;
    }

    /// <summary>Gets a value indicating whether the provisioning dialog is open.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Gets the provisioning draft.</summary>
    public ProvisionDraft Draft { get; private set; } = new();

    /// <summary>Gets the localization key of the last provisioning error, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Opens the provisioning dialog with a fresh draft (must-change default on).</summary>
    public void Open()
    {
        this.Draft = new ProvisionDraft();
        this.ErrorKey = null;
        this.IsOpen = true;
    }

    /// <summary>Closes the provisioning dialog and drops the draft (including the typed password).</summary>
    public void Close()
    {
        this.IsOpen = false;
        this.Draft = new ProvisionDraft();
    }

    /// <summary>Submits the provisioning dialog; on failure the dialog stays open with an error.</summary>
    public async Task<bool> SubmitAsync(CancellationToken ct = default)
    {
        IIdentitySocketClient? client = _gate.TryBegin();
        if (client is null)
        {
            return false;
        }

        this.ErrorKey = null;
        string password = this.Draft.InitialPassword;
        this.Draft.InitialPassword = string.Empty;
        try
        {
            (OpStatus status, _) = await client.ProvisionMemberAsync(
                this.Draft.Email.Trim(),
                this.Draft.DisplayName.Trim(),
                password,
                this.Draft.MustChangePassword,
                [.. this.Draft.RoleSlugs.Select(RoleGrantWire.Permanent)],
                ct).ConfigureAwait(false);

            if (status != OpStatus.Ok)
            {
                this.ErrorKey = ScreenErrors.ForStatus(status);
                return false;
            }

            this.Close();
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            this.ErrorKey = ScreenErrors.Network;
            return false;
        }
        finally
        {
            _gate.End();
        }

        await _reload(ct).ConfigureAwait(false);
        return true;
    }
}
