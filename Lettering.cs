namespace DefconSaver;

/// <summary>
/// The square block capitals the readouts and map labels are set in. Each letter is a five by
/// five pattern whose odd rows and columns are strokes and whose even ones are the gaps
/// between, so one drawing works at every size: the strokes keep one thickness and the gaps
/// take up the rest. Everything lands on whole pixels, which is what keeps it crisp when it is
/// nine pixels tall, and it draws the same on every platform because no font is involved.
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

    /// <summary>Whole-pixel dimensions for lettering of roughly the wanted cap height.</summary>
    public readonly struct Face
    {
        public readonly int Stroke, Rise, Run, Height, Width, Gap;

        public Face(float cap)
        {
            Stroke = Math.Max(1, (int)MathF.Round(cap * 0.18f));
            Rise = Math.Max(1, (int)MathF.Round((cap - 3 * Stroke) * 0.5f));
            Run = Math.Max(1, (int)MathF.Round((cap * 0.84f - 3 * Stroke) * 0.5f));
            Height = 3 * Stroke + 2 * Rise;
            Width = 3 * Stroke + 2 * Run;
            Gap = Math.Max(1, (int)MathF.Round(cap * 0.18f));
        }

        /// <summary>Where grid line <paramref name="i"/> falls, given the size of the gaps.</summary>
        public int At(int i, int gap) => (i + 1) / 2 * Stroke + i / 2 * gap;
    }

    private static int Advance(in Face f, char c)
    {
        if (c == ' ') return f.Width * 6 / 10 + f.Gap;
        if (c == Pad) return f.Width + f.Gap;
        Glyph g = c < 128 ? Glyphs[c] : null;
        return (g == null ? f.Width : g.Columns == 1 ? f.Stroke : f.Width) + f.Gap;
    }

    public static float Measure(string text, in Face f)
    {
        int w = 0;
        foreach (char c in text) w += Advance(f, char.ToUpperInvariant(c));
        return Math.Max(0, w - f.Gap);
    }

    /// <summary>
    /// Draws a line of text with its top left corner at the given point. The scale is for a
    /// layer of another size: the text is laid out at full size and shrunk as a whole, because
    /// rounding it afresh would leave its glow sitting beside it instead of behind it.
    /// </summary>
    public static void Draw(IDrawTarget target, string text, float x, float y, in Face f, Color colour,
                            float scale = 1f)
    {
        if (colour.A == 0) return;
        int px = (int)MathF.Round(x), py = (int)MathF.Round(y);
        foreach (char raw in text)
        {
            char c = char.ToUpperInvariant(raw);
            Glyph g = c < 128 ? Glyphs[c] : null;
            if (g != null)
                foreach (Cell r in g.Cells)
                {
                    int x0 = f.At(r.X0, f.Run), x1 = f.At(r.X1, f.Run);
                    int y0 = f.At(r.Y0, f.Rise), y1 = f.At(r.Y1, f.Rise);
                    target.FillRect(new RectangleF((px + x0) * scale, (py + y0) * scale,
                                                   (x1 - x0) * scale, (y1 - y0) * scale), colour);
                }
            px += Advance(f, c);
        }
    }
}
