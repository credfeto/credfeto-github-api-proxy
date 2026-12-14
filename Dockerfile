# Build context is the published output folder (dotnet publish -r <rid> --self-contained), not the repository root
FROM gcr.io/distroless/cc-debian13@sha256:d3060f1f46d2e4b2e11b5dfc1244df4402ec9f3e3cc2ecca5eae6bd1ee76890a

# distroless cc ships no ICU libraries
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true

WORKDIR /usr/src/app

# Bundle App and basic config
COPY Credfeto.GitHub.Api.Proxy .
COPY appsettings.json .

ENV PORT=3000

# Keep the uid/gid used by earlier images so existing volumes stay writable
USER 1654:1654

# Fail the image build, not production, when the binary cannot start in this runtime image
RUN [ "/usr/src/app/Credfeto.GitHub.Api.Proxy", "--self-test" ]

EXPOSE 3000/tcp
ENTRYPOINT [ "/usr/src/app/Credfeto.GitHub.Api.Proxy" ]

# Perform a healthcheck.  note that ECS ignores this, so this is for local development
HEALTHCHECK --interval=5s --timeout=2s --retries=3 --start-period=5s CMD [ "/usr/src/app/Credfeto.GitHub.Api.Proxy", "--health-check", "http://127.0.0.1:3000/ping" ]
