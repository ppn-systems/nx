// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Shell.Platform.Protection;
using Xunit;

namespace Nx.UI.Tests.Protection;

/// <summary>One test per row of the sorting table.</summary>
public sealed class KeystoreFailureClassifierTests
{
    private static string Sort(KeystoreError error, int apiLevel, bool hasCause = false, int? code = null, bool isTransient = false)
        => KeystoreFailureClassifier.Sort(new KeystoreFault(error, hasCause, code, isTransient), apiLevel).ToString();

    [Theory]
    [InlineData(24)]
    [InlineData(36)]
    public void AKeyThePlatformCallsInvalidated_IsLost(int apiLevel)
        => Assert.Equal("KeyLost", Sort(KeystoreError.Invalidated, apiLevel));

    [Theory]
    [InlineData(31)]
    [InlineData(36)]
    public void FromAndroid12_AKeyThatIsNotGivenOutWithoutACause_IsLost(int apiLevel)
        => Assert.Equal("KeyLost", Sort(KeystoreError.UnrecoverableKey, apiLevel));

    [Fact]
    public void BeforeAndroid12_AKeyThatIsNotGivenOutWithoutACause_IsUnclear()
        => Assert.Equal("Unclear", Sort(KeystoreError.UnrecoverableKey, 30));

    [Theory]
    [InlineData(6)]
    [InlineData(7)]
    public void ACodeForAKeyThatIsNotThereOrCorrupted_IsALostKey(int code)
    {
        Assert.Equal("KeyLost", Sort(KeystoreError.UnrecoverableKey, 34, hasCause: true, code));
        Assert.Equal("KeyLost", Sort(KeystoreError.FailedOperation, 34, hasCause: true, code));
    }

    [Theory]
    [InlineData(KeystoreError.UnrecoverableKey)]
    [InlineData(KeystoreError.FailedOperation)]
    public void AFailureThePlatformCallsTransient_IsTransient(KeystoreError error)
        => Assert.Equal("Transient", Sort(error, 34, hasCause: true, code: 10, isTransient: true));

    // 4 is "internal system error", which the platform does not call transient; 11 is a general Keystore failure.
    [Theory]
    [InlineData(4)]
    [InlineData(11)]
    public void AnotherCode_IsUnclear(int code)
        => Assert.Equal("Unclear", Sort(KeystoreError.UnrecoverableKey, 34, hasCause: true, code));

    [Theory]
    [InlineData(30)]
    [InlineData(32)]
    public void ACauseThatCannotBeRead_IsUnclear(int apiLevel)
        => Assert.Equal("Unclear", Sort(KeystoreError.UnrecoverableKey, apiLevel, hasCause: true));

    // Cipher.doFinal wraps every Keystore failure in IllegalBlockSizeException, a passing one too.
    [Theory]
    [InlineData(30, true)]
    [InlineData(34, false)]
    public void AFailedEncryptionOrDecryption_IsNeverTakenForDamagedData(int apiLevel, bool hasCause)
        => Assert.Equal("Unclear", Sort(KeystoreError.FailedOperation, apiLevel, hasCause));

    [Fact]
    public void AWrongTag_IsDamagedData()
        => Assert.Equal("Permanent", Sort(KeystoreError.BadTag, 34, hasCause: true));

    [Fact]
    public void AnyOtherKeystoreProblem_IsTransient()
        => Assert.Equal("Transient", Sort(KeystoreError.Other, 34));
}
