# The build context is the Native AOT publish output directory (server-dist/<platform>), into which
# the build pipeline copies this Dockerfile; publish the app before building the image
FROM mcr.microsoft.com/dotnet/runtime-deps:11.0.0-resolute-chiseled

WORKDIR /usr/src/app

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
