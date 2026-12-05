# Build context is the published output folder (dotnet publish -r <rid> --self-contained), not the repository root
FROM mcr.microsoft.com/dotnet/runtime-deps:11.0.0-resolute-chiseled@sha256:6f6dde9333aee4931d59d4aae8638151764dca2ca919962b05b291ec44e39cce

WORKDIR /usr/src/app

# Bundle App and basic config
COPY Credfeto.GitHub.Api.Proxy .
COPY appsettings.json .

ENV PORT=3000

USER 1654

# Fail the image build, not production, when the binary cannot start in this runtime image
RUN [ "/usr/src/app/Credfeto.GitHub.Api.Proxy", "--self-test" ]

EXPOSE 3000/tcp
ENTRYPOINT [ "/usr/src/app/Credfeto.GitHub.Api.Proxy" ]

# Perform a healthcheck.  note that ECS ignores this, so this is for local development
HEALTHCHECK --interval=5s --timeout=2s --retries=3 --start-period=5s CMD [ "/usr/src/app/Credfeto.GitHub.Api.Proxy", "--health-check", "http://127.0.0.1:3000/ping" ]
