// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Web;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Nx.Sidecar.Storage;
using Xunit;

namespace Nx.Sidecar.Tests;

public sealed class AwsS3ObjectUrlPresignerTests
{
    private const string Secret = "super-secret-key-value-1234567890";
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);

    private static AwsS3ObjectUrlPresigner Create(bool pathStyle)
        => new("https://s3.example.test", "nx-bucket", "us-east-1", "AKIATEST", Secret, pathStyle);

    internal static StoragePresignTicket Ticket(string method, string key, string contentType = "application/octet-stream", long size = 5)
        => new()
        {
            Method = method,
            OrganizationId = OrganizationId.NewVersion7(),
            ObjectId = StorageObjectId.NewVersion7(),
            ObjectKey = key,
            ContentType = contentType,
            SizeBytes = size,
            ExpiresAtUnixMs = s_now.AddMinutes(5).ToUnixTimeMilliseconds(),
        };

    [Fact]
    public void PathStyle_PutsBucketInPath()
    {
        using AwsS3ObjectUrlPresigner presigner = Create(true);
        Uri url = new(presigner.CreatePresignedUrl(Ticket("PUT", "organization/obj.bin"), s_now, TimeSpan.FromMinutes(5)));

        Assert.Equal("s3.example.test", url.Host);
        Assert.Equal("/nx-bucket/organization/obj.bin", url.AbsolutePath);
    }

    [Fact]
    public void VirtualHostStyle_PutsBucketInHost()
    {
        using AwsS3ObjectUrlPresigner presigner = Create(false);
        Uri url = new(presigner.CreatePresignedUrl(Ticket("GET", "organization/obj.bin"), s_now, TimeSpan.FromMinutes(5)));

        Assert.Equal("nx-bucket.s3.example.test", url.Host);
        Assert.Equal("/organization/obj.bin", url.AbsolutePath);
    }

    [Fact]
    public void Expiry_ReflectsLifetime_AndSecretNeverAppears()
    {
        using AwsS3ObjectUrlPresigner presigner = Create(true);
        string raw = presigner.CreatePresignedUrl(Ticket("GET", "k"), DateTimeOffset.UtcNow, TimeSpan.FromMinutes(5));
        System.Collections.Specialized.NameValueCollection query = HttpUtility.ParseQueryString(new Uri(raw).Query);

        long expires = long.Parse(query["X-Amz-Expires"] ?? query["Expires"] ?? "0", System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(expires, 250, 305);
        Assert.DoesNotContain(Secret, raw, StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownMethod_Throws()
    {
        using AwsS3ObjectUrlPresigner presigner = Create(true);
        _ = Assert.Throws<ArgumentOutOfRangeException>(() => presigner.CreatePresignedUrl(Ticket("POST", "k"), s_now, TimeSpan.FromMinutes(1)));
    }

    [Fact]
    public void Put_SignsContentType()
    {
        using AwsS3ObjectUrlPresigner presigner = Create(true);
        string raw = presigner.CreatePresignedUrl(Ticket("PUT", "organization/obj.bin", "text/plain", 5), s_now, TimeSpan.FromMinutes(5));
        string signed = HttpUtility.ParseQueryString(new Uri(raw).Query)["X-Amz-SignedHeaders"] ?? string.Empty;

        Assert.Contains("content-type", signed.Split(';'), StringComparer.Ordinal);
    }

    [Fact]
    public void Get_ForcesAttachmentForHtmlAndSvg()
    {
        using AwsS3ObjectUrlPresigner presigner = Create(true);
        foreach (string type in new[] { "text/html", "image/svg+xml" })
        {
            string raw = presigner.CreatePresignedUrl(Ticket("GET", "organization/obj.bin", type), s_now, TimeSpan.FromMinutes(5));
            System.Collections.Specialized.NameValueCollection query = HttpUtility.ParseQueryString(new Uri(raw).Query);

            Assert.Equal("attachment", query["response-content-disposition"]);
            Assert.Equal(type, query["response-content-type"]);
        }
    }

    [Fact]
    public void Get_OmitsDispositionForPng()
    {
        using AwsS3ObjectUrlPresigner presigner = Create(true);
        string raw = presigner.CreatePresignedUrl(Ticket("GET", "organization/obj.bin", "image/png"), s_now, TimeSpan.FromMinutes(5));
        System.Collections.Specialized.NameValueCollection query = HttpUtility.ParseQueryString(new Uri(raw).Query);

        Assert.Null(query["response-content-disposition"]);
        Assert.Equal("image/png", query["response-content-type"]);
    }

    private static StoragePresignTicket ExportTicket()
    {
        StoragePresignTicket ticket = Ticket("GET", "k", "application/zip");
        return ticket with { ObjectKey = StorageDomainPolicy.BuildObjectKey(ticket.OrganizationId, StorageObjectPurpose.DataExport, ticket.ObjectId) };
    }

    private static string? Disposition(StoragePresignTicket ticket)
    {
        using AwsS3ObjectUrlPresigner presigner = Create(true);
        string raw = presigner.CreatePresignedUrl(ticket, s_now, TimeSpan.FromMinutes(5));
        return HttpUtility.ParseQueryString(new Uri(raw).Query)["response-content-disposition"];
    }

    [Fact]
    public void Get_NamesADataExportByItsObjectId()
    {
        StoragePresignTicket ticket = ExportTicket();

        Assert.Equal($"attachment; filename=\"data-export-{ticket.ObjectId.Value:N}.zip\"", Disposition(ticket));
    }

    // Only the whole export key of this organization and object, with the zip type, gets a name; no part of a key is copied.
    [Fact]
    public void Get_LeavesEveryOtherDownloadAsItWas()
    {
        StoragePresignTicket export = ExportTicket();
        StoragePresignTicket[] others =
        [
            export with { ObjectKey = StorageDomainPolicy.BuildObjectKey(export.OrganizationId, StorageObjectPurpose.ChatAttachment, export.ObjectId) },
            export with { ObjectKey = StorageDomainPolicy.BuildObjectKey(OrganizationId.NewVersion7(), StorageObjectPurpose.DataExport, export.ObjectId) },
            export with { ContentType = "application/pdf" },
            export with { ObjectKey = export.ObjectKey + "\"; filename=\"a.exe" },
            export with { ObjectKey = export.ObjectKey + "\r\nSet-Cookie: a=b" },
            export with { ObjectKey = "organization/data-exports/B\u1ea3n xu\u1ea5t" },
        ];

        Assert.All(others, static other => Assert.Equal("attachment", Disposition(other)));
    }

    [Fact]
    public void Head_And_Delete_UseInternalEndpointHost()
    {
        using AwsS3ObjectUrlPresigner presigner = new(
            "https://files.example.test", "nx-bucket", "us-east-1", "AKIATEST", Secret, true, "http://object-storage:8333");

        Uri put = new(presigner.CreatePresignedUrl(Ticket("PUT", "k"), s_now, TimeSpan.FromMinutes(5)));
        Uri get = new(presigner.CreatePresignedUrl(Ticket("GET", "k"), s_now, TimeSpan.FromMinutes(5)));
        Uri head = new(presigner.CreatePresignedUrl(Ticket("HEAD", "k"), s_now, TimeSpan.FromMinutes(5)));
        Uri delete = new(presigner.CreatePresignedUrl(Ticket("DELETE", "k"), s_now, TimeSpan.FromMinutes(5)));

        Assert.Equal("files.example.test", put.Host);
        Assert.Equal("files.example.test", get.Host);
        Assert.Equal("object-storage", head.Host);
        Assert.Equal("object-storage", delete.Host);
        Assert.Equal("http", head.Scheme);
    }

    [Fact]
    public void Put_SignsContentLength()
    {
        using AwsS3ObjectUrlPresigner presigner = Create(true);
        string raw = presigner.CreatePresignedUrl(Ticket("PUT", "organization/obj.bin", "text/plain", 5), s_now, TimeSpan.FromMinutes(5));
        string signed = HttpUtility.ParseQueryString(new Uri(raw).Query)["X-Amz-SignedHeaders"] ?? string.Empty;

        Assert.Contains("content-length", signed.Split(';'), StringComparer.Ordinal);
    }
}
