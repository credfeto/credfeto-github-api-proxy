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
- Updated esbuild to 0.28.1 to fix dev server path traversal vulnerability (GHSA-g7r4-m6w7-qqqr)
- Pin docker-publish.yml actions to commit SHAs and enable Dependabot github-actions updates
- Gate PR merges (REST and GraphQL) on mergeability so admin PATs cannot bypass reviews or checks
- Hard-block the no-PR merge endpoints (merges, merge-upstream, mergeBranch)
- Mask viewerCanMergeAsAdmin in GraphQL responses
- Collapse dot-segment paths (e.g. /pulls/1/x/../merge) before routing, blocklist and gate checks
- Push container images to ghcr.io instead of the private registry in docker-publish.yml (issue #118)
### Added
- Health endpoint (/health) for Docker HEALTHCHECK
- GitHub Actions workflow for Docker image build and publish
- Automated tests covering all startup paths, auth failure modes, and EACCES/EPERM permission errors
- Tests confirming proxy correctly forwards gh run view jobs and log endpoints (issue #27)
- ETag conditional requests and short-TTL response caching to reduce GitHub API rate-limit consumption
- Rewrite absolute api.github.com URLs back to the proxy's own host in responses (issue #65)
- Initial implementation: GitHub API proxy blocking git writes but passing issues, PRs and CI reads
- Docker support via Dockerfile, docker-compose and distroless/nodejs20 image running as nonroot
- Support multiple credential pairs via credentials.json array, replacing single-pair env vars
- Added .http test files for proxy endpoints and consumed api.github.com/uploads.github.com APIs
- Log redacted upstream request/response detail when GitHub returns a 5xx for a proxied POST
### Fixed
- Accept /api/v3/ prefix that gh CLI prepends for non-github.com hosts
- Graceful SIGTERM/SIGINT shutdown to prevent hang on docker compose stop
- Request logging added to console for all forwarded requests
- Rewrite /api/graphql to /graphql for GitHub Enterprise gh CLI compatibility
- Docker build fails when tests fail, preventing broken images from being published
- Restored public npm registry fallback when NPM_REGISTRY is not configured
- Auto-populate headRepositoryId in createPullRequest mutations when omitted (non-github.com GH_HOST)
- Resolved Vite CJS deprecation warning: vitest 1.3.1 to 2.1.9, vitest.config.mts for native ESM
- Restored NPM_REGISTRY guards and public-registry fallback in the npm composite action
- Fixed super-linter ESLint n/no-missing-import and n/no-unpublished-import false positives
- Added eslint.config.mjs flat config, as super-linter v8 (ESLint v9) silently ignored .eslintrc.yml
- Fix 401 on gh --body with --add-label: strip Transfer-Encoding and write Buffer bodies directly
- Fix Docker healthcheck: bake it into the Dockerfile and remove the broken compose override
- gh 'workflow run' and '--search' listings failing via the proxy with 'malformed version:' (#47)
- Replace unnamed wildcard catch-all route with the named wildcard syntax required by Express 5
- Root path (GET /) now forwards to GitHub instead of 404ing, fixing gh auth login and status
- Rewritten URLs use the public scheme behind TLS-terminating proxies via X-Forwarded-Proto (#107)
- Added optional PUBLIC_BASE_SCHEME override for the scheme of rewritten proxy URLs (#107)
### Changed
- Build uses esbuild to produce a single-file bundle with no node_modules in the runtime image
- Migrated docker-compose.yml and deployment docs to support rootless Podman compose (issue #33)
- Upgraded vitest and @vitest/coverage-v8 from 4.1.11 to 5.0.0 together (peers need matching majors)
- Bump vitest and @vitest/coverage-v8 from 5.0.0 to 5.0.5 to resolve npm peer-dependency conflict
- Document gh CLI HTTP cache causing stale "malformed version:" errors on --search (issue #66)
- Updated GitHub Actions to Node.js 24: checkout v6.0.3, setup-buildx v4.1.0, build-push v7.2.0
- Bump vitest and @vitest/coverage-v8 from 4.1.8 to 4.1.11 to resolve npm peer-dependency conflict
### Deprecated
### Removed
### Deployment Changes
- Renamed GHCR image ghcr.io/credfeto/credfeto-github-api-proxy to ghcr.io/credfeto/github-api-proxy

<!--
Releases that have at least been deployed to staging, BUT NOT necessarily released to live.  Changes should be moved from [Unreleased] into here as they are merged into the appropriate release branch
-->

## [0.0.0] - Project created