# 624 — deploy, portal: a connector that was never switched on is named, instead of a login that waits for nothing

- **Type:** fix
- **Scope:** deploy, wasm (texts)
- **Depends on:** none
- **Declared paths:**
  - `deploy/resolve-features.sh`, `.github/workflows/deploy.yml` (step that validates the omnichannel configuration)
  - `wasm/Nx.Web/Resources/Strings.resx`, `wasm/Nx.Web/Resources/Strings.en.resx`
  - `docs/deploy/secrets-and-variables.md`, `docs/deploy/README.md`
  - `tests/architecture/Nx.Architecture.Tests/OptionalFeatureDeploymentTests.cs`, `MessengerDeploymentWiringTests.cs`, `tests/wasm/Nx.Web.Tests/**`

## Findings (from the owner's production deployment of 0.0.5)

1. `NX_OMNI_SECRET_KEY` and `NX_PAGE_TOKEN_KEY` were set and `NX_OMNICHANNEL_CONNECTORS` was empty, so no connector ran. `resolve-features.sh` warns about a listed connector without its key, never about a key without its connector. The deployment was green and silent.
2. In the portal, "add a Zalo account" then waits 20 s and says "Bộ kết nối Zalo chưa phản hồi. Hãy thử lại sau ít phút." (`Channels_Login_NoResponse`). Trying again never helps when the connector is not switched on.
3. `deploy.yml` checks the form of `NX_PAGE_TOKEN_KEY` and `NX_CHANNEL_PROXY_KEY`, not that of `NX_OMNI_SECRET_KEY`. `ZaloConnectorOptions` refuses anything but the base64 of 32 bytes, so a malformed key stops the connector only on the server.

## Decided

- `resolve-features.sh`: when the key of a connector is set and the list does not name the connector, one `::warning::` line names the feature, the variable and the value to add. Nothing is switched on by it, and stdout stays as it is. A connector whose key is absent and which is not listed stays silent.
- `deploy.yml`: `NX_OMNI_SECRET_KEY`, when set, has the same form check as the other two keys and fails before anything is deployed, naming only the variable. An existing valid key stays valid.
- The portal's text says that the connector did not answer, that it may not be switched on or may be restarting, and who can help (the person who runs the server), in both languages. No variable name in the portal: its reader is an organization's administrator.
- The two documents say that a connector needs both its key and its name in the list.

## Definition of done

- [ ] The script is run by tests for: key set and not listed (Zalo, Messenger, both), key set and listed, neither, listed without a key; spaces in the list too. No value of a key ever appears in the output.
- [ ] A malformed, a truncated and a valid `NX_OMNI_SECRET_KEY` are tested against the workflow's own check, as the other keys are.
- [ ] Each new test fails when its production line is reverted; both languages hold the new text.

## Constraints

- Skills `deploy-and-ci` and `admin-portal`.

## Verification

```bash
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
bash tests/deploy/run.sh
```

## Out of scope

- Showing in the portal whether a connector runs; a changed default for the list.
