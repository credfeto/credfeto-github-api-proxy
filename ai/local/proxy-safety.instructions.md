# Proxy Safety Instructions

[Back to Local Instructions Index](index.md)

## Critical Constraint

**This proxy is the AI agent's own communication channel to GitHub.** Breaking it cuts off the agent from the GitHub API entirely, preventing it from opening PRs, reading issues, or doing any further work. Treat every change to this repo as potentially self-breaking.

## Test Coverage

- Every code path that runs at startup (`CredentialsLoader`, configuration parsing, endpoint wiring) **must** have automated tests.
- Tests must cover all failure modes: missing file, unreadable file, invalid JSON, empty array, malformed entries.
- Do not merge any change that reduces test coverage on the startup path.
- Run the full .NET test suite locally and confirm it passes before pushing.

## Blocked Operations

- The proxy refuses every operation that pushes commits or moves refs, including pull request branch updates (`PUT /repos/:owner/:repo/pulls/:pull_number/update-branch` and the `updatePullRequestBranch` GraphQL mutation). The full list is in `README.md` (R2 and R3).
- When blocking a new operation, add the rule to `src/Credfeto.GitHub.Api.Proxy.Policy/RestBlocklist.cs` or `GraphQLBlocklist.cs`, tests for it in `src/Credfeto.GitHub.Api.Proxy.Policy.Tests/RestBlocklistTests.cs` or `GraphQLBlocklistTests.cs` and `src/Credfeto.GitHub.Api.Proxy.Tests/Forwarding/ProxyRequestHandlerTests.cs`, a row in the `README.md` tables, and a `BLOCKED:` example in `docs/github-api-proxy.http`.
- GraphQL mutation detection must parse the document (`src/Credfeto.GitHub.Api.Proxy.Policy/GraphQLMutationParser.cs`) rather than pattern-match it, and must fail closed when the document cannot be parsed.

## Manual Operational Changes

Any change that requires a manual step on the host (editing a file, setting a permission, creating a directory, pulling a new image) **must** be:

1. Called out explicitly in the PR description with step-by-step instructions.
2. Documented in `README.md` under the relevant setup section.

If the change cannot be applied without downtime, say so in the PR.

## File Permissions on Volume Mounts

The container runs as a **non-root user**. Files accessed via Docker volume mounts (e.g. `credentials.json`) must be readable by that user.

- Document the required permission in `README.md`: the credentials file must be readable by the container's UID.
- When adding any new volume-mounted file, add a note in the PR and README stating the required permissions.
- Example: `chmod 640 credentials.json` with the file owned by the host user that matches the container UID, or `chmod 644` if world-readable is acceptable for that file.

## Container Startup Logging

Startup code must log enough information to diagnose failures without an agent present:

- Log which configuration source is being used (e.g. `CREDENTIALS_FILE=/proxy/credentials.json`).
- Log the number of credential pairs loaded on success.
- Log the full error message and the relevant config value (file path, env var name) on every failure before exiting with a non-zero code.
- Do **not** log credential values (tokens, PATs); log only metadata (file path, pair count, token prefix if needed for debugging).
