# GitHub API Proxy

[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)
[![Changelog](https://img.shields.io/badge/changelog-view-blue)](CHANGELOG.md)

A lightweight reverse proxy that sits between an AI agent and the GitHub API.
The proxy holds your real GitHub Personal Access Token (PAT); agents get a
**fake proxy token** that only works through this proxy and can never be used
to hit GitHub directly.

The proxy **blocks all operations that would write code to a repository**
(commits, ref updates, file writes, git push) while passing through everything
else: reading and creating issues, reading and creating pull requests, reading
CI/Actions results, etc.

---

## Requirements

### R1 — Token isolation

| Requirement | Detail |
| --- | --- |
| Agents receive a fake token | The `PROXY_TOKEN` env var is issued to agents. It has no value outside the proxy. |
| Proxy holds the real PAT | `GITHUB_PAT` is only known to the proxy process. Agents never see it. |
| Token swap is transparent | The proxy replaces `Authorization: Bearer <fake>` with `Authorization: token <real>` before forwarding. Both `Bearer` and `token` schemes are accepted from the agent side. |

### R2 — Blocked REST operations

All of the following return **HTTP 403** with a JSON body explaining why:

| Method | Path pattern | Why blocked |
| --- | --- | --- |
| `POST` | `/repos/:owner/:repo/git/blobs` | Creates a git blob — raw building block of commits |
| `POST` | `/repos/:owner/:repo/git/trees` | Creates a git tree — raw building block of commits |
| `POST` | `/repos/:owner/:repo/git/commits` | Directly creates a git commit |
| `POST` | `/repos/:owner/:repo/git/refs` | Creates a branch or tag |
| `PATCH` | `/repos/:owner/:repo/git/refs/**` | Advances a branch (fast-forward / force-push equivalent) |
| `DELETE` | `/repos/:owner/:repo/git/refs/**` | Deletes a branch or tag |
| `PUT` | `/repos/:owner/:repo/contents/**` | Creates or updates a file (generates a commit) |
| `DELETE` | `/repos/:owner/:repo/contents/**` | Deletes a file (generates a commit) |
| `POST` | `**/git-receive-pack` | HTTPS git push (server-side receive) |
| `GET` | `**/info/refs?service=git-receive-pack` | HTTPS git push advertisement phase |
| `POST` | `/repos/:owner/:repo/merges` | Merges a branch directly, with no pull request or review involved |
| `POST` | `/repos/:owner/:repo/merge-upstream` | Syncs a fork with its upstream, with no pull request or review involved |
| `PUT` | `/repos/:owner/:repo/pulls/:pull_number/update-branch` | Merges or rebases the base branch into the pull request branch, pushing new commits to it |

GitHub also serves every repository endpoint under the
`/repositories/:repository_id/...` alias, so each `/repos/:owner/:repo/...`
rule above blocks the same method on the `/repositories/:repository_id/...`
form of the path too.

**Read operations on the same paths are allowed** (e.g. `GET /repos/:owner/:repo/git/commits/:sha`).

`PUT /repos/:owner/:repo/pulls/:pull_number/merge` (merging an actual pull
request) is not hard-blocked here — see R3a, the merge gate, below.

### R3 — Blocked GraphQL mutations

GraphQL mutations that create, move, or delete git objects, or merge a branch
with no pull request/review involved, are blocked:

| Mutation | Why blocked |
| --- | --- |
| `createCommitOnBranch` | Commits code directly via GraphQL |
| `createRef` | Creates a branch or tag |
| `createLinkedBranch` | Creates a branch linked to an issue |
| `updateRef` | Advances a branch |
| `updateRefs` | Advances, creates or deletes several branches or tags in one batch |
| `deleteRef` | Deletes a branch or tag |
| `revertPullRequest` | Creates a revert commit on a new branch |
| `mergeBranch` | Merges a branch directly, with no pull request or review involved |
| `updatePullRequestBranch` | Merges or rebases the base branch into a pull request branch, pushing new commits to it (any `updateMethod`) |

Mutations are detected by parsing the GraphQL document, so aliases,
fragments, comments and extra operations selected away with
`operationName` do not hide a blocked mutation. A document the proxy cannot
parse is refused if it contains a blocked mutation name anywhere.

All **queries** are allowed. **Non-git mutations** (e.g. `createIssue`,
`addComment`, `createPullRequest`) are allowed. `mergePullRequest` is not
hard-blocked — see R3a below.

### R3a — Merge gate (admin-bypass protection)

GitHub honours a merge request from a repo admin/owner PAT even when
required reviews or status checks are unmet, unless the target repo has
branch protection's "Do not allow bypassing the above settings"
(`enforce_admins`) turned on. This proxy has no visibility into which target
repos have that setting, so it applies its own independent gate to every PR
merge attempt — REST `PUT /repos/:owner/:repo/pulls/:pull_number/merge` and
GraphQL `mergePullRequest` — rather than trusting GitHub to apply the same
gate it would apply to a non-admin caller:

1. The proxy looks up the PR's `mergeStateStatus` from GitHub using its own
   real PAT.
2. The merge is forwarded only when `mergeStateStatus` is `CLEAN`,
   `HAS_HOOKS`, or `UNSTABLE` — exactly the states a non-admin caller could
   merge through unassisted (mirroring `gh`'s own `isImmediatelyMergeable`
   check).
3. Every other state (`BLOCKED`, `BEHIND`, `DIRTY`, `DRAFT`, `UNKNOWN`), and
   any lookup failure or timeout, returns **HTTP 403** — the proxy fails
   closed rather than risking a bypass.

A REST merge through the numeric repository alias
(`PUT /repositories/:repository_id/pulls/:pull_number/merge`) gives the proxy
no owner and name to look the PR up by, so it always returns **HTTP 403**;
use the `/repos/:owner/:repo/...` form of the endpoint instead.

`enablePullRequestAutoMerge` / `disablePullRequestAutoMerge` are **not**
gated: they schedule a merge for later rather than merging immediately, so a
PR that isn't yet mergeable can still queue itself to land once it goes
green.

As advisory signalling (not a control on its own, since the gate above
already blocks the underlying action), any `viewerCanMergeAsAdmin: true`
field in a GraphQL response is rewritten to `false` before being returned to
the caller — a caller behind this proxy has no usable admin-bypass path, so
the API should not claim otherwise.

### R4 — Allowed operations (non-exhaustive)

The proxy explicitly allows:

- Reading and creating issues (`GET /repos/:o/:r/issues`, `POST /repos/:o/:r/issues`)
- Reading and creating issue comments
- Reading and creating pull requests (`GET/POST /repos/:o/:r/pulls`)
- Updating pull requests (title, body, state) — `PATCH /repos/:o/:r/pulls/:id`
- Listing and reading CI/Actions runs (`GET /repos/:o/:r/actions/runs`)
- Listing and reading workflow files (`GET /repos/:o/:r/actions/workflows`)
- Triggering workflow dispatches (`POST /repos/:o/:r/actions/workflows/:id/dispatches`)
- Reading notifications (`GET /notifications`)
- Reading user info (`GET /user`)
- All GraphQL queries (read-only operations)
- Non-git GraphQL mutations (issue/PR management)
- `GET /info/refs?service=git-upload-pack` (git fetch/clone — read-only)

### R5 — GitHub CLI compatibility

The proxy speaks the same HTTP API as `api.github.com`, so the GitHub CLI
(`gh`) works without modification if you redirect it:

```sh
export GH_HOST=localhost:3000   # or your proxy address
export GH_TOKEN=<your-proxy-token>
# gh now routes through the proxy
gh issue list --repo owner/repo
gh pr view 42 --repo owner/repo
```

Destructive `gh` commands (creating commits via `gh api`) will be blocked by the
proxy with a 403 response and a human-readable message.

#### Why we strip a `/api/v3/` prefix from incoming URLs

There's one subtle gotcha that the `gh` CLI imposes on us, documented here so
that future debugging doesn't have to re-derive it.

When `GH_HOST` is set to anything other than `github.com`, gh assumes the
target is a **GitHub Enterprise Server** instance and hardcodes the GHES URL
convention: every REST call is prefixed with `/api/v3/`. So instead of
sending `GET /user`, gh sends `GET /api/v3/user`. There is no env var or
config flag that turns this off; it's compiled into gh's HTTP client.

`api.github.com` does **not** use that prefix — `/user` is the canonical
path. This proxy speaks the `api.github.com` URL surface (so that requests
forward 1:1 upstream), so without intervention every `gh` call against the
proxy 404s.

The fix is `EnterprisePathNormalizer`
(`src/Credfeto.GitHub.Api.Proxy.Policy/EnterprisePathNormalizer.cs`), which
strips `/api/v3` from incoming URLs (and maps `/api/graphql` to `/graphql`)
before the auth/blocklist/forward pipeline sees them. Both
`/user` and `/api/v3/user` reach the same handler, are subject to the same
auth, and are subject to the same blocklist (so `POST /api/v3/repos/o/r/git/commits`
is still rejected).

**Future maintenance note:** if GitHub ever introduces an `/api/v4/` REST
surface and the gh CLI starts sending `/api/v4/...` to non-github.com hosts,
add the new prefix to `EnterprisePathNormalizer`. The
GraphQL endpoint (`/graphql`) is independent of this REST versioning and
needs no rewrite.

#### Stale `malformed version:` errors from gh's local HTTP cache

If `gh issue list --search`, `gh pr list --search` or `gh workflow run` fails
with a `malformed version:` error even though the proxy's `/meta` response
includes `installed_version`, the cause is usually on the client side, not in
the proxy.

gh sends `X-GH-CACHE-TTL: 24h0m0s` on its feature-detection requests, which
enables go-gh's on-disk HTTP cache. That cache checks only the response status
code, not the body or any `Cache-Control` header, so a `200` `/meta` response
captured before the proxy returned `installed_version` keeps being replayed for
up to 24 hours. The proxy cannot defeat this from the server side.

Workaround: clear gh's HTTP cache (by default `~/.cache/gh`, or the directory
set in `$GH_CACHE_DIR`), or wait for the 24-hour TTL to expire.

---

## Architecture

```text
Agent / gh CLI
      │  Authorization: Bearer <fake-proxy-token>
      ▼
┌─────────────────────────────────────────────────────┐
│  GitHub API Proxy  (this server)                    │
│                                                     │
│  1. Auth middleware      — validate fake token      │
│                          — swap to real PAT         │
│  2. REST blocklist       — 403 on commit endpoints  │
│  3. GraphQL blocklist    — 403 on git mutations     │
│  4. Forward              — pipe to api.github.com   │
└─────────────────────────────────────────────────────┘
      │  Authorization: token <real-github-pat>
      ▼
  api.github.com
```

---

## Getting started

### Prerequisites

- The .NET SDK version pinned in `src/global.json`
- A GitHub PAT (classic with `repo`, `read:org`, `workflow` scopes, or a
  fine-grained PAT with Issues, Pull Requests, Actions, Workflows read/write
  as appropriate)

### Install

```sh
dotnet restore src/Credfeto.Template.slnx
```

### Configure

Copy `credentials.example.json` to `credentials.json` and fill in your
`{proxyToken, githubPat}` pairs (see [Credentials file](#credentials-file)).

The proxy reads its settings from environment variables (or command-line
arguments, or an optional `appsettings-local.json` next to the binary); it
does not load a `.env` file itself. `.env.example` lists the settings:

| Setting | Meaning |
| --- | --- |
| `CREDENTIALS_FILE` | Path to the credentials file (required) |
| `PORT` | Port to listen on (default `3000`) |
| `PUBLIC_BASE_SCHEME` | Scheme for rewritten URLs; see below |
| `CACHE_TTL_SECONDS` | Seconds a cached response is served without asking GitHub, 1 to 86400 (default `60`) |
| `CACHE_MAX_MEGABYTES` | Most memory, in MiB, the response cache holds, 1 to 65536 (default `256`); see below |
| `LOG_LEVEL` | Least severe log level written: `Verbose`, `Debug`, `Information`, `Warning`, `Error` or `Fatal` (default `Information`); see below |

#### Response cache size (`CACHE_MAX_MEGABYTES`)

The response cache counts the size of each stored response body (and its
cache key) against `CACHE_MAX_MEGABYTES`. When storing a response would go
over the limit, the responses stored longest ago are dropped first, together
with their ETags. A single response larger than the whole limit is passed to
the client but not cached. A value outside the range stops the proxy at
startup with `Invalid CACHE_MAX_MEGABYTES`; an invalid `CACHE_TTL_SECONDS`
does the same with `Invalid CACHE_TTL_SECONDS`.

#### Log level (`LOG_LEVEL`)

The proxy writes log lines at `LOG_LEVEL` and above, `Information` when unset
or empty. ASP.NET Core and the HTTP client log routing and connection detail
below `Warning`, so those two stay at `Warning` unless `LOG_LEVEL` is `Debug`
or `Verbose`, which turns their detail on too for troubleshooting. The value
is case-insensitive; any other value (including a number) stops the proxy at
startup with `Invalid LOG_LEVEL`. In docker compose, add `LOG_LEVEL=Debug` to
the service's `environment` list and recreate the container.

#### Public URL scheme (`PUBLIC_BASE_SCHEME`)

The proxy rewrites every `https://api.github.com` URL in response bodies and
headers (for example `jobs_url` fields and `Link` pagination headers) to point
back at itself, so the scheme it uses must be the one clients actually reach it
on. The proxy itself only speaks plain HTTP; when clients connect over HTTPS,
TLS must be terminated by a reverse proxy (nginx, caddy, etc.) in front of it.

| `PUBLIC_BASE_SCHEME` | Scheme used for rewritten URLs |
| --- | --- |
| unset or empty | The scheme from the `X-Forwarded-Proto` header, trusted only when the connection comes from a loopback, link-local or private (unique-local) address; `http` otherwise or when the header is absent |
| `http` | Always `http`; `X-Forwarded-Proto` is ignored |
| `https` | Always `https`; `X-Forwarded-Proto` is ignored |

Any other value (including upper-case `HTTPS`) stops the proxy at startup with
`Invalid PUBLIC_BASE_SCHEME`.

Set `PUBLIC_BASE_SCHEME=https` when the TLS-terminating reverse proxy connects
from a public address, or does not send `X-Forwarded-Proto`. Otherwise make
sure the reverse proxy sets `X-Forwarded-Proto` (nginx:
`proxy_set_header X-Forwarded-Proto $scheme;`; caddy sets it by default).

### Run

```sh
# Development
CREDENTIALS_FILE=./credentials.json \
  dotnet run --project src/Credfeto.GitHub.Api.Proxy/Credfeto.GitHub.Api.Proxy.csproj

# Production: publish the Native AOT binary (see "Build and run" below) and run it
CREDENTIALS_FILE=./credentials.json server-dist/linux-x64/Credfeto.GitHub.Api.Proxy
```

### Test

```sh
dotnet test src/Credfeto.Template.slnx
```

Tests cover:

- All blocked REST endpoints return 403
- All allowed REST endpoints pass through
- Blocked GraphQL mutations return 403
- Allowed GraphQL queries and non-git mutations pass through
- Auth: missing token → 401, wrong token → 403, correct token → token swapped
  and forwarded

---

## Docker

The image is built from the .NET Native AOT server in
`src/Credfeto.GitHub.Api.Proxy` on a chiseled, non-root runtime image. It
listens on `PORT` (default `3000`). The image build runs the binary with
`--self-test`, which loads its configuration, globalisation, cryptography and
endpoint wiring without starting the server, and fails if any of those fail.
The Dockerfile `HEALTHCHECK` runs it with `--health-check` against `/ping`.

Health endpoints:

| Endpoint | Used by | Response |
| --- | --- | --- |
| `/ping` | The image's own `HEALTHCHECK` | A JSON `pong` value for `GET`; no authentication needed |
| `/health` | External monitors and load balancers (unchanged from the Node proxy) | `{"status":"ok"}` for `GET` or `HEAD`; no authentication needed |

The Docker health check no longer calls `/health`, but `/health` stays
available so existing external checks keep working.

The container runs as the non-root UID **1654** on a read-only root
filesystem (`read_only: true` in `docker-compose.yml`, with only `/tmp` as a
`tmpfs`). Nothing is written inside the container, so mount the credentials
file read-only and make sure UID 1654 can read it on the host (see
[Credentials file](#credentials-file)).

### Headers not forwarded to GitHub

The proxy sends GitHub only its own credentials. It never forwards these
client headers:

- `Authorization`, which is replaced with the real PAT;
- `Proxy-Authorization`;
- `Cookie`.

The Node proxy forwarded `Cookie` and `Proxy-Authorization`; the .NET proxy
drops them, so a client that relied on them reaching GitHub must stop doing so.

Both the fake proxy token and the real GitHub PAT are passed via a
**credentials file** — never baked into the image.

### Credentials file

Create a `credentials.json` file (using `credentials.example.json` as a
template) with one or more `{proxyToken, githubPat}` pairs:

```json
[
  {
    "proxyToken": "your-fake-agent-token-here",
    "githubPat": "ghp_your_real_github_pat_here"
  }
]
```

> **File-permission requirement when running in Docker**
>
> The production container image runs as the non-root `app` user (UID **1654**).
> The credentials file must be readable by that UID, so ensure it has at least
> world-readable permissions on the host before mounting it:
>
> ```sh
> chmod 644 credentials.json
> ```
>
> If the file is readable only by its owner (e.g. `chmod 600`) the container
> will fail to start with:
>
> ```text
> Failed to load credentials: Failed to read credentials file: …: Access to the path '…' is denied.
> ```

If the credentials cannot be loaded the server writes one line to standard
error and exits with a code that says why:

| Exit code | Reason                                                  |
| --------- | ------------------------------------------------------- |
| 1         | `CREDENTIALS_FILE` is not set                           |
| 2         | The credentials file cannot be read                     |
| 3         | The credentials file is not valid JSON                  |
| 4         | The credentials file is empty or not a list of pairs    |
| 5         | A `proxyToken` is the same as a real `githubPat`        |

`scripts/test-startup.sh` checks these exit codes against a published binary.
Any other startup failure exits with 1.

### Build and run

```sh
# Ensure the credentials file is world-readable before mounting it
chmod 644 credentials.json

# The image is runtime-only: publish the Native AOT binary first, then build
# the image with the publish output as the build context (linux-x64 is the
# only supported target)
dotnet publish src/Credfeto.GitHub.Api.Proxy/Credfeto.GitHub.Api.Proxy.csproj \
  --configuration Release \
  --runtime linux-x64 \
  --output server-dist/linux-x64

docker build -t github-api-proxy -f Dockerfile server-dist/linux-x64

docker run -p 3000:3000 \
  -e CREDENTIALS_FILE=/app/credentials.json \
  -v "$(pwd)/credentials.json:/app/credentials.json:ro" \
  github-api-proxy
```

### docker-compose / podman compose

Copy `credentials.example.json` to `credentials.json`, fill in your tokens,
make it readable, publish the app to `server-dist/linux-x64` as shown in
"Build and run" above (the compose file builds the image from that publish
output), then bring the stack up with either Docker Compose or rootless
Podman Compose: `docker-compose.yml` works unmodified with both.

```sh
chmod 644 credentials.json

# Docker
docker compose up -d

# Rootless Podman
podman compose up -d
```

The compose file mounts `credentials.json` read-only into the container and
sets `CREDENTIALS_FILE` so the proxy reads tokens from it; no `PROXY_TOKEN` or
`GITHUB_PAT` environment variables are used.

#### Rootless Podman notes

- `restart: unless-stopped` is only honoured while a `podman` process is
  managing the container, so it does not survive a host reboot on its own.
  For restart-on-boot, run the compose stack under a systemd unit or enable
  the `podman-restart` service.
- Podman's `pasta` network backend does not bypass firewalld the way Docker's
  iptables integration does. If the published port was reachable over the LAN
  under Docker with no explicit firewalld rule, add one when moving to
  Podman, or the port will stop being reachable.
- The file-permission requirement described above applies under rootless
  Podman too: the container's nonroot UID maps through the host's subuid
  range, so the same `chmod 644` step is still required.
- Podman's default image build format is OCI, which silently ignores the
  Dockerfile `HEALTHCHECK`. If `podman compose build` builds the image
  (rather than pulling a pre-built one), build with `--format docker` to
  keep the healthcheck active.

---

## Security notes

- **Never commit `.env`** — the `.gitignore` excludes it.
- The proxy token should be a long random string (32+ bytes of hex).
- Run the proxy on localhost or a private network — it is not hardened for
  public internet exposure (no rate limiting, no TLS termination built-in).
- If you expose it externally, put it behind a TLS-terminating reverse proxy
  (nginx, caddy, etc.), and make sure rewritten URLs use `https` as described
  in [Public URL scheme](#public-url-scheme-public_base_scheme).
- `X-Forwarded-Proto` is only trusted from loopback, link-local and private
  addresses, so a client connecting directly from a public address cannot
  choose the scheme of the URLs the proxy hands back.
- The GraphQL inspection parses each query with a GraphQL parser
  (`GraphQLMutationParser`) and checks the real names of the mutation's root
  fields, so an alias does not hide a blocked mutation. A query that does not
  parse fails closed: it is refused with 403 if any blocked mutation name
  appears anywhere in it. The blocklist covers all known GitHub git-write
  mutations. If GitHub adds new git-write
  mutations in future, the blocklist in
  `src/Credfeto.GitHub.Api.Proxy.Policy/GraphQLBlocklist.cs` must be updated.
