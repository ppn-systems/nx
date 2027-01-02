// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Messaging;

namespace Nx.Satellites.Media;

/// <summary>Why an outbound file cannot be sent: a code of <see cref="OutboundFailureCodes"/> and whether the job is tried again.</summary>
public sealed record OutboundFileFailure(string Code, bool Retryable);

/// <summary>The stored attachment of a job and the platform's rule it passed, before any byte is read.</summary>
public sealed record ResolvedOutboundAttachment(OutboundAttachment Row, ChannelAttachmentRule Rule);

/// <summary>The verified file ready to upload: its bytes, with the content type and the name extension of what they are.</summary>
public sealed record LoadedOutboundAttachment(byte[] Bytes, string FileName, string ContentType);

/// <summary>
/// Prepares the file of an outbound job for a connector, in two steps so that it can refuse more in between. The allowed types
/// and sizes are those of the platform's capability row. Nothing is recorded here: the caller records a failure, and both steps
/// run before the send fence.
/// </summary>
public sealed class OutboundAttachmentLoader
{
    private readonly IMediaObjectStore? _media;
    private readonly IMediaBlobStore? _blobs;
    private readonly ChannelCapabilities _capabilities;
    private readonly bool _asciiFileNames;

    /// <summary>Creates the loader of one platform; without a store or a bucket every file is refused.</summary>
    public OutboundAttachmentLoader(IMediaObjectStore? media, IMediaBlobStore? blobs, ChannelCapabilities capabilities, bool asciiFileNames)
    {
        ArgumentNullException.ThrowIfNull(capabilities);
        _media = media;
        _blobs = blobs;
        _capabilities = capabilities;
        _asciiFileNames = asciiFileNames;
    }

    /// <summary>Finds the attachment of the job and checks it against the platform's type and size limits.</summary>
    public async Task<(ResolvedOutboundAttachment? Attachment, OutboundFileFailure? Failure)> ResolveAsync(OrganizationId organizationId, Guid jobId, CancellationToken ct)
    {
        if (_media is null)
        {
            return Refused(OutboundFailureCodes.MediaNotConfigured);
        }

        OutboundAttachment? row = await _media.GetOutboundAttachmentAsync(organizationId, jobId, ct).ConfigureAwait(false);
        if (row is null)
        {
            return Refused(OutboundFailureCodes.AttachmentNotFound);
        }

        if (_blobs is null)
        {
            return Refused(OutboundFailureCodes.MediaNotConfigured);
        }

        ChannelAttachmentRule? rule = _capabilities.FindAttachment(row.ContentType);
        if (rule is null)
        {
            return Refused(OutboundFailureCodes.AttachmentKindNotSupported);
        }

        return row.SizeBytes > rule.MaxBytes
            ? Refused(OutboundFailureCodes.AttachmentTooLarge)
            : (new ResolvedOutboundAttachment(row, rule), null);

        static (ResolvedOutboundAttachment?, OutboundFileFailure?) Refused(string code) => (null, new OutboundFileFailure(code, false));
    }

    /// <summary>
    /// Reads the bytes of a resolved attachment and checks that they are of its declared type, or, for an image, of another image
    /// type the platform takes: a file is declared from its name, and images are often saved under the wrong one. The size limit
    /// of the type the bytes are applies. A failed read is tried again: nothing has reached the provider yet.
    /// </summary>
    public async Task<(LoadedOutboundAttachment? File, OutboundFileFailure? Failure)> FetchAsync(ResolvedOutboundAttachment attachment, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        if (_blobs is null)
        {
            return (null, new OutboundFileFailure(OutboundFailureCodes.MediaNotConfigured, false));
        }

        byte[] bytes;
        try
        {
            bytes = await _blobs.GetAsync(attachment.Row.ObjectKey, attachment.Rule.MaxBytes, ct).ConfigureAwait(false);
        }
        catch (MediaStorageException)
        {
            return (null, new OutboundFileFailure(OutboundFailureCodes.MediaUnavailable, true));
        }

        // Never trust the stored or declared type: what is sent is what the bytes are.
        string sniffed = MediaSniffer.SniffContentType(bytes);
        ChannelAttachmentRule? rule = this.RuleOfBytes(attachment.Rule, sniffed);
        if (rule is null)
        {
            return (null, new OutboundFileFailure(OutboundFailureCodes.AttachmentContentMismatch, false));
        }

        return bytes.LongLength > rule.MaxBytes
            ? (null, new OutboundFileFailure(OutboundFailureCodes.AttachmentTooLarge, false))
            : (new LoadedOutboundAttachment(bytes, MediaFileName.WithSniffedExtension(attachment.Row.FileName, sniffed, _asciiFileNames), sniffed), null);
    }

    // The rule that bytes of the sniffed type are sent under, or null when they may not stand for the declared type.
    private ChannelAttachmentRule? RuleOfBytes(ChannelAttachmentRule declared, string sniffed)
    {
        if (string.Equals(sniffed, declared.ContentType, StringComparison.Ordinal))
        {
            return declared;
        }

        return IsImage(declared.ContentType) && IsImage(sniffed) ? _capabilities.FindAttachment(sniffed) : null;

        static bool IsImage(string contentType) => contentType.StartsWith("image/", StringComparison.Ordinal);
    }
}
