FROM mcr.microsoft.com/dotnet/sdk:11.0.100-resolute-aot AS builder

# Native AOT cannot cross-compile between architectures, so the build stage runs on the target platform
ARG TARGETARCH

WORKDIR /src

COPY .editorconfig .globalconfig ./
COPY src/global.json src/Directory.Build.props src/Packaging.props src/UnitTests.props src/Credfeto.Template.slnx src/
COPY src/Credfeto.GitHub.Api.Proxy/ src/Credfeto.GitHub.Api.Proxy/

RUN case "${TARGETARCH}" in \
      amd64) RID=linux-x64 ;; \
      arm64) RID=linux-arm64 ;; \
      *) echo "Unsupported architecture: ${TARGETARCH}" >&2; exit 1 ;; \
    esac \
    && dotnet publish src/Credfeto.GitHub.Api.Proxy/Credfeto.GitHub.Api.Proxy.csproj \
      --configuration Release \
      --runtime "${RID}" \
      --output /out


FROM mcr.microsoft.com/dotnet/runtime-deps:11.0.0-resolute-chiseled AS runtime

WORKDIR /usr/src/app

COPY --from=builder /out/Credfeto.GitHub.Api.Proxy ./
COPY --from=builder /out/appsettings.json ./

ENV PORT=3000

EXPOSE 3000

# 1654 is the non-root "app" user that the chiseled image provides
USER 1654

# Fails the image build if the AOT binary cannot load its configuration, globalisation or cryptography
RUN ["/usr/src/app/Credfeto.GitHub.Api.Proxy", "--self-test"]

HEALTHCHECK --interval=30s --timeout=5s --start-period=5s --retries=3 \
  CMD ["/usr/src/app/Credfeto.GitHub.Api.Proxy", "--health-check", "http://127.0.0.1:3000/ping"]

ENTRYPOINT ["/usr/src/app/Credfeto.GitHub.Api.Proxy"]
