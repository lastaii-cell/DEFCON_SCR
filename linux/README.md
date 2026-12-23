# DEFCON Globe — Linux

A port of the [DEFCON Globe screensaver](../README.md) to Linux. The simulation and every
line of drawing logic are the same files the Windows build uses — `Scene` draws against
`IDrawTarget`, so a platform only has to supply a back end. This one is Skia, with SDL for
the window.

> **Status: works, lightly tested.** The window has been run on a real Linux desktop through
> X11, and each release has its drawing checked on Ubuntu with `--frames`. Full screen under a
> tiling compositor, and running as a native Wayland client, have had little or no testing.

## Running it

Download `defcon-saver-linux-x64.tar.gz` from the
[releases page](https://github.com/lastaii-cell/DEFCON_SCR/releases), then:

```bash
tar xzf defcon-saver-linux-x64.tar.gz
cd defcon-saver
chmod +x defcon-saver
./defcon-saver --window          # in a window first
./defcon-saver --fullscreen      # the real thing
```

Any key, a mouse click or a nudge of the mouse ends it.

## Settings

There is no registry and no settings dialog here, so the saver reads
`~/.config/defcon-saver/config` and writes it with every key the first time it runs. Edit and
restart:

```
scanlines  = on      # the CRT raster
bloom      = 2       # 0 off, 1 soft, 2 full
speed      = 1       # simulation rate, 0.25 to 3
```

Earlier builds ignored any line that still had its `# comment` on the end, which was all of
them, so nothing you changed took effect. That is fixed. A file you edited then will start
doing what it says; delete it to get the defaults back.

Scanlines are **on** by default here although the Windows default is off, because they are a
large part of how the thing is meant to look. Turn them off in the file if you disagree.

The build is self-contained: no .NET runtime, no SDL and no Skia packages needed, since all
three are inside the tarball. Fontconfig and freetype are the only system libraries it leans
on, and both are already there on any desktop Arch install.

### If the window never appears

```bash
./defcon-saver --frames out
```

That renders ten stills across a whole scenario to `out/` and exits, touching neither SDL nor
the compositor. If those PNGs look right then the port itself is fine and the problem is
windowing alone, which is a much smaller thing to chase. Send them back either way.

## Making it an actual screensaver

Omarchy runs Hyprland, and Wayland has no screensaver protocol — there is nothing equivalent
to an XScreenSaver hack or a Windows `.scr`. What Hyprland does have is `hypridle`, which can
run any command on idle, so the effect is the same. In `~/.config/hypr/hypridle.conf`:

```
listener {
    timeout = 300
    on-timeout = /opt/defcon-saver/defcon-saver --fullscreen
    on-resume = pkill -f defcon-saver
}
```

It cannot be the `hyprlock` background: hyprlock takes images, not arbitrary renderers.

If `--fullscreen` leaves a tiled or floating window rather than filling the screen, the saver
asks SDL for fullscreen after the window exists, which is the path that works on Wayland - but
a tiling compositor can still have opinions. A window rule settles it:

```
windowrulev2 = fullscreen, title:^(DEFCON)$
```

## X11 or Wayland

The saver prints which video driver SDL picked. It will say `x11` out of the box even on a
Wayland session, because the SDL bundled in the tarball — Silk.NET ships 2.30.1 — is built
without Wayland support. Checked rather than assumed: that library contains `libX11.so` and
`XOpenDisplay` but not one of `wl_compositor`, `xdg_wm_base` or `libwayland-client.so`. So
`SDL_VIDEODRIVER=wayland` will not help; it cannot.

XWayland is fine and everything works through it. It does cost an extra copy, and it leaves
window sizing to the X server rather than the compositor, which a tiling WM may have opinions
about. For native Wayland, use the system SDL, which on Arch is built with it:

```bash
sudo pacman -S sdl2
rm libSDL2-2.0.so          # in the extracted folder, next to the binary
./defcon-saver --fullscreen
```

With the bundled copy gone, the loader falls through to the system one. The driver line should
then say `wayland`. Put the file back if anything breaks — nothing else depends on which it is.

## Building from source

Needs the .NET 8 SDK or newer (`pacman -S dotnet-sdk`):

```bash
cd linux
dotnet publish -c Release -r linux-x64 --self-contained true -o publish
```

## Differences from the Windows build

| | Windows | Linux |
|---|---|---|
| Drawing | Direct2D, GDI+ fallback | Skia |
| Window | WinForms | SDL |
| Settings | registry, `/c` dialog | `~/.config/defcon-saver/config` |
| Blur | fake, by downscale and upscale | a real gaussian, which Skia has |

All of the drawing is done on the processor here. A 1920 x 1080 frame takes about 29 ms on an
i9-13900K, so expect around 30 frames a second, and fewer on a larger screen. `--frames` prints
the time per frame on your own machine. `bloom = 0` and `population = off` are the settings that
save the most.

The lettering is drawn by the saver itself, so the readout looks the same whatever fonts are
installed.
