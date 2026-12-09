# Changelog
All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

<!--
Please ADD ALL Changes to the UNRELEASED SECTION and not a specific release
-->

## [Unreleased]
### Security
- Docker - move the runtime image to distroless cc-debian13 pinned by digest - #282
- Block updatePullRequestBranch GraphQL mutation and PUT pulls/{n}/update-branch (#198)
- Updated esbuild to 0.28.1 to fix dev server path traversal vulnerability (GHSA-g7r4-m6w7-qqqr)
- Pin docker-publish.yml actions to commit SHAs and enable Dependabot github-actions updates
- Gate PR merges (REST and GraphQL) on mergeability so a repo-admin PAT cannot bypass protections
- Hard-block the no-PR merge endpoints (merges, merge-upstream, mergeBranch)
- Mask viewerCanMergeAsAdmin in GraphQL responses
- Collapse dot-segment paths before routing, blocklist and gate checks so they cannot be evaded
- Push container images to ghcr.io instead of the private registry in docker-publish.yml (#118)
### Added
- Health endpoint (/health) for Docker HEALTHCHECK
- GitHub Actions workflow for Docker image build and publish
- Automated tests covering all startup paths, auth failure modes, and EACCES/EPERM permission errors
- Tests confirming proxy correctly forwards gh run view jobs and log endpoints (issue #27)
- ETag conditional requests and short-TTL response caching to reduce GitHub API rate-limit consumption
- Rewrite absolute api.github.com URLs back to the proxy's own host in responses (issue #65)
- Initial implementation: GitHub API proxy blocking git writes, passing issues, PRs and CI reads
- Docker support via Dockerfile, docker-compose and a distroless/nodejs20 image running as nonroot
- Support multiple credential pairs via a credentials.json array instead of single-pair env vars
- Added .http test files for proxy endpoints and consumed api.github.com/uploads.github.com APIs
- Log redacted upstream request/response detail on 5xx for proxied POSTs to diagnose PR creation
- CACHE_MAX_MEGABYTES caps response cache memory (default 256 MiB), evicting oldest entries first
- End-to-end smoke tests run the proxy over HTTP against a fake GitHub upstream
### Fixed
- Log at Information by default and read the level from LOG_LEVEL instead of always Verbose (#274)
- Accept /api/v3/ prefix that gh CLI prepends for non-github.com hosts
- Graceful SIGTERM/SIGINT shutdown to prevent hang on docker compose stop
- Request logging added to console for all forwarded requests
- Rewrite /api/graphql to /graphql for GitHub Enterprise gh CLI compatibility
- Docker build fails when tests fail, preventing broken images from being published
- Restored public npm registry fallback when NPM_REGISTRY is not configured
- Populate headRepositoryId in createPullRequest mutations when omitted (non-github.com GH_HOST)
- Fix Vite CJS deprecation warning: vitest 1.3.1 to 2.1.9 and vitest.config.ts to vitest.config.mts
- Restored NPM_REGISTRY guards and public-registry fallback in the npm composite action
- Fix super-linter ESLint n/no-missing-import false positives with a flat eslint.config.mjs
- Fix 401 Bad credentials on gh --body with --add-label by stripping Transfer-Encoding
- Fix Docker healthcheck: bake it into the Dockerfile and remove the broken compose override
- gh 'workflow run' and '--search' listings failing via the proxy with 'malformed version:' (#47)
- Replace unnamed wildcard catch-all route with the Express 5 / path-to-regexp 8 named wildcard
- Root path (GET /) now forwards to GitHub, fixing gh auth login and gh auth status via the proxy
- Rewritten URLs use the public scheme behind TLS-terminating proxies via X-Forwarded-Proto (#107)
- Add optional PUBLIC_BASE_SCHEME override for the scheme of rewritten proxy URLs (#107)
### Changed
- Build uses esbuild to produce a single-file bundle with no node_modules in the runtime image
- Migrated docker-compose.yml and deployment docs to support rootless Podman compose (issue #33)
- Upgraded vitest and @vitest/coverage-v8 from 4.1.11 to 5.0.0 together (peer majors must match)
- Bump vitest and @vitest/coverage-v8 from 5.0.0 to 5.0.5 to resolve npm peer-dependency conflict
- Document gh CLI HTTP cache caveat behind stale "malformed version:" errors (issue #66)
- Bump vitest and @vitest/coverage-v8 from 4.1.8 to 4.1.11 to resolve npm peer-dependency conflict
- Updated actions to Node.js 24: checkout v6.0.3, setup-buildx-action v4.1.0, build-push-action v7.2.0
- Stage 1 of .NET 11 Native AOT rewrite: solution scaffold, /ping, --self-test/--health-check
- Replace Node Dockerfile with chiseled non-root .NET image and update compose
- The .NET server targets linux-x64 only
- README documents UID 1654 read-only container, /ping vs /health, and headers not forwarded
- GraphQL request bodies are parsed once per request and shared by every policy check
- The .NET server exits with codes 1-5 for credentials errors, checked by scripts/test-startup.sh
- Pinned the Docker runtime-deps base image by digest so builds use a verified image
- SDK - Updated DotNet SDK to 11.0.101
- Use FrozenSet for static header, segment and merge-state lookup sets
### Deprecated
### Removed
- docker-publish.yml; the pre-release and release workflows build and publish the image
### Deployment Changes
- Renamed GHCR image ghcr.io/credfeto/credfeto-github-api-proxy to ghcr.io/credfeto/github-api-proxy

<!--
Releases that have at least been deployed to staging, BUT NOT necessarily released to live.  Changes should be moved from [Unreleased] into here as they are merged into the appropriate release branch
-->

## [0.0.0] - Project created