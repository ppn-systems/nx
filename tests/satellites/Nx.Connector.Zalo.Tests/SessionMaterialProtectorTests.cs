// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nx.Connector.Zalo.Security;
using Nx.Domain.Identifiers;
using Xunit;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests;

public sealed class SessionMaterialProtectorTests
{
    private static readonly OrganizationId s_organization = OrganizationId.NewVersion7();
    private static readonly Guid s_account = Guid.CreateVersion7();

    [Fact]
    public void ProtectThenUnprotect_RoundTrips()
    {
        using SessionMaterialProtector protector = new(TestData.NewKey());
        ZaloSessionMaterial material = TestData.Material();

        byte[] blob = protector.Protect(s_organization, s_account, material);
        ZaloSessionMaterial restored = protector.Unprotect(s_organization, s_account, blob);

        Assert.Equal(material, restored);
        Assert.Equal(1, blob[0]);
    }

    // Fails without the per-call AesGcm: one shared instance has one native cipher context and returns wrong
    // plaintext or throws when decrypted from several threads (the Zalo test-host SIGSEGV, issue 242).
    [Fact]
    public void Unprotect_FromEightThreadsOnOneProtector_AlwaysReturnsTheMaterial()
    {
        using SessionMaterialProtector protector = new(TestData.NewKey());
        ZaloSessionMaterial material = TestData.Material();
        byte[] blob = protector.Protect(s_organization, s_account, material);
        int bad = 0;

        _ = Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, _ =>
        {
            for (int i = 0; i < 500; i++)
            {
                try
                {
                    if (!material.Equals(protector.Unprotect(s_organization, s_account, blob)))
                    {
                        _ = Interlocked.Increment(ref bad);
                    }
                }
                catch (SessionMaterialUnreadableException)
                {
                    _ = Interlocked.Increment(ref bad);
                }
            }
        });

        Assert.Equal(0, bad);
    }

    [Fact]
    public void ProtectAndUnprotect_AfterDispose_ThrowObjectDisposed()
    {
        SessionMaterialProtector protector = new(TestData.NewKey());
        byte[] blob = protector.Protect(s_organization, s_account, TestData.Material());
        protector.Dispose();

        _ = Assert.Throws<ObjectDisposedException>(() => protector.Protect(s_organization, s_account, TestData.Material()));
        _ = Assert.Throws<ObjectDisposedException>(() => protector.Unprotect(s_organization, s_account, blob));
    }

    [Fact]
    public void Blob_NeverContainsCookieOrSecretText()
    {
        using SessionMaterialProtector protector = new(TestData.NewKey());

        byte[] blob = protector.Protect(s_organization, s_account, TestData.Material());
        string haystack = Encoding.Latin1.GetString(blob);

        Assert.DoesNotContain(TestData.CookieSentinel, haystack, StringComparison.Ordinal);
        Assert.DoesNotContain(TestData.SecretSentinel, haystack, StringComparison.Ordinal);
    }

    [Fact]
    public void TamperingWithAnyByte_Fails()
    {
        using SessionMaterialProtector protector = new(TestData.NewKey());
        byte[] blob = protector.Protect(s_organization, s_account, TestData.Material());

        for (int i = 0; i < blob.Length; i++)
        {
            byte[] tampered = (byte[])blob.Clone();
            tampered[i] ^= 0x01;
            _ = Assert.Throws<SessionMaterialUnreadableException>(() => protector.Unprotect(s_organization, s_account, tampered));
        }
    }

    [Fact]
    public void WrongOrganizationOrAccount_Fails()
    {
        using SessionMaterialProtector protector = new(TestData.NewKey());
        byte[] blob = protector.Protect(s_organization, s_account, TestData.Material());

        _ = Assert.Throws<SessionMaterialUnreadableException>(() => protector.Unprotect(OrganizationId.NewVersion7(), s_account, blob));
        _ = Assert.Throws<SessionMaterialUnreadableException>(() => protector.Unprotect(s_organization, Guid.CreateVersion7(), blob));
    }

    [Fact]
    public void WrongKey_Fails()
    {
        using SessionMaterialProtector writer = new(TestData.NewKey());
        using SessionMaterialProtector reader = new(TestData.NewKey());
        byte[] blob = writer.Protect(s_organization, s_account, TestData.Material());

        _ = Assert.Throws<SessionMaterialUnreadableException>(() => reader.Unprotect(s_organization, s_account, blob));
    }

    [Fact]
    public void TruncatedBlob_Fails()
    {
        using SessionMaterialProtector protector = new(TestData.NewKey());

        _ = Assert.Throws<SessionMaterialUnreadableException>(() => protector.Unprotect(s_organization, s_account, new byte[10]));
    }
}
