# The base is pinned by digest (decision RUNTIME-PATCH1): a refreshed floating tag could bring an
# SDK whose packs directory changes which runtime-family packs restore downloads.
FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:e1ffd2a92ae84c1291bc1b6887501f8af98e6331e7af6d4c8d37168c5e87a64c

RUN apt-get update \
    && apt-get install -y --no-install-recommends ca-certificates clang curl git lld \
    && rm -rf /var/lib/apt/lists/*

RUN curl -fsSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh \
    && bash /tmp/dotnet-install.sh --version 10.0.303 --install-dir /usr/share/dotnet --skip-non-versioned-files \
    && rm /tmp/dotnet-install.sh \
    && dotnet tool install PowerShell --tool-path /opt/powershell

ENV PATH="/opt/powershell:${PATH}"
WORKDIR /workspace
