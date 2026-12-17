// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.UI.Core.Services;

/// <summary>
/// Distinct failure classification returned to the Choose-Server UI.
/// </summary>
public enum ServerVerificationFailure
{
    /// <summary>Verification succeeded.</summary>
    None = 0,

    /// <summary>The server address is empty or malformed.</summary>
    InvalidUrl = 1,

    /// <summary>HTTPS is required outside localhost development.</summary>
    HttpsRequired = 2,

    /// <summary>Network or HTTP failure fetching <c>/.well-known/nx-chat</c>.</summary>
    NetworkError = 3,

    /// <summary>The server is not activated with Tenant Registry or failed signature verification.</summary>
    UnactivatedOrInvalidSignature = 4,

    /// <summary>The server public key is invalid or failed pinning.</summary>
    InvalidPublicKey = 5,

    /// <summary>Client wire protocol version does not match the server.</summary>
    ClientUpgradeRequired = 6,
}
