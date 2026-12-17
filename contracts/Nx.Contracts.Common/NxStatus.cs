namespace Nx.Contracts.Common;

/// <summary>
/// Application-level status codes returned in Nx packet responses.
/// </summary>
public enum NxStatus : ushort
{
    /// <summary>Request succeeded.</summary>
    Ok = 0,

    /// <summary>Caller is not authenticated or session expired.</summary>
    Unauthorized = 1,

    /// <summary>Caller lacks permission or organization scope mismatch.</summary>
    Forbidden = 2,

    /// <summary>Request payload failed validation.</summary>
    InvalidRequest = 3,

    /// <summary>Requested entity was not found in the caller's organization.</summary>
    NotFound = 4,

    /// <summary>Rate limit exceeded.</summary>
    RateLimited = 5,

    /// <summary>Unexpected server error.</summary>
    InternalError = 500,
}
