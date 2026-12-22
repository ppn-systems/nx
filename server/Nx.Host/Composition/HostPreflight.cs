// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.IO;
using Microsoft.Extensions.Logging;
using Nx.Host.Configuration;
using Nx.Host.Internal;

namespace Nx.Host.Composition;

/// <summary>Validates identity key configuration and reports the certificate state before the host builds.</summary>
internal static class HostPreflight
{
    /// <summary>Runs the pre-flight checks.</summary>
    /// <param name="options">The host options.</param>
    /// <param name="logger">The host logger.</param>
    /// <returns><c>false</c> (with exit code 78 set) when the identity key path is invalid; otherwise <c>true</c>.</returns>
    internal static bool TryPass(HostOptions options, ILogger logger)
    {
        string? identityKeyError = options.ValidateIdentityKeyPath();
        if (identityKeyError is not null)
        {
            logger.IdentityKeyPathInvalid(identityKeyError);
            System.Environment.ExitCode = 78;
            return false;
        }

        if (options.CertificatePath is { Length: > 0 } certificatePath)
        {
            if (File.Exists(certificatePath))
            {
                logger.IdentityKeyFound(certificatePath);
            }
            else
            {
                logger.IdentityKeyMissing(certificatePath);
            }
        }

        return true;
    }
}
