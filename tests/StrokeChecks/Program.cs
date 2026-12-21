using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using ScreenTranslate.WindowLab;
using Int32Rect = System.Windows.Int32Rect;

// A tiny fixed-width game font keeps every comparison independent of system fonts and DPI.
var font = new Dictionary<char, string>
{
    [' '] = "...../...../...../...../...../...../.....",
    ['A'] = ".###./#...#/#...#/#####/#...#/#...#/#...#",
    ['E'] = "#####/#..../#..../####./#..../#..../#####",
    ['F'] = "#####/#..../#..../####./#..../#..../#....",
    ['G'] = ".###./#...#/#..../#.###/#...#/#...#/.###.",
    ['T'] = "#####/..#../..#../..#../..#../..#../..#..",
    ['0'] = ".###./#...#/#..##/#.#.#/##..#/#...#/.###.",
    ['1'] = "..#../.##../..#../..#../..#../..#../.###.",
    ['8'] = ".###./#...#/#...#/.###./#...#/#...#/.###.",
    ['9'] = ".###./#...#/#...#/.####/....#/....#/.###.",
    ['日'] = "#####/#...#/#...#/#####/#...#/#...#/#####",
    ['目'] = "#####/#...#/#####/#...#/#####/#...#/#####"
};
const int scale = 4;
const string gate = "GATE 18";
var area = new Rectangle(-1700, 215, 320, 120);
int total = 0, failures = 0;

Bitmap Frame(string text, int x = 55, int y = 72, bool darkInk = false, bool pan = false)
{
    var frame = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppRgb);
    using var graphics = Graphics.FromImage(frame);
    var from = darkInk ? Color.WhiteSmoke : Color.MidnightBlue;
    var to = darkInk ? Color.LightYellow : Color.DarkSlateGray;
    using var sky = new LinearGradientBrush(new Rectangle(Point.Empty, frame.Size),
        pan ? to : from, pan ? from : to, 30f);
    graphics.FillRectangle(sky, 0, 0, area.Width, area.Height);
    // Bright objects can move outside the subtitle without invalidating it.
    graphics.FillEllipse(Brushes.White, pan ? 160 : 20, 30, 16, 16);
    foreach (char ch in text)
    {
        var rows = font[ch].Split('/');
        for (int row = 0; row < rows.Length; row++)
            for (int col = 0; col < rows[row].Length; col++)
                if (rows[row][col] == '#')
                    graphics.FillRectangle(darkInk ? Brushes.Black : Brushes.White,
                        x + col * scale, y + row * scale, scale, scale);
        x += 6 * scale;
    }
    return frame;
}

GlyphStamp Read(string text, int x = 55, int y = 72, bool darkInk = false)
{
    using var image = Frame(text, x, y, darkInk);
    var box = new Int32Rect(area.X + x, area.Y + y, (text.Length * 6 - 1) * scale, 7 * scale);
    return new GlyphStamp(image, area, box);
}

void Check(string name, GlyphStamp stamp, Bitmap next, bool expected)
{
    total++;
    using (next)
    {
        if (stamp.Matches(next) == expected) return;
        failures++;
        Console.Error.WriteLine($"FAIL {name}: expected match={expected}");
    }
}

var first = Read(gate);
Check("negative monitor origin", first, Frame(gate), true);
Check("moving background", first, Frame(gate, pan: true), true);
var noisy = Frame(gate, pan: true);
noisy.SetPixel(86, 76, Color.White);
noisy.SetPixel(153, 80, Color.White);
Check("isolated bright pixels", first, noisy, true);
Check("changed Latin letter", first, Frame("FATE 18"), false);
Check("changed digit", first, Frame("GATE 10"), false);
Check("similar digit 8 to 9", first, Frame("GATE 19"), false);
Check("similar digit at start", Read("8 GATE 1"), Frame("9 GATE 1"), false);
Check("similar dark digit inside long line", Read("GATE 18 AT 1", 12, 65, true),
    Frame("GATE 19 AT 1", 12, 65, true), false);
Check("one changed CJK glyph", Read("日日"), Frame("日目"), false);
Check("disappeared", first, Frame(""), false);
Check("inverse colours", first, Frame(gate, darkInk: true), false);
Check("dark ink on moving light surface", Read(gate, darkInk: true), Frame(gate, darkInk: true, pan: true), true);
Check("moved off old position", first, Frame(gate, 125, 1), false);
Check("reacquired new position", Read(gate, 125, 1), Frame(gate, 125, 1), true);
foreach (var (x, y) in new[] { (-8, -3), (170, 99) })
{
    var clipped = Read(gate, x, y);
    Check($"clipped at {x},{y}", clipped, Frame(gate, x, y), true);
    Check($"removed at {x},{y}", clipped, Frame(""), false);
}
Check("outside client area", Read(gate, area.Width + 100), Frame(gate), false);
Check("empty rectangle of ink", Read("   "), Frame(""), false);

Console.WriteLine($"{total - failures}/{total} stroke checks passed");
return failures == 0 ? 0 : 1;
