#!/bin/sh
# Goodbye Wave for Linux: removes it, including the keyboard shortcuts.
#   sh uninstall.sh
here=$(cd "$(dirname "$0")" && pwd)
py=$(command -v /usr/bin/python3 || command -v python3)
if [ -z "$py" ]; then
    echo "Python 3 is needed to run the uninstaller."
    exit 1
fi
exec "$py" "$here/install.py" --uninstall "$@"
