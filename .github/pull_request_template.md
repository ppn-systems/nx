## Summary

<!-- Briefly describe what this PR implements or fixes. -->

Closes #<!-- issue number -->

---

## Type of Change

- [ ] Bug fix
- [ ] Feature / enhancement
- [ ] Refactor
- [ ] Performance / AOT improvement
- [ ] Documentation / skills update
- [ ] Security fix
- [ ] Tests

---

## Review Gates

- [ ] Builds with `TreatWarningsAsErrors=true` (zero warnings, zero IL2xxx/IL3xxx regressions)
- [ ] Every new/updated DB query is scoped by `organization_id` with a cross-organization isolation test
- [ ] Push payloads and logs contain zero message text, tokens, or PII
- [ ] Wire protocol change: handlers, clients, tests, manifest and docs updated together; `WireProtocol.Version` unchanged during development
- [ ] No new HTTP endpoints added to `Nx.Sidecar` outside the allowlist (or ADR approved)

---

## How to Test

1.
2.
