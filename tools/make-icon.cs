#:package Svg.Skia@5.2.5
// Regenerates the app's icon images from Assets\Dogear.svg: a lemon note with its bottom-left corner folded (a dog-ear)
// on a tilted peach note.
//   Assets\Dogear.ico      the app icon (16-256 px), each size drawn from the SVG itself (not shrunk from 256 px)
//   Assets\Dogear.png      the same picture at 256 px, shown when the notes list is empty
//   Assets\DogearNote.png  the front note on its own at 128 px, shown when the Trash is empty
// The SVG leaves a wide margin around the drawing, which makes the icon look small next to other apps, so the drawing
// is enlarged to fill its square. At 32 px and below (taskbar, Start, title bar) the crop is tighter still: the drop
// shadow is too small to see there, so the two notes fill the square edge to edge.
// Usage (from the repository folder): dotnet run --file tools/make-icon.cs
using System.Text.RegularExpressions;
using SkiaSharp;
using Svg.Skia;

var root = Directory.GetCurrentDirectory();
var assets = Path.Combine(root, "Assets");
var source = File.ReadAllText(Path.Combine(assets, "Dogear.svg"));

// The two notes cover about (36,24)-(232,220) of the 256 x 256 viewBox; with the drop shadow, (30,24)-(238,232).
using var full = Load(source);
// The front note alone covers about (34,36)-(222,232), drop shadow included.
var frontOnly = Regex.Replace(source, @"<g filter=""url\(#elev\)"">\s*<rect[^>]*rotate\(9 134 122\)""\s*/>\s*</g>", "");
if (frontOnly == source) throw new InvalidOperationException("Couldn't find the back note in Dogear.svg");
using var note = Load(frontOnly);

int[] sizes = { 16, 20, 24, 32, 48, 64, 256 };
var images = sizes.Select(s => s <= 32 ? Render(full, s, 36, 24, 232, 220) : Render(full, s, 30, 24, 238, 232)).ToList();
WriteIco(Path.Combine(assets, "Dogear.ico"), images);
File.WriteAllBytes(Path.Combine(assets, "Dogear.png"), Png(images[^1]));
using (var trashNote = Render(note, 128, 34, 36, 222, 232)) File.WriteAllBytes(Path.Combine(assets, "DogearNote.png"), Png(trashNote));
foreach (var image in images) image.Dispose();
Console.WriteLine($"wrote Dogear.ico, Dogear.png and DogearNote.png in {assets}");

static SKSvg Load(string svgText)
{
    var svg = new SKSvg();
    using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(svgText));
    if (svg.Load(stream) is null) throw new InvalidOperationException("Can't read the SVG");
    return svg;
}

// Draws the SVG area (x0,y0)-(x1,y1) centred in a size x size square.
static SKBitmap Render(SKSvg svg, int size, float x0, float y0, float x1, float y1)
{
    var bitmap = new SKBitmap(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Unpremul));
    using var canvas = new SKCanvas(bitmap);
    canvas.Clear(SKColors.Transparent);
    float scale = size / Math.Max(x1 - x0, y1 - y0);
    canvas.Translate(size / 2f, size / 2f);
    canvas.Scale(scale);
    canvas.Translate(-(x0 + x1) / 2, -(y0 + y1) / 2);
    canvas.DrawPicture(svg.Picture);
    return bitmap;
}

static byte[] Png(SKBitmap bitmap)
{
    using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
    return png.ToArray();
}

// Classic icon entry: a 32-bit BGRA bitmap (rows bottom-up) plus an empty 1-bit AND mask.
static byte[] Dib(SKBitmap bitmap)
{
    int n = bitmap.Width, maskStride = (n + 31) / 32 * 4;
    using var ms = new MemoryStream();
    using var w = new BinaryWriter(ms);
    w.Write(40); w.Write(n); w.Write(n * 2); w.Write((short)1); w.Write((short)32);
    w.Write(0); w.Write(n * n * 4 + maskStride * n); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
    var pixels = bitmap.Bytes; // BGRA, unpremultiplied, top-down
    for (int y = n - 1; y >= 0; y--) w.Write(pixels, y * n * 4, n * 4);
    w.Write(new byte[maskStride * n]);
    return ms.ToArray();
}

// ICO file: bitmap entries below 256 px and a PNG entry at 256 px, the layout every part of Windows reads.
static void WriteIco(string path, List<SKBitmap> images)
{
    var data = images.Select(b => b.Width >= 256 ? Png(b) : Dib(b)).ToList();
    using var w = new BinaryWriter(File.Create(path));
    w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)images.Count);
    int offset = 6 + 16 * images.Count;
    for (int i = 0; i < images.Count; i++)
    {
        byte dim = (byte)(images[i].Width >= 256 ? 0 : images[i].Width);
        w.Write(dim); w.Write(dim); w.Write((byte)0); w.Write((byte)0);
        w.Write((ushort)1); w.Write((ushort)32);
        w.Write((uint)data[i].Length); w.Write((uint)offset);
        offset += data[i].Length;
    }
    foreach (var d in data) w.Write(d);
}
