namespace DefconSaver;

/// <summary>
/// The square block capitals the readouts and map labels are set in. Each letter is a five by
/// five pattern whose odd rows and columns are strokes and whose even ones are the gaps
/// between, so one drawing works at every size: the strokes keep one thickness and the gaps
/// take up the rest. The proportions are always whole pixels, which is what keeps it crisp when
/// it is nine pixels tall, and it draws the same on every platform because no font is involved.
/// </summary>
public static class Lettering
{
    /// <summary>A space as wide as a digit, for columns of figures that have to line up.</summary>
    public const char Pad = '\u2007';

    private static readonly Dictionary<char, string> Patterns = new()
    {
        ['A'] = "##### #...# ##### #...# #...#", ['B'] = "####. #..#. ##### #...# #####",
        ['C'] = "##### #.... #.... #.... #####", ['D'] = "####. #...# #...# #...# ####.",
        ['E'] = "##### #.... ####. #.... #####", ['F'] = "##### #.... ####. #.... #....",
        ['G'] = "##### #.... #.### #...# #####", ['H'] = "#...# #...# ##### #...# #...#",
        ['I'] = "# # # # #",                     ['J'] = "....# ....# ....# #...# #####",
        ['K'] = "#...# #..#. ###.. #..#. #...#", ['L'] = "#.... #.... #.... #.... #####",
        ['M'] = "##### #.#.# #.#.# #...# #...#", ['N'] = "#...# ##..# #.#.# #..## #...#",
        ['O'] = "##### #...# #...# #...# #####", ['P'] = "##### #...# ##### #.... #....",
        ['Q'] = "##### #...# #...# #...# ##### ...#.", ['R'] = "##### #...# ##### #..#. #...#",
        ['S'] = "##### #.... ##### ....# #####", ['T'] = "##### ..#.. ..#.. ..#.. ..#..",
        ['U'] = "#...# #...# #...# #...# #####", ['V'] = "#...# #...# #...# .#.#. ..#..",
        ['W'] = "#...# #...# #.#.# #.#.# #####", ['X'] = "#...# .#.#. ..#.. .#.#. #...#",
        ['Y'] = "#...# #...# ##### ..#.. ..#..", ['Z'] = "##### ...#. ..#.. .#... #####",
        ['0'] = "##### #...# #.#.# #...# #####", ['1'] = "###.. ..#.. ..#.. ..#.. #####",
        ['2'] = "##### ....# ##### #.... #####", ['3'] = "##### ....# .#### ....# #####",
        ['4'] = "#...# #...# ##### ....# ....#", ['5'] = "##### #.... ##### ....# #####",
        ['6'] = "##### #.... ##### #...# #####", ['7'] = "##### ....# ....# ....# ....#",
        ['8'] = "##### #...# ##### #...# #####", ['9'] = "##### #...# ##### ....# #####",
        ['-'] = "..... ..... .###. ..... .....", ['+'] = "..... ..#.. .###. ..#.. .....",
        ['.'] = ". . . . #", [','] = ". . . . # #", [':'] = ". # . # .", ['\''] = "# # . . .",
        ['/'] = "....# ...#. ..#.. .#... #....",
    };

    /// <summary>A block of cells: first column, first row, one past the last of each.</summary>
    private readonly record struct Cell(byte X0, byte Y0, byte X1, byte Y1);

    private sealed class Glyph { public Cell[] Cells; public int Columns; }

    private static readonly Glyph[] Glyphs = Build();

    private static Glyph[] Build()
    {
        var all = new Glyph[128];
        foreach ((char c, string pattern) in Patterns)
        {
            string[] rows = pattern.Split(' ');
            int w = rows[0].Length;
            int h = rows.Length;         // a comma, and the tail of a Q, hang a row below the line
            var used = new bool[w, h];
            var cells = new List<Cell>();

            // Greedy rectangles that never overlap. A letter is often drawn part transparent,
            // and any cell covered twice would show up as a darker patch.
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (rows[y][x] != '#' || used[x, y]) continue;
                    int x1 = x;
                    while (x1 < w && rows[y][x1] == '#' && !used[x1, y]) x1++;
                    int y1 = y + 1;
                    while (y1 < h && Enumerable.Range(x, x1 - x).All(i => rows[y1][i] == '#' && !used[i, y1])) y1++;
                    for (int i = x; i < x1; i++)
                        for (int j = y; j < y1; j++) used[i, j] = true;
                    cells.Add(new Cell((byte)x, (byte)y, (byte)x1, (byte)y1));
                }
            all[c] = new Glyph { Cells = cells.ToArray(), Columns = w };
        }
        return all;
    }

    /// <summary>
    /// Dimensions for lettering of roughly the wanted cap height, all in whole pixels unless it
    /// is to move.
    /// </summary>
    /// <remarks>
    /// Lettering that moves has strokes half a pixel thicker, and is that much larger. A stroke of
    /// a whole number of pixels is sharp when it lines up with the screen and washed out when it
    /// falls between, so it would flicker as it slid along; at a pixel and a half it stays even.
    /// </remarks>
    public readonly struct Face
    {
        public readonly float Stroke, Rise, Run, Height, Width, Gap;

        public Face(float cap, bool moving = false)
        {
            Stroke = Math.Max(1f, MathF.Round(cap * 0.18f));
            Rise = Math.Max(1f, MathF.Round((cap - 3f * Stroke) * 0.5f));
            Run = Math.Max(1f, MathF.Round((cap * 0.84f - 3f * Stroke) * 0.5f));
            if (moving) Stroke += 0.5f;
            Height = 3f * Stroke + 2f * Rise;
            Width = 3f * Stroke + 2f * Run;
            Gap = Math.Max(1f, MathF.Round(cap * 0.18f));
        }

        /// <summary>Where grid line <paramref name="i"/> falls, given the size of the gaps.</summary>
        public float At(int i, float gap) => (i + 1) / 2 * Stroke + i / 2 * gap;
    }

    private static float Advance(in Face f, char c)
    {
        if (c == ' ') return MathF.Floor(f.Width * 6f / 10f) + f.Gap;
        if (c == Pad) return f.Width + f.Gap;
        Glyph g = c < 128 ? Glyphs[c] : null;
        return (g == null ? f.Width : g.Columns == 1 ? f.Stroke : f.Width) + f.Gap;
    }

    public static float Measure(string text, in Face f)
    {
        float w = 0f;
        foreach (char c in text) w += Advance(f, char.ToUpperInvariant(c));
        return Math.Max(0f, w - f.Gap);
    }

    /// <summary>
    /// Draws a line of text on whole pixels, with its top left corner at the given point. The
    /// scale is for a layer of another size: the text is laid out at full size and shrunk as a
    /// whole, because rounding it afresh would leave its glow beside it instead of behind it.
    /// </summary>
    public static void Draw(IDrawTarget target, string text, float x, float y, in Face f, Color colour,
                            float scale = 1f)
    {
        if (colour.A == 0) return;
        float px = MathF.Round(x), py = MathF.Round(y);
        foreach (RectangleF r in Lay(text, f))
            target.FillRect(new RectangleF((px + r.X) * scale, (py + r.Y) * scale,
                                           r.Width * scale, r.Height * scale), colour);
    }

    // One per thread, because on the software path each monitor is drawn on its own.
    [ThreadStatic] private static Dictionary<(string, float, float, float, float), RectShape> _moving;

    /// <summary>
    /// Draws a line of text exactly where it is asked for, between pixels if need be. For
    /// anything fixed to the globe: that turns by a fraction of a pixel a frame, so text held to
    /// whole pixels stands still for a few frames and then jumps. Wants a face made for moving.
    /// </summary>
    public static void DrawMoving(IDrawTarget target, string text, float x, float y, in Face f, Color colour)
    {
        if (colour.A == 0) return;
        _moving ??= new();
        var key = (text, f.Stroke, f.Rise, f.Run, f.Gap);
        if (!_moving.TryGetValue(key, out RectShape shape))
        {
            if (_moving.Count >= 256) _moving.Clear();
            _moving[key] = shape = new RectShape(Lay(text, f).ToArray());
        }
        target.FillShape(shape, x, y, colour);
    }

    /// <summary>The rectangles a line of text is made of.</summary>
    private static IEnumerable<RectangleF> Lay(string text, Face f)
    {
        float x = 0f;
        foreach (char raw in text)
        {
            char c = char.ToUpperInvariant(raw);
            Glyph g = c < 128 ? Glyphs[c] : null;
            if (g != null)
                foreach (Cell r in g.Cells)
                {
                    float x0 = x + f.At(r.X0, f.Run), x1 = x + f.At(r.X1, f.Run);
                    float y0 = f.At(r.Y0, f.Rise), y1 = f.At(r.Y1, f.Rise);
                    yield return new RectangleF(x0, y0, x1 - x0, y1 - y0);
                }
            x += Advance(f, c);
        }
    }
}
