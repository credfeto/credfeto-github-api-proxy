# Changelog
All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

<!--
Please ADD ALL Changes to the UNRELEASED SECTION and not a specific release
-->

## [Unreleased]
### Security
- Block updatePullRequestBranch GraphQL mutation and PUT pulls/{n}/update-branch (#198)
- Updated esbuild to 0.28.1 to fix dev server path traversal (GHSA-g7r4-m6w7-qqqr)
- Pin docker-publish.yml GitHub Actions to commit SHAs and enable Dependabot github-actions
- Gate PR merges on real mergeability, block no-PR merge endpoints, collapse dot-segment paths
- Push container images to ghcr.io instead of the private registry (issue #118)
### Added
- Health endpoint (/health) for Docker HEALTHCHECK
- GitHub Actions workflow for Docker image build and publish
- Automated tests covering all startup paths, auth failure modes, and EACCES/EPERM permission errors
- Tests confirming proxy correctly forwards gh run view jobs and log endpoints (issue #27)
- ETag conditional requests and short-TTL response caching to reduce GitHub API rate-limit consumption
- Rewrite absolute api.github.com URLs back to the proxy's own host in responses (issue #65)
- Initial GitHub API proxy blocking git-write operations, passing issue, PR and CI reads
- Docker support via Dockerfile, docker-compose and distroless nodejs20 nonroot image
- Support multiple credential pairs via a credentials.json array instead of env vars
- Added .http test files for proxy-exposed endpoints and consumed GitHub APIs
- Log upstream request/response detail (Authorization redacted) on 5xx for proxied POSTs
### Fixed
- Accept /api/v3/ prefix that gh CLI prepends for non-github.com hosts
- Graceful SIGTERM/SIGINT shutdown to prevent hang on docker compose stop
- Request logging added to console for all forwarded requests
- Rewrite /api/graphql to /graphql for GitHub Enterprise gh CLI compatibility
- Docker build fails when tests fail, preventing broken images from being published
- Restored public npm registry fallback when NPM_REGISTRY is not configured
- Populate headRepositoryId in createPullRequest mutations when omitted for non-github.com hosts
- Fix Vite CJS deprecation warning: vitest 2.1.9 and renamed config to vitest.config.mts
- Restored NPM_REGISTRY guards and public registry fallback in npm composite action
- Added eslint.config.mjs disabling n/no-missing-import and n/no-unpublished-import in super-linter
- Fix 401 Bad credentials when gh CLI combines --body with --add-label
- Fix Docker healthcheck: enable in Dockerfile and remove broken compose override
- Fix gh 'workflow run' and '--search' listings failing with 'malformed version:' (issue #47)
- Replace unnamed wildcard catch-all route with named wildcard for Express 5
- Root path (GET /) now forwards to GitHub, fixing gh auth login and status
- Use correct public scheme in rewritten URLs behind a TLS proxy; add PUBLIC_BASE_SCHEME (#107)
### Changed
- Build uses esbuild to produce a single-file bundle with no node_modules in the runtime image
- Migrated docker-compose.yml and deployment docs to support rootless Podman compose (issue #33)
- Upgraded vitest and @vitest/coverage-v8 from 4.1.11 to 5.0.0 together
- Bump vitest and @vitest/coverage-v8 from 5.0.0 to 5.0.5 to fix peer-dependency conflict
- Document gh CLI local HTTP cache caveat behind stale "malformed version:" errors (#66)
- Updated GitHub Actions to Node.js 24 compatible versions (checkout, buildx, build-push)
- Bump vitest and @vitest/coverage-v8 from 4.1.8 to 4.1.11 to fix peer-dependency conflict
### Deprecated
### Removed
### Deployment Changes
- Renamed GHCR image from ghcr.io/credfeto/credfeto-github-api-proxy to .../github-api-proxy
- Renamed GHCR image to ghcr.io/credfeto/github-api-proxy

<!--
Releases that have at least been deployed to staging, BUT NOT necessarily released to live.  Changes should be moved from [Unreleased] into here as they are merged into the appropriate release branch
-->

## [0.0.0] - Project created