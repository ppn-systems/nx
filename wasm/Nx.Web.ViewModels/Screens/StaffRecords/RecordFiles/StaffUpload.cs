// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Identity.StaffRecords;

namespace Nx.Web.ViewModels.Screens.StaffRecords.RecordFiles;

/// <summary>One chosen file on its way. A stored file leaves the list.</summary>
public sealed class StaffUpload
{
    internal StaffUpload(string key, string label, string name, StaffFileKind kind, string contentType, long size, Guid replaces)
    {
        this.Key = key;
        this.Label = label;
        this.Name = name;
        this.Kind = kind;
        this.ContentType = contentType;
        this.Size = size;
        this.Replaces = replaces;
    }

    /// <summary>Gets what the script keeps the bytes under.</summary>
    public string Key { get; }

    /// <summary>Gets the name of the chosen file, to tell the files apart on this page. Personal data.</summary>
    public string Label { get; }

    /// <summary>Gets the kind of the slot it was chosen in.</summary>
    public StaffFileKind Kind { get; }

    /// <summary>Gets how far the file is.</summary>
    public StaffUploadState State { get; internal set; }

    /// <summary>Gets the localization key of why it did not arrive, or null.</summary>
    public string? ErrorKey { get; internal set; }

    /// <summary>Gets the part of the bytes sent, in percent.</summary>
    public int Percent { get; internal set; }

    /// <summary>Gets a value indicating whether it can be sent again without choosing it anew.</summary>
    public bool CanRetry { get; internal set; }

    internal string Name { get; }

    internal string ContentType { get; }

    internal long Size { get; }

    internal Guid Replaces { get; }

    /// <summary>The object whose bytes arrived, so that only the completion is sent again; else empty.</summary>
    internal Guid ObjectId { get; set; }

    /// <summary>The kind only: the names are personal data.</summary>
    public override string ToString() => $"{nameof(StaffUpload)} {this.Kind} {this.State}";
}

/// <summary>How far a chosen file is.</summary>
public enum StaffUploadState
{
    /// <summary>Waits for its turn, or for the connection.</summary>
    Waiting,

    /// <summary>Its bytes are going up.</summary>
    Sending,

    /// <summary>The server is asked to file it; this can no longer be cancelled.</summary>
    Completing,

    /// <summary>It did not arrive.</summary>
    Failed,
}
