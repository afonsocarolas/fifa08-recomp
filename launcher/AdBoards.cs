using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Fifa08Launcher;

/// <summary>
/// The player's own picture on the stadium ad boards. Each
/// data/sceneassets/adboard/adboard_N.rx2 holds one 512x512 DXT1 texture of 8
/// ad strips (512x64 each) that the boards scroll through; every strip gets
/// the picture. The copies go in data7.
/// </summary>
public static class AdBoards
{
    static bool IsAdBoard(string name) =>
        name.StartsWith("data/sceneassets/adboard/adboard_", StringComparison.OrdinalIgnoreCase) &&
        name.EndsWith(".rx2", StringComparison.OrdinalIgnoreCase);

    /// <summary>"christmas" instead of a picture: festive boards drawn here.</summary>
    public const string Christmas = "christmas";

    static readonly (string text, Color back, Color fore)[] ChristmasAds =
    {
        ("MERRY CHRISTMAS", Color.FromRgb(190, 20, 30), Colors.White),
        ("FELIZ NATAL", Color.FromRgb(20, 110, 50), Color.FromRgb(255, 210, 80)),
        ("HAPPY HOLIDAYS", Colors.White, Color.FromRgb(190, 20, 30)),
        ("HO HO HO!", Color.FromRgb(190, 20, 30), Color.FromRgb(255, 210, 80)),
        ("SEASON'S GREETINGS", Color.FromRgb(20, 110, 50), Colors.White),
        ("FIFA 08 RECOMP", Color.FromRgb(15, 30, 70), Color.FromRgb(255, 210, 80)),
        ("BOAS FESTAS", Colors.White, Color.FromRgb(20, 110, 50)),
        ("HAPPY NEW YEAR", Color.FromRgb(15, 30, 70), Colors.White),
    };

    static BitmapSource ChristmasBoard()
    {
        var visual = new DrawingVisual();
        var face = new Typeface(new FontFamily("Arial Black"), FontStyles.Normal, FontWeights.Black, FontStretches.Normal);
        using (var dc = visual.RenderOpen())
            for (int i = 0; i < 8; i++)
            {
                var (text, back, fore) = ChristmasAds[i];
                dc.DrawRectangle(new SolidColorBrush(back), null, new Rect(0, i * 64, 512, 64));
                var ft = new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture,
                                           FlowDirection.LeftToRight, face, 40, new SolidColorBrush(fore), 1.0);
                if (ft.Width > 480)
                    ft.SetFontSize(40 * 480 / ft.Width);
                dc.DrawText(ft, new Point((512 - ft.Width) / 2, i * 64 + (64 - ft.Height) / 2));
                // a few snowflakes
                var flake = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255));
                for (int k = 0; k < 6; k++)
                    dc.DrawEllipse(flake, null, new Point((k * 97 + i * 41) % 512, i * 64 + (k * 23 + i * 7) % 60 + 2), 2.2, 2.2);
            }
        var target = new RenderTargetBitmap(512, 512, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();
        return target;
    }

    /// <summary>"games" instead of a picture: Olympic-style boards drawn here.</summary>
    public const string Games = "games";

    // The five ring colours: blue, yellow, black, green, red.
    static readonly Color[] RingColors =
    {
        Color.FromRgb(0, 129, 200), Color.FromRgb(252, 177, 49), Color.FromRgb(20, 20, 20),
        Color.FromRgb(0, 166, 81), Color.FromRgb(238, 51, 78),
    };

    static readonly (string text, Color back, Color fore)[] GamesAds =
    {
        ("SUMMER GAMES", Colors.White, Color.FromRgb(0, 129, 200)),
        ("GO FOR GOLD", Color.FromRgb(0, 129, 200), Color.FromRgb(252, 177, 49)),
        ("FOOTBALL TOURNAMENT", Colors.White, Color.FromRgb(20, 20, 20)),
        ("GOLD  SILVER  BRONZE", Color.FromRgb(20, 20, 20), Color.FromRgb(252, 177, 49)),
        ("FAIR PLAY", Colors.White, Color.FromRgb(0, 166, 81)),
        ("FASTER HIGHER STRONGER", Color.FromRgb(0, 166, 81), Colors.White),
        ("LET THE GAMES BEGIN", Colors.White, Color.FromRgb(238, 51, 78)),
        ("FIFA 08 RECOMP", Color.FromRgb(238, 51, 78), Colors.White),
    };

    static BitmapSource GamesBoard()
    {
        var visual = new DrawingVisual();
        var face = new Typeface(new FontFamily("Arial Black"), FontStyles.Normal, FontWeights.Black, FontStretches.Normal);
        using (var dc = visual.RenderOpen())
            for (int i = 0; i < 8; i++)
            {
                var (text, back, fore) = GamesAds[i];
                dc.DrawRectangle(new SolidColorBrush(back), null, new Rect(0, i * 64, 512, 64));
                // five coloured rings on the left, the text on the right
                for (int k = 0; k < 5; k++)
                {
                    var ring = RingColors[k] == back ? Colors.White : RingColors[k];
                    dc.DrawEllipse(null, new Pen(new SolidColorBrush(ring), 3.5),
                                   new Point(18 + k * 17, i * 64 + (k % 2 == 0 ? 26 : 38)), 9, 9);
                }
                var ft = new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture,
                                           FlowDirection.LeftToRight, face, 34, new SolidColorBrush(fore), 1.0);
                if (ft.Width > 380)
                    ft.SetFontSize(34 * 380 / ft.Width);
                dc.DrawText(ft, new Point(120 + (380 - ft.Width) / 2, i * 64 + (64 - ft.Height) / 2));
            }
        var target = new RenderTargetBitmap(512, 512, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();
        return target;
    }

    /// <summary>Animated boards: "anim:ball" (drawn here) or "anim:" + a GIF. The 8 strips are the
    /// frames of a flip-book that the game plays (--ad_anim).</summary>
    public const string AnimPrefix = "anim:";
    public const string AnimBall = AnimPrefix + "ball";

    public static bool IsAnimated(string picture) => picture.StartsWith(AnimPrefix, StringComparison.Ordinal);

    static bool IsBuiltIn(string picture) => picture == Christmas || picture == Games || picture == AnimBall || IsSponsors(picture);

    /// <summary>"sponsors:" + names split by commas: the player's own sponsors, one per strip.</summary>
    public const string SponsorPrefix = "sponsors:";

    public static bool IsSponsors(string picture) => picture.StartsWith(SponsorPrefix, StringComparison.Ordinal);

    static readonly (Color back, Color fore)[] SponsorColors =
    {
        (Color.FromRgb(210, 22, 45), Colors.White),
        (Color.FromRgb(15, 30, 70), Color.FromRgb(255, 210, 80)),
        (Colors.White, Color.FromRgb(20, 90, 170)),
        (Color.FromRgb(20, 110, 50), Colors.White),
        (Color.FromRgb(255, 200, 40), Color.FromRgb(20, 20, 20)),
        (Color.FromRgb(20, 20, 20), Colors.White),
        (Color.FromRgb(240, 110, 20), Colors.White),
        (Color.FromRgb(110, 40, 150), Colors.White),
    };

    /// <summary>The names typed in the launcher, one per strip (repeated to fill all 8).</summary>
    static BitmapSource SponsorBoard(string picture)
    {
        var names = new List<string>();
        foreach (var n in picture.Substring(SponsorPrefix.Length).Split(','))
            if (n.Trim().Length > 0)
                names.Add(n.Trim());
        if (names.Count == 0)
            names.Add("FIFA 08 RECOMP");
        var visual = new DrawingVisual();
        var face = new Typeface(new FontFamily("Arial Black"), FontStyles.Normal, FontWeights.Black, FontStretches.Normal);
        using (var dc = visual.RenderOpen())
            for (int i = 0; i < 8; i++)
            {
                var (back, fore) = SponsorColors[i % SponsorColors.Length];
                dc.DrawRectangle(new SolidColorBrush(back), null, new Rect(0, i * 64, 512, 64));
                var ft = new FormattedText(names[i % names.Count], System.Globalization.CultureInfo.CurrentCulture,
                                           FlowDirection.LeftToRight, face, 40, new SolidColorBrush(fore), 1.0);
                if (ft.Width > 480)
                    ft.SetFontSize(40 * 480 / ft.Width);
                dc.DrawText(ft, new Point((512 - ft.Width) / 2, i * 64 + (64 - ft.Height) / 2));
            }
        var target = new RenderTargetBitmap(512, 512, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();
        return target;
    }

    /// <summary>The whole board (8 ads) for the launcher's preview: the game's own one when the
    /// picture is empty. Null if it can't be read.</summary>
    public static BitmapSource? Preview(string? dataFolder, string picture)
    {
        try
        {
            if (picture.Length > 0)
                return Strips(picture);
            if (dataFolder == null)
                return null;
            for (int n = 0; n <= 6; n++)
            {
                string big = Path.Combine(dataFolder, $"data{n}.big");
                if (!File.Exists(big))
                    continue;
                foreach (var e in BigArchive.Entries(big))
                    if (IsAdBoard(e.Name))
                        return NetTexture.Decode(BigArchive.Read(big, e));
            }
        }
        catch (Exception)
        {
            // no preview
        }
        return null;
    }

    /// <summary>8 frames of footballs bouncing along under "FIFA 08 RECOMP".</summary>
    static BitmapSource BallBoard()
    {
        var visual = new DrawingVisual();
        var face = new Typeface(new FontFamily("Arial Black"), FontStyles.Normal, FontWeights.Black, FontStretches.Normal);
        var back = new SolidColorBrush(Color.FromRgb(15, 30, 70));
        var gold = new SolidColorBrush(Color.FromRgb(255, 210, 80));
        var outline = new Pen(Brushes.Black, 1.5);
        using (var dc = visual.RenderOpen())
            for (int k = 0; k < 8; k++)
            {
                double top = k * 64;
                dc.DrawRectangle(back, null, new Rect(0, top, 512, 64));
                dc.PushClip(new RectangleGeometry(new Rect(0, top, 512, 64)));
                // 5 balls 128 px apart moving 16 px a frame: after 8 frames it loops.
                double bounce = Math.Sin(Math.PI * k / 8);
                for (int b = -1; b < 4; b++)
                {
                    var c = new Point(b * 128 + k * 16 + 40, top + 50 - 34 * bounce);
                    dc.DrawEllipse(Brushes.White, outline, c, 11, 11);
                    double a = k * Math.PI / 4;  // rolling
                    dc.DrawEllipse(Brushes.Black, null, new Point(c.X + 5 * Math.Cos(a), c.Y + 5 * Math.Sin(a)), 4, 4);
                    dc.DrawEllipse(Brushes.Black, null, new Point(c.X - 5 * Math.Cos(a), c.Y - 5 * Math.Sin(a)), 3, 3);
                }
                dc.Pop();
                var ft = new FormattedText("FIFA 08 RECOMP", System.Globalization.CultureInfo.InvariantCulture,
                                           FlowDirection.LeftToRight, face, 30, gold, 1.0);
                dc.DrawGeometry(gold, new Pen(Brushes.Black, 2), ft.BuildGeometry(new Point((512 - ft.Width) / 2, top + 2)));
            }
        var target = new RenderTargetBitmap(512, 512, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();
        return target;
    }

    /// <summary>8 frames spread over the GIF, each frame drawn on the ones before it like a GIF player.</summary>
    static BitmapSource GifBoard(string path)
    {
        var decoder = new GifBitmapDecoder(new Uri(path), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        int count = decoder.Frames.Count;
        int width = decoder.Frames[0].PixelWidth, height = decoder.Frames[0].PixelHeight;
        if (decoder.Metadata is BitmapMetadata meta)
        {
            if (meta.GetQuery("/logscrdesc/Width") is ushort w) width = w;
            if (meta.GetQuery("/logscrdesc/Height") is ushort h) height = h;
        }
        var canvas = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        var whole = new BitmapSource[count];
        for (int i = 0; i < count; i++)
        {
            var frame = decoder.Frames[i];
            double left = 0, top = 0;
            if (frame.Metadata is BitmapMetadata fm)
            {
                if (fm.GetQuery("/imgdesc/Left") is ushort l) left = l;
                if (fm.GetQuery("/imgdesc/Top") is ushort t) top = t;
            }
            var v = new DrawingVisual();
            using (var dc = v.RenderOpen())
                dc.DrawImage(frame, new Rect(left, top, frame.PixelWidth, frame.PixelHeight));
            canvas.Render(v);
            var copy = new WriteableBitmap(canvas);
            copy.Freeze();
            whole[i] = copy;
        }
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            for (int k = 0; k < 8; k++)
                dc.DrawImage(whole[k * count / 8], new Rect(0, k * 64, 512, 64));
        var target = new RenderTargetBitmap(512, 512, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();
        return target;
    }

    /// <summary>8 strips of the picture, 512 x 512.</summary>
    static BitmapSource Strips(string picturePath)
    {
        if (picturePath == Christmas)
            return ChristmasBoard();
        if (picturePath == Games)
            return GamesBoard();
        if (picturePath == AnimBall)
            return BallBoard();
        if (IsSponsors(picturePath))
            return SponsorBoard(picturePath);
        if (IsAnimated(picturePath))
            return GifBoard(picturePath.Substring(AnimPrefix.Length));
        var picture = new BitmapImage();
        picture.BeginInit();
        picture.CacheOption = BitmapCacheOption.OnLoad;
        picture.UriSource = new Uri(picturePath);
        picture.EndInit();
        picture.Freeze();
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            // A squarish picture is a whole board (8 ads, like the game's own);
            // a wide one is one ad, put on every strip.
            if (picture.PixelWidth < picture.PixelHeight * 2)
                dc.DrawImage(picture, new Rect(0, 0, 512, 512));
            else
                for (int i = 0; i < 8; i++)
                    dc.DrawImage(picture, new Rect(0, i * 64, 512, 64));
        }
        var target = new RenderTargetBitmap(512, 512, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();
        return target;
    }

    /// <summary>Puts the picture on every ad board (empty path removes them again), keeping other files.</summary>
    public static void WriteMod(string dataFolder, string picturePath)
    {
        string path = Path.Combine(dataFolder, BigArchive.ModArchive);
        var files = new List<(string, byte[])>();
        if (File.Exists(path))
            foreach (var e in BigArchive.Entries(path))
                if (!IsAdBoard(e.Name))
                    files.Add((e.Name, BigArchive.Read(path, e)));
        if (picturePath.Length > 0)
        {
            if (!IsBuiltIn(picturePath) && !File.Exists(IsAnimated(picturePath) ? picturePath.Substring(AnimPrefix.Length) : picturePath))
                throw new FileNotFoundException("The ad board picture was not found: " + picturePath);
            var strips = Strips(picturePath);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int n = 0; n <= 6; n++)
            {
                string big = Path.Combine(dataFolder, $"data{n}.big");
                if (!File.Exists(big))
                    continue;
                foreach (var e in BigArchive.Entries(big))
                    if (IsAdBoard(e.Name) && seen.Add(e.Name))
                    {
                        try
                        {
                            files.Add((e.Name, NetTexture.Encode(BigArchive.Read(big, e), strips)));
                        }
                        catch (InvalidDataException)
                        {
                            // A board laid out differently keeps its own ads.
                        }
                    }
            }
        }
        if (files.Count == 0)
        {
            File.Delete(path);
            File.Delete(Path.ChangeExtension(path, ".bh"));
            return;
        }
        BigArchive.Write(path, files);
    }
}
