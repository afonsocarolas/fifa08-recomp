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
        // Real football
        ("Premier League", new[] { 744, 250, 260, 250, 230, 170, -40 }),
        ("Bundesliga", new[] { 744, 250, 240, 240, 215, 165, 0 }),
        ("La Liga", new[] { 744, 250, 200, 190, 200, 140, -30 }),
        ("Classic Wembley", new[] { 744, 250, 240, 50, 100, 70, 0 }),
        ("Retro 1950s", new[] { 744, 250, 210, 45, 90, 60, 0 }),
        ("World Cup 1994", new[] { 744, 250, 220, 90, 95, 65, 0 }),
        ("World Cup 2006", new[] { 744, 250, 300, 280, 240, 190, -30 }),
        ("World Cup 2010", new[] { 744, 250, 240, 225, 220, 160, -20 }),
        ("World Cup 2022", new[] { 744, 250, 250, 250, 225, 175, 0 }),
        // Video games
        ("FIFA 98", new[] { 744, 250, 230, 30, 91, 61, 0 }),
        ("FIFA 2003", new[] { 744, 250, 225, 60, 91, 61, 0 }),
        ("FIFA 2005", new[] { 744, 250, 200, 110, 91, 61, 0 }),
        ("FIFA 06 RTWC", new[] { 744, 250, 290, 285, 235, 185, -25 }),
        ("FIFA 07", new[] { 744, 250, 235, 205, 91, 61, 0 }),
        ("FIFA 14", new[] { 744, 250, 280, 270, 230, 180, -30 }),
        ("FIFA 23", new[] { 744, 250, 250, 245, 225, 170, -20 }),
        ("PES 3", new[] { 744, 250, 160, 80, 85, 55, 0 }),
        ("PES 5", new[] { 744, 250, 230, 70, 95, 65, 0 }),
        ("PES 6", new[] { 744, 250, 290, 150, 100, 70, 0 }),
        ("PES 2013", new[] { 744, 250, 310, 300, 235, 200, -35 }),
        ("PES 2021", new[] { 744, 250, 255, 240, 225, 170, -30 }),
        ("Football Kingdom 2004", new[] { 744, 250, 320, 280, 120, 90, 0 }),
        // Fun and experimental
        ("Pyramid", new[] { 744, 250, 300, 30, 91, 61, 0 }),
        ("Tunnel", new[] { 744, 250, 700, 650, 91, 61, 0 }),
        ("Dome", new[] { 744, 250, 250, 200, 120, 90, 120 }),
        ("Ultra wide", new[] { 1300, 250, 229, 198, 91, 61, 0 }),
        ("Ultra tall", new[] { 744, 380, 229, 198, 120, 61, 0 }),
        ("Flat net", new[] { 744, 250, 55, 40, 30, 20, 0 }),
        ("Mini goal", new[] { 400, 160, 100, 80, 40, 30, 0 }),
        ("Beach soccer", new[] { 550, 220, 150, 130, 60, 40, 0 }),
        ("Futsal", new[] { 300, 200, 100, 90, 40, 30, 0 }),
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

    // Softness: how many times per step the game pulls the net back into shape
    // (passes, 3 = original), how tight the net is (tightness, 1.01 = original,
    // lower = baggier) and how much the ball bounces back out (bounce, percent
    // of the original). 0 = the game's own value. The game styles are guesses at
    // each feel with these three knobs, not copies of those games. Each group
    // is shown under a header in the list, in this order.
    internal static readonly (string group, string name, double passes, double tight, int bounce)[] Softness =
    {
        ("Basic", "Very soft", 1, 0, 0),
        ("Basic", "Soft", 2, 0, 0),
        ("Basic", "Original", 3, 0, 0),
        ("Basic", "Stiff", 6, 0, 0),
        ("FIFA & EA SPORTS FC", "FIFA International Soccer (1993, hardly moves)", 14, 1.05, 70),
        ("FIFA & EA SPORTS FC", "FIFA 95 (very stiff)", 12, 1.05, 80),
        ("FIFA & EA SPORTS FC", "FIFA 96 (short, simple rebound)", 7, 1.03, 90),
        ("FIFA & EA SPORTS FC", "FIFA 97 (stiff, little movement)", 10, 1.04, 75),
        ("FIFA & EA SPORTS FC", "FIFA 98: Road to World Cup (loose, classic ripple)", 1.5, 0.97, 110),
        ("FIFA & EA SPORTS FC", "FIFA 99 (light and bouncy)", 1.5, 1.02, 160),
        ("FIFA & EA SPORTS FC", "FIFA 2000 (firm, shallow stretch)", 7, 1.03, 75),
        ("FIFA & EA SPORTS FC", "FIFA 2001 (stiff, small ripple)", 10, 1.05, 85),
        ("FIFA & EA SPORTS FC", "FIFA 2002 (rigid)", 12, 1.05, 80),
        ("FIFA & EA SPORTS FC", "FIFA 2003 (stiff)", 10, 1.04, 90),
        ("FIFA & EA SPORTS FC", "FIFA 2004 (firm, shallow stretch)", 8, 1.03, 75),
        ("FIFA & EA SPORTS FC", "FIFA 2005 (firm, short rebound)", 6, 1.02, 60),
        ("FIFA & EA SPORTS FC", "FIFA 06 (firm, shallow)", 7, 1.03, 70),
        ("FIFA & EA SPORTS FC", "FIFA 06: Road to FIFA World Cup (medium-soft, broad stretch)", 2.5, 0.99, 75),
        ("FIFA & EA SPORTS FC", "FIFA 07 (moderate, quick recovery)", 3, 1.01, 90),
        ("FIFA & EA SPORTS FC", "FIFA 09 (deep stretch, gentle ripple)", 2, 0.95, 70),
        ("FIFA & EA SPORTS FC", "FIFA 10 (soft, quick rebound)", 2, 1.01, 140),
        ("FIFA & EA SPORTS FC", "FIFA 11 (balanced)", 3, 1.0, 100),
        ("FIFA & EA SPORTS FC", "FIFA 12 (soft, responsive)", 2, 1.0, 110),
        ("FIFA & EA SPORTS FC", "FIFA 13 (flexible, balanced ripple)", 2.5, 1.0, 105),
        ("FIFA & EA SPORTS FC", "FIFA 14 style (firm, quick ripple)", 5, 1.02, 100),
        ("FIFA & EA SPORTS FC", "FIFA 15 (deep stretch, fast settling)", 4, 0.95, 50),
        ("FIFA & EA SPORTS FC", "FIFA 16 (smooth ripple)", 2.5, 0.97, 90),
        ("FIFA & EA SPORTS FC", "FIFA 17 (weighted, controlled)", 3, 0.96, 40),
        ("FIFA & EA SPORTS FC", "FIFA 18 (smooth, controlled swing)", 3, 0.99, 80),
        ("FIFA & EA SPORTS FC", "FIFA 19 (firm, local ripple)", 5, 1.03, 90),
        ("FIFA & EA SPORTS FC", "FIFA 20 (weighted, elastic)", 2.5, 0.97, 140),
        ("FIFA & EA SPORTS FC", "FIFA 21 (soft impact, slow recovery)", 2, 0.97, 30),
        ("FIFA & EA SPORTS FC", "FIFA 22 (elastic, realistic)", 2.5, 0.99, 130),
        ("FIFA & EA SPORTS FC", "FIFA 22 Legacy (light, quick rebound)", 2, 1.02, 130),
        ("FIFA & EA SPORTS FC", "FIFA 23 style (stretch, fast recovery)", 4, 1.0, 80),
        ("FIFA & EA SPORTS FC", "EA SPORTS FC 24 (controlled, settles slowly)", 3.5, 1.0, 60),
        ("FIFA & EA SPORTS FC", "EA SPORTS FC 25 (smooth, natural)", 3, 0.99, 70),
        ("FIFA & EA SPORTS FC", "EA SPORTS FC 26 (weighted, lively ripples)", 3, 0.97, 80),
        ("FIFA & EA SPORTS FC", "EA SPORTS FC 27 (responsive, stretches more on hard shots)", 2.5, 0.97, 100),
        ("FIFA & EA SPORTS FC", "FIFA Street (2005, tight and elastic)", 6, 1.05, 180),
        ("FIFA & EA SPORTS FC", "FIFA Street 2 (tight, fast vibration)", 8, 1.06, 140),
        ("FIFA & EA SPORTS FC", "FIFA Street 3 (quick, big bounce)", 4, 1.04, 300),
        ("FIFA & EA SPORTS FC", "FIFA Street (2012, compact, firm rebound)", 7, 1.04, 120),
        ("Tournaments", "1998 FIFA World Cup (soft, deep stretch)", 1.5, 0.94, 70),
        ("Tournaments", "2002 FIFA World Cup (broad ripple)", 2, 0.99, 105),
        ("Tournaments", "UEFA Euro 2004 (balanced, gentle rebound)", 3, 1.0, 85),
        ("Tournaments", "UEFA Champions League 2004-2005 (firm, responsive)", 5, 1.02, 105),
        ("Tournaments", "UEFA Champions League 2006-2007 (smooth, weighted)", 3, 0.96, 55),
        ("Tournaments", "UEFA Euro 2008 (flexible, smooth ripple)", 2, 1.0, 105),
        ("Tournaments", "2010 FIFA World Cup (deep, weighted)", 2.5, 0.95, 70),
        ("Tournaments", "UEFA Euro 2012 (firm, controlled stretch)", 5, 1.02, 80),
        ("Tournaments", "2014 FIFA World Cup (elastic, smooth recovery)", 2, 0.99, 140),
        ("PES, ISS & eFootball", "ISS Deluxe (stiff, short vibration)", 9, 1.05, 110),
        ("PES, ISS & eFootball", "ISS 64 (simple, big moves)", 1, 0.95, 200),
        ("PES, ISS & eFootball", "ISS 98 (loose, big rebound)", 1, 0.95, 230),
        ("PES, ISS & eFootball", "ISS 2000 (deep, gentle ripple)", 1.5, 0.94, 80),
        ("PES, ISS & eFootball", "ISS 2 (flexible, quick recovery)", 2, 1.01, 100),
        ("PES, ISS & eFootball", "ISS 3 (soft, balanced)", 2.5, 1.0, 90),
        ("PES, ISS & eFootball", "PES 1 (stiff, little movement)", 10, 1.04, 85),
        ("PES, ISS & eFootball", "PES 2 (firm, short rebound)", 6, 1.02, 65),
        ("PES, ISS & eFootball", "PES 3 (loose, gentle stretch)", 1.5, 0.95, 60),
        ("PES, ISS & eFootball", "PES 4 (loose, big stretch)", 1, 0.93, 60),
        ("PES, ISS & eFootball", "PES 5 (loose, deep stretch)", 1.5, 0.93, 40),
        ("PES, ISS & eFootball", "PES 6 style (loose, deep)", 2, 0.93, 30),
        ("PES, ISS & eFootball", "PES 2008 (soft, big rebound)", 2, 0.96, 200),
        ("PES, ISS & eFootball", "PES 2009 (deep, slow rebound)", 1.5, 0.94, 70),
        ("PES, ISS & eFootball", "PES 2010 (heavy, slow recovery)", 2, 0.95, 15),
        ("PES, ISS & eFootball", "PES 2011 (deep, flowing)", 1.5, 0.94, 90),
        ("PES, ISS & eFootball", "PES 2012 (soft, quick recovery)", 2, 1.01, 120),
        ("PES, ISS & eFootball", "PES 2013 style (deep, gentle rebound)", 2, 0.94, 60),
        ("PES, ISS & eFootball", "PES 2014 (heavy, fluid)", 2, 0.95, 25),
        ("PES, ISS & eFootball", "PES 2015 (smooth, deep ripple)", 2, 0.95, 85),
        ("PES, ISS & eFootball", "PES 2016 (fluid, wide ripple)", 1.5, 1.01, 110),
        ("PES, ISS & eFootball", "PES 2017 (responsive, gentle ripple)", 3, 1.0, 70),
        ("PES, ISS & eFootball", "PES 2018 (deep, smooth recovery)", 2, 0.94, 80),
        ("PES, ISS & eFootball", "PES 2019 (elastic, controlled rebound)", 2.5, 0.99, 110),
        ("PES, ISS & eFootball", "PES 2020 (weighted, realistic)", 3, 0.97, 60),
        ("PES, ISS & eFootball", "PES 2021 style (smooth, weighted)", 3, 0.97, 50),
        ("PES, ISS & eFootball", "eFootball (flexible, weighted)", 2.5, 0.96, 50),
        ("This Is Football", "This Is Football 1999 (stiff)", 11, 1.04, 80),
        ("This Is Football", "This Is Football 2 (firm, short rebound)", 6, 1.02, 55),
        ("This Is Football", "This Is Football 2002 (loose, quick ripple)", 1.5, 1.0, 115),
        ("This Is Football", "This Is Football 2003 (soft, deep stretch)", 1.5, 0.95, 75),
        ("This Is Football", "This Is Football 2004 (flexible, broad ripple)", 2, 1.0, 95),
        ("This Is Football", "This Is Football 2005 (weighted, smooth recovery)", 3, 0.96, 55),
        ("Virtua Striker", "Virtua Striker (1994, stiff)", 11, 1.05, 85),
        ("Virtua Striker", "Virtua Striker 2 (firm, quick rebound)", 6, 1.03, 110),
        ("Virtua Striker", "Virtua Striker 2 '98 (loose, short ripple)", 1.5, 1.01, 95),
        ("Virtua Striker", "Virtua Striker 2 '99 (elastic, big stretch)", 2, 0.93, 260),
        ("Virtua Striker", "Virtua Striker 2 ver. 2000 (deep, smooth rebound)", 2, 0.94, 100),
        ("Virtua Striker", "Virtua Striker 3 (soft, broad ripple)", 1.5, 0.99, 120),
        ("Virtua Striker", "Virtua Striker 4 (weighted, responsive)", 3, 0.97, 90),
        ("Other classics", "Football Kingdom 2004 (very soft, deep)", 1, 0.91, 60),
        ("Other classics", "Actua Soccer (stiff, short rebound)", 8, 1.04, 70),
        ("Other classics", "Actua Soccer 2 (firm, quick recovery)", 5, 1.02, 110),
        ("Other classics", "Actua Soccer 3 (loose, broad movement)", 1.5, 0.97, 110),
        ("Other classics", "UFL (firm, natural swing)", 4, 1.02, 95),
        ("Other classics", "RedCard 2003 (powerful stretch)", 1, 0.92, 150),
        ("Other classics", "Sega Soccer Slam (big elastic bounce)", 2, 1.0, 350),
        ("Other classics", "Pure Football (heavy, deep)", 2, 0.93, 20),
        ("Other classics", "Super Mario Strikers (fast, arcade)", 4, 1.05, 220),
        ("Other classics", "Mario Strikers Charged (powerful, energetic ripple)", 1.5, 1.0, 260),
        ("Other classics", "Mario Strikers: Battle League (tight, quick recovery)", 8, 1.06, 160),
        ("Other classics", "Captain Tsubasa: Rise of New Champions (dramatic stretch)", 1, 0.9, 200),
        ("Other classics", "Adidas Power Soccer (loose, rapid ripple)", 1.5, 1.03, 180),
        ("Other classics", "Adidas Power Soccer 98 (deep, elastic stretch)", 1, 0.93, 140),
        ("Other classics", "Ronaldo V-Football (soft, gentle rebound)", 2, 0.97, 60),
        ("Other classics", "Michael Owen's World League Soccer 99 (firm, short swing)", 8, 1.04, 90),
        ("Other classics", "David Beckham Soccer (smooth, medium stretch)", 3, 0.99, 85),
        ("Other classics", "Chris Kamara's Street Soccer (quick arcade bounce)", 5, 1.05, 250),
        ("Other classics", "Pro Beach Soccer (loose, flowing movement)", 1.5, 0.95, 70),
        ("Other classics", "World Tour Soccer 2006 (balanced, natural rebound)", 4, 1.0, 100),
        ("Other classics", "Sega Worldwide Soccer 97 (stiff, quick recovery)", 12, 1.05, 110),
        ("Other classics", "Sega Worldwide Soccer 98 (broad, lightweight ripple)", 2, 1.02, 135),
        ("Other classics", "Sega Worldwide Soccer 2000 (deep, smooth deformation)", 1.5, 0.94, 50),
        ("Other classics", "UEFA Euro 2000 (soft, wide stretch)", 2, 0.96, 70),
        ("Other classics", "UEFA Euro 2016 (tight, controlled ripple)", 6, 1.03, 90),
        ("Other classics", "Olympic Soccer 1996 (light, short rebound)", 7, 1.03, 120),
        ("Other classics", "Sensible Soccer 2006 (fast, exaggerated bounce)", 3, 1.06, 300),
        ("Other classics", "Kick Off Revival (simple, snappy movement)", 10, 1.05, 150),
        ("Real football", "Classic 1990s (loose, big moves)", 1, 0.94, 150),
        ("Real football", "Ultra stiff (hardly moves)", 20, 1.05, 100),
        ("Real football", "Heavy net (slow, settles late)", 2, 0.96, 10),
        ("Real football", "Premier League style (tight box)", 6, 1.03, 70),
        ("Real football", "World Cup 2006 style (broad ripple)", 2.5, 1.0, 100),
        ("Real football", "Loose bottom (baggy, approximate)", 1.5, 0.95, 40),
        ("Real football", "Shock absorber (no rebound)", 3, 0.97, 5),
        ("Real football", "Stadium professional (tight top, approximate)", 4, 0.97, 60),
        ("Real football", "Old Wembley (deep, loose)", 1.5, 0.93, 50),
        ("Real football", "Indoor football (short stretch, fast recovery)", 6, 1.02, 120),
        ("Real football", "Thick nylon (heavy, no rebound)", 3, 0.96, 10),
        ("Real football", "Thin nylon (light, fast flutter)", 1, 1.03, 130),
        ("Real football", "Corner ripple (approximate)", 1.5, 1.02, 100),
        ("Real football", "Progressive stretch (harder shots stretch more)", 2, 0.97, 70),
        ("Fun", "Elastic (stretches, springs back)", 2, 1.0, 300),
        ("Fun", "Wave (ripples across)", 1.5, 1.03, 120),
        ("Fun", "Jelly (very wobbly)", 1, 0.91, 250),
        ("Fun", "Pocket net (wraps the ball)", 1, 0.92, 5),
        ("Fun", "Trampoline (strong spring back)", 4, 1.04, 400),
        ("Fun", "Ocean wave (many ripples)", 1.5, 1.04, 150),
        ("Fun", "Slow motion (slow, approximate)", 1, 0.96, 20),
        ("Fun", "Rubber band (stretch and snap)", 2, 0.92, 350),
        ("Fun", "Earthquake (shaky, approximate)", 1, 1.06, 200),
        ("Fun", "Infinite wobble (keeps swinging)", 1, 1.0, 300),
        ("Fun", "Silk (smooth, light)", 1, 0.97, 60),
        ("Fun", "Spider web (stretches around the ball, approximate)", 2, 1.04, 20),
        ("Fun", "Curtain (swings back like fabric)", 1, 0.94, 10),
        ("Fun", "Double bounce (springs back twice)", 2, 1.02, 250),
        ("Fun", "Butterfly (flutters, approximate)", 1.5, 1.02, 180),
        ("Fun", "Liquid net (smooth, like water)", 1, 0.95, 40),
        ("Fun", "Boomerang net (throws the ball back out)", 3, 1.05, 400),
        ("Fun", "Satisfying net (silky ripples, calm settle)", 2, 0.97, 45),
        ("Experimental", "Water drop (ripples, approximate)", 1, 1.05, 140),
        ("Experimental", "Tornado (twisting, approximate)", 1, 0.95, 320),
        ("Experimental", "Accordion (folds and springs)", 1.5, 0.92, 280),
        ("Experimental", "Zero gravity (floats slowly)", 1, 0.97, 15),
        ("Experimental", "Balloon (puffs out, then shrinks)", 1, 0.9, 80),
        ("Experimental", "Magnetic net (holds the ball)", 2, 0.94, 1),
        ("Experimental", "Delayed reaction (approximate)", 1.5, 0.96, 90),
        ("Experimental", "Glitch net (fast, jittery)", 1, 1.08, 220),
        ("Experimental", "Random (a different style every match)", 3, 0, -1),
    };
    public sealed record SoftnessChoice(string Group, string Name);
    /// <summary>"Random": bounce -1 means pick a style at every Play.</summary>
    internal const int RandomBounce = -1;

    /// <summary>A random style (passes, tightness, bounce) from the game, real and fun groups.</summary>
    internal static (double passes, double tight, int bounce) RandomStyle()
    {
        var pool = Array.FindAll(Softness, s => s.group != "Basic" && s.bounce != RandomBounce);
        var pick = pool[Random.Shared.Next(pool.Length)];
        return (pick.passes, pick.tight, pick.bounce);
    }
    const double OriginalPasses = 3, MinPasses = 1, MaxPasses = 20;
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

    (double tight, int bounce) SelectedStyle
    {
        get
        {
            int i = SoftnessBox.SelectedIndex;
            return i >= 0 && i < Softness.Length ? (Softness[i].tight, Softness[i].bounce) : (0, 0);
        }
    }

    void ShowSoftness(double passes, double tight, int bounce)
    {
        if (passes <= 0)
            passes = OriginalPasses;
        int i = Array.FindIndex(Softness, s => s.passes == passes && s.tight == tight && s.bounce == bounce);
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
        // One list with a header per group (the order above), "Custom" last.
        var softnessChoices = new List<SoftnessChoice>(Array.ConvertAll(Softness, s => new SoftnessChoice(s.group, s.name)))
        {
            new("Your own", "Custom"),
        };
        var view = new System.Windows.Data.ListCollectionView(softnessChoices);
        view.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(nameof(SoftnessChoice.Group)));
        SoftnessBox.ItemsSource = view;
        SoftnessBox.DisplayMemberPath = nameof(SoftnessChoice.Name);
        ShowSoftness(settings.NetSoftness, settings.NetTightness, settings.NetBounce);
        savedTexture = settings.NetTexture ?? "";
        ShowTextureChoice(savedTexture);
        AnimBox.SelectedIndex = settings.NetAnim is >= 0 and <= 4 ? settings.NetAnim : 0;
        MovementBox.SelectedIndex = settings.NetMovement == 1 ? 1 : 0;
        NetSoundBox.SelectedIndex = settings.NetSound is >= 0 and <= 3 ? settings.NetSound : 0;
        NetWindBox.SelectedIndex = settings.NetWind is >= 0 and <= 2 ? settings.NetWind : 0;
        StatusText.Text = IsOriginal ? "The original net is used." : "Your saved net is used in every match.";
        ShowMesh();
    }

    void ShowMesh()
    {
        bool pes = PesNet.IsOn(dataFolder), fifa07 = Fifa07Net.IsOn(dataFolder);
        MeshStatus.Text = pes ? "Now: PES 6 hexagon net." : fifa07 ? "Now: FIFA 07 net." : "Now: FIFA 08's own net.";
        PesNetButton.Content = pes ? "Back to FIFA 08's net" : "PES 6 hexagon net...";
        Fifa07NetButton.Content = fifa07 ? "Back to FIFA 08's net" : "FIFA 07 net...";
    }

    /// <summary>Puts FIFA 07's net in (from the player's FIFA 07 disc image), or takes it out.</summary>
    void OnFifa07Net(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Fifa07Net.IsOn(dataFolder))
            {
                Fifa07Net.Remove(dataFolder);
            }
            else
            {
                var dialog = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "Open your FIFA 07 (Xbox 360) disc image",
                    Filter = "Xbox 360 disc image (*.iso)|*.iso|All files|*.*",
                };
                if (dialog.ShowDialog(this) != true)
                    return;
                Cursor = System.Windows.Input.Cursors.Wait;
                Fifa07Net.Build(dialog.FileName, dataFolder);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "FIFA 07 net", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            Cursor = null;
            ShowMesh();
        }
    }

    /// <summary>Puts PES 6's hexagon net in (from the player's PES 6 disc image), or takes it out.</summary>
    void OnPesNet(object sender, RoutedEventArgs e)
    {
        try
        {
            if (PesNet.IsOn(dataFolder))
            {
                PesNet.Remove(dataFolder);
            }
            else
            {
                var dialog = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "Open your PES 6 (Xbox 360) disc image",
                    Filter = "Xbox 360 disc image (*.iso)|*.iso|All files|*.*",
                };
                if (dialog.ShowDialog(this) != true)
                    return;
                Cursor = System.Windows.Input.Cursors.Wait;
                PesNet.Build(dialog.FileName, dataFolder);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "PES 6 net", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            Cursor = null;
        }
        ShowMesh();
    }

    static int Saved(int value, Limit limit) => value > 0 ? value : limit.Original;

    bool IsOriginal => fields.TrueForAll(f => f.get() == f.limit.Original) && TextureSetting == "" &&
                              SelectedPasses == OriginalPasses && SelectedStyle == (0, 0);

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
        settings.NetAnim = Math.Max(0, AnimBox.SelectedIndex);
        settings.NetMovement = Math.Max(0, MovementBox.SelectedIndex);
        settings.NetSound = Math.Max(0, NetSoundBox.SelectedIndex);
        settings.NetWind = Math.Max(0, NetWindBox.SelectedIndex);
        settings.NetSoftness = SelectedPasses == OriginalPasses ? 0 : SelectedPasses;
        (settings.NetTightness, settings.NetBounce) = SelectedStyle;
        settings.NetPesStyle = false;  // replaced by tightness and bounce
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
        ShowSoftness(0, 0, 0);
        StatusText.Text = "Original net set. Click Save to keep it.";
    }
}
