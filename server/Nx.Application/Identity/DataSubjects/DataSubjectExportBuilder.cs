// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.DataSubjects;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Domain.Identity.DataSubjects;

namespace Nx.Application.Identity.DataSubjects;

/// <summary>Outcome of a successful export build.</summary>
public readonly record struct DataSubjectExportResult(long MessageCount, long SizeBytes);

/// <summary>Raised when the generated export would exceed the configured cap; no partial export is ever delivered.</summary>
public sealed class DataSubjectExportTooLargeException : Exception
{
    /// <summary>Initializes a new <see cref="DataSubjectExportTooLargeException"/>.</summary>
    public DataSubjectExportTooLargeException()
        : base("The data-subject export exceeds the configured size cap.")
    {
    }
}

/// <summary>Builds the zip of an export request with the writer for its kind.</summary>
public sealed class DataSubjectExportBuilder
{
    private readonly IDataSubjectExportReader _reader;
    private readonly TimeProvider _timeProvider;

    /// <summary>Initializes a new <see cref="DataSubjectExportBuilder"/>.</summary>
    public DataSubjectExportBuilder(IDataSubjectExportReader reader, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _reader = reader;
        _timeProvider = timeProvider;
    }

    /// <summary>Writes the export zip for <paramref name="request"/> into <paramref name="destination"/> (seekable, left open).</summary>
    /// <exception cref="DataSubjectExportTooLargeException">The archive exceeded <paramref name="maxBytes"/>.</exception>
    public async Task<DataSubjectExportResult> BuildAsync(DataSubjectRequest request, Stream destination, long maxBytes, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(destination);
        if (request.Kind == DataSubjectRequestKind.GroupSenderExport)
        {
            return await new GroupSenderExportWriter(_reader, _timeProvider).WriteAsync(request, destination, maxBytes, ct).ConfigureAwait(false);
        }

        if (request.Kind == DataSubjectRequestKind.ContactExport)
        {
            return await new ContactExportWriter(_reader, _timeProvider).WriteAsync(request, destination, maxBytes, ct).ConfigureAwait(false);
        }

        return await new MemberExportWriter(_reader, _timeProvider).WriteAsync(request, destination, maxBytes, ct).ConfigureAwait(false);
    }
}
