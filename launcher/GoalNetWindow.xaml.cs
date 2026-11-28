using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;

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

    /// <summary>The net being edited, in centimetres. The roof never reaches past the depth.</summary>
    public sealed class NetSize : INotifyPropertyChanged
    {
        int width = WidthLimit.Original, height = HeightLimit.Original, depth = DepthLimit.Original,
            roof = RoofLimit.Original, poleHeight = PoleHeightLimit.Original, poleBack = PoleBackLimit.Original;
        public int Width { get => width; set => Set(ref width, Clamp(value, WidthLimit)); }
        public int Height { get => height; set => Set(ref height, Clamp(value, HeightLimit)); }
        public int Depth
        {
            get => depth;
            set
            {
                Set(ref depth, Clamp(value, DepthLimit));
                if (roof > depth)
                    Roof = depth;
            }
        }
        /// <summary>How far back the roof goes; the back then slopes down to the depth.</summary>
        public int Roof { get => roof; set => Set(ref roof, Math.Min(Clamp(value, RoofLimit), depth)); }
        /// <summary>Support poles: height above the crossbar.</summary>
        public int PoleHeight { get => poleHeight; set => Set(ref poleHeight, Clamp(value, PoleHeightLimit)); }
        /// <summary>Support poles: distance behind the bottom of the net.</summary>
        public int PoleBack { get => poleBack; set => Set(ref poleBack, Clamp(value, PoleBackLimit)); }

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

    readonly LauncherSettings settings;
    readonly NetSize net = new();
    readonly List<(TextBox box, Limit limit, Func<int> get, Action<int> set)> fields;
    bool updatingBoxes;

    public GoalNetWindow(LauncherSettings settings)
    {
        InitializeComponent();
        this.settings = settings;
        fields = new()
        {
            (WidthBox, WidthLimit, () => net.Width, v => net.Width = v),
            (HeightBox, HeightLimit, () => net.Height, v => net.Height = v),
            (DepthBox, DepthLimit, () => net.Depth, v => net.Depth = v),
            (RoofBox, RoofLimit, () => net.Roof, v => net.Roof = v),
            (PoleHeightBox, PoleHeightLimit, () => net.PoleHeight, v => net.PoleHeight = v),
            (PoleBackBox, PoleBackLimit, () => net.PoleBack, v => net.PoleBack = v),
        };
        if (settings.NetWidth > 0)
        {
            net.Width = settings.NetWidth;
            net.Height = Saved(settings.NetHeight, HeightLimit);
            net.Depth = Saved(settings.NetDepth, DepthLimit);
            net.Roof = Saved(settings.NetRoof, RoofLimit);
            net.PoleHeight = Saved(settings.NetPoleHeight, PoleHeightLimit);
            net.PoleBack = Saved(settings.NetPoleBack, PoleBackLimit);
        }
        net.PropertyChanged += (_, _) => ShowValuesInBoxes();
        Preview.Show(net);
        ShowValuesInBoxes();
        StatusText.Text = IsOriginal ? "The original net is used." : "Your saved net is used in every match.";
    }

    static int Saved(int value, Limit limit) => value > 0 ? value : limit.Original;

    bool IsOriginal => fields.TrueForAll(f => f.get() == f.limit.Original);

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
        ShowValuesInBoxes();  // e.g. a roof longer than the depth was cut back
        bool original = IsOriginal;
        settings.NetWidth = original ? 0 : net.Width;
        settings.NetHeight = original ? 0 : net.Height;
        settings.NetDepth = original ? 0 : net.Depth;
        settings.NetRoof = original ? 0 : net.Roof;
        settings.NetPoleHeight = original ? 0 : net.PoleHeight;
        settings.NetPoleBack = original ? 0 : net.PoleBack;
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
        StatusText.Text = "Original net set. Click Save to keep it.";
    }
}
