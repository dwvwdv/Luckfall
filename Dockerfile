# 專用伺服器。建置階段會下載 Godot 與匯出範本（約 1.3 GB），最終映像只含匯出後的遊戲。
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG GODOT=4.8-stable
RUN apt-get update && apt-get install -y --no-install-recommends curl unzip fontconfig && rm -rf /var/lib/apt/lists/*
RUN set -e; \
    base="https://github.com/godotengine/godot/releases/download/${GODOT}"; \
    name="Godot_v${GODOT}_mono_linux"; \
    dest="/root/.local/share/godot/export_templates/$(echo "$GODOT" | tr - .).mono"; \
    curl -sSfL -o /tmp/godot.zip "$base/${name}_x86_64.zip"; \
    curl -sSfL -o /tmp/templates.zip "$base/Godot_v${GODOT}_mono_export_templates.tpz"; \
    unzip -q /tmp/godot.zip -d /opt/godot; \
    ln -s "/opt/godot/${name}_x86_64/${name}.x86_64" /usr/local/bin/godot; \
    mkdir -p "$dest"; \
    unzip -qjo /tmp/templates.zip templates/version.txt templates/linux_release.x86_64 -d "$dest"; \
    rm /tmp/*.zip
WORKDIR /src
COPY . .
RUN dotnet build Luckfall.csproj && godot --headless --import && mkdir -p build/linux && \
    godot --headless --export-release Linux && test -s build/linux/Luckfall.x86_64

FROM debian:trixie-slim
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
RUN useradd --create-home --uid 1000 luckfall
COPY --from=build --chown=luckfall /src/build/linux /game
USER luckfall
EXPOSE 7777/udp
ENTRYPOINT ["/game/Luckfall.x86_64", "--headless", "--", "--server"]
CMD ["--port=7777", "--rooms=10"]
