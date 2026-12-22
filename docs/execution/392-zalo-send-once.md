# 392 — Never send a Zalo message twice

> **Type:** fix
> **Scope:** satellites
> **Depends on:** none
> **Declared paths:**
> - `satellites/Nx.Connector.Zalo/Outbound/**`
> - `tests/satellites/Nx.Connector.Zalo.Tests/**`: only outbound tests and their doubles
> - `tests/satellites/**`: the shared outbound delivery contract test, if it must learn the case

## Context

After the send fence is taken, a request may already have reached Zalo. A retry then sends the customer the same message again.

## Findings

- Verified: `ZaloMessageSender` fails a job with `transport_error` and `retry = true` for `HttpRequestException`, `TimeoutException` and `IOException`, for messages and for reactions, although the fence is already taken. A deadline in the same place is recorded as `send_outcome_unknown` and is not retried.
- Verified: the omnichannel skill forbids a retry after the fence; the Messenger connector follows it.
- Verified: `Characterize_TransportError_AfterFence_IsRetried` pins the wrong behaviour, and the harness of the Zalo delivery contract test throws `InvalidOperationException`, so the shared rule never sees a transport error.
- Verified: the attachment is read from storage inside the same `try`, before Zalo is called. That failure is safe to retry.
- Hypothesis: `ZaloApiException` always means that Zalo refused the message. Check in `Zalo.Net` which cases raise it, such as an unreadable answer after a send.

## Tasks

1. A transport failure of the provider call is `send_outcome_unknown` and is never retried, for messages and reactions. A failure while the attachment is read keeps its retry.
2. Retry a `ZaloApiException` only where it proves a refusal; otherwise treat it as unknown.
3. Replace the wrong test, and make the harness of the contract test throw a transport error.
4. Remove the duplicated error handling of the message and the reaction path.

## Constraints

- Pacing, limits and the block throttle stay as they are or become stricter.
- No message text, phone number or provider id in logs.

## Definition of done

- [ ] Tests show one provider call for each of the three exception types, for message and reaction, also after a second delivery pass.
- [ ] A test shows that a failed attachment read is retried and later sent once.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The account runtime (393) and other connectors.
