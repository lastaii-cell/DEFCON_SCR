# DEFCON Globe Screensaver

A Windows screensaver in the style of Introversion Software's *DEFCON* (2006), and of the
Mac-only DEFCON Globe screensaver that Ambrosia shipped alongside it. A vector globe turns
slowly against near-black space while six blocs fight a full nuclear exchange on it: fleets
put to sea, radar sweeps, bombers scramble, and at DEFCON 1 the missiles fly.

![DEFCON 1: Moscow, Luanda and Nairobi hit, with missiles crossing the pole](screenshots/defcon1-exchange.png)

Nothing here is Introversion's code or art — it is an original build that borrows the look.

## What it does

A complete war runs in about five and a half minutes, then resets with a fresh scenario:

| Phase | Roughly | What happens |
|---|---|---|
| DEFCON 5 | 42 s | Silos, radar and airbases fade in; fleets form up and put to sea |
| DEFCON 4 | 30 s | Radar goes live, fleets manoeuvre in formation. Surface ships keep below 66 degrees; only submarines work under the ice |
| DEFCON 3 | 30 s | Conventional war: aircraft launch from airbases and carrier decks, and everything may shoot |
| DEFCON 2 | 28 s | The same, with the clock running down to release |
| DEFCON 1 | 165 s | Nuclear release: ICBMs, SLBMs, interceptors, cities burn. Hidden orbital platforms unmask and open fire |
| Aftermath | 26 s | "END OF SIMULATION", final tally, then a new world |

Fleets at sea and air patrols up at DEFCON 3, before anything has been fired:

![DEFCON 3, fleets deployed and air patrols flying](screenshots/defcon3-buildup.png)

And five and a half minutes later, with the tally up and the map gone quiet:

![The aftermath screen, with the final casualty tally](screenshots/aftermath.png)

## What comes from the original

The rules follow the game's where a demo that plays itself can use them:

- Each bloc has six silos of ten missiles, seven radars and four airbases.
- **A silo defends or launches, never both.** On watch it shoots down aircraft and incoming
  warheads and is drawn as a tilted box launcher; when its turn comes it opens up as a triangle,
  gives its position away (LAUNCH DETECTED, with a yellow trefoil) and stops defending. Each
  bloc's silos switch over one after another rather than all together.
- A silo takes three hits to destroy and an airbase two, and each hit costs it half of what it
  has left.
- Submarines stay down, drawn faint, until they surface to fire.
- A red trefoil under a city means a warhead is on its way to it, and a strike is announced over
  the place it happened, with that city's dead.
- The Middle East belongs to Asia, Ukraine and Belarus to Europe, and the Soviet cities have
  their period names.

So does the look: a deep blue sea that brightens toward every coast, near-black land, one pale
blue for all coastlines with country borders in a dimmer one, ships and bases as side-on silhouettes, cities as diamonds, dashed
missile tracks, and solid white fireballs.

## Orbital platforms

Not in the original game. At DEFCON 1 each bloc unmasks one or two weapons platforms, already
in orbit and until then hidden. Each rides its own great circle, and the stretch of orbit ahead
of it is drawn so you can see where it is heading. A platform picks a city in the cone beneath
it and fires: the beam shows for a little over half a second and does half the damage of a
warhead, spread over the same ground.

Strikes come in pairs. Having hit a city, a platform re-engages the same one a second or two
later while it is still overhead, and the log calls that a RESTRIKE; if the city has gone over
the horizon in the meantime the follow-up is dropped and the platform picks a fresh target. So
it fires about twice as often as it used to for half the effect each time, and carries ten to
sixteen rounds to pay for it.

![Orbital platforms in their tracks, with an orbital strike in the log](screenshots/orbital-platforms.png)

The coloured arcs are the stretch of orbit each platform is about to fly through. A beam is
mid-strike at the bottom of the globe, on Kinshasa, and the log carries the strikes and their
follow-up restrikes as they land.

A platform is not defenceless. It carries five interceptors and will put one in the way of an
anti-satellite shot climbing toward it, one at a time and never two at the same round. They
work about half the time: at a certainty five of them made a platform almost unkillable and
took the silos out of the picture entirely, so a miss leaves the shot climbing and costs the
platform another round.

Silos on watch shoot back, with a direct-ascent anti-satellite shot at any platform high enough
above the silo's horizon to be engaged. They need eighteen seconds to track the platforms after
they unmask; without that every silo opened up at once and the platforms were gone before they
had done much. The shots climb out of the atmosphere under their own guidance and chase the
platform to wherever it has moved. Over eight scenarios (`/m` with `DEFCON_SEED` 1 to 8) that
came to 70 platforms, 769 laser strikes, 186 anti-satellite shots and 44 platforms knocked down.

Each cycle randomises the alliances (two blocs / three pacts / asymmetric / free-for-all),
unit placement and camera. The camera spins at its own steady rate, randomised each cycle and
in either direction, while its latitude drifts on a slow sine. It does not chase the fighting —
see Known rough edges for why not.

## Requirements

- Windows 10 or 11, x64
- [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) to run
- .NET SDK 8 or newer to build
- A Direct2D-capable display driver for the fast path; without one it falls back to software

Build with `-SelfContained` to bundle the runtime and drop the dependency (59 MB instead of 2.4 MB).

## Download

Ready-built copies are on the [releases page](https://github.com/lastaii-cell/DEFCON_SCR/releases):

- **Windows**: `DefconSaver.scr`. Needs the .NET 8 Desktop Runtime. Right-click it and choose
  *Install*, or double-click to see it run. It is not code-signed, so Windows may ask you to
  confirm the first time.
- **Linux**: `defcon-saver-linux-x64.tar.gz`. .NET is included, and any desktop Linux already has the
  two libraries it uses. See [linux/README.md](linux/README.md).

## Build

```powershell
.\build.ps1
```

Produces `dist\DefconSaver.scr`, a single 2.4 MB file. Everything is inside it: the
coastline data is an embedded resource and the Direct2D assemblies are bundled, so copying
that one file to another x64 machine with the .NET 8 Desktop Runtime is the whole install.

For a machine without the runtime:

```powershell
.\build.ps1 -SelfContained
```

## Install

```powershell
.\install.ps1
```

Per-user, no administrator rights: it points `HKCU\Control Panel\Desktop\SCRNSAVE.EXE` at the
`.scr` and turns the screensaver on with a five-minute idle delay. Undo with
`.\install.ps1 -Revert`.

Windows' *Screen saver* dropdown only lists `.scr` files in `%SystemRoot%\System32`, which is
why the script sets the value directly. If you would rather have it in the dropdown, copy
`dist\DefconSaver.scr` into `System32` from an elevated prompt.

## Running it by hand

| Command | What it does |
|---|---|
| `DefconSaver.scr /s` | Full screen on every monitor; any key or a mouse nudge exits |
| `DefconSaver.scr /c` | Settings dialog |
| `DefconSaver.scr /w [w h]` | Runs in an ordinary window — handy for a look without locking the screen |
| `DefconSaver.scr /p <hwnd>` | Preview pane (Windows calls this one) |
| `DefconSaver.scr /g <dir> [w h] [camLat] [camLon]` | Dumps ten PNG stills across one scenario, with per-stage frame timings |
| `DefconSaver.scr /x <file> [camLat] [camLon] [px py]` | Writes land-fill geometry diagnostics: which rings sweep the limb, and which ones cover a probe pixel |
| `DefconSaver.scr /b <file> [w h frames]` | Steady-state frame timing with a per-stage breakdown, off-screen, for whichever backend is in use |
| `DefconSaver.scr /e <file>` | One explosion at twelve moments, side by side |
| `DefconSaver.scr /m <file> [seconds]` | Ship movement statistics, for checking that units travel rather than fidget in place, and the pace of the exchange every fifteen seconds. Takes `DEFCON_SEED` |
| `DefconSaver.scr /d <file>` | Reports which drawing backend this machine gets, and why |
| `DefconSaver.scr /r <file>` | Every city's bloc, and a coarse map of which bloc owns what land |

Note that PowerShell's `Start-Process` on a `.scr` goes through the shell and ignores your
arguments. Invoke it with the call operator (`& .\dist\DefconSaver.scr /w`) or from `cmd`.

## Settings

Stored under `HKCU\Software\DefconSaver`.

- **Simulation speed** — 0.25x to 3x
- **Globe size** — 60 % to 125 % of the default radius
- **Glow** — Off / Soft (one blur pass) / Full bloom (two). Drop this first if frames are tight
- **Glow spread** — how far the bloom reaches, 0.9x to 3.0x. Strokes in the glow layer sit
  below a pixel at quarter scale, so this is the floor that keeps them visible
- **Frame cap** — 20 to 120 fps; the loop also sheds a glow pass by itself if it cannot keep up
- **HUD**, **city labels**, **lat/lon grid**, **country borders**, **CRT scanlines**
- **A different longitude on each monitor** — on by default, so a multi-monitor setup reads as
  a bank of consoles rather than a mirror
- **Draw with the GPU** — on by default; turn it off to force software rendering
- **Population haze** — a mist over inhabited ground that thins as the people under it die
- **Colour coastlines by bloc** — off by default, which draws them all in the original's pale
  blue. Turn it on to have each coast in its owner's colour, as earlier versions did

![The settings dialog](screenshots/settings.png)

The readout, green throughout, with the scanlines on:

![The DEFCON readout in the top-left corner](screenshots/hud-readout.png)

The lettering is the saver's own (`Lettering.cs`), so it does not depend on an installed font.
Only the lit readiness cell is at full brightness; everything else in the interface sits one
step down, so the eye goes to the DEFCON level first.

The haze from Europe to India at DEFCON 3, while the population is still intact. It burns off
city by city as the warheads land:

![Population haze over Europe, the Middle East and India](screenshots/population-haze.png)

## Performance

Two backends draw the same scene. Direct2D is the default and puts it on the GPU; GDI+ is the
software fallback, used when Direct2D will not start or when you turn the GPU off in settings.
`DEFCON_BACKEND` forces either one.

Measured with `/b` on a 24-core i9-13900K with an RTX 5090: the same busy DEFCON 1 scene, drawn
off-screen with no frame cap and no display to wait for, 200 frames after 50 to warm up.

| Resolution | GDI+ | Direct2D |
|---|---|---|
| 1280 x 720 | 16.6 ms (p95 17.8), 60 fps | 11.6 ms (p95 13.4), 86 fps |
| 1920 x 1080 | 24.7 ms (p95 26.7), 41 fps | 15.5 ms (p95 16.8), 64 fps |

The Direct2D figures include copying each frame back into a bitmap, which a real window does not
do. On the software path the light along the coasts costs most, then the coastlines, the
population haze and the glow. If frames are tight, turn the glow down first, then the haze.

Multiple monitors are drawn in parallel on the software path, one task each, so a second screen
costs wall-clock time only if it is slower than the first rather than adding to it. Direct2D
render targets cannot be used that way — `CanDrawOffThread` is false for them — so with the GPU
backend the screens are drawn one after another on the UI thread.

## How it is put together

One file per concern, with the two backends interchangeable behind one interface:

| File | Role |
|---|---|
| `Geo.cs` | Orthographic sphere camera, coastline rings, the land/sea mask |
| `LandFill.cs` | Turns a coastline ring into its screen-space silhouette polygon |
| `Territories.cs` | The six blocs, as prioritised lat/lon boxes |
| `Cities.cs` | 143 cities with populations; they are the targets and the score |
| `Sim.cs` | Units, missiles, blasts, orbital platforms, the DEFCON clock, the AI |
| `Scene.cs` | Everything drawn, in terms neither backend owns |
| `IDrawTarget.cs` | The drawing operations `Scene` needs, and nothing else |
| `GdiTarget.cs` / `D2DTarget.cs` | The software and GPU implementations of it |
| `Lettering.cs` | The block capitals all on-screen text is drawn in |
| `Palette.cs` | Faction and interface colours |
| `SaverForm.cs` / `SaverHost.cs` | Windows, input handling, the frame loop |
| `ConfigForm.cs` | The `/c` dialog |
| `Settings.cs` | The registry-backed options |
| `Program.cs` | Entry point, argument parsing and the diagnostic modes |
| `Profile.cs` | Per-stage timings, on only for `/g` and `/b` |

Eight details worth knowing if you change things:

- **A carrier flies its own wing.** Six aircraft, launched from the deck rather than counted
  against the bloc's airbases, and recovered aboard when their endurance runs out so the deck
  keeps cycling. Naval fighters go after shipping as well as other aircraft, which land-based
  fighters do not, and naval air can be vectored onto an inbound warhead like a silo or a
  battleship. The limit is the deck: six aloft from that carrier, whatever else the bloc is
  flying.
- **Ships sail in groups, not alone.** Each bloc puts to sea with two or three surface fleets,
  a carrier and its escorts, and one or two submarine packs, two to five hulls in each.
  Submarines get their own packs rather than riding with a carrier, because they can work under
  the ice and a carrier cannot follow them there. One ship leads and picks where the group is
  going; the rest hold stations around it in the original's pattern, one at the centre and four
  about it. The bearings are compass bearings rather than measured from the leader's heading, so
  a fleet that turns does not have to wheel round. A ship within `StationSlack` of its station stops steering
  altogether and matches the leader's course — steering at a point a fraction of a degree away
  is precisely what used to make ships pirouette. Stations are 3.4 degrees out, because a degree
  is about eight pixels at the centre of the globe at 1080p and a ship icon is nearer
  twenty-five: any closer and the group draws as one smudge.
- **The whole readout is one colour**, green: the DEFCON ladder, the clock and casualty
  total, the per-bloc tallies, the event log, the aftermath FINAL TALLY panel and the big
  centre banner. The only colour in the
  interface is the dimmed swatch at the end of each tally row, which is there as a key to the
  blocs on the globe. Everything used to be tinted by faction, and six colours of text in one
  corner read as decoration rather than as an instrument. The banner is drawn twice, once crisp
  and once into the glow layer. The second one is laid out at full size and scaled down as a
  whole, because rounding it afresh at a quarter of the size put its glow beside it.
- **The glow**, on both backends, is the scene re-drawn into a quarter-size *transparent*
  buffer at half alpha and blended back up. Over a near-black background that reads as additive
  bloom, and it avoids GDI+'s slow colour-matrix path. It is done twice a frame: once under the
  land, for the light along the shores, and once over it, for everything else. There used to be
  one pass, under the land, and the land then covered most of the bloom of anything that
  exploded on it. Because that layer is a quarter scale, a stroke thinner than four pixels lands
  under one pixel in it and disappears — `Scene.Stroke` is the floor that stops that, and the
  glow spread setting scales it.
- **An explosion is mostly timing.** It reaches full size in about an eighth of a second,
  overshoots by nearly a third and settles, under a flash five times its width that is gone in 0.4 s and
  a shock ring that runs out fast and thins as it goes. It burns solid white for a second and
  then fades over six more to a soft ghost, so a busy front has old ones and new ones on it
  together. `/e` prints the sequence:

  ![One explosion at twelve moments, from 0.02 to 6.8 seconds](screenshots/detonation.png)

  A lens flare goes on in the glow layer only, where the blur is what softens it. There is a long
  streak across and a short faint vertical, and no diagonals: four even arms read as a drawn star
  rather than as an optical artefact. `DEFCON_FLARE=0` turns it off for comparison.
- **The light along the coasts** is thirteen wide, very faint strokes of the coastline laid under
  the land, so only the seaward half shows. Narrow seas are within reach of both their shores and
  fill in, which is why the Mediterranean is the brightest water on the map. `Halo` strokes each
  set as one shape, because drawn line by line the overlaps show. GDI+ and Skia, which draw on
  the processor, do them in pairs at half the cost.
- **That upscale is the one loop written out by hand.** `Graphics.DrawImage` will do it in a
  line, but its bilinear stretch costs about 7 ns per destination pixel on a single thread,
  which at 1440p was half the frame. `GdiTarget.CompositeGlow` does the same filtering across
  all cores and skips fully transparent pixels, which took it from 14.7 ms to 0.95 ms. Dropping
  to nearest-neighbour instead is cheaper still and looks visibly blocky, so it is not used.
- **Landmasses crossing the horizon** are filled by projecting hidden vertices out onto the limb
  circle, which closes the silhouette without any clipping maths. Orthographic projection is
  two-to-one, though, so this needs two guards, and both of them were bugs first:
  a vertex has to still be near the limb to be kept (one far behind the globe has a meaningless
  azimuth, and keeping it let a coastline wind several times around the edge), and consecutive
  limb vertices are joined by an arc along the edge rather than a chord across the disc.

## Map data

Coastlines come from [Natural Earth](https://www.naturalearthdata.com/) 1:50m land polygons,
public domain. `Assets\land.bin` is a 50 KB binary of 633 rings / 12,209 points, produced by
Douglas-Peucker simplification and 16-bit quantisation of `ne_50m_land.geojson`.

Country borders are Natural Earth's too, from `ne_50m_admin_0_boundary_lines_land.geojson`:
`Assets\borders.bin`, 17 KB, 390 lines / 4,161 points. They are today's borders, not those of the
period the city names suggest, and disputed ones are drawn like any other, where Natural Earth
puts them. The converter cuts each line off at the simplified coast, so that none stops short of
it or runs out to sea, and adds points along the long straight ones so that they follow the
curve of the globe. Nothing in the war uses them.

Both files are committed, so building needs nothing else. To regenerate them — a different
simplification tolerance, say — fetch the GeoJSON (each script's header says where) and run, in
this order, since the borders are fitted to the coastlines:

```powershell
python tools\make_land_bin.py ne_50m_land.geojson Assets\land.bin
python tools\make_borders_bin.py ne_50m_admin_0_boundary_lines_land.geojson Assets\land.bin Assets\borders.bin
```

## Known rough edges

- Nuclear missile arcs are clipped at the surface horizon rather than drawn above it, so a
  warhead vanishes as it crosses the limb. Deliberate: it keeps the edge of the globe clean.
  Anything that genuinely flies high — platforms, their beams, anti-satellite shots and the
  kills — is culled against the horizon for its own altitude instead.
- A landmass that is almost entirely behind the globe contributes a thin sliver of fill along
  the limb rather than its true silhouette. At that angle the difference is a pixel or two.
- Inland seas that are holes in a land polygon (the Caspian, for one) are filled as land.
- Bloc boundaries are still boxes and do not follow the country borders drawn on the map. It
  shows only with coastlines coloured by bloc, where a colour can change part way along a country.
  The boxes are an ordered list and the first one containing a point wins, which lets a narrow
  claim sit ahead of a broad one; that is how Anatolia, southern Spain, the Caucasus, Greenland
  and the Primorsky coast are kept out of the blocs whose wide boxes would otherwise reach over
  them. Run `/r` to see the
  whole assignment as a map before changing any of it.
- The camera turns at a steady rate and does not follow the fighting. An earlier version aimed
  it at each launch and detonation, which at DEFCON 1 meant a new target several times a second
  and a view that jumped rather than turned.

If the saver ever exits the moment it starts, run it with `DEFCON_TRACE=1` set: it appends the
reason the loop ended to `%TEMP%\DefconSaver.log`. Nine times in ten that is a mouse being
nudged, which is the saver doing its job.

## Environment overrides

Useful when comparing backends or chasing a rendering difference; none are needed in normal use.

| Variable | Effect |
|---|---|
| `DEFCON_BACKEND` | `gdi` or `d2d`, overriding the setting |
| `DEFCON_SEED` | Fixes the scenario seed |
| `DEFCON_STAMPS` | Comma-separated times in seconds for `/g` to take its stills at, instead of the usual ten |
| `DEFCON_FREEZE_AT` | Winds the world to this many seconds and holds it there |
| `DEFCON_FPSLOG` | Writes frame timings to this file on exit |
| `DEFCON_UNCAP` | Ignores the frame cap |
| `DEFCON_TRACE` | Logs why the full-screen loop ended |
| `DEFCON_LAND` | Land fill colour as `r,g,b`, if you want it lighter or deeper |
| `DEFCON_GLOWSTROKE` | Overrides the glow spread setting, for testing |
| `DEFCON_UIFONT` | Point size for the `/c` dialog font, 6 to 48. Checks the layout at the sizes a high-DPI screen produces |
| `DEFCON_FLARE` | Scales the flare over a detonation, 0 to 4. Zero turns it off, which is the only way to see what it contributes |

A fixed seed plus a frozen clock is what makes the two backends render the very same world,
which is the only way to compare them pixel for pixel.

## Licence

GPL-3.0. See [LICENSE](LICENSE).

An unofficial homage. *DEFCON* is Introversion Software's game and trademark, and this project
is not affiliated with, endorsed by, or connected to Introversion in any way. None of their
code, art or data is used here; the globe, the units and the interface were all written from
scratch to evoke the look. The DEFCON Globe screensaver this imitates was Ambrosia's, Mac-only,
and is not the ancestor of any code in this repository.

Third-party components:

- [Vortice.Windows](https://github.com/amerkoleci/Vortice.Windows) (MIT) for the Direct2D bindings
- [Natural Earth](https://www.naturalearthdata.com/) 1:50m land polygons and boundary lines, public domain
