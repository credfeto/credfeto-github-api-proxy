# The build context is the Native AOT publish output directory (server-dist/<platform>), into which
# the build pipeline copies this Dockerfile; publish the app before building the image

# Runs the startup tests (scripts/test-startup.sh) against the published binary. This stage needs a shell,
# which the chiseled image does not have, and the tests never reach the final image.
FROM mcr.microsoft.com/dotnet/runtime-deps:11.0.0-resolute AS tester

WORKDIR /usr/src/app

COPY Credfeto.GitHub.Api.Proxy appsettings.json test-startup.sh ./

# Non-root, as in the final image, so the unreadable credentials file case is really unreadable
USER 1654

# Fails the image build if any startup exit code changes or a valid credentials file stops the server starting
RUN ["/bin/sh", "/usr/src/app/test-startup.sh", "/usr/src/app/Credfeto.GitHub.Api.Proxy", "/tmp/startup-tests.passed"]

FROM mcr.microsoft.com/dotnet/runtime-deps:11.0.0-resolute-chiseled

WORKDIR /usr/src/app

# BuildKit only builds the stages the final image depends on, so this marker is what makes the tester stage run
COPY --from=tester /tmp/startup-tests.passed /tmp/startup-tests.passed

COPY Credfeto.GitHub.Api.Proxy appsettings.json ./

ENV PORT=3000

EXPOSE 3000

# 1654 is the non-root "app" user that the chiseled image provides
USER 1654

# Fails the image build if the AOT binary cannot load its configuration, globalisation or cryptography
RUN ["/usr/src/app/Credfeto.GitHub.Api.Proxy", "--self-test"]

HEALTHCHECK --interval=30s --timeout=5s --start-period=5s --retries=3 \
  CMD ["/usr/src/app/Credfeto.GitHub.Api.Proxy", "--health-check", "http://127.0.0.1:3000/ping"]

ENTRYPOINT ["/usr/src/app/Credfeto.GitHub.Api.Proxy"]
