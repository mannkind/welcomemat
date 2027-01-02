# syntax=docker/dockerfile:1
# Compile wwwroot/app.js here; the .NET SDK image has no node.
FROM --platform=$BUILDPLATFORM node:24-alpine AS client
WORKDIR /client

COPY package.json package-lock.json tsconfig.json ./
RUN npm ci --no-audit --no-fund

COPY WelcomeMat/Scripts/ WelcomeMat/Scripts/
RUN npx tsc

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0.405-alpine3.24 AS build
WORKDIR /src

ARG TARGETARCH

COPY WelcomeMat/WelcomeMat.csproj WelcomeMat/
RUN dotnet restore WelcomeMat/WelcomeMat.csproj -a $TARGETARCH

COPY WelcomeMat/ WelcomeMat/
COPY --from=client /client/WelcomeMat/wwwroot/app.js WelcomeMat/wwwroot/app.js

RUN dotnet publish WelcomeMat/WelcomeMat.csproj \
    -c Release \
    -a $TARGETARCH \
    --self-contained false \
    --no-restore \
    -p:SkipClientBuild=true \
    -o /app/publish

# The state directory and sqlite3 CLI for the target architecture. A RUN in the final
# stage would need QEMU to build arm64, which the Forgejo runner doesn't have.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/aspnet:10.0.16-alpine3.24-extra AS rootfs
ARG TARGETARCH
RUN case "$TARGETARCH" in amd64) arch=x86_64 ;; arm64) arch=aarch64 ;; *) exit 1 ;; esac && \
    apk add --no-cache --initdb --no-scripts --root /sqlite --arch "$arch" \
        --keys-dir "/usr/share/apk/keys/$arch" --repositories-file /etc/apk/repositories sqlite && \
    mkdir -p /rootfs/etc /rootfs/usr/bin /rootfs/usr/lib \
        /rootfs/app/state/images /rootfs/app/state/data-protection-keys && \
    cp -a /sqlite/usr/bin/sqlite3 /rootfs/usr/bin/ && \
    cp -a /sqlite/usr/lib/libreadline.so.* /sqlite/usr/lib/libncursesw.so.* /rootfs/usr/lib/ && \
    cp -a /sqlite/etc/terminfo /rootfs/etc/ && \
    chown -R app:app /rootfs/app/state

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16-alpine3.24-extra AS final
WORKDIR /app

COPY --from=rootfs /rootfs/ /
COPY --from=build /app/publish .

VOLUME /app/state
EXPOSE 8080

HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 \
  CMD host="${BASE_URL:-http://localhost:8080}"; \
      host="${host%%,*}"; \
      host="${host#http://}"; \
      host="${host#https://}"; \
      host="${host%%/*}"; \
      host="${host%%:*}"; \
      wget -qO- --header="Host: ${host}" http://127.0.0.1:8080/healthz >/dev/null || exit 1

USER app

ENTRYPOINT ["dotnet", "WelcomeMat.dll"]
