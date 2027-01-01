// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Identity.StaffRecords;

namespace Nx.Web.ViewModels.Screens.StaffRecords.RecordFiles;

/// <summary>What is typed to correct a file: its name, its kind and the row it belongs to.</summary>
public sealed class StaffFileForm
{
    internal StaffFileForm(StaffFile file)
    {
        this.FileId = file.FileId;
        this.Version = file.Version;
        this.Kind = file.Kind;
        this.Name = file.Name;
        this.ContractRowId = file.ContractRowId;
        this.EventRowId = file.EventRowId;
        this.WasIdCard = StaffFileRules.IsIdCard(file.Kind);
    }

    /// <summary>Gets the file.</summary>
    public Guid FileId { get; }

    /// <summary>Gets the name typed. Ignored for an ID picture.</summary>
    public string Name { get; set; }

    /// <summary>Gets the kind chosen.</summary>
    public StaffFileKind Kind { get; private set; }

    /// <summary>Gets or sets the contract row the file belongs to.</summary>
    public Guid ContractRowId { get; set; }

    /// <summary>Gets or sets the event the file belongs to.</summary>
    public Guid EventRowId { get; set; }

    /// <summary>Gets a value indicating whether the file was an ID picture, so that it has no name to start from.</summary>
    public bool WasIdCard { get; }

    /// <summary>Gets what is stored now, when somebody else changed the file meanwhile.</summary>
    public StaffFile? Present { get; internal set; }

    internal long Version { get; set; }

    /// <summary>Chooses another kind; a row that does not fit it is cleared.</summary>
    public void SetKind(StaffFileKind kind)
    {
        this.Kind = kind;
        if (kind != StaffFileKind.Contract)
        {
            this.ContractRowId = Guid.Empty;
        }

        if (kind != StaffFileKind.Decision)
        {
            this.EventRowId = Guid.Empty;
        }
    }

    internal StaffFileEdit Edit()
        => new(
            this.Kind,
            StaffFileRules.IsIdCard(this.Kind) ? string.Empty : StaffFileRules.CleanName(this.Name),
            this.ContractRowId,
            this.EventRowId);
}
