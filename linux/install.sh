#!/bin/sh
# Goodbye Wave for Linux: installs it for you (no root needed except to add missing packages).
#   sh install.sh
here=$(cd "$(dirname "$0")" && pwd)

as_root() {
    if [ "$(id -u)" = 0 ]; then "$@"
    elif command -v sudo >/dev/null 2>&1; then sudo "$@"
    elif command -v doas >/dev/null 2>&1; then doas "$@"
    else pkexec "$@"
    fi
}

pick_python() {
    for p in /usr/bin/python3 python3; do
        if command -v "$p" >/dev/null 2>&1; then command -v "$p"; return 0; fi
    done
    return 1
}

py=$(pick_python)
if [ -z "$py" ]; then
    echo "Goodbye Wave needs Python 3, installing it now (you may be asked for your password)..."
    if command -v apt-get >/dev/null 2>&1; then as_root apt-get install -y python3
    elif command -v dnf >/dev/null 2>&1; then as_root dnf install -y python3
    elif command -v zypper >/dev/null 2>&1; then as_root zypper --non-interactive install python3
    elif command -v pacman >/dev/null 2>&1; then as_root pacman -S --needed --noconfirm python
    elif command -v apk >/dev/null 2>&1; then as_root apk add python3
    elif command -v xbps-install >/dev/null 2>&1; then as_root xbps-install -y python3
    elif command -v eopkg >/dev/null 2>&1; then as_root eopkg install -y python3
    elif command -v emerge >/dev/null 2>&1; then as_root emerge --noreplace dev-lang/python
    fi
    py=$(pick_python)
    if [ -z "$py" ]; then
        echo "Please install Python 3 with your package manager, then run this again."
        exit 1
    fi
fi
exec "$py" "$here/install.py" "$@"
