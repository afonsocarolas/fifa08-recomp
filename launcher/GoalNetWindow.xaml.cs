using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace Fifa08Launcher;

/// <summary>
/// Picks the goal net size and shape for every match. FIFA 08 ignores the
/// stadium table's net fields and builds all nets from numbers in its code, so
/// the values are saved in the launcher settings and passed to the game as
/// --goalnet_* flags (see game/src/goalnet_patch.h).
/// </summary>
public partial class GoalNetWindow : Window
{
    /// <summary>One net value: its range and its original size, in centimetres.</summary>
    public sealed record Limit(string Name, int Original, int Min, int Max);

    public static readonly Limit WidthLimit = new("Width", 744, 300, 1500);
    public static readonly Limit HeightLimit = new("Height", 250, 150, 400);
    public static readonly Limit DepthLimit = new("Depth", 229, 50, 800);
    public static readonly Limit RoofLimit = new("Roof", 198, 30, 800);
    public static readonly Limit PoleHeightLimit = new("Pole height", 91, 10, 300);
    public static readonly Limit PoleBackLimit = new("Pole distance", 61, 10, 300);
    public static readonly Limit LiftLimit = new("Back lift", 0, -180, 250);  // negative: the roof slopes down

    /// <summary>The net being edited, in centimetres. The roof never reaches past the depth.</summary>
    public sealed class NetSize : INotifyPropertyChanged
    {
        int width = WidthLimit.Original, height = HeightLimit.Original, depth = DepthLimit.Original,
            roof = RoofLimit.Original, poleHeight = PoleHeightLimit.Original, poleBack = PoleBackLimit.Original,
            lift = LiftLimit.Original;
        public int Width { get => width; set => Set(ref width, Clamp(value, WidthLimit)); }
        public int Height { get => height; set => Set(ref height, Clamp(value, HeightLimit)); }
        public int Depth
        {
            get => depth;
            set
            {
                Set(ref depth, Clamp(value, DepthLimit));
            }
        }
        /// <summary>How far back the roof goes; the back then slopes down to the depth (inward when
        /// the roof reaches further than the depth, like a box net).</summary>
        public int Roof { get => roof; set => Set(ref roof, Clamp(value, RoofLimit)); }
        /// <summary>Support poles: height above the crossbar.</summary>
        public int PoleHeight { get => poleHeight; set => Set(ref poleHeight, Clamp(value, PoleHeightLimit)); }
        /// <summary>Support poles: distance behind the bottom of the net.</summary>
        public int PoleBack { get => poleBack; set => Set(ref poleBack, Clamp(value, PoleBackLimit)); }
        /// <summary>Box net: how far the top-back is raised above the crossbar (0 = flat roof).</summary>
        public int Lift { get => lift; set => Set(ref lift, Clamp(value, LiftLimit)); }

        static int Clamp(int value, Limit limit) => Math.Clamp(value, limit.Min, limit.Max);

        public event PropertyChangedEventHandler? PropertyChanged;
        void Set(ref int field, int value, [CallerMemberName] string? name = null)
        {
            if (field == value)
                return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    /// <summary>Built-in net styles: width, height, depth, roof, pole height, pole distance, back lift (cm).</summary>
    static readonly (string name, int[] cm)[] Styles =
    {
        ("Original", new[] { 744, 250, 229, 198, 91, 61, 0 }),
        ("Box net (stadium)", new[] { 744, 250, 230, 220, 220, 160, -45 }),
        ("Deep net", new[] { 744, 250, 320, 290, 91, 61, 0 }),
        ("Sloping back (classic)", new[] { 744, 250, 229, 60, 91, 61, 0 }),
        ("Small training goal", new[] { 744, 250, 120, 100, 60, 40, 0 }),
        ("Giant goal", new[] { 1100, 360, 300, 270, 120, 80, 0 }),
    };
    bool choosingStyle;

    void OnStyleChosen(object sender, SelectionChangedEventArgs e)
    {
        int i = StyleBox.SelectedIndex;
        if (choosingStyle || i < 0 || i >= Styles.Length)
            return;
        choosingStyle = true;
        int[] cm = Styles[i].cm;
        net.Depth = cm[2];
        for (int k = 0; k < fields.Count; k++)
            fields[k].set(cm[k]);
        choosingStyle = false;
        StatusText.Text = $"{Styles[i].name} set. Click Save to keep it.";
    }

    /// <summary>Selects the style matching the current shape, or "Custom".</summary>
    void ShowStyle()
    {
        if (choosingStyle || StyleBox.Items.Count == 0)
            return;
        choosingStyle = true;
        int match = Array.FindIndex(Styles, s =>
        {
            for (int k = 0; k < fields.Count; k++)
                if (fields[k].get() != s.cm[k])
                    return false;
            return true;
        });
        StyleBox.SelectedIndex = match >= 0 ? match : Styles.Length;
        choosingStyle = false;
    }

    readonly LauncherSettings settings;
    readonly string dataFolder;
    readonly NetSize net = new();

    // Texture choice: the combo box lists "Original", the game's 8 net textures, then "My picture".
    const int OriginalTexture = 0, PictureTexture = NetTexture.Count + 1;

    // Solid net colours (after "My picture", so saved choices keep their place):
    // the white net tinted, white parts take the colour.
    static readonly (string name, byte r, byte g, byte b)[] NetColors =
    {
        ("Red net", 230, 40, 40), ("Blue net", 50, 110, 255), ("Gold net", 255, 200, 50),
        ("Green net", 40, 200, 80), ("Pink net", 255, 110, 190), ("Black net", 55, 55, 60),
    };
    string picturePath = "";
    string savedTexture;
    readonly List<(TextBox box, Limit limit, Func<int> get, Action<int> set)> fields;

    // Softness: how many times per step the game pulls the net back into shape (3 = original).
    static readonly (string name, double passes)[] Softness =
    {
        ("Very soft", 1), ("Soft", 2), ("Original", 3), ("Stiff", 6),
    };
    const double OriginalPasses = 3, MinPasses = 0.98, MaxPasses = 20;
    int CustomSoftness => Softness.Length;  // the last combo box entry, "Custom"

    /// <summary>The chosen passes, or 0 if the custom number is not valid.</summary>
    double SelectedPasses
    {
        get
        {
            int i = SoftnessBox.SelectedIndex;
            if (i == CustomSoftness)
                return double.TryParse(CustomSoftnessBox.Text.Replace(',', '.'), System.Globalization.NumberStyles.Float,
                                       System.Globalization.CultureInfo.InvariantCulture, out double v) &&
                       v >= MinPasses && v <= MaxPasses ? v : 0;
            return i >= 0 ? Softness[i].passes : OriginalPasses;
        }
    }

    void ShowSoftness(double passes)
    {
        if (passes <= 0)
            passes = OriginalPasses;
        int i = Array.FindIndex(Softness, s => s.passes == passes);
        CustomSoftnessBox.Text = passes.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        SoftnessBox.SelectedIndex = i >= 0 ? i : CustomSoftness;
    }

    void OnSoftnessChosen(object sender, SelectionChangedEventArgs e) =>
        CustomSoftnessPanel.Visibility = SoftnessBox.SelectedIndex == CustomSoftness ? Visibility.Visible : Visibility.Collapsed;
    bool updatingBoxes;

    public GoalNetWindow(LauncherSettings settings, string dataFolder)
    {
        InitializeComponent();
        this.settings = settings;
        this.dataFolder = dataFolder;
        fields = new()
        {
            (WidthBox, WidthLimit, () => net.Width, v => net.Width = v),
            (HeightBox, HeightLimit, () => net.Height, v => net.Height = v),
            (DepthBox, DepthLimit, () => net.Depth, v => net.Depth = v),
            (RoofBox, RoofLimit, () => net.Roof, v => net.Roof = v),
            (PoleHeightBox, PoleHeightLimit, () => net.PoleHeight, v => net.PoleHeight = v),
            (PoleBackBox, PoleBackLimit, () => net.PoleBack, v => net.PoleBack = v),
            (LiftBox, LiftLimit, () => net.Lift, v => net.Lift = v),
        };
        if (settings.NetWidth > 0)
        {
            net.Width = settings.NetWidth;
            net.Height = Saved(settings.NetHeight, HeightLimit);
            net.Depth = Saved(settings.NetDepth, DepthLimit);
            net.Roof = Saved(settings.NetRoof, RoofLimit);
            net.PoleHeight = Saved(settings.NetPoleHeight, PoleHeightLimit);
            net.PoleBack = Saved(settings.NetPoleBack, PoleBackLimit);
            net.Lift = settings.NetLift;
        }
        var styleChoices = new List<string>(Array.ConvertAll(Styles, s => s.name)) { "Custom" };
        StyleBox.ItemsSource = styleChoices;
        net.PropertyChanged += (_, _) => { ShowValuesInBoxes(); ShowStyle(); };
        ShowStyle();
        Preview.Show(net);
        ShowValuesInBoxes();

        var choices = new List<string> { "Original (each stadium's own)" };
        choices.AddRange(NetTexture.StyleNames);
        choices.Add("My picture");
        choices.AddRange(Array.ConvertAll(NetColors, c => c.name));
        TextureBox.ItemsSource = choices;
        var softnessChoices = new List<string>(Array.ConvertAll(Softness, s => s.name)) { "Custom" };
        SoftnessBox.ItemsSource = softnessChoices;
        ShowSoftness(settings.NetSoftness);
        savedTexture = settings.NetTexture ?? "";
        ShowTextureChoice(savedTexture);
        StatusText.Text = IsOriginal ? "The original net is used." : "Your saved net is used in every match.";
    }

    static int Saved(int value, Limit limit) => value > 0 ? value : limit.Original;

    bool IsOriginal => fields.TrueForAll(f => f.get() == f.limit.Original) && TextureSetting == "" &&
                              SelectedPasses == OriginalPasses;

    /// <summary>The texture choice as saved in the settings.</summary>
    string TextureSetting
    {
        get
        {
            int i = TextureBox.SelectedIndex;
            if (i <= OriginalTexture)
                return "";
            if (i == PictureTexture)
                return picturePath.Length > 0 ? "picture:" + picturePath : "";
            if (i > PictureTexture)
                return $"color:{i - PictureTexture - 1}";
            return $"style:{i - 1}";
        }
    }

    void ShowTextureChoice(string setting)
    {
        if (setting.StartsWith("style:") && int.TryParse(setting[6..], out int n) && n >= 0 && n < NetTexture.Count)
            TextureBox.SelectedIndex = n + 1;
        else if (setting.StartsWith("color:") && int.TryParse(setting[6..], out int c) && c >= 0 && c < NetColors.Length)
            TextureBox.SelectedIndex = PictureTexture + 1 + c;
        else if (setting.StartsWith("picture:"))
        {
            picturePath = setting[8..];
            TextureBox.SelectedIndex = PictureTexture;
        }
        else
            TextureBox.SelectedIndex = OriginalTexture;
        ShowTexture();
    }

    void OnTextureChosen(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded)
            return;
        if (TextureBox.SelectedIndex == PictureTexture && picturePath.Length == 0)
        {
            OnChoosePicture(sender, e);
            return;
        }
        ShowTexture();
    }

    void OnChoosePicture(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose a picture for the nets",
            Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif|All files|*.*",
        };
        if (dialog.ShowDialog(this) == true)
            picturePath = dialog.FileName;
        TextureBox.SelectedIndex = picturePath.Length > 0 ? PictureTexture : OriginalTexture;
        ShowTexture();
    }

    static BitmapSource LoadPicture(string path)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;  // don't keep the file open
        bmp.UriSource = new Uri(path);
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    /// <summary>The 8 texture files for the current choice (null = the game's own).</summary>
    byte[][]? BuildTextures()
    {
        int choice = TextureBox.SelectedIndex;
        if (choice <= OriginalTexture || (choice == PictureTexture && picturePath.Length == 0))
            return null;
        var textures = new byte[NetTexture.Count][];
        if (choice == PictureTexture)
        {
            var picture = LoadPicture(picturePath);
            for (int n = 0; n < NetTexture.Count; n++)
                textures[n] = NetTexture.Encode(NetTexture.Original(dataFolder, n), picture);
        }
        else if (choice > PictureTexture)
        {
            var (_, r, g, b) = NetColors[choice - PictureTexture - 1];
            byte[] white = (byte[])NetTexture.Original(dataFolder, 0).Clone();
            BallTexture.Tint(white, r, g, b);
            for (int n = 0; n < NetTexture.Count; n++)
                textures[n] = white;
        }
        else
        {
            byte[] style = NetTexture.Original(dataFolder, choice - 1);
            for (int n = 0; n < NetTexture.Count; n++)
                textures[n] = style;
        }
        return textures;
    }

    void ShowTexture()
    {
        try
        {
            int choice = TextureBox.SelectedIndex;
            PictureButton.Content = choice == PictureTexture ? "Choose another picture..." : "Choose picture...";
            if (choice <= OriginalTexture)
            {
                TexturePreview.Source = NetTexture.Decode(NetTexture.Original(dataFolder, 0));
                TextureNote.Text = "Each stadium keeps its own net (white, striped...). Shown: the white one.";
            }
            else
            {
                TexturePreview.Source = NetTexture.Decode(BuildTextures()![0]);
                TextureNote.Text = choice == PictureTexture
                    ? $"{Path.GetFileName(picturePath)}, squeezed to 128 x 128 like the game's own. " +
                      "The top part covers the roof, the lower part the back and sides."
                    : "Every net uses this texture, the practice arena too.";
            }
        }
        catch (Exception ex)
        {
            TexturePreview.Source = null;
            TextureNote.Text = $"Could not show the texture: {ex.Message}";
        }
    }

    void ShowValuesInBoxes()
    {
        updatingBoxes = true;
        foreach (var (box, _, get, _) in fields)
            box.Text = get().ToString();
        updatingBoxes = false;
    }

    void OnSizeTyped(object sender, TextChangedEventArgs e)
    {
        if (updatingBoxes || !IsLoaded)
            return;
        foreach (var (box, limit, _, set) in fields)
            if (box == sender && int.TryParse(box.Text, out int v) && v >= limit.Min && v <= limit.Max)
                set(v);
    }

    void OnSave(object sender, RoutedEventArgs e)
    {
        foreach (var (box, limit, get, _) in fields)
        {
            if (!int.TryParse(box.Text, out int v) || v < limit.Min || v > limit.Max)
            {
                StatusText.Text = $"{limit.Name} must be {limit.Min}-{limit.Max} cm.";
                return;
            }
        }
        if (SelectedPasses == 0)
        {
            StatusText.Text = $"Custom softness must be {MinPasses}-{MaxPasses}.";
            return;
        }
        ShowValuesInBoxes();  // e.g. a roof longer than the depth was cut back
        string texture = TextureSetting;
        if (texture != savedTexture || texture.StartsWith("picture:"))
        {
            if (Process.GetProcessesByName("fifa08").Length > 0)
            {
                StatusText.Text = "Close FIFA 08 first: the game keeps the texture file open while it runs.";
                return;
            }
            try
            {
                NetTexture.WriteMod(dataFolder, BuildTextures());
            }
            catch (Exception ex)
            {
                StatusText.Text = $"Could not save the texture: {ex.Message}";
                return;
            }
            savedTexture = texture;
        }
        settings.NetTexture = texture;
        settings.NetSoftness = SelectedPasses == OriginalPasses ? 0 : SelectedPasses;
        bool original = IsOriginal;
        settings.NetWidth = original ? 0 : net.Width;
        settings.NetHeight = original ? 0 : net.Height;
        settings.NetDepth = original ? 0 : net.Depth;
        settings.NetRoof = original ? 0 : net.Roof;
        settings.NetPoleHeight = original ? 0 : net.PoleHeight;
        settings.NetPoleBack = original ? 0 : net.PoleBack;
        settings.NetLift = original ? 0 : net.Lift;
        settings.Save();
        StatusText.Text = original
            ? "Saved: the original net is used."
            : "Saved. Press Play to see the new nets (restart the game if it is running).";
    }

    void OnRestore(object sender, RoutedEventArgs e)
    {
        net.Depth = DepthLimit.Original;
        foreach (var (_, limit, _, set) in fields)
            set(limit.Original);
        TextureBox.SelectedIndex = OriginalTexture;
        ShowTexture();
        ShowSoftness(0);
        StatusText.Text = "Original net set. Click Save to keep it.";
    }
}
