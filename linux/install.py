#!/usr/bin/env python3
"""Install, update or remove Goodbye Wave for the current user.

    sh install.sh                 install (or update), set up the shortcuts, play a test
    sh uninstall.sh               remove everything again
    python3 install.py --dry-run  show what would change, change nothing
"""

import argparse
import ast
import os
import re
import shlex
import shutil
import subprocess
import sys

APP = "goodbye-wave"
SRC = os.path.dirname(os.path.realpath(__file__))
HOME = os.path.expanduser("~")
DATA = os.environ.get("XDG_DATA_HOME") or os.path.join(HOME, ".local", "share")
CONFIG = os.environ.get("XDG_CONFIG_HOME") or os.path.join(HOME, ".config")
DEST = os.path.join(DATA, APP)
EXE = os.path.join(DEST, APP)
BIN_LINK = os.path.join(HOME, ".local", "bin", APP)
APPS_DIR = os.path.join(DATA, "applications")
FILES = (APP, "install.py", "install.sh", "uninstall.sh")
BEGIN, END = "# >>> goodbye-wave >>>", "# <<< goodbye-wave <<<"

CMD_REAL = shlex.quote(EXE)
CMD_TEST = shlex.quote(EXE) + " --test"

GTK_PROBE = ("import gi; gi.require_version('Gtk', '3.0'); gi.require_version('Gdk', '3.0'); "
             "gi.require_version('GdkPixbuf', '2.0'); from gi.repository import Gtk, Gdk, GdkPixbuf; "
             "import cairo; gi.require_foreign('cairo')")

# package manager -> (install command, packages for GTK 3 with Python bindings, package for grim)
PACKAGES = (
    ("apt-get", ["apt-get", "install", "-y"], ["python3-gi", "python3-gi-cairo", "gir1.2-gtk-3.0"], "grim"),
    ("dnf", ["dnf", "install", "-y"], ["python3-gobject", "python3-cairo", "gtk3"], "grim"),
    ("yum", ["yum", "install", "-y"], ["python3-gobject", "python3-cairo", "gtk3"], "grim"),
    ("zypper", ["zypper", "--non-interactive", "install"],
     ["python3-gobject", "python3-gobject-cairo", "python3-cairo", "typelib-1_0-Gtk-3_0"], "grim"),
    ("pacman", ["pacman", "-S", "--needed", "--noconfirm"], ["python-gobject", "python-cairo", "gtk3"], "grim"),
    ("apk", ["apk", "add"], ["py3-gobject3", "py3-cairo", "gtk+3.0"], "grim"),
    ("xbps-install", ["xbps-install", "-y"], ["python3-gobject", "python3-cairo", "gtk+3"], "grim"),
    ("eopkg", ["eopkg", "install", "-y"], ["python-gobject", "python-cairo", "libgtk-3"], "grim"),
    ("emerge", ["emerge", "--noreplace"], ["dev-python/pygobject", "dev-python/pycairo", "x11-libs/gtk+:3"],
     "gui-apps/grim"),
)

WLROOTS = ("sway", "hyprland", "river", "wayfire", "labwc", "niri", "dwl", "qtile", "cage")

DRY = False
NOTES = []


def say(text=""):
    print(text, flush=True)


def read(cmd, timeout=20):
    """Run a command that only looks at things. Returns (exit code, output)."""
    try:
        r = subprocess.run(cmd, stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                           universal_newlines=True, timeout=timeout)
        return r.returncode, r.stdout.strip()
    except (OSError, subprocess.SubprocessError) as e:
        return 127, str(e)


def change(cmd, interactive=False, timeout=60):
    """Run a command that changes something (skipped with --dry-run)."""
    if DRY:
        say("    would run: " + " ".join(shlex.quote(c) for c in cmd))
        return 0, ""
    if interactive:
        try:
            return subprocess.call(cmd), ""
        except OSError as e:
            return 127, str(e)
    return read(cmd, timeout)


def write_file(path, text, mode=0o644):
    if DRY:
        say("    would write " + path)
        return
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w") as f:
        f.write(text)
    os.chmod(path, mode)


def have(name):
    return shutil.which(name) is not None


def desktops():
    names = set()
    for var in ("XDG_CURRENT_DESKTOP", "XDG_SESSION_DESKTOP", "DESKTOP_SESSION"):
        for part in re.split(r"[:;,]", os.environ.get(var, "")):
            part = part.strip().lower()
            if part:
                names.add(os.path.basename(part))
    if os.environ.get("SWAYSOCK"):
        names.add("sway")
    if os.environ.get("HYPRLAND_INSTANCE_SIGNATURE"):
        names.add("hyprland")
    if os.environ.get("I3SOCK"):
        names.add("i3")
    return names


def any_in(names, keys):
    return any(k in n for n in names for k in keys)


# ---------------------------------------------------------------- Python with GTK

def python_candidates():
    seen, out = set(), []
    pool = ["/usr/bin/python3", shutil.which("python3"), sys.executable]
    pool += ["/usr/bin/python3.%d" % v for v in range(20, 5, -1)]
    for p in pool:
        if p and os.path.exists(p):
            real = os.path.realpath(p)
            if real not in seen:
                seen.add(real)
                out.append(p)
    return out


def find_gtk_python():
    for p in python_candidates():
        code, _ = read([p, "-c", GTK_PROBE])
        if code == 0:
            return p
    return None


def root_prefix():
    if os.geteuid() == 0:
        return []
    for tool in ("sudo", "doas", "pkexec"):
        if have(tool):
            return [tool]
    return None


def install_packages(extra_grim):
    for manager, cmd, pkgs, grim in PACKAGES:
        if not have(manager):
            continue
        prefix = root_prefix()
        if prefix is None:
            NOTES.append("Install these packages with your package manager: " + " ".join(pkgs))
            return False
        want = list(pkgs) + ([grim] if extra_grim else [])
        say("  Installing: %s (you may be asked for your password)" % " ".join(want))
        code, _ = change(prefix + cmd + want, interactive=True, timeout=900)
        if code != 0 and manager == "apt-get":
            change(prefix + ["apt-get", "update"], interactive=True, timeout=900)
            code, _ = change(prefix + cmd + want, interactive=True, timeout=900)
        if code != 0 and extra_grim:
            code, _ = change(prefix + cmd + list(pkgs), interactive=True, timeout=900)
        return code == 0
    if have("nix-env") or os.path.exists("/etc/NIXOS"):
        NOTES.append("On NixOS add python3Packages.pygobject3, python3Packages.pycairo and gtk3 to your "
                     "configuration, then run this again.")
    else:
        NOTES.append("Install Python GObject bindings (PyGObject), pycairo and GTK 3 with your package manager, "
                     "then run this again.")
    return False


# ---------------------------------------------------------------- shortcuts

def gv(text):
    """A string in GVariant text format."""
    return "'" + text.replace("\\", "\\\\").replace("'", "\\'") + "'"


def strv_parse(text):
    text = (text or "").strip()
    if text.startswith("@as"):
        text = text[3:].strip()
    try:
        value = ast.literal_eval(text)
        return [str(v) for v in value] if isinstance(value, (list, tuple)) else []
    except (ValueError, SyntaxError):
        return []


def strv_format(items):
    return "[" + ", ".join(gv(i) for i in items) + "]" if items else "@as []"


def has_schema(schema, relocatable=False):
    if not have("gsettings"):
        return False
    code, out = read(["gsettings", "list-relocatable-schemas" if relocatable else "list-schemas"])
    return code == 0 and schema in out.split()


def gs_set(schema, key, value):
    code, out = change(["gsettings", "set", schema, key, value])
    if code != 0:
        raise RuntimeError("gsettings set %s %s: %s" % (schema, key, out))


def gs_get(schema, key):
    code, out = read(["gsettings", "get", schema, key])
    return out if code == 0 else ""


def keys_gnome(remove):
    schema = "org.gnome.settings-daemon.plugins.media-keys"
    if not has_schema(schema):
        return None
    base = "/org/gnome/settings-daemon/plugins/media-keys/custom-keybindings/"
    ours = [base + "goodbye-wave/", base + "goodbye-wave-test/"]
    keep = [p for p in strv_parse(gs_get(schema, "custom-keybindings")) if p not in ours]
    if remove:
        gs_set(schema, "custom-keybindings", strv_format(keep))
        for path in ours:
            for key in ("name", "command", "binding"):
                change(["gsettings", "reset", schema + ".custom-keybinding:" + path, key])
        return "GNOME"
    for path, name, command, binding in ((ours[0], "Goodbye Wave", CMD_REAL, "<Control><Alt>q"),
                                         (ours[1], "Goodbye Wave (test)", CMD_TEST, "<Control><Alt><Shift>q")):
        rel = schema + ".custom-keybinding:" + path
        gs_set(rel, "name", gv(name))
        gs_set(rel, "command", gv(command))
        gs_set(rel, "binding", gv(binding))
    gs_set(schema, "custom-keybindings", strv_format(keep + ours))
    return "GNOME"


def keys_cinnamon(remove):
    schema = "org.cinnamon.desktop.keybindings"
    if not has_schema(schema):
        return None
    base = "/org/cinnamon/desktop/keybindings/custom-keybindings/"
    ids = ["goodbye-wave", "goodbye-wave-test"]
    keep = [i for i in strv_parse(gs_get(schema, "custom-list")) if i not in ids]
    if remove:
        gs_set(schema, "custom-list", strv_format(keep))
        for i in ids:
            for key in ("name", "command", "binding"):
                change(["gsettings", "reset", schema + ".custom-keybinding:" + base + i + "/", key])
        return "Cinnamon"
    for i, name, command, binding in ((ids[0], "Goodbye Wave", CMD_REAL, "<Primary><Alt>q"),
                                      (ids[1], "Goodbye Wave (test)", CMD_TEST, "<Primary><Alt><Shift>q")):
        rel = schema + ".custom-keybinding:" + base + i + "/"
        gs_set(rel, "name", gv(name))
        gs_set(rel, "command", gv(command))
        gs_set(rel, "binding", strv_format([binding]))
    gs_set(schema, "custom-list", strv_format(keep + ids))
    return "Cinnamon"


def keys_mate(remove):
    schema = "org.mate.control-center.keybinding"
    if not has_schema(schema, relocatable=True):
        return None
    base = "/org/mate/desktop/keybindings/"
    for i, name, command, binding in (("goodbye-wave", "Goodbye Wave", CMD_REAL, "<Primary><Alt>q"),
                                      ("goodbye-wave-test", "Goodbye Wave (test)", CMD_TEST, "<Primary><Alt><Shift>q")):
        rel = schema + ":" + base + i + "/"
        if remove:
            if have("dconf"):
                change(["dconf", "reset", "-f", base + i + "/"])
            else:
                for key in ("name", "action", "binding"):
                    change(["gsettings", "reset", rel, key])
            continue
        gs_set(rel, "name", gv(name))
        gs_set(rel, "action", gv(command))
        gs_set(rel, "binding", gv(binding))
    return "MATE"


def keys_xfce(remove):
    if not have("xfconf-query"):
        return None
    for prop, command in (("/commands/custom/<Primary><Alt>q", CMD_REAL),
                          ("/commands/custom/<Primary><Alt><Shift>q", CMD_TEST)):
        if remove:
            change(["xfconf-query", "-c", "xfce4-keyboard-shortcuts", "-p", prop, "-r"])
            continue
        code, out = change(["xfconf-query", "-c", "xfce4-keyboard-shortcuts", "-p", prop, "-n", "-t", "string",
                            "-s", command])
        if code != 0:
            raise RuntimeError("xfconf-query: " + out)
    return "Xfce"


def keys_kde(remove):
    tool = "kwriteconfig6" if have("kwriteconfig6") else ("kwriteconfig5" if have("kwriteconfig5") else None)
    if tool is None:
        return None
    for desktop_file, keys in (("goodbye-wave.desktop", "Ctrl+Alt+Q"), ("goodbye-wave-test.desktop", "Ctrl+Alt+Shift+Q")):
        cmd = [tool, "--file", "kglobalshortcutsrc", "--group", "services", "--group", desktop_file, "--key", "_launch"]
        code, out = change(cmd + (["--delete"] if remove else [keys]))
        if code != 0:
            raise RuntimeError(tool + ": " + out)
    # kglobalaccel reads the file when it starts
    if have("systemctl") and read(["systemctl", "--user", "cat", "plasma-kglobalaccel.service"])[0] == 0:
        change(["systemctl", "--user", "restart", "plasma-kglobalaccel.service"])
    elif not remove:
        NOTES.append("KDE: if Ctrl+Alt+Q does nothing yet, sign out and back in once.")
    return "KDE Plasma"


def edit_block(path, lines, remove, fallback_sources=()):
    """Add (or remove) our marked block of lines in a window manager's config file."""
    text = ""
    if os.path.exists(path):
        with open(path) as f:
            text = f.read()
    elif remove:
        return False
    else:
        for src in fallback_sources:
            if os.path.exists(src):
                with open(src) as f:
                    text = f.read()       # start from the system config so nothing else changes
                break
        else:
            return False
    original = text
    text = re.sub(r"\n?" + re.escape(BEGIN) + r".*?" + re.escape(END) + r"\n?", "\n", text, flags=re.S)
    if not remove:
        text = text.rstrip("\n") + "\n\n" + BEGIN + "\n" + "\n".join(lines) + "\n" + END + "\n"
    if text == original:
        return not remove        # already set up, or nothing of ours to remove
    write_file(path, text)
    return True


def keys_i3(remove):
    paths = [os.path.join(CONFIG, "i3", "config"), os.path.join(HOME, ".i3", "config")]
    path = next((p for p in paths if os.path.exists(p)), paths[0])
    lines = ["bindsym Ctrl+Mod1+q exec --no-startup-id " + CMD_REAL,
             "bindsym Ctrl+Mod1+Shift+q exec --no-startup-id " + CMD_TEST]
    if not edit_block(path, lines, remove, ("/etc/xdg/i3/config", "/etc/i3/config")):
        return None
    if have("i3-msg"):
        change(["i3-msg", "reload"])
    return "i3"


def keys_sway(remove):
    path = os.path.join(CONFIG, "sway", "config")
    lines = ["bindsym Ctrl+Mod1+q exec " + CMD_REAL, "bindsym Ctrl+Mod1+Shift+q exec " + CMD_TEST]
    if not edit_block(path, lines, remove, ("/etc/sway/config", "/etc/xdg/sway/config")):
        return None
    if have("swaymsg") and os.environ.get("SWAYSOCK"):
        change(["swaymsg", "reload"])
    return "sway"


def keys_hyprland(remove):
    path = os.path.join(CONFIG, "hypr", "hyprland.conf")
    lines = ["bind = CTRL ALT, Q, exec, " + CMD_REAL, "bind = CTRL ALT SHIFT, Q, exec, " + CMD_TEST]
    if not edit_block(path, lines, remove):
        return None
    return "Hyprland"          # Hyprland reloads its config by itself


METHODS = (
    (("gnome", "unity", "ubuntu", "budgie", "pantheon", "pop", "zorin"), keys_gnome),
    (("cinnamon",), keys_cinnamon),
    (("mate",), keys_mate),
    (("xfce",), keys_xfce),
    (("kde", "plasma"), keys_kde),
    (("i3",), keys_i3),
    (("sway",), keys_sway),
    (("hyprland",), keys_hyprland),
)


def desktop_entries(remove):
    for name, title, command in (("goodbye-wave.desktop", "Goodbye Wave", CMD_REAL),
                                 ("goodbye-wave-test.desktop", "Goodbye Wave (test)", CMD_TEST)):
        path = os.path.join(APPS_DIR, name)
        if remove:
            if os.path.exists(path) and not DRY:
                os.remove(path)
            continue
        write_file(path, "[Desktop Entry]\nType=Application\nName=%s\nComment=Wave goodbye, fade to black, power off\n"
                         "Exec=%s\nIcon=system-shutdown\nTerminal=false\nNoDisplay=true\nCategories=Utility;\n"
                         % (title, command))


def shortcuts(remove):
    names = desktops()
    done, failed = [], []
    for keys, method in METHODS:
        # when removing, clean every place we might have written to; when installing, only this desktop
        if not remove and not any_in(names, keys):
            continue
        try:
            result = method(remove)
            if result:
                done.append(result)
        except Exception as e:
            failed.append("%s (%s)" % (method.__name__[5:], e))
    return done, failed


# ---------------------------------------------------------------- install / remove

def install(run_test):
    names = desktops()
    say("Installing Goodbye Wave for %s" % os.environ.get("USER", "you"))
    say("  desktop: %s, session: %s" % (", ".join(sorted(names)) or "not detected",
                                         os.environ.get("XDG_SESSION_TYPE") or "unknown"))

    wayland = os.environ.get("XDG_SESSION_TYPE") == "wayland" or bool(os.environ.get("WAYLAND_DISPLAY"))
    want_grim = wayland and any_in(names, WLROOTS) and not have("grim")
    python = find_gtk_python()
    if python is None or want_grim:
        if not install_packages(want_grim) and python is None:
            raise RuntimeError("GTK 3 for Python is missing and could not be installed automatically.")
        python = python or find_gtk_python()
        if python is None and not DRY:
            raise RuntimeError("GTK 3 for Python is still missing after installing the packages.")
    python = python or "/usr/bin/python3"
    say("  Python with GTK: " + python)

    # copy the files, pointing the app at the Python that has GTK (pyenv or conda can shadow it)
    if not DRY:
        os.makedirs(DEST, exist_ok=True)
        frames_dst = os.path.join(DEST, "frames")
        if os.path.realpath(SRC) != os.path.realpath(DEST):     # running the installed copy again needs no copy
            if os.path.isdir(frames_dst):
                shutil.rmtree(frames_dst)
            shutil.copytree(os.path.join(SRC, "frames"), frames_dst)
        for name in FILES:
            src = os.path.join(SRC, name)
            if os.path.exists(src) and os.path.realpath(src) != os.path.realpath(os.path.join(DEST, name)):
                shutil.copy2(src, os.path.join(DEST, name))
        with open(EXE) as f:
            body = f.read().split("\n", 1)[1]
        with open(EXE, "w") as f:
            f.write("#!" + python + "\n" + body)
        for name in FILES:
            if os.path.exists(os.path.join(DEST, name)):
                os.chmod(os.path.join(DEST, name), 0o755)
        os.makedirs(os.path.dirname(BIN_LINK), exist_ok=True)
        if os.path.islink(BIN_LINK) or os.path.exists(BIN_LINK):
            os.remove(BIN_LINK)
        os.symlink(EXE, BIN_LINK)
    say("  files copied to " + DEST)

    desktop_entries(False)
    done, failed = shortcuts(False)
    if done:
        say("  Ctrl+Alt+Q and Ctrl+Alt+Shift+Q set up for " + ", ".join(done))
    for f in failed:
        say("  could not set the keys up automatically for " + f)
    if not done:
        NOTES.append("Add two keyboard shortcuts in your desktop's keyboard settings:\n"
                     "      Ctrl+Alt+Q         %s\n      Ctrl+Alt+Shift+Q   %s" % (CMD_REAL, CMD_TEST))

    if not DRY:
        say("")
        subprocess.call([EXE, "--check"])
    if run_test and not DRY and (os.environ.get("DISPLAY") or os.environ.get("WAYLAND_DISPLAY")):
        say("\n  Playing the test version now (nothing closes, no shutdown)...")
        code = subprocess.call([EXE, "--test"])
        say("  Test finished." if code == 0 else "  The test did not run cleanly, see ~/.local/state/goodbye-wave/wave.log")

    say("")
    say("Goodbye Wave is installed.")
    say("  Ctrl+Alt+Q          wave goodbye, fade to black, power off")
    say("  Ctrl+Alt+Shift+Q    test: the same show, nothing shuts down")
    say("  Esc or a click      cancels, any time before the power-off")
    say("  To remove it:       sh %s" % os.path.join(DEST, "uninstall.sh"))
    for note in NOTES:
        say("\n  Note: " + note)


def uninstall():
    say("Removing Goodbye Wave")
    done, failed = shortcuts(True)
    if done:
        say("  keyboard shortcuts removed")
    for f in failed:
        say("  could not remove the shortcuts from " + f)
    desktop_entries(True)
    if not DRY:
        if os.path.islink(BIN_LINK):
            os.remove(BIN_LINK)
        if os.path.isdir(DEST):
            shutil.rmtree(DEST)
    say("Goodbye Wave removed. Ctrl+Alt+Q no longer shuts down the computer.")


def main():
    global DRY
    p = argparse.ArgumentParser(description="Install or remove Goodbye Wave for the current user.")
    p.add_argument("--uninstall", action="store_true", help="remove Goodbye Wave")
    p.add_argument("--dry-run", action="store_true", help="show what would change, change nothing")
    p.add_argument("--no-test", action="store_true", help="do not play the test after installing")
    args = p.parse_args()
    DRY = args.dry_run
    if os.geteuid() == 0 and not DRY:
        say("Please run this as your normal user, not as root: the shortcuts belong to your desktop session.")
        return 1
    try:
        if args.uninstall:
            uninstall()
        else:
            install(not args.no_test)
    except Exception as e:
        say("\nINSTALL FAILED: %s" % e)
        for note in NOTES:
            say("  Note: " + note)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
