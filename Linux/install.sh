#!/usr/bin/env bash
# Install Glass Island for Ubuntu / Linux (no root required)
set -euo pipefail

DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
BIN_DIR="$HOME/.local/bin"
APP_DIR="$HOME/.local/share/applications"

python3 - << 'PY'
import gi
gi.require_version("Gtk", "3.0")
gi.require_version("Gdk", "3.0")
gi.require_version("PangoCairo", "1.0")
from gi.repository import Gtk, Gdk, PangoCairo  # noqa: F401
import cairo  # noqa: F401
print("✔ GTK3 + Cairo + PangoCairo dependencies OK")
PY

chmod +x "$DIR/glass_island.py" "$DIR/test_glass_island.py"
mkdir -p "$BIN_DIR" "$APP_DIR"
ln -sf "$DIR/glass_island.py" "$BIN_DIR/glass-island"

cat > "$APP_DIR/glass-island.desktop" << EOF
[Desktop Entry]
Type=Application
Name=Glass Island
Comment=Liquid Glass Dynamic Island floating panel for Clawd Studio Kit
Exec=$BIN_DIR/glass-island
Terminal=false
Categories=Development;Utility;
EOF

echo "✔ 已安装命令: $BIN_DIR/glass-island"
echo "✔ 已创建应用菜单入口: $APP_DIR/glass-island.desktop"
echo "运行方式: glass-island  (或 glass-island --expanded)"
