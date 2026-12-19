// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Socket.Abstractions;

namespace Nx.Web.ViewModels.Screens;

/// <summary>Personal-data export dialog of the members page.</summary>
/// <param name="gate">Shared busy flag.</param>
public sealed class MemberExportDialog(MemberDialogGate gate)
{

    /// <summary>Gets a value indicating whether the dialog is open.</summary>
    public bool IsOpen => this.Target is not null;

    /// <summary>Gets the member whose export dialog is open, or null.</summary>
    public MemberRow? Target { get; private set; }

    /// <summary>Gets the localization key of the last export error, or null.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>Opens the export dialog.</summary>
    public void Open(MemberRow member)
    {
        ArgumentNullException.ThrowIfNull(member);
        this.ErrorKey = null;
        this.Target = member;
    }

    /// <summary>Closes the export dialog.</summary>
    public void Close() => this.Target = null;

    /// <summary>Queues a data export for the target member.</summary>
    public async Task<bool> ConfirmAsync(CancellationToken ct = default)
    {
        MemberRow? target = this.Target;
        if (target is null)
        {
            return false;
        }

        IIdentitySocketClient? client = gate.TryBegin();
        if (client is null)
        {
            return false;
        }

        this.ErrorKey = null;
        try
        {
            (OpStatus status, _) = await client
                .CreateDataSubjectRequestAsync(DataSubjectRequestKind.Export, target.MemberId, Guid.Empty, string.Empty, ct)
                .ConfigureAwait(false);
            if (status != OpStatus.Ok)
            {
                this.ErrorKey = ScreenErrors.ForStatus(status);
                return false;
            }

            this.Target = null;
            return true;
        }
        catch (Exception ex) when (ScreenErrors.IsTransport(ex))
        {
            this.ErrorKey = ScreenErrors.Network;
            return false;
        }
        finally
        {
            gate.End();
        }
    }
}
