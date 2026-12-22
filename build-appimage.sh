#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DIST_DIR="$ROOT_DIR/dist"
APPDIR="$DIST_DIR/PerfMonitor.AppDir"
PORTABLE_DIR="$DIST_DIR/PerfMonitor-Portable-linux-x64"

echo "==> Publishing PerfMonitor.Avalonia (linux-x64, self-contained single-file)..."
rm -rf "$APPDIR" "$PORTABLE_DIR"
mkdir -p "$APPDIR/usr/bin" "$PORTABLE_DIR"

dotnet publish "$ROOT_DIR/PerfMonitor.Avalonia/PerfMonitor.Avalonia.csproj" \
  -c Release \
  -r linux-x64 \
  --self-contained true \
  -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true \
  -p:DebugType=none \
  -p:DebugSymbols=false \
  -o "$APPDIR/usr/bin"

chmod +x "$APPDIR/usr/bin/PerfMonitor"

# 1. Create Linux Portable tarball (stores settings.json alongside binary via portable.flag)
cp -r "$APPDIR/usr/bin/." "$PORTABLE_DIR/"
echo "PerfMonitor Portable Mode" > "$PORTABLE_DIR/portable.flag"
tar -czf "$DIST_DIR/PerfMonitor-Portable-linux-x64.tar.gz" -C "$DIST_DIR" "PerfMonitor-Portable-linux-x64"

# 2. Populate AppDir metadata & icon
cp "$ROOT_DIR/PerfMonitor.Avalonia/Assets/app_icon.png" "$APPDIR/perfmonitor.png"
ln -sf "perfmonitor.png" "$APPDIR/.DirIcon"

cat > "$APPDIR/perfmonitor.desktop" <<'EOF'
[Desktop Entry]
Type=Application
Name=PerfMonitor
Comment=Gerenciador de Tarefas, Monitor de Hardware e Controlador de Fans
Exec=PerfMonitor
Icon=perfmonitor
Categories=System;Monitor;Utility;
Terminal=false
EOF

cat > "$APPDIR/AppRun" <<'EOF'
#!/usr/bin/env bash
HERE="$(dirname "$(readlink -f "${0}")")"
exec "$HERE/usr/bin/PerfMonitor" "$@"
EOF
chmod +x "$APPDIR/AppRun"

# 3. Package .AppImage via appimagetool
APPIMAGETOOL="$DIST_DIR/appimagetool-x86_64.AppImage"
if ! command -v appimagetool >/dev/null 2>&1; then
  if [ ! -f "$APPIMAGETOOL" ]; then
    echo "==> Downloading appimagetool..."
    curl -fsSL "https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-x86_64.AppImage" -o "$APPIMAGETOOL"
    chmod +x "$APPIMAGETOOL"
  fi
  TOOL_CMD="$APPIMAGETOOL"
else
  TOOL_CMD="appimagetool"
fi

echo "==> Building PerfMonitor-x86_64.AppImage..."
ARCH=x86_64 "$TOOL_CMD" --appimage-extract-and-run "$APPDIR" "$DIST_DIR/PerfMonitor-x86_64.AppImage"

echo ""
echo "Pronto!"
echo "  AppImage: $DIST_DIR/PerfMonitor-x86_64.AppImage"
echo "  Portable: $DIST_DIR/PerfMonitor-Portable-linux-x64.tar.gz"
