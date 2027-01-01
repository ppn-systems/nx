// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.Storage.LocalStore.Database;

/// <summary>
/// Raised when the local workspace database was written by a newer app version than this build supports.
/// It is raised before any write; the file is left untouched. I/O and SQLite failures are reported as
/// <c>IOException</c> or <c>SqliteException</c> instead.
/// </summary>
public sealed class LocalStoreSchemaTooNewException : InvalidOperationException
{
    /// <summary>Initializes a new instance of the <see cref="LocalStoreSchemaTooNewException"/> class.</summary>
    public LocalStoreSchemaTooNewException()
        : this(0, 0)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="LocalStoreSchemaTooNewException"/> class.</summary>
    /// <param name="message">Ignored detail; the message text is fixed.</param>
    public LocalStoreSchemaTooNewException(string? message)
        : this(0, 0) => _ = message;

    /// <summary>Initializes a new instance of the <see cref="LocalStoreSchemaTooNewException"/> class.</summary>
    /// <param name="message">Ignored detail; the message text is fixed.</param>
    /// <param name="innerException">The inner exception.</param>
    public LocalStoreSchemaTooNewException(string? message, Exception? innerException)
        : base(Text, innerException) => _ = message;

    /// <summary>Initializes a new instance of the <see cref="LocalStoreSchemaTooNewException"/> class.</summary>
    /// <param name="databaseVersion">The <c>user_version</c> found in the file.</param>
    /// <param name="supportedVersion">The highest version this build supports.</param>
    public LocalStoreSchemaTooNewException(long databaseVersion, int supportedVersion)
        : base(Text)
    {
        this.DatabaseVersion = databaseVersion;
        this.SupportedVersion = supportedVersion;
    }

    private const string Text = "The local workspace database was created by a newer app version.";

    /// <summary>Gets the schema version stored in the database file.</summary>
    public long DatabaseVersion { get; }

    /// <summary>Gets the highest schema version this build supports.</summary>
    public int SupportedVersion { get; }
}
