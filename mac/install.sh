#!/bin/bash
# Installs the War Thunder -> SocialTap background app for the current Mac user,
# builds its small screen-reading helper, logs in to SocialTap if needed, and makes it start
# automatically at login.
set -e
cd "$(dirname "$0")"

LABEL="social.socialtap.warthunder"
APP_DIR="$HOME/Library/Application Support/WarThunderSocialTap"
PLIST="$HOME/Library/LaunchAgents/$LABEL.plist"

PYTHON="$(command -v python3 || true)"
if [ -z "$PYTHON" ] || ! "$PYTHON" -c "import sys; sys.exit(0 if sys.version_info >= (3, 8) else 1)" 2>/dev/null; then
  echo "Python 3.8 or newer is needed. Run this once, then run install.sh again:"
  echo "    xcode-select --install"
  exit 1
fi

if ! command -v swiftc >/dev/null 2>&1; then
  echo "Apple's developer tools are needed to build the screen helper. Run this once, then run install.sh again:"
  echo "    xcode-select --install"
  exit 1
fi

if [ ! -f config.json ]; then
  cp config.example.json config.json
  echo "Created config.json - put your SocialTap client ID in it, then run install.sh again."
  exit 1
fi

mkdir -p "$APP_DIR" "$HOME/Library/LaunchAgents"

# Stop a previous copy if one is running.
launchctl unload "$PLIST" 2>/dev/null || true

# Build the helper that reads the game window (Apple's built-in text recognition, offline).
echo "Building the screen helper..."
swiftc -O wt_helper.swift -o "$APP_DIR/wt-helper"

cp wt_socialtap.py wt_logic.py config.json "$APP_DIR/"

# One-time SocialTap login (skipped when already connected or a token is in config.json).
if [ ! -f "$APP_DIR/tokens.json" ] && ! grep -q '"access_token"[[:space:]]*:[[:space:]]*"[^"]' config.json; then
  "$PYTHON" "$APP_DIR/wt_socialtap.py" --connect
fi

cat > "$PLIST" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>Label</key><string>$LABEL</string>
  <key>ProgramArguments</key>
  <array>
    <string>$PYTHON</string>
    <string>$APP_DIR/wt_socialtap.py</string>
  </array>
  <key>RunAtLoad</key><true/>
  <key>KeepAlive</key><true/>
  <key>ProcessType</key><string>Background</string>
</dict>
</plist>
EOF

launchctl load "$PLIST"
echo "Installed and running. It will start by itself every time you log in."
echo "To check what it can see right now (with War Thunder in front): $PYTHON $APP_DIR/wt_socialtap.py --check"
echo "Log: $APP_DIR/app.log"
