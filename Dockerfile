# 專用伺服器，x86_64 與 ARM64 主機都能建置。建置階段會下載 Godot 與匯出範本（約 1.3 GB），最終映像只含匯出後的遊戲。
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG GODOT=4.8-stable
RUN apt-get update && apt-get install -y --no-install-recommends curl unzip fontconfig && rm -rf /var/lib/apt/lists/*
RUN set -e; \
    arch=$(uname -m | sed s/aarch64/arm64/); \
    base="https://github.com/godotengine/godot/releases/download/${GODOT}"; \
    name="Godot_v${GODOT}_mono_linux"; \
    dest="/root/.local/share/godot/export_templates/$(echo "$GODOT" | tr - .).mono"; \
    curl -sSfL -o /tmp/godot.zip "$base/${name}_${arch}.zip"; \
    curl -sSfL -o /tmp/templates.zip "$base/Godot_v${GODOT}_mono_export_templates.tpz"; \
    unzip -q /tmp/godot.zip -d /opt/godot; \
    ln -s "/opt/godot/${name}_${arch}/${name}.${arch}" /usr/local/bin/godot; \
    mkdir -p "$dest"; \
    unzip -qjo /tmp/templates.zip templates/version.txt "templates/linux_release.${arch}" -d "$dest"; \
    rm /tmp/*.zip
WORKDIR /src
COPY . .
RUN preset=Linux; [ "$(uname -m)" = x86_64 ] || preset="Linux ARM64"; \
    dotnet build Luckfall.csproj && godot --headless --import && mkdir -p build/server && \
    godot --headless --export-release "$preset" build/server/Luckfall && test -s build/server/Luckfall

FROM debian:trixie-slim
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
RUN useradd --create-home --uid 1000 luckfall
COPY --from=build --chown=luckfall /src/build/server /game
USER luckfall
EXPOSE 7777/udp
ENTRYPOINT ["/game/Luckfall", "--headless", "--", "--server"]
CMD ["--port=7777", "--rooms=10"]
