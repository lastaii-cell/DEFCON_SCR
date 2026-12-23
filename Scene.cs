namespace DefconSaver;

/// <summary>
/// Draws the world through an <see cref="IDrawTarget"/>. Everything about what the globe looks
/// like lives here; nothing about how the pixels get there.
/// </summary>
public sealed class Scene
{
    private readonly Settings _cfg;
    private readonly float _lonOffset;
    private readonly bool _minimal;      // preview pane: no glow, no HUD

    private IDrawTarget _target;
    private float _cx, _cy, _radius, _ui;
    private Rectangle _globeBox;

    private bool _inGlow;
    private float _glowScale = 1f;
    private const float GlowAlpha = 0.50f;

    /// <summary>Set by the environment only for testing; otherwise the setting decides.</summary>
    private static readonly float? GlowStrokeOverride =
        float.TryParse(Environment.GetEnvironmentVariable("DEFCON_GLOWSTROKE"), out float gs)
            ? Math.Clamp(gs, 0.5f, 6f) : null;

    /// <summary>Minimum stroke width inside the glow layer, in that layer's own pixels.</summary>
    private float GlowStrokeFloor => GlowStrokeOverride ?? _cfg.GlowStroke;

    /// <summary>
    /// Scales the flare over a detonation, 1 being the built-in strength. Zero turns it off,
    /// which is the only way to see what it is actually contributing: comparing one flare
    /// against another says nothing about whether either is visible.
    /// </summary>
    private static readonly float FlareScale =
        float.TryParse(Environment.GetEnvironmentVariable("DEFCON_FLARE"), out float fl)
            ? Math.Clamp(fl, 0f, 4f) : 1f;

    private int _lastDefcon = 5;
    private bool _lastAftermath;
    private string _alert;
    private Color _alertColour = Color.White;
    private float _alertT;

    private readonly PointF[][] _runCache = new PointF[8192][];
    private readonly PointF[] _glyph = new PointF[32];
    private PointF[] _poly = new PointF[8192];
    private int _polyN;
    private PointF[] _fill = new PointF[16384];

    // Projected coastlines, one set per layer size: [0] full, [1] glow. Both are in use at once.
    private readonly PointF[][][] _ringProj = new PointF[2][][];
    private readonly bool[][][] _ringVis = new bool[2][][];
    private int Layer => _inGlow ? 1 : 0;

    // Place names ease in and out as the globe turns, rather than blinking when two collide.
    private City[] _labelCities;
    private int[] _labelOrder;
    private float[] _labelFade;
    private readonly List<RectangleF> _labelBoxes = new();
    private readonly List<RectangleF> _calloutBoxes = new();
    private readonly Dictionary<Callout, int> _calloutLine = new();
    private float _dt;

    public Scene(Settings cfg, float lonOffset, bool minimal)
    {
        _cfg = cfg;
        _lonOffset = lonOffset;
        _minimal = minimal;
    }

    private bool Glowing => !_minimal && _cfg.Bloom > 0;

    private Color Col(Color c) => _inGlow ? Palette.Fade(c, GlowAlpha) : c;

    // ---- frame -------------------------------------------------------------

    public void Draw(IDrawTarget target, World w, float dt)
    {
        _target = target;
        _ui = target.Ui;
        _cx = target.Width * 0.5f;
        _cy = target.Height * 0.5f;
        _radius = Math.Min(target.Width, target.Height) * 0.43f * _cfg.GlobeScale;

        // The whole surface, not just the globe: the banner glows and the scanlines have to
        // cross the readout in the corner, both of which sit outside any box around the globe.
        _globeBox = new Rectangle(0, 0, target.Width, target.Height);

        if (w.Defcon != _lastDefcon || w.Aftermath != _lastAftermath)
        {
            _lastDefcon = w.Defcon;
            _lastAftermath = w.Aftermath;
            _alert = w.Aftermath ? "END OF SIMULATION" : $"DEFCON {w.Defcon}";
            _alertColour = Palette.Status;
            _alertT = 1f;
        }
        if (_alertT > 0f) _alertT = Math.Max(0f, _alertT - dt * 0.28f);

        float lon = w.CamLon + _lonOffset;

        _dt = dt;
        target.BeginFrame();
        target.Backdrop(_cx, _cy, _radius);

        bool glowing = Glowing && target.WantsGlowLayer;
        var cam = new Cam();
        cam.Set(_cx, _cy, _radius, lon, w.CamLat);
        var camGlow = new Cam();
        float gs = target.GlowScale;
        camGlow.Set(_cx * gs, _cy * gs, _radius * gs, lon, w.CamLat);

        // The glow goes down in two passes with the land between them. The light in the water
        // belongs under the land. Everything else that shines has to go over it: a single pass
        // beneath meant the land, which is nearly opaque, swallowed the bloom off anything
        // standing on it, detonations most of all.
        double t0 = Profile.Now;
        if (glowing) EnterGlow();
        ref Cam wash = ref (glowing ? ref camGlow : ref cam);
        ProjectRings(ref wash, Color.Empty);
        target.ClipDisc(wash.Cx, wash.Cy, wash.R);
        DrawShoreLight(ref wash);
        target.Unclip();
        if (glowing) LeaveGlow();
        t0 = Profile.Mark("shore", t0);

        ProjectRings(ref cam, Color.FromArgb(224, Palette.Land));
        t0 = Profile.Mark("land", t0);

        if (glowing)
        {
            EnterGlow();
            DrawWorld(ref camGlow, _glowScale, w);
            if (_cfg.ShowHud && !_minimal) DrawBannerGlow();
            LeaveGlow();
            Profile.Mark("glow", t0);
        }

        DrawWorld(ref cam, 1f, w);
        if (_cfg.ShowHud && !_minimal) DrawCallouts(ref cam, w);

        if (_cfg.ShowHud && !_minimal)
        {
            double th = Profile.Now;
            DrawHud(w);
            Profile.Mark("hud", th);
        }

        if (_cfg.Scanlines && !_minimal) target.Scanlines(_globeBox);

        target.EndFrame();
    }

    private void EnterGlow()
    {
        _glowScale = _target.GlowScale;
        _inGlow = true;
        _target.BeginGlowLayer();
    }

    private void LeaveGlow()
    {
        _target.EndGlowLayer(_globeBox);
        _inGlow = false;
        _glowScale = 1f;
    }

    private void DrawWorld(ref Cam cam, float px, World w)
    {
        string tag = _inGlow ? ".g" : "";
        double t = Profile.Now;

        DrawPopulation(ref cam, w);
        t = Profile.Mark("mist" + tag, t);

        // The graticule goes on after the land is filled, so it reads across continents as
        // well as ocean, and before the coastlines so those stay the brightest thing.
        if (_cfg.ShowGrid && !_inGlow) DrawGraticule(ref cam, px);
        t = Profile.Mark("grid" + tag, t);

        if (_cfg.ShowBorders && !_inGlow) DrawBorders(ref cam);
        t = Profile.Mark("borders" + tag, t);

        DrawCoastlines(ref cam, px);
        t = Profile.Mark("coast" + tag, t);

        DrawLimb(ref cam, px);
        if (!_inGlow) DrawRadarCoverage(ref cam, px, w);
        t = Profile.Mark("radar" + tag, t);

        DrawCities(ref cam, px, w);
        t = Profile.Mark("cities" + tag, t);

        DrawOrbitTracks(ref cam, w);

        DrawUnits(ref cam, px, w);
        t = Profile.Mark("units" + tag, t);

        DrawTracers(ref cam, px, w);
        DrawLasers(ref cam, w);
        DrawMissiles(ref cam, px, w);
        t = Profile.Mark("missiles" + tag, t);

        DrawBlasts(ref cam, px, w);
        Profile.Mark("blasts" + tag, t);
    }

    /// <summary>
    /// Stroke width for the layer being drawn. The glow layer is a quarter of the size, so a
    /// hairline there would come out under a pixel wide: GDI+ rounds that up to a solid line
    /// but Direct2D honours it and anti-aliases it away to nearly nothing, which is why the
    /// bloom looked so much weaker on the GPU. Holding a real floor keeps both honest, and a
    /// fatter source is what the blur wants anyway.
    /// </summary>
    private float Stroke(float width)
    {
        float px = _inGlow ? _glowScale : 1f;
        return Math.Max(_inGlow ? GlowStrokeFloor : 0.9f, width * px);
    }

    // ---- globe -------------------------------------------------------------

    private void DrawGraticule(ref Cam cam, float px)
    {
        float minorW = Stroke(1.0f);
        float majorW = Stroke(1.2f);
        Color minor = Col(Palette.Grid), major = Col(Palette.GridMajor);

        for (int lat = -75; lat <= 75; lat += 15)
        {
            bool isMajor = lat == 0;
            PolyReset();
            for (int d = 0; d <= 360; d += 5)
            {
                if (cam.ProjectLL(lat, d - 180f, out float sx, out float sy) > 0f) PolyAdd(sx, sy);
                else PolyFlush(isMajor ? major : minor, isMajor ? majorW : minorW);
            }
            PolyFlush(isMajor ? major : minor, isMajor ? majorW : minorW);
        }

        for (int lon = -180; lon < 180; lon += 15)
        {
            bool isMajor = lon is 0 or -180;
            PolyReset();
            // Run right up to the poles: stopping short leaves an undrawn cap that reads as
            // a dark hole once the camera tilts far enough to show it.
            for (int lat = -90; lat <= 90; lat += 5)
            {
                if (cam.ProjectLL(lat, lon, out float sx, out float sy) > 0f) PolyAdd(sx, sy);
                else PolyFlush(isMajor ? major : minor, isMajor ? majorW : minorW);
            }
            PolyFlush(isMajor ? major : minor, isMajor ? majorW : minorW);
        }
    }

    /// <summary>
    /// Projects every visible ring for the current layer, and fills its silhouette unless the
    /// colour is empty. The projection is kept for whatever strokes the coast afterwards.
    /// </summary>
    private void ProjectRings(ref Cam cam, Color fill)
    {
        cam.Axis(out float axc, out float ayc, out float azc);
        float minSpan = 1.6f / Math.Max(1f, cam.R);

        Ring[] rings = Geo.Rings;
        PointF[][] projs = _ringProj[Layer] ??= new PointF[rings.Length][];
        bool[][] viss = _ringVis[Layer] ??= new bool[rings.Length][];

        for (int ri = 0; ri < rings.Length; ri++)
        {
            Ring r = rings[ri];
            if (r.Span < minSpan) continue;
            if (r.Ax * axc + r.Ay * ayc + r.Az * azc <= r.MinDot) continue;

            PointF[] proj = projs[ri] ??= new PointF[r.Count];
            bool[] vis = viss[ri] ??= new bool[r.Count];
            int n = LandFill.Build(r, ref cam, ref _fill, proj, vis, out int visible);

            // A ring with nothing showing has no silhouette; its fill would be pure invention.
            if (fill.IsEmpty || visible == 0 || n < 3) continue;
            _target.Polygon(_fill, n, fill);
        }
    }

    // How far the light carries off a coast and off a small island, in pixels at 1080p.
    private const float ShoreReach = 64f, IsletReach = 22f;
    private const int ShorePasses = 13, IsletPasses = 6;
    private readonly List<int> _haloRuns = new();

    /// <summary>
    /// The light along the shore, as wide strokes laid under the land so that only the seaward
    /// half shows in full. Narrow seas are inside the reach of both their coasts and fill in,
    /// which is why the Mediterranean is the brightest water on the original's map.
    /// </summary>
    private void DrawShoreLight(ref Cam cam)
    {
        ShoreGroup(ref cam, islets: false, ShoreReach, ShorePasses);
        ShoreGroup(ref cam, islets: true, IsletReach, IsletPasses);
    }

    private void ShoreGroup(ref Cam cam, bool islets, float reach, int passes)
    {
        cam.Axis(out float axc, out float ayc, out float azc);
        float layer = _inGlow ? _glowScale : 1f;
        float full = cam.R / layer;                     // globe radius at full size, in pixels
        float keep = 9f * layer; keep *= keep;

        Ring[] rings = Geo.Rings;
        PointF[][] projs = _ringProj[Layer];
        bool[][] viss = _ringVis[Layer];
        PolyReset();
        _haloRuns.Clear();

        for (int ri = 0; ri < rings.Length; ri++)
        {
            Ring r = rings[ri];
            float across = r.Span * full;
            if (projs[ri] == null || across < 4f || across < 34f != islets) continue;
            if (r.Ax * axc + r.Ay * ayc + r.Az * azc <= r.MinDot) continue;

            PointF[] proj = projs[ri];
            bool[] vis = viss[ri];
            int start = _polyN;
            for (int i = 0; i < r.Count; i++)
            {
                if (!vis[i] || r.Ter[i] == 254) { EndRun(ref start); continue; }

                // Detail finer than a few pixels cannot show in lines this wide.
                PointF q = proj[i];
                if (_polyN > start && i < r.Count - 1)
                {
                    float dx = q.X - _poly[_polyN - 1].X, dy = q.Y - _poly[_polyN - 1].Y;
                    if (dx * dx + dy * dy < keep) continue;
                }
                PolyAdd(q.X, q.Y);
            }
            EndRun(ref start);
        }

        // Many faint passes, closer together near the shore. A few strong ones draw contours.
        var strokes = new (float, Color)[passes];
        Color ink = Palette.Fade(Palette.Shore, 0.62f / ShorePasses);
        for (int i = 0; i < passes; i++)
        {
            float u = 1f - i / (float)passes;
            strokes[i] = (Math.Max(1f, 2f * reach * MathF.Pow(u, 1.5f) * cam.R / 464f), ink);
        }
        _target.Halo(_poly, _haloRuns, strokes);
        PolyReset();
    }

    private void EndRun(ref int start)
    {
        if (_polyN - start >= 2) _haloRuns.Add(_polyN - start);
        else _polyN = start;
        start = _polyN;
    }

    /// <summary>
    /// A haze over inhabited ground, built from a few concentric discs per city rather than a
    /// real radial gradient so both backends draw it identically and cheaply. Opacity follows
    /// the share of each city still alive, so a strike visibly thins the mist around it.
    /// </summary>
    private void DrawPopulation(ref Cam cam, World w)
    {
        if (_inGlow || !_cfg.ShowPopulation) return;

        const int rings = 8;
        const float perRing = 0.055f;

        foreach (City c in w.Cities)
        {
            if (c.Dead) continue;
            float depth = cam.Project(c.Px, c.Py, c.Pz, out float sx, out float sy);
            if (depth <= 0.03f) continue;

            float share = Math.Clamp(c.Alive / Math.Max(0.1f, c.Population), 0f, 1f);
            if (share <= 0.02f) continue;

            // Foreshorten toward the limb: a flat disc would otherwise spill off the edge.
            float degrees = 2.0f + MathF.Sqrt(c.Population) * 1.05f;
            float radius = cam.R * MathF.Sin(degrees * (float)Geo.D2R) * depth;
            if (radius < 1.5f) continue;

            Color ink = Palette.Fade(Palette.Mist, share * depth * perRing);
            for (int i = rings; i >= 1; i--)
            {
                float rr = radius * i / rings;
                _target.FillEllipse(sx, sy, rr, rr, ink);
            }
        }
    }

    /// <summary>
    /// Country borders: under the coastlines, well below them in brightness, and left out of the
    /// glow, so that they divide the land without competing with anything on it.
    /// </summary>
    private void DrawBorders(ref Cam cam)
    {
        cam.Axis(out float axc, out float ayc, out float azc);
        float minSpan = 1.6f / Math.Max(1f, cam.R), width = Stroke(1f);

        PolyReset();
        foreach (Ring r in Geo.Borders)
        {
            if (r.Span < minSpan) continue;
            if (r.Ax * axc + r.Ay * ayc + r.Az * azc <= r.MinDot) continue;
            for (int i = 0; i < r.Count; i++)
            {
                if (cam.Project(r.Px[i], r.Py[i], r.Pz[i], out float sx, out float sy) > 0f) PolyAdd(sx, sy);
                else PolyFlush(Palette.Border, width);
            }
            PolyFlush(Palette.Border, width);
        }
    }

    /// <summary>Strokes the coastlines, reusing the projection the fill pass just did.</summary>
    private void DrawCoastlines(ref Cam cam, float px)
    {
        cam.Axis(out float axc, out float ayc, out float azc);

        var coast = new Color[7];
        float cw = Stroke(1.2f);
        for (int t = 0; t < 7; t++)
            coast[t] = !_cfg.BlocCoasts ? Col(Palette.Fade(Palette.Coast, 0.85f))
                     : t < 6 ? Col(Palette.Mix(Palette.Coast, Palette.Faction[t], 0.75f))
                             : Col(Palette.CoastNeutral);

        // Anything under a pixel across is noise once it is drawn; skip it.
        float minSpan = 1.6f / Math.Max(1f, cam.R);
        Ring[] rings = Geo.Rings;
        PointF[][] projs = _ringProj[Layer];
        bool[][] viss = _ringVis[Layer];
        bool oneColour = !_cfg.BlocCoasts;

        for (int ri = 0; ri < rings.Length; ri++)
        {
            Ring r = rings[ri];
            if (r.Span < minSpan) continue;
            if (r.Ax * axc + r.Ay * ayc + r.Az * azc <= r.MinDot) continue;

            PointF[] proj = projs[ri];
            bool[] vis = viss[ri];
            if (proj == null) continue;

            int i = 0;
            while (i < r.Count)
            {
                if (!vis[i] || r.Ter[i] == 254) { i++; continue; }
                byte t = r.Ter[i];
                int start = i;
                while (i + 1 < r.Count && vis[i + 1]
                       && (r.Ter[i + 1] == t || (oneColour && r.Ter[i + 1] != 254))) i++;

                // Carry the run one vertex into the next bloc, and start the next run from that
                // same vertex. The segment straddling the border belongs to neither colour, so
                // without this every change of colour left a gap in the coastline.
                int end = i;
                bool joined = false;
                if (end + 1 < r.Count && vis[end + 1] && r.Ter[end + 1] != 254)
                {
                    end++;
                    joined = true;
                }

                int len = end - start + 1;
                if (len >= 2)
                {
                    PointF[] buf = RunBuf(len);
                    Array.Copy(proj, start, buf, 0, len);
                    _target.Polyline(buf, len, coast[t == 255 ? 6 : t], cw);
                }

                i = joined ? end : end + 1;
            }
        }
    }

    private void DrawLimb(ref Cam cam, float px)
        => _target.Ellipse(cam.Cx, cam.Cy, cam.R, cam.R, Col(Palette.Limb), Stroke(1.6f));

    // ---- world contents ----------------------------------------------------

    private void DrawRadarCoverage(ref Cam cam, float px, World w)
    {
        float width = Stroke(1f);
        foreach (Unit u in w.Units)
        {
            if (u.Kind != UnitKind.Radar || u.Fade <= 0f) continue;
            if (cam.Project(u.Px, u.Py, u.Pz, out _, out _) <= -0.25f) continue;

            Color c = Col(Palette.Fade(Palette.Faction[u.Faction], 0.13f * Math.Clamp(u.Fade, 0f, 1f)));
            SmallCircle(ref cam, c, width, u.Px, u.Py, u.Pz, 13f, 30);
        }
    }

    /// <summary>Traces a circle of constant angular radius on the sphere, skipping hidden arcs.</summary>
    private void SmallCircle(ref Cam cam, Color colour, float width,
                             float cxs, float cys, float czs, float radiusDeg, int steps,
                             float alt = 1f)
    {
        Geo.Basis(cxs, cys, czs, out float ux, out float uy, out float uz,
                                 out float vx, out float vy, out float vz);
        float rad = radiusDeg * (float)Geo.D2R;
        float ca = MathF.Cos(rad), sa = MathF.Sin(rad);

        PolyReset();
        for (int i = 0; i <= steps; i++)
        {
            float th = i * MathF.Tau / steps;
            float ct = MathF.Cos(th), st = MathF.Sin(th);
            float x = cxs * ca + (ux * ct + vx * st) * sa;
            float y = cys * ca + (uy * ct + vy * st) * sa;
            float z = czs * ca + (uz * ct + vz * st) * sa;
            if (cam.ProjectAlt(x, y, z, alt, out float sx, out float sy) > OrbitalHorizon(alt))
                PolyAdd(sx, sy);
            else PolyFlush(colour, width);
        }
        PolyFlush(colour, width);
    }

    /// <summary>
    /// A filled diamond per city, sized by its people, with a radiation sign under any that has
    /// warheads on the way. A city that has been emptied is left as an outline.
    /// </summary>
    private void DrawCities(ref Cam cam, float px, World w)
    {
        float scale = _ui * px;
        float thin = Stroke(1f);
        Color empty = Col(Color.FromArgb(120, 120, 128, 170));

        foreach (City c in w.Cities)
        {
            if (cam.Project(c.Px, c.Py, c.Pz, out float sx, out float sy) <= 0.02f) continue;

            float k = CityMark(c) * scale;
            Set(0, sx, sy - k); Set(1, sx + k, sy); Set(2, sx, sy + k); Set(3, sx - k, sy); Set(4, sx, sy - k);
            if (c.Dead) { _target.Polyline(Take(5), 5, empty, thin); continue; }

            Color own = Palette.Faction[c.Territory];
            Color body = c.Flash > 0f ? Palette.Hot(own, c.Flash) : own;
            _target.Polygon(Take(4), 4, Col(Palette.Fade(body, 0.72f)));

            if (c.Inbound > 0 && !_inGlow)
                Trefoil(sx, sy + k + 5.5f * scale, 4.2f * scale, Palette.Fade(Palette.Inbound, 0.85f));
        }

        if (!_inGlow && _cfg.ShowCityNames && _ui >= 0.6f && !_minimal) DrawPlaceNames(ref cam, w);
    }

    private static float CityMark(City c) => 2.2f + MathF.Sqrt(c.Population) * 0.86f;

    /// <summary>
    /// Names the cities it can fit, biggest first. Whether a name fits changes as the globe
    /// turns, so each one eases toward shown or hidden instead of snapping.
    /// </summary>
    private void DrawPlaceNames(ref Cam cam, World w)
    {
        if (_labelCities != w.Cities)
        {
            _labelCities = w.Cities;
            _labelOrder = Enumerable.Range(0, w.Cities.Length)
                                    .OrderByDescending(i => w.Cities[i].Population).ToArray();
            _labelFade = new float[w.Cities.Length];
        }

        _labelBoxes.Clear();
        var small = new Lettering.Face(_target.FontSize(FontSlot.Small) * 0.62f, moving: true);
        var large = new Lettering.Face(_target.FontSize(FontSlot.Medium) * 0.66f, moving: true);

        foreach (int i in _labelOrder)
        {
            City c = w.Cities[i];
            float depth = cam.Project(c.Px, c.Py, c.Pz, out float sx, out float sy);
            bool want = depth > 0.18f && c.Population >= 2.4f && !c.Dead;

            var box = RectangleF.Empty;
            ref readonly Lettering.Face face = ref (c.Population >= 9f ? ref large : ref small);
            if (depth > 0f && (want || _labelFade[i] > 0f))
            {
                float tw = Lettering.Measure(c.Name, face);
                float k = CityMark(c) * _ui;
                box = new RectangleF(sx - tw * 0.5f, sy - k - face.Height - 3f * _ui, tw, face.Height);
                if (want)
                    foreach (RectangleF b in _labelBoxes)
                        if (b.IntersectsWith(box)) { want = false; break; }
            }
            if (want)
            {
                RectangleF claim = box;
                claim.Inflate(3f * _ui, 2f * _ui);
                _labelBoxes.Add(claim);
            }

            float f = _labelFade[i] += Math.Clamp((want ? 1f : 0f) - _labelFade[i], -_dt * 3.5f, _dt * 2.5f);
            if (f <= 0.01f || box.IsEmpty) continue;

            float a = f * Math.Clamp(depth * 3f, 0f, 1f) * (c.Population >= 9f ? 0.62f : 0.5f);
            Color ink = c.Flash > 0f ? Palette.Hot(Palette.Label, c.Flash) : Palette.Label;
            Lettering.DrawMoving(_target, c.Name, box.X, box.Y, face, Palette.Fade(ink, Math.Min(1f, a + c.Flash * 0.4f)));
        }
    }

    /// <summary>The radiation sign: three blades round a hub.</summary>
    private void Trefoil(float cx, float cy, float r, Color colour)
    {
        for (int blade = 0; blade < 3; blade++)
        {
            float mid = (-90f + 120f * blade) * (float)Geo.D2R;
            int n = 0;
            for (int i = 0; i <= 5; i++)
            {
                float a = mid - 0.52f + 1.04f * i / 5f;
                Set(n++, cx + MathF.Cos(a) * r, cy + MathF.Sin(a) * r);
            }
            Set(n++, cx + MathF.Cos(mid + 0.52f) * r * 0.32f, cy + MathF.Sin(mid + 0.52f) * r * 0.32f);
            Set(n++, cx + MathF.Cos(mid - 0.52f) * r * 0.32f, cy + MathF.Sin(mid - 0.52f) * r * 0.32f);
            _target.Polygon(Take(n), n, colour);
        }
        _target.FillEllipse(cx, cy, r * 0.17f, r * 0.17f, colour);
    }

    /// <summary>
    /// The stretch of orbit immediately ahead of each platform, fading out with distance. A
    /// full great circle per platform rings the whole globe and buries everything under it;
    /// a leading arc says the same thing about where it is going and stays out of the way.
    /// </summary>
    private void DrawOrbitTracks(ref Cam cam, World w)
    {
        const int bands = 3;
        const int stepsPerBand = 14;
        const float span = 1.9f;           // radians of orbit shown, about 110 degrees

        foreach (Unit u in w.Units)
        {
            if (!u.IsOrbital || u.Fade <= 0f) continue;

            float fade = Math.Clamp(u.Fade, 0f, 1f);
            float dir = u.OrbitRate < 0f ? -1f : 1f;
            float width = Stroke(1f);
            float horizon = OrbitalHorizon(u.Alt);

            for (int band = 0; band < bands; band++)
            {
                float a0 = u.Theta + dir * span * band / bands;
                float a1 = u.Theta + dir * span * (band + 1) / bands;
                Color c = Col(Palette.Fade(Palette.Faction[u.Faction],
                                           fade * (0.30f - 0.085f * band)));

                PolyReset();
                for (int i = 0; i <= stepsPerBand; i++)
                {
                    float th = a0 + (a1 - a0) * i / stepsPerBand;
                    float ct = MathF.Cos(th), st = MathF.Sin(th);
                    float x = u.Ox * ct + u.Wx * st;
                    float y = u.Oy * ct + u.Wy * st;
                    float z = u.Oz * ct + u.Wz * st;
                    if (cam.ProjectAlt(x, y, z, u.Alt, out float sx, out float sy) > horizon)
                        PolyAdd(sx, sy);
                    else PolyFlush(c, width);
                }
                PolyFlush(c, width);
            }
        }
    }

    /// <summary>
    /// How far past the terminator something at this altitude can still be seen. A platform is
    /// high enough to clear the horizon well beyond the edge of the disc.
    /// </summary>
    private static float OrbitalHorizon(float alt)
        => -MathF.Sqrt(Math.Max(0f, 1f - 1f / (alt * alt)));

    private void DrawUnits(ref Cam cam, float px, World w)
    {
        float scale = _ui * px;
        float hair = Stroke(0.9f);

        foreach (Unit u in w.Units)
        {
            if (u.Fade <= 0f) continue;
            float cull = u.IsOrbital ? OrbitalHorizon(u.Alt) : 0.02f;
            if (cam.ProjectAlt(u.Px, u.Py, u.Pz, u.Alt, out float sx, out float sy) <= cull) continue;

            Color own = Palette.Faction[u.Faction];
            float fade = Math.Clamp(u.Fade, 0f, 1f);

            // A submerged boat is a shadow of itself until it comes up to launch.
            if (u.Kind == UnitKind.Sub && u.Surfaced <= 0f) fade *= 0.5f;

            float cos = 1f, sin = 0f;
            if (u.IsAir || u.IsOrbital)
            {
                float ang = ScreenAngle(ref cam, u.Lat, u.Lon, u.Heading) * (float)Geo.D2R;
                cos = MathF.Cos(ang); sin = MathF.Sin(ang);
            }
            else if (u.IsShip)
            {
                // East is to the right on the near side of the pole and to the left beyond it.
                bool beyond = u.Px * cam.CosLon + u.Py * cam.SinLon < 0f;
                cos = u.FaceEast != beyond ? 1f : -1f;
            }

            if (!_inGlow && (u.IsAir || u.IsShip)) DrawWake(ref cam, u, sx, sy, own, fade, hair);
            DrawGlyph(u, Col(Palette.Fade(own, fade)), Col(Palette.Fade(own, 0.20f * fade)), scale, sx, sy, cos, sin);

            // Carriers sweep for submarines once there is a war on.
            if (u.Kind != UnitKind.Carrier || _inGlow || w.Defcon > 3 || w.Aftermath) continue;
            float beat = (u.Sweep / 3f) % 9f;
            if (beat < 1.5f)
                SmallCircle(ref cam, Palette.Fade(own, 0.5f * (1f - beat / 1.5f)), hair,
                            u.Px, u.Py, u.Pz, 0.8f + 4.6f * beat / 1.5f, 28);
        }
    }

    /// <summary>The thin line a moving unit drags behind it, going out along its length.</summary>
    private void DrawWake(ref Cam cam, Unit u, float sx, float sy, Color own, float fade, float width)
    {
        float reach = u.IsShip ? 1.7f : 3.4f;
        float x = sx, y = sy;
        for (int i = 1; i <= 2; i++)
        {
            Geo.Move(u.Lat, u.Lon, u.Heading + 180f, reach * i * 0.5f, out float la, out float lo);
            if (cam.ProjectLL(la, lo, out float nx, out float ny) <= 0f) return;
            _target.Line(x, y, nx, ny, Palette.Fade(own, fade * (i == 1 ? 0.42f : 0.18f)), width);
            x = nx; y = ny;
        }
    }

    /// <summary>Screen-space rotation, in degrees, for an icon on a given compass bearing.</summary>
    private static float ScreenAngle(ref Cam cam, float lat, float lon, float bearing)
    {
        Geo.Move(lat, lon, bearing, 0.6f, out float la, out float lo);
        cam.ProjectLL(lat, lon, out float x0, out float y0);
        cam.ProjectLL(la, lo, out float x1, out float y1);
        float dx = x1 - x0, dy = y1 - y0;
        if (dx * dx + dy * dy < 1e-6f) return 0f;
        return (float)(Math.Atan2(dy, dx) * Geo.R2D);
    }

    // Outlines on a unit square, x to the right and y down, drawn from the original's: ships
    // side-on, installations as you would see them standing there, aircraft from above.
    private static readonly float[] CarrierHull = { -1f, -.06f, 1f, -.06f, .80f, .36f, -.84f, .36f };
    private static readonly float[] CarrierIsle = { .06f, -.06f, .06f, -.40f, .16f, -.40f, .16f, -.66f, .24f, -.66f, .24f, -.40f, .38f, -.40f, .38f, -.06f };
    private static readonly float[] BattleHull = { -1f, .02f, 1f, -.08f, .74f, .36f, -.82f, .36f };
    private static readonly float[] BattleTop = { -.34f, 0f, -.34f, -.28f, -.14f, -.28f, -.14f, -.62f, .06f, -.62f, .06f, -.28f, .28f, -.28f, .28f, -.03f };
    private static readonly float[] SubHull = { -1f, .10f, -.78f, -.10f, .72f, -.10f, 1f, .10f, .72f, .30f, -.78f, .30f };
    private static readonly float[] SubSail = { -.04f, -.10f, .02f, -.44f, .28f, -.44f, .34f, -.10f };
    private static readonly float[] BomberPlan =
        { 1f, 0f, .72f, .11f, .30f, .13f, .06f, .96f, -.18f, .96f, -.12f, .13f, -.62f, .10f, -.74f, .40f, -.92f, .40f, -.88f, 0f,
          -.92f, -.40f, -.74f, -.40f, -.62f, -.10f, -.12f, -.13f, -.18f, -.96f, .06f, -.96f, .30f, -.13f, .72f, -.11f };
    private static readonly float[] FighterPlan = { 1f, 0f, -.78f, .74f, -.40f, 0f, -.78f, -.74f };

    private void DrawGlyph(Unit u, Color line, Color fill, float s, float ox, float oy, float cos, float sin)
    {
        float w = Stroke(1.35f), heavy = Stroke(1.9f), fine = Stroke(0.95f);
        switch (u.Kind)
        {
            case UnitKind.Silo:
            {
                float k = 8.2f * s;
                if (u.Launching)
                {
                    Shape(new[] { 0f, -1f, .96f, .74f, -.96f, .74f }, k, ox, oy, 1f, 0f, line, heavy, fill);
                    break;
                }

                // On watch: a box launcher, tilted at the sky on its mounting.
                _target.Line(ox - k, oy + .8f * k, ox + k, oy + .8f * k, line, heavy);
                _target.Line(ox - .1f * k, oy + .8f * k, ox - .1f * k, oy + .1f * k, line, heavy);
                Shape(new[] { -.78f, -.36f, .78f, -.36f, .78f, .36f, -.78f, .36f }, k * 0.92f,
                      ox, oy - .28f * k, .883f, -.469f, line, w, fill);
                break;
            }
            case UnitKind.Radar:
            {
                // The dish is a quarter circle; the fine lines are the feed held at its focus.
                float k = 8.0f * s;
                for (int i = 0; i <= 8; i++)
                {
                    float a = (180f - 90f * i / 8f) * (float)Geo.D2R;
                    Set(i, ox + (.92f + 1.6f * MathF.Cos(a)) * k, oy + (-.95f + 1.5f * MathF.Sin(a)) * k);
                }
                _target.Polyline(Take(9), 9, line, heavy);
                Set(0, ox - .68f * k, oy - .95f * k); Set(1, ox + .72f * k, oy - .95f * k); Set(2, ox + .72f * k, oy + .54f * k);
                _target.Polyline(Take(3), 3, line, fine);
                _target.Line(ox - .42f * k, oy + .02f * k, ox - .72f * k, oy + .95f * k, line, w);
                _target.Line(ox + .02f * k, oy + .36f * k, ox - .16f * k, oy + .95f * k, line, w);
                _target.Line(ox - 1.0f * k, oy + .95f * k, ox + .16f * k, oy + .95f * k, line, heavy);
                break;
            }
            case UnitKind.Airbase:
            {
                // A control tower at the end of its runway.
                float k = 8.4f * s;
                _target.Line(ox - k, oy + .7f * k, ox + k, oy + .7f * k, line, heavy);
                _target.Line(ox - .74f * k, oy + .7f * k, ox - .74f * k, oy - .3f * k, line, w);
                _target.Line(ox - .44f * k, oy + .7f * k, ox - .44f * k, oy - .3f * k, line, w);
                Shape(new[] { -.30f, -.20f, .30f, -.20f, .38f, .04f, .22f, .26f, -.22f, .26f, -.38f, .04f }, k,
                      ox - .59f * k, oy - .55f * k, 1f, 0f, line, w, fill);
                break;
            }
            case UnitKind.Carrier:
                Shape(CarrierHull, 12.5f * s, ox, oy, cos, 0f, line, w, fill);
                Shape(CarrierIsle, 12.5f * s, ox, oy, cos, 0f, line, w, Color.Empty);
                break;
            case UnitKind.Battleship:
            {
                float k = 11.5f * s;
                Shape(BattleHull, k, ox, oy, cos, 0f, line, w, fill);
                Shape(BattleTop, k, ox, oy, cos, 0f, line, w, Color.Empty);
                _target.Line(ox + cos * .42f * k, oy - .12f * k, ox + cos * .80f * k, oy - .28f * k, line, w);
                _target.Line(ox - cos * .48f * k, oy - .10f * k, ox - cos * .84f * k, oy - .24f * k, line, w);
                break;
            }
            case UnitKind.Sub:
                Shape(SubHull, 10f * s, ox, oy, cos, 0f, line, w, fill);
                Shape(SubSail, 10f * s, ox, oy, cos, 0f, line, w, Color.Empty);
                break;
            case UnitKind.Bomber:
                Shape(BomberPlan, 7.8f * s, ox, oy, cos, sin, line, fine, fill);
                break;
            case UnitKind.Fighter:
                Shape(FighterPlan, 5.8f * s, ox, oy, cos, sin, line, w, fill);
                break;
            case UnitKind.Orbital:
            {
                // A boxy bus with a solar wing either side.
                float k = 7.4f * s;
                Shape(new[] { -.34f, -.42f, .34f, -.42f, .34f, .42f, -.34f, .42f }, k, ox, oy, cos, sin, line, w, fill);
                Shape(new[] { .40f, -.52f, 1.55f, -.52f, 1.55f, .52f, .40f, .52f }, k, ox, oy, cos, sin, line, w, Color.Empty);
                Shape(new[] { -.40f, -.52f, -1.55f, -.52f, -1.55f, .52f, -.40f, .52f }, k, ox, oy, cos, sin, line, w, Color.Empty);
                break;
            }
        }
    }

    /// <summary>
    /// Fills and outlines a closed shape. With a sine of zero the cosine is only a facing, so a
    /// silhouette is mirrored rather than turned upside down.
    /// </summary>
    private void Shape(float[] xy, float k, float ox, float oy, float cos, float sin, Color line, float width, Color fill)
    {
        int n = xy.Length / 2;
        for (int i = 0; i < n; i++)
        {
            float x = xy[i * 2] * k, y = xy[i * 2 + 1] * k;
            if (sin == 0f) Set(i, ox + x * cos, oy + y);
            else Set(i, ox + x * cos - y * sin, oy + x * sin + y * cos);
        }
        if (!fill.IsEmpty) _target.Polygon(Take(n), n, fill);
        _glyph[n] = _glyph[0];
        _target.Polyline(Take(n + 1), n + 1, line, width);
    }

    private void DrawTracers(ref Cam cam, float px, World w)
    {
        float width = Stroke(1.1f);
        foreach (Tracer t in w.Tracers)
        {
            if (cam.Project(t.Ax, t.Ay, t.Az, out float x0, out float y0) <= 0f) continue;
            if (cam.Project(t.Bx, t.By, t.Bz, out float x1, out float y1) <= 0f) continue;
            float a = Math.Clamp(t.Life / t.MaxLife, 0f, 1f);
            _target.Line(x0, y0, x1, y1,
                         Col(Palette.Fade(Palette.Hot(Palette.Faction[t.Faction], 0.5f), a)), width);
        }
    }

    /// <summary>
    /// A hot white core inside a wider sheath in the firing bloc's colour. Both passes draw it,
    /// so the glow layer picks it up and the beam blooms.
    /// </summary>
    private void DrawLasers(ref Cam cam, World w)
    {
        foreach (Laser l in w.Lasers)
        {
            if (cam.ProjectAlt(l.Ax, l.Ay, l.Az, l.Alt, out float x0, out float y0)
                <= OrbitalHorizon(l.Alt)) continue;
            if (cam.Project(l.Bx, l.By, l.Bz, out float x1, out float y1) <= 0f) continue;

            float a = Math.Clamp(l.Life / l.MaxLife, 0f, 1f);
            _target.Line(x0, y0, x1, y1,
                         Col(Palette.Fade(Palette.Hot(Palette.Faction[l.Faction], 0.45f), a * 0.85f)),
                         Stroke(5.5f));
            _target.Line(x0, y0, x1, y1, Col(Palette.Fade(Color.White, a)), Stroke(1.9f));
        }
    }

    private void DrawMissiles(ref Cam cam, float px, World w)
    {
        float scale = _ui * px;
        float thin = Stroke(1.1f);
        float hair = Stroke(0.9f);
        Color interceptor = Col(Color.FromArgb(95, 210, 230, 255));
        Color asat = Col(Color.FromArgb(120, 255, 236, 180));
        Color head = Col(Palette.Nuke);

        foreach (Missile m in w.Missiles)
        {
            if (m.Nuke)
            {
                // One weight and one colour for the whole flown arc, the faint one. It used
                // to brighten and thicken toward the warhead, which at DEFCON 1 put dozens of
                // hot streaks over the globe and buried everything under them. Dashed, as the
                // original draws it, with the dashes fixed to the ground so they do not crawl;
                // the glow keeps an unbroken line, being too coarse to hold a dash.
                Color own = Palette.Faction[m.Faction];
                if (_inGlow) ArcBand(ref cam, m, 0f, m.T, Col(Palette.Fade(own, 0.26f)), thin);
                else ArcDashes(ref cam, m, Palette.Fade(own, 0.42f), thin);
                DrawWarhead(ref cam, m, scale, own);
                continue;
            }

            Color streak = m.TargetPlatform != null ? asat : interceptor;
            PolyReset();
            for (int i = 0; i < m.TrailCount; i++)
            {
                float depth = cam.ProjectAlt(m.Tx[i], m.Ty[i], m.Tz[i], m.Ta[i],
                                             out float sx, out float sy);
                if (depth > OrbitalHorizon(m.Ta[i])) PolyAdd(sx, sy);
                else PolyFlush(streak, hair);
            }
            PolyFlush(streak, hair);

            if (cam.ProjectAlt(m.Px, m.Py, m.Pz, m.Alt, out float hx, out float hy) > OrbitalHorizon(m.Alt))
                _target.FillEllipse(hx, hy, 1.3f * scale, 1.3f * scale, head);
        }
    }

    /// <summary>The missile itself: a small blunt round, pointing the way it is flying.</summary>
    private void DrawWarhead(ref Cam cam, Missile m, float scale, Color own)
    {
        if (cam.ProjectAlt(m.Px, m.Py, m.Pz, m.Alt, out float hx, out float hy) <= 0f) return;
        float back = Math.Max(0f, m.T - 0.02f);
        Missile.ArcPoint(m, back, out float bx, out float by, out float bz);
        cam.ProjectAlt(bx, by, bz, 1f + m.Arc * MathF.Sin(MathF.PI * back), out float tx, out float ty);
        float dx = hx - tx, dy = hy - ty, len = MathF.Sqrt(dx * dx + dy * dy);
        if (len < 1e-3f) { dx = 0f; dy = -1f; } else { dx /= len; dy /= len; }
        if (dy == 0f) dy = 1e-4f;       // a sine of exactly zero means "facing" to Shape
        Shape(new[] { 1f, 0f, .45f, .48f, -1f, .48f, -1f, -.48f, .45f, -.48f }, 4.4f * scale, hx, hy, dx, dy,
              Col(Palette.Hot(own, 0.55f)), Stroke(1f), Col(Palette.Hot(own, 0.8f)));
    }

    /// <summary>The flown part of an arc in dashes of a fixed length over the ground.</summary>
    private void ArcDashes(ref Cam cam, Missile m, Color colour, float width)
    {
        const float dash = 0.030f, pitch = 0.047f;      // radians
        float flown = m.Omega * m.T;
        for (float at = 0f; at < flown; at += pitch)
        {
            float to = Math.Min(at + dash, flown);
            ArcAt(ref cam, m, at / m.Omega, out float x0, out float y0, out bool see0);
            ArcAt(ref cam, m, to / m.Omega, out float x1, out float y1, out bool see1);
            if (!see0 || !see1) continue;
            PolyReset(); PolyAdd(x0, y0); PolyAdd(x1, y1); PolyFlush(colour, width);
        }
    }

    private static void ArcAt(ref Cam cam, Missile m, float u, out float sx, out float sy, out bool seen)
    {
        Missile.ArcPoint(m, u, out float x, out float y, out float z);
        seen = cam.ProjectAlt(x, y, z, 1f + m.Arc * MathF.Sin(MathF.PI * u), out sx, out sy) > 0f;
    }

    /// <summary>Draws the stretch of a missile path between two flight fractions.</summary>
    private void ArcBand(ref Cam cam, Missile m, float u0, float u1, Color colour, float width)
    {
        if (u1 - u0 < 1e-4f) return;
        int steps = Math.Clamp((int)((u1 - u0) * 60f) + 1, 2, 26);

        PolyReset();
        for (int i = 0; i <= steps; i++)
        {
            float u = u0 + (u1 - u0) * i / steps;
            Missile.ArcPoint(m, u, out float x, out float y, out float z);
            float alt = 1f + m.Arc * MathF.Sin(MathF.PI * u);
            if (cam.ProjectAlt(x, y, z, alt, out float sx, out float sy) > 0f) PolyAdd(sx, sy);
            else PolyFlush(colour, width);
        }
        PolyFlush(colour, width);
    }

    /// <summary>
    /// One arm of a flare, in segments whose alpha falls away toward the tip. A single line at
    /// one alpha stops dead at its end, which is what makes a flare read as a drawn stroke -
    /// light thins out instead.
    /// </summary>
    private void FlareArm(float cx, float cy, float dx, float dy, float len, float alpha, float width)
    {
        const int steps = 8;
        float px = cx, py = cy;

        for (int i = 1; i <= steps; i++)
        {
            float u = i / (float)steps;
            float nx = cx + dx * len * u;
            float ny = cy + dy * len * u;

            // Taken at the middle of the segment, and squared, so the arm is brightest at the
            // fireball and gone well before its nominal length.
            float mid = (i - 0.5f) / steps;
            float a = alpha * (1f - mid) * (1f - mid);
            if (a > 0.008f) _target.Line(px, py, nx, ny, Col(Palette.Fade(Color.White, a)), width);

            px = nx; py = ny;
        }
    }

    /// <summary>
    /// A lens flare over a detonation: the long streak across, and a short faint vertical.
    /// Four even arms read as a drawn star rather than as an optical artefact, so the
    /// diagonals are gone and the vertical is a quarter of the length. Glow layer only - on
    /// the sharp layer the same lines look like lines.
    /// </summary>
    private void Flare(float cx, float cy, float reach, float alpha)
    {
        if (reach < 3f || alpha <= 0.02f) return;

        float a = alpha * 0.76f * FlareScale;
        if (a <= 0.004f) return;
        float wide = Stroke(1.2f);
        float thin = Stroke(1f);

        FlareArm(cx, cy, -1f, 0f, reach, a, wide);
        FlareArm(cx, cy, 1f, 0f, reach, a, wide);

        FlareArm(cx, cy, 0f, -1f, reach * 0.26f, a * 0.55f, thin);
        FlareArm(cx, cy, 0f, 1f, reach * 0.26f, a * 0.55f, thin);
    }

    /// <summary>
    /// A detonation, in the order it happens: a flash that lights the ground around it, a
    /// fireball that snaps out past its full size and settles back, a shock front racing away
    /// across the surface, and then the ball standing there going slowly soft until only a
    /// ghost of it is left. The suddenness is the punch. It used to be at its largest on the
    /// first frame and do nothing but shrink from there.
    /// </summary>
    private void DrawBlasts(ref Cam cam, float px, World w)
    {
        float scale = _ui * px;

        // Oldest first, so a fresh one is never hidden behind the ghost of another.
        foreach (Blast b in w.Blasts)
        {
            float s = b.T * b.Duration;                                     // seconds since
            float size = b.MaxRad / (Blast.Warhead * (float)Geo.D2R);       // 1 for a warhead
            bool real = size > 0.6f;
            float full = 36f * scale * MathF.Pow(size, 0.85f);

            if (cam.ProjectAlt(b.Px, b.Py, b.Pz, b.Alt, out float sx, out float sy)
                > OrbitalHorizon(b.Alt) - 0.06f)
            {
                float hold = real ? 1.1f : 0.12f;
                float age = Math.Clamp((s - hold) / Math.Max(0.1f, b.Duration - hold), 0f, 1f);
                float body = MathF.Pow(1f - age, real ? 1.15f : 1.6f);
                float bump = (s - 0.13f) / 0.085f;
                float r = full * (1f - MathF.Exp(-s * 24f)) * (1f + 0.30f * MathF.Exp(-bump * bump) + 0.16f * age);
                Color ball = Palette.Mix(Color.White, Palette.Ember, age);

                float flash = 1f - s / (real ? 0.38f : 0.16f);
                if (flash > 0f)
                    _target.SoftDisc(sx, sy, full * (real ? 5.4f : 2.6f) * (1f - 0.45f * flash),
                                     Col(Palette.Fade(Color.White, flash * flash * 0.72f)), 0f);

                if (_inGlow)
                {
                    _target.SoftDisc(sx, sy, r * 2.7f, Col(Palette.Fade(ball, body * 0.70f)), 0.05f);
                    if (real) Flare(sx, sy, r * 6.5f, body * MathF.Exp(-Math.Max(0f, s - 0.4f) * 1.1f));
                }

                // Solid to over half its width while it is hot, soft all the way in by the end.
                _target.SoftDisc(sx, sy, r, Col(Palette.Fade(ball, body)), 0.62f * (1f - MathF.Sqrt(age)));
            }

            // The front is fastest at first and thins as it goes. Only a real one has one.
            float run = s / 0.85f;
            if (!real || run >= 1f) continue;
            float out_ = 1f - MathF.Pow(1f - run, 2.4f);
            SmallCircle(ref cam, Col(Palette.Fade(Palette.Hot(Palette.Faction[b.Faction], 0.75f), 0.9f * (1f - run))),
                        Stroke(1f + 3.2f * (1f - run)), b.Px, b.Py, b.Pz, (1.2f + 9.5f * out_) * size, 40, b.Alt);
        }
    }

    private bool Crowded(RectangleF box)
    {
        box.Inflate(4f * _ui, 2f * _ui);
        foreach (RectangleF b in _calloutBoxes) if (b.IntersectsWith(box)) return true;
        return false;
    }

    /// <summary>
    /// What happened, said where it happened: the name and the dead over a city that has been
    /// hit, a warning over a launcher that has just given itself away.
    /// </summary>
    private void DrawCallouts(ref Cam cam, World w)
    {
        _calloutBoxes.Clear();
        if (_calloutLine.Count > w.Callouts.Count + 16)
            foreach (Callout gone in _calloutLine.Keys.Where(k => !w.Callouts.Contains(k)).ToList())
                _calloutLine.Remove(gone);

        foreach (Callout c in w.Callouts)
        {
            float depth = cam.Project(c.Px, c.Py, c.Pz, out float sx, out float sy);
            if (depth <= 0.08f) continue;
            float a = Math.Clamp(c.Age * 8f, 0f, 1f) * Math.Clamp((c.Life - c.Age) * 1.6f, 0f, 1f);

            float top = sy - 44f * _ui;
            if (c.Launch)
            {
                float r = 11f * _ui;
                float beat = 0.72f + 0.28f * MathF.Cos(c.Age * 7f);
                Trefoil(sx, sy - 19f * _ui, r, Palette.Fade(Palette.Hazard, a * beat));
                top = sy - 34f * _ui;
            }
            if (c.Text == null) continue;

            var face = new Lettering.Face(_target.FontSize(c.Launch || c.Weight < 4f ? FontSlot.Medium : FontSlot.Big) * 0.68f,
                                          moving: true);
            float tw = Lettering.Measure(c.Text, face);
            float x = Math.Clamp(sx - tw * 0.5f, 8f * _ui, Math.Max(8f * _ui, _target.Width - tw - 8f * _ui));
            float line = face.Height + 5f * _ui;

            // Two cities close together, hit close together, would print over each other. A new
            // message takes the first clear line above its city and then stays on it, so that it
            // does not drop when the one below it goes.
            if (!_calloutLine.TryGetValue(c, out int up))
            {
                while (up < 5 && Crowded(new RectangleF(x, top - face.Height - up * line, tw, face.Height))) up++;
                _calloutLine[c] = up;
            }
            float y = top - face.Height - up * line;
            _calloutBoxes.Add(new RectangleF(x, y, tw, face.Height));

            Lettering.DrawMoving(_target, c.Text, x + 1f, y + 1f, face, Palette.Fade(Color.Black, a * 0.7f));
            Lettering.DrawMoving(_target, c.Text, x, y, face, Palette.Fade(Color.White, a));
        }
    }

    // ---- HUD ---------------------------------------------------------------

    /// <summary>
    /// Lays the alert banner into the glow layer so it blooms like everything else on the globe.
    /// </summary>
    private void DrawBannerGlow()
    {
        if (_alertT <= 0f || string.IsNullOrEmpty(_alert)) return;
        float a = _alertT < 0.25f ? _alertT / 0.25f : 1f;
        Banner(Col(Palette.Fade(_alertColour, a)), _glowScale);
    }

    private void Banner(Color colour, float scale)
    {
        float em = _target.FontSize(FontSlot.Huge);
        var box = new RectangleF(0f, _target.Height * 0.5f - _radius * 0.62f, _target.Width, em * 1.6f);
        WriteIn(_alert, FontSlot.Huge, colour, box, TextAlign.Centre, scale);
    }

    private void DrawHud(World w)
    {
        float m = 22f * _ui;
        float fBig = _target.FontSize(FontSlot.Big);
        float fMed = _target.FontSize(FontSlot.Medium);

        // The readiness readout reads as one instrument, so it is all one colour.
        Color statusBright = Palette.Status;
        Color statusMid = Palette.Fade(Palette.Status, 0.72f);
        Color statusDim = Palette.Fade(Palette.Status, 0.42f);

        Write("DEFCON", FontSlot.Big, statusMid, m, m);

        float cellW = 26f * _ui, cellH = 24f * _ui;
        float y = m + fBig * 1.5f;
        for (int i = 0; i < 5; i++)
        {
            int level = 5 - i;
            float x = m + i * (cellW + 4f * _ui);
            bool on = !w.Aftermath && level == w.Defcon;
            var cell = new RectangleF(x, y, cellW, cellH);
            if (on) _target.FillRect(cell, Palette.Fade(Palette.Status, 0.22f));
            _target.DrawRect(cell, on ? statusBright : statusDim, on ? 2f * _ui : 1f * _ui);
            WriteIn(level.ToString(), FontSlot.Medium,
                           on ? statusBright : statusDim, cell, TextAlign.Centre);
        }

        string sub = w.Aftermath
            ? $"RESET IN {Fmt(w.PhaseTime)}"
            : w.Defcon > 1 ? $"DEFCON {w.Defcon - 1} IN {Fmt(w.PhaseTime)}"
                           : $"EXCHANGE ENDS IN {Fmt(w.PhaseTime)}";
        Write(sub, FontSlot.Medium, statusMid, m, y + cellH + 6f * _ui);
        Write(w.ScenarioName, FontSlot.Small, statusDim,
                     m, y + cellH + 6f * _ui + fMed * 1.6f);

        // Same green as the dead count under it and the tallies below that. At full Status it
        // was the brightest thing in the corner; the clock earns its prominence from the Big
        // font slot, so it does not need the extra brightness as well.
        WriteIn($"T+{Fmt(w.Clock)}", FontSlot.Big, statusMid,
                       new RectangleF(0, m, _target.Width - m, fBig * 1.4f), TextAlign.Right);
        WriteIn($"DEAD {w.TotalDead():#,##0.0}M", FontSlot.Medium, statusMid,
                       new RectangleF(0, m + fBig * 1.6f, _target.Width - m, fMed * 1.5f), TextAlign.Right);

        float ty = m + fBig * 1.6f + fMed * 3.2f;
        float rowH = fMed * 1.65f;
        for (int f = 0; f < World.Factions; f++)
        {
            if (!w.Playing[f]) continue;
            float rx = _target.Width - m;

            // The swatch is the only thing in this block that carries a bloc's colour, and it
            // is dimmed so six of them read as a key beside the figures rather than competing
            // with them.
            float swH = fMed * 0.95f;
            _target.FillRect(new RectangleF(rx - 9f * _ui, ty + fMed * 0.10f, 9f * _ui, swH),
                             Palette.Fade(Palette.Faction[f], 0.55f));

            int units = w.CountUnits(f, _ => true);
            WriteIn($"{Territories.ShortNames[f]} {units,3}U {w.Kills[f],7:#,##0.0}M".Replace(' ', Lettering.Pad),
                           FontSlot.Medium, statusMid,
                           new RectangleF(0, ty, rx - 14f * _ui, rowH), TextAlign.Right);
            ty += rowH;
        }

        float ly = _target.Height - m - w.Log.Count * fMed * 1.5f;
        foreach (Ticker t in w.Log)
        {
            float a = Math.Clamp(1.6f - t.Age * 0.045f, 0.18f, 1f);
            Write(t.Text, FontSlot.Medium, Palette.Fade(Palette.Status, a), m, ly);
            ly += fMed * 1.5f;
        }

        if (_alertT > 0f)
        {
            float a = _alertT < 0.25f ? _alertT / 0.25f : 1f;
            Banner(Palette.Fade(_alertColour, a * 0.9f), 1f);
        }

        if (w.Aftermath) DrawScoreboard(w);
    }

    private void DrawScoreboard(World w)
    {
        int[] order = Enumerable.Range(0, World.Factions)
                                .Where(f => w.Playing[f])
                                .OrderByDescending(f => w.Kills[f]).ToArray();

        float fMed = _target.FontSize(FontSlot.Medium);
        float rowH = fMed * 1.75f;
        float bw = 440f * _ui, bh = rowH * (order.Length + 2.6f);
        float bx = (_target.Width - bw) * 0.5f, by = _target.Height * 0.5f + _radius * 0.28f;
        if (by + bh > _target.Height) by = _target.Height - bh - 12f * _ui;

        _target.FillRect(new RectangleF(bx, by, bw, bh), Color.FromArgb(180, 2, 8, 20));
        _target.DrawRect(new RectangleF(bx, by, bw, bh), Palette.Fade(Palette.Limb, 0.7f), 1.2f * _ui);

        Write("FINAL TALLY", FontSlot.Medium, Palette.Status, bx + 14f * _ui, by + 10f * _ui);
        WriteIn("KILLED      LOST", FontSlot.Medium, Palette.Fade(Palette.Status, 0.42f),
                       new RectangleF(0, by + 10f * _ui, bx + bw - 14f * _ui, rowH), TextAlign.Right);

        float y = by + 10f * _ui + rowH * 1.25f;
        foreach (int f in order)
        {
            Color row = Palette.Fade(Palette.Status, 0.78f);
            Write(Territories.Names[f], FontSlot.Medium, row, bx + 14f * _ui, y);
            WriteIn($"{w.Kills[f],7:#,##0.0}M {w.Losses[f],7:#,##0.0}M".Replace(' ', Lettering.Pad), FontSlot.Medium,
                           row, new RectangleF(0, y, bx + bw - 14f * _ui, rowH), TextAlign.Right);
            y += rowH;
        }
    }

    private static string Fmt(float seconds)
    {
        if (seconds < 0f) seconds = 0f;
        int s = (int)seconds;
        return $"{s / 60:00}:{s % 60:00}";
    }

    // ---- lettering ---------------------------------------------------------

    /// <summary>
    /// Text placed as a line of the slot's font size would be: capitals start a third of the
    /// way down it, which is what the readouts were laid out around.
    /// </summary>
    private void Write(string text, FontSlot slot, Color colour, float x, float y)
        => WriteIn(text, slot, colour, new RectangleF(x, y, _target.Width, 0f), TextAlign.Left);

    private void WriteIn(string text, FontSlot slot, Color colour, RectangleF box, TextAlign align,
                         float scale = 1f)
    {
        if (string.IsNullOrEmpty(text)) return;
        float em = _target.FontSize(slot);
        var face = new Lettering.Face(em * 0.64f);
        float tw = Lettering.Measure(text, face);

        // The banner is the one thing that can outgrow the screen, on a tall narrow monitor.
        if (align == TextAlign.Centre && tw > box.Width * 0.94f && box.Width > 60f)
        {
            face = new Lettering.Face(em * 0.64f * box.Width * 0.94f / tw);
            tw = Lettering.Measure(text, face);
        }

        float x = align switch
        {
            TextAlign.Right => box.Right - tw,
            TextAlign.Centre => box.Left + (box.Width - tw) * 0.5f,
            _ => box.Left,
        };
        float y = align == TextAlign.Centre ? box.Top + (box.Height - face.Height) * 0.5f : box.Top + em * 0.26f;
        Lettering.Draw(_target, text, x, y, face, colour, scale);
    }

    // ---- small helpers -----------------------------------------------------

    private void PolyReset() => _polyN = 0;

    private void PolyAdd(float x, float y)
    {
        if (_polyN == _poly.Length) Array.Resize(ref _poly, _poly.Length * 2);
        _poly[_polyN++] = new PointF(x, y);
    }

    private void PolyFlush(Color colour, float width)
    {
        if (_polyN >= 2) _target.Polyline(_poly, _polyN, colour, width);
        _polyN = 0;
    }

    private PointF[] RunBuf(int n)
        => n < _runCache.Length ? _runCache[n] ??= new PointF[n] : new PointF[n];

    private void Set(int i, float x, float y) => _glyph[i] = new PointF(x, y);

    private void Rot(int i, float ox, float oy, float cos, float sin, float x, float y)
        => _glyph[i] = new PointF(ox + x * cos - y * sin, oy + x * sin + y * cos);

    private PointF[] Take(int n)
    {
        PointF[] buf = RunBuf(n);
        Array.Copy(_glyph, buf, n);
        return buf;
    }
}
