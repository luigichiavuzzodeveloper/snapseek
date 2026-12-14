using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;

// Renders assets/logo.svg into a multi-size app.ico and a 256 px PNG.
// Supports exactly the SVG subset the logo uses: rect (rx, solid or linear-gradient fill),
// path (stroke, M/H/V/A/L commands), circle, and <g> with inherited stroke attributes.
// Usage: dotnet run --project tools/Snapseek.IconGen -- assets/logo.svg assets
internal static class Program
{
    private static readonly int[] IconSizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };

    [STAThread]
    private static int Main(string[] args)
    {
        var svgPath = args.Length > 0 ? args[0] : Path.Combine("assets", "logo.svg");
        var outputDirectory = args.Length > 1 ? args[1] : "assets";
        var svg = XDocument.Load(svgPath);
        var drawing = SvgDrawing.Build(svg);

        var images = IconSizes.Select(size => (size, Png: Render(drawing, size))).ToList();
        Directory.CreateDirectory(outputDirectory);
        File.WriteAllBytes(Path.Combine(outputDirectory, "logo-256.png"), images.Last().Png);
        WriteIco(Path.Combine(outputDirectory, "app.ico"), images);
        Console.WriteLine($"Wrote app.ico ({string.Join(", ", IconSizes)} px) and logo-256.png to {outputDirectory}");
        return 0;
    }

    private static byte[] Render(Drawing drawing, int size)
    {
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            var scale = size / 256.0;
            context.PushTransform(new ScaleTransform(scale, scale));
            context.DrawDrawing(drawing);
        }

        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>ICO with PNG-compressed images (supported since Windows Vista).</summary>
    private static void WriteIco(string path, IReadOnlyList<(int Size, byte[] Png)> images)
    {
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write((short)0);
        writer.Write((short)1);
        writer.Write((short)images.Count);
        var offset = 6 + (16 * images.Count);
        foreach (var (size, png) in images)
        {
            writer.Write((byte)(size >= 256 ? 0 : size));
            writer.Write((byte)(size >= 256 ? 0 : size));
            writer.Write((byte)0);
            writer.Write((byte)0);
            writer.Write((short)1);
            writer.Write((short)32);
            writer.Write(png.Length);
            writer.Write(offset);
            offset += png.Length;
        }

        foreach (var (_, png) in images)
        {
            writer.Write(png);
        }
    }
}

internal static class SvgDrawing
{
    private static readonly XNamespace Ns = "http://www.w3.org/2000/svg";

    public static Drawing Build(XDocument svg)
    {
        var root = svg.Root ?? throw new InvalidDataException("Empty SVG");
        var gradients = root.Descendants(Ns + "linearGradient").ToDictionary(g => (string)g.Attribute("id")!, ParseGradient);
        var group = new DrawingGroup();
        Walk(root, group, new Dictionary<string, string>(), gradients);
        group.Freeze();
        return group;
    }

    private static void Walk(XElement element, DrawingGroup group, Dictionary<string, string> inherited, Dictionary<string, Brush> gradients)
    {
        foreach (var child in element.Elements())
        {
            var attributes = new Dictionary<string, string>(inherited);
            foreach (var attribute in child.Attributes())
            {
                attributes[attribute.Name.LocalName] = attribute.Value;
            }

            switch (child.Name.LocalName)
            {
                case "g":
                    Walk(child, group, attributes, gradients);
                    break;
                case "rect":
                    var rx = Number(attributes, "rx");
                    Add(group, new RectangleGeometry(new Rect(Number(attributes, "x"), Number(attributes, "y"), Number(attributes, "width"), Number(attributes, "height")), rx, rx), attributes, gradients);
                    break;
                case "circle":
                    var r = Number(attributes, "r");
                    Add(group, new EllipseGeometry(new Point(Number(attributes, "cx"), Number(attributes, "cy")), r, r), attributes, gradients);
                    break;
                case "path":
                    Add(group, Geometry.Parse(attributes["d"]), attributes, gradients);
                    break;
            }
        }
    }

    private static void Add(DrawingGroup group, Geometry geometry, Dictionary<string, string> attributes, Dictionary<string, Brush> gradients)
    {
        var fill = ParsePaint(attributes.GetValueOrDefault("fill", "#000000"), gradients);
        Pen? pen = null;
        if (ParsePaint(attributes.GetValueOrDefault("stroke", "none"), gradients) is { } stroke)
        {
            var cap = attributes.GetValueOrDefault("stroke-linecap") == "round" ? PenLineCap.Round : PenLineCap.Flat;
            pen = new Pen(stroke, Number(attributes, "stroke-width", 1))
            {
                StartLineCap = cap,
                EndLineCap = cap,
                LineJoin = attributes.GetValueOrDefault("stroke-linejoin") == "round" ? PenLineJoin.Round : PenLineJoin.Miter,
            };
        }

        group.Children.Add(new GeometryDrawing(fill, pen, geometry));
    }

    private static Brush? ParsePaint(string value, Dictionary<string, Brush> gradients)
    {
        if (value == "none")
        {
            return null;
        }

        if (value.StartsWith("url(#", StringComparison.Ordinal))
        {
            return gradients[value[5..^1]];
        }

        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
    }

    private static Brush ParseGradient(XElement element)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(Number(element, "x1"), Number(element, "y1")),
            EndPoint = new Point(Number(element, "x2", 1), Number(element, "y2")),
        };
        foreach (var stop in element.Elements(Ns + "stop"))
        {
            brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString((string)stop.Attribute("stop-color")!), Number(stop, "offset")));
        }

        return brush;
    }

    private static double Number(Dictionary<string, string> attributes, string name, double fallback = 0) =>
        attributes.TryGetValue(name, out var text) ? double.Parse(text, CultureInfo.InvariantCulture) : fallback;

    private static double Number(XElement element, string name, double fallback = 0) =>
        element.Attribute(name) is { } attribute ? double.Parse(attribute.Value, CultureInfo.InvariantCulture) : fallback;
}
