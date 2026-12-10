# Goodbye Wave

One keyboard shortcut to end the day. A 3D cartoon hand rises from the bottom of the screen and waves goodbye. Your open windows lift off, gather into a deck above the hand and get brushed away one by one with each swing. Then the screen fades to black and the computer shuts down.

![Goodbye Wave on Windows](docs/preview.gif)

<sub>Preview of the Windows version, rendered from the same animation code that runs on the PC.</sub>

| Keys | What happens |
| --- | --- |
| **Ctrl + Alt + Q** | The full show, then every app closes and the computer powers off |
| **Ctrl + Alt + Shift + Q** | Test run: the same show, nothing closes, everything comes back |
| **Esc** | Cancels (on Windows until the windows start moving, on Linux any time before the power-off) |

## Windows

1. Download this repo (**Code > Download ZIP**) and unzip it.
2. Open the `windows` folder and double-click **Install.cmd**. If Windows asks whether to run it, click **Run**.

That's it. No admin rights needed. The installer plays the test version once so you can see it work, and from then on the shortcut is ready a few seconds after you sign in. To remove it, double-click **Uninstall.cmd**.

- Works on Windows 10 (version 2004 or newer) and Windows 11, any screen size and scaling.
- The shutdown does not install pending updates and is not held up by apps asking to save.
- Windows opened as administrator (like Task Manager) still close, they just skip the card effect.

## Linux

```sh
sh linux/install.sh
```

Run it as your normal user. It adds GTK for Python if it is missing (asking for your password once), copies everything to `~/.local/share/goodbye-wave`, sets up the shortcuts and plays the test. To remove it:

```sh
sh ~/.local/share/goodbye-wave/uninstall.sh
```

- Works on X11 and Wayland, on any distro with Python 3 and GTK 3. The installer knows apt, dnf, zypper, pacman, apk, xbps, eopkg and emerge.
- The shortcuts are set up for you on GNOME (Ubuntu, Fedora, Pop!_OS, Zorin), Budgie, elementary, Cinnamon (Linux Mint), MATE, Xfce, KDE Plasma, sway, Hyprland and i3. On anything else the installer prints the two commands to add in your keyboard settings.
- On Linux you get the hand, the dimming and the fade to black. Linux does not let one app grab and move other apps' windows (Wayland blocks it outright), so there is no card deck here.
- The power-off goes through systemd-logind, elogind or ConsoleKit, so no root is needed. If a package update is being installed at that moment, it waits for it to finish instead of cutting it off.
- `goodbye-wave --check` shows what your desktop supports.

## How it works

**The hand** is 61 frames rendered by a small signed-distance-field raymarcher written in Python and Numba (`tools/hand`), with soft skin shading and a subsurface glow, played back at 45 fps.

**On Windows** a background listener (PowerShell hosting C# that is compiled on your PC at install time, so the repo ships no binaries) registers the global hotkeys. When you press one, it:

1. freezes the screen with a capture and covers it with a full-screen WPF overlay drawn on the GPU,
2. takes a picture of every window (`PrintWindow`), quietly minimizes the real windows behind the overlay and photographs the empty desktop,
3. animates the pictures as cards: damped springs gather them into a deck, each flick lands exactly mid-swing in the direction the hand is moving, and the cards fly off with air drag, spin and gravity,
4. asks every app to close, fades to black and calls `InitiateShutdown` without the install-updates flag.

The test key does steps 1 to 3, then puts every window back where it was.

**On Linux** the overlay is Python, GTK 3 and Cairo. Desktops whose compositor draws the windows behind a see-through overlay (GNOME, KDE and the like) get the live desktop dimming behind the hand. Elsewhere it draws over a screenshot (`grim` on sway and Hyprland, the X server on X11 without a compositor).

## Repository layout

```
windows/        installer, listener and the C# overlay (Choreo.cs is the motion engine)
linux/          the app, its installer and the hand frames
tools/hand/     the 3D hand renderer that produced the frames
tools/preview/  the fake-desktop renderer behind the preview above
```

## License

MIT
