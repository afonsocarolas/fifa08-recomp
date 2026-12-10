using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Fifa08Launcher;

public partial class MainWindow : Window
{
    readonly LauncherSettings settings = LauncherSettings.Load();
    bool loaded;  // controls filled in (so picking in them is the player's doing)
    CancellationTokenSource? copying;  // set while game files are copied out of an ISO

    public MainWindow()
    {
        SetColors(ChristmasOn);  // before the window is built: its styles take the colours once
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height;  // small screens: the cards scroll, PLAY stays
        ApplyChristmasLook();
        LoadIntoControls();
        UpdateStatus();
    }

    void LoadIntoControls()
    {
        (settings.Fullscreen ? FullscreenRadio : WindowRadio).IsChecked = true;
        RemoveWindowSizesThatDoNotFit();
        SelectByContent(WindowSizeBox, settings.WindowSize);

        MonitorBox.Items.Add(new ComboBoxItem { Content = "Default", Tag = 0 });
        for (int i = 1; i <= System.Windows.Forms.Screen.AllScreens.Length; i++)
            MonitorBox.Items.Add(new ComboBoxItem { Content = $"Monitor {i}", Tag = i });
        SelectByTag(MonitorBox, settings.Monitor);
        FillScreenBox.IsChecked = settings.FillScreen;

        (settings.RenderScale switch { 2 => Scale2, 3 => Scale3, _ => Scale1 }).IsChecked = true;
        (settings.Upscaling switch { "bilinear" => UpBilinear, "cas" => UpCas, _ => UpFsr }).IsChecked = true;
        SharpnessSlider.Value = settings.Sharpness;
        MotionBlurSlider.Value = Math.Clamp(settings.MotionBlur, 0, 90);
        OnMotionBlurChanged(null!, null!);
        SelectByTag(FrameRateBox, settings.FrameRate);
        SelectByTag(BeginnerBox, settings.Beginner);
        for (int i = 0; i < BallTexture.Colors.Length; i++)
            BallColorBox.Items.Add(new ComboBoxItem { Content = BallTexture.Colors[i].name, Tag = i });
        SelectByTag(BallColorBox, settings.BallColor);
        BallColorBox.SelectionChanged += OnBallColorChosen;
        for (int i = 0; i < BallShape.Names.Length; i++)
            BallShapeBox.Items.Add(new ComboBoxItem { Content = BallShape.Names[i], Tag = i });
        SelectByTag(BallShapeBox, settings.BallShape);
        SelectByTag(BallTrailBox, settings.BallTrail is >= 0 and <= 4 ? settings.BallTrail : 0);
        SelectByTag(BallGlowBox, settings.BallGlow is >= 0 and <= 8 ? settings.BallGlow : 0);
        GlowSlider.Value = Math.Clamp(settings.BallGlowStrength, 0, 200);
        for (int i = 0; i < RefereeKit.Colors.Length; i++)
            RefereeBox.Items.Add(new ComboBoxItem { Content = RefereeKit.Colors[i].name, Tag = i });
        SelectByTag(RefereeBox, settings.RefereeColor);
        SelectByTag(AdBox, settings.AdPicture == AdBoards.Christmas ? 2 : settings.AdPicture == AdBoards.Games ? 3 :
                           settings.AdPicture == AdBoards.AnimBall ? 4 : AdBoards.IsAnimated(settings.AdPicture) ? 5 :
                           AdBoards.IsSponsors(settings.AdPicture) ? 6 :
                           settings.AdPicture.Length > 0 ? 1 : 0);
        for (int i = 0; i < Scoreboard.Colors.Length; i++)
            ScoreColorBox.Items.Add(new ComboBoxItem { Content = Scoreboard.Colors[i].name, Tag = i });
        SelectByTag(ScoreColorBox, settings.ScoreColor);
        SelectByTag(ScoreLogoBox, settings.ScoreFull.Length > 0 ? 2 : settings.ScoreLogo.Length > 0 ? 1 : 0);
        ScoreLogoBox.SelectionChanged += OnScoreLogoChosen;
        SelectByTag(RetroBox, settings.RetroSound);
        SelectByString(AntiAliasBox, settings.AntiAlias);
        SelectByTag(AnisoBox, settings.Anisotropic is -1 or 3 or 4 or 5 ? settings.Anisotropic : 3);
        SelectByTag(MusicBox, settings.MenuMusic.Length > 0 ? 1 : 0);
        MusicBox.SelectionChanged += OnMusicChosen;
        SelectByTag(GoalPartyBox, settings.GoalParty ? Math.Clamp(settings.GoalPartyStyle, 1, 3) : 0);
        SelectByTag(DiscoBox, settings.Disco ? 1 : 0);
        SelectByTag(ConfettiBox, settings.GoalConfetti is >= 0 and <= 3 ? settings.GoalConfetti : 0);
        GoalTextBox.IsChecked = settings.GoalText;
        XpErrorBox.IsChecked = settings.GoalXpError;
        SunsetBox.IsChecked = settings.SunsetMatch;
        SelectByTag(BonkBox, settings.PostBonk is >= 0 and <= 3 ? settings.PostBonk : 0);
        SelectByTag(ChickenBox, settings.SaveChicken is >= 0 and <= 3 ? settings.SaveChicken : 0);
        Win95Box.IsChecked = settings.Win95Scoreboard;
        MotmBox.IsChecked = settings.ManOfMatch;
        SparklesBox.IsChecked = settings.BallSparkles;
        PowerShotBox.IsChecked = settings.PowerShot;
        SelectByTag(VuvuzelaBox, settings.Vuvuzela is >= 0 and <= 3 ? settings.Vuvuzela : 0);
        SelectByTag(AdRotateBox, settings.AdRotate is 15 or 30 or 60 or -1 ? settings.AdRotate : 0);
        SelectByTag(AdOrderBox, settings.AdRandom ? 1 : 0);
        SponsorsBox.Text = settings.Sponsors;
        SelectByTag(SlowMoBox, settings.GoalSlowMo is 50 or 30 or 20 ? settings.GoalSlowMo : 0);
        SelectByTag(EndlessBox, settings.EndlessMatch ? 1 : 0);
        SelectByTag(KeeperBox, settings.Keepers is 1 or 2 ? settings.Keepers : 0);
        SelectByTag(FpsBox, settings.FpsCounter is >= 0 and <= 3 ? settings.FpsCounter : -1);
        SelectByTag(WeatherBox, settings.Weather);
        SelectByTag(ChannelLogoBox, settings.ChannelLogo.Length > 0 ? 1 : 0);
        ChannelLogoBox.SelectionChanged += OnChannelLogoChosen;
        SelectByTag(HeadBox, settings.BigHead);
        SelectByString(PostBox, settings.PostColor);
        SelectByTag(CamHeightBox, settings.CameraHeight);
        SelectByTag(CamDistanceBox, settings.CameraDistance);
        SelectByTag(CamZoomBox, settings.CameraZoom);
        SelectByTag(CamShakeBox, settings.CameraShake);
        AdBox.SelectionChanged += OnAdChosen;
        SponsorsBox.TextChanged += (_, _) =>
        {
            if (((AdBox.SelectedItem as ComboBoxItem)?.Tag as string) == "6")
            {
                settings.AdPicture = AdBoards.SponsorPrefix + SponsorsBox.Text.Trim();
                ShowAdPreview();
            }
        };
        ShowAdPreview();
        SelectByTag(BallBounceBox, settings.BallBounce);
        SelectByTag(GravityBox, settings.Gravity);
        SelectByTag(GameSpeedBox, settings.GameSpeed);
        SelectByTag(CrowdBox, settings.Crowd);
        SelectByTag(CommentaryBox, settings.Commentary);
        var (_, fansData) = FindGame();
        SelectByTag(WhistleBox, fansData != null && Whistle.IsReady(fansData) ? 1 : 0);
        SelectByTag(MenuSoundsBox, fansData != null && MenuSounds.IsReady(fansData) ? 1 : 0);
        SelectByTag(CheerBox, fansData != null && GoalCheer.IsReady(fansData) ? 1 : 0);
        SelectByTag(FansBox, fansData != null && CrowdLook.IsOn(fansData) ? 1 : 0);
        loaded = true;
        SelectByTag(PitchBox, settings.PitchTheme);
        SelectByTag(MowBox, fansData != null ? MowPattern.Current(fansData) : 0);
        BallSizeBox.SelectedItem = BallSizeBox.Items.OfType<ComboBoxItem>()
                                       .FirstOrDefault(i => int.Parse((string)i.Tag) == settings.BallSize)
                                   ?? BallSizeBox.Items[1];
    }

    void SaveFromControls()
    {
        settings.Fullscreen = FullscreenRadio.IsChecked == true;
        settings.WindowSize = (WindowSizeBox.SelectedItem as ComboBoxItem)?.Content as string ?? "1280x720";
        settings.Monitor = (MonitorBox.SelectedItem as ComboBoxItem)?.Tag as int? ?? 0;
        settings.FillScreen = FillScreenBox.IsChecked == true;
        settings.ScoreColor = (ScoreColorBox.SelectedItem as ComboBoxItem)?.Tag as int? ?? 0;
        settings.RetroSound = int.Parse((RetroBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        settings.AntiAlias = (AntiAliasBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "none";
        settings.Anisotropic = int.Parse((AnisoBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "3");
        int party = int.Parse((GoalPartyBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        settings.GoalParty = party > 0;
        if (party > 0)
            settings.GoalPartyStyle = party;
        settings.Disco = (DiscoBox.SelectedItem as ComboBoxItem)?.Tag as string == "1";
        settings.GoalConfetti = int.Parse((ConfettiBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        settings.GoalText = GoalTextBox.IsChecked == true;
        settings.GoalXpError = XpErrorBox.IsChecked == true;
        settings.SunsetMatch = SunsetBox.IsChecked == true;
        settings.PostBonk = int.Parse((BonkBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        settings.SaveChicken = int.Parse((ChickenBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        settings.Win95Scoreboard = Win95Box.IsChecked == true;
        settings.ManOfMatch = MotmBox.IsChecked == true;
        settings.BallSparkles = SparklesBox.IsChecked == true;
        settings.PowerShot = PowerShotBox.IsChecked == true;
        settings.Vuvuzela = int.Parse((VuvuzelaBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        settings.AdRotate = int.Parse((AdRotateBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        settings.AdRandom = ((AdOrderBox.SelectedItem as ComboBoxItem)?.Tag as string) == "1";
        settings.Sponsors = SponsorsBox.Text.Trim();
        settings.GoalSlowMo = int.Parse((SlowMoBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        settings.EndlessMatch = (EndlessBox.SelectedItem as ComboBoxItem)?.Tag as string == "1";
        settings.Keepers = int.Parse((KeeperBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        settings.FpsCounter = int.Parse((FpsBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "-1");
        settings.Weather = int.Parse((WeatherBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        settings.BigHead = int.Parse((HeadBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        settings.PostColor = (PostBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        settings.CameraHeight = int.Parse((CamHeightBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        settings.CameraDistance = int.Parse((CamDistanceBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        settings.CameraZoom = int.Parse((CamZoomBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        settings.CameraShake = int.Parse((CamShakeBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        settings.RenderScale = Scale3.IsChecked == true ? 3 : Scale2.IsChecked == true ? 2 : 1;
        settings.Upscaling = UpBilinear.IsChecked == true ? "bilinear" : UpCas.IsChecked == true ? "cas" : "fsr";
        settings.Sharpness = (int)SharpnessSlider.Value;
        settings.MotionBlur = (int)MotionBlurSlider.Value;
        settings.FrameRate = int.Parse((FrameRateBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "60");
        settings.Beginner = int.Parse((BeginnerBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        settings.BallColor = (BallColorBox.SelectedItem as ComboBoxItem)?.Tag as int? ?? 0;
        settings.RefereeColor = (RefereeBox.SelectedItem as ComboBoxItem)?.Tag as int? ?? 0;
        settings.BallShape = (BallShapeBox.SelectedItem as ComboBoxItem)?.Tag as int? ?? 0;
        settings.BallTrail = int.Parse((BallTrailBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        settings.BallGlow = int.Parse((BallGlowBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        settings.BallGlowStrength = (int)GlowSlider.Value;
        settings.BallSize = int.Parse((BallSizeBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        settings.BallBounce = int.Parse((BallBounceBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        settings.Gravity = int.Parse((GravityBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        settings.GameSpeed = int.Parse((GameSpeedBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        settings.Crowd = int.Parse((CrowdBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        settings.Commentary = int.Parse((CommentaryBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        settings.PitchTheme = int.Parse((PitchBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        settings.Save();
    }

    /// <summary>
    /// The game takes the window size in logical pixels (scaled by Windows display scaling),
    /// the same units as WPF, so compare against the work area. Keep the smallest size always.
    /// </summary>
    void RemoveWindowSizesThatDoNotFit()
    {
        const double titleBar = 40;
        var area = SystemParameters.WorkArea;
        foreach (var item in WindowSizeBox.Items.OfType<ComboBoxItem>().Skip(1).ToList())
        {
            if (LauncherSettings.TryParseSize((string)item.Content, out int w, out int h) &&
                (w > area.Width || h + titleBar > area.Height))
                WindowSizeBox.Items.Remove(item);
        }
    }

    static void SelectByContent(ComboBox box, string content)
    {
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Content == content)
                           ?? box.Items[0];
    }

    static void SelectByString(ComboBox box, string value)
    {
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == value)
                           ?? box.Items[0];
    }

    /// <summary>Low / Medium / High / Ultra: resolution, smooth edges and texture sharpness together.</summary>
    void OnGraphicsPreset(object sender, RoutedEventArgs e)
    {
        int level = int.Parse((string)((Button)sender).Tag);
        (level switch { 0 or 1 => Scale1, 2 => Scale2, _ => Scale3 }).IsChecked = true;
        SelectByString(AntiAliasBox, level switch { 0 => "none", 3 => "fxaa_extreme", _ => "fxaa" });
        SelectByTag(AnisoBox, level switch { 0 => -1, 1 => 3, 2 => 4, _ => 5 });
        StatusText.Text = $"{((Button)sender).Content} graphics picked. Press Play to see them.";
    }

    static void SelectByTag(ComboBox box, int value)
    {
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Convert.ToInt32(i.Tag) == value)
                           ?? box.Items[0];
    }

    /// <summary>
    /// The PES 6 crowd is made from the player's own PES 6 ISO, once, on this
    /// PC (game files folder\pes_local). Nothing of PES 6 comes with the launcher.
    /// </summary>
    /// <summary>Meme goal commentary: made once from the player's Bomba Patch (PS2) ISO.</summary>
    async void OnCommentaryChosen(object sender, SelectionChangedEventArgs e)
    {
        if (!loaded || (CommentaryBox.SelectedItem as ComboBoxItem)?.Tag as string != "1")
            return;
        var (_, data) = FindGame();
        if (data == null || MemeCommentary.IsReady(data))
            return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Open your Bomba Patch (PS2) disc image",
            Filter = "PS2 disc image (*.iso)|*.iso|All files|*.*",
        };
        if (dialog.ShowDialog(this) != true)
        {
            SelectByTag(CommentaryBox, 0);
            return;
        }
        string iso = dialog.FileName;
        try
        {
            IsEnabled = false;
            Cursor = System.Windows.Input.Cursors.Wait;
            StatusText.Text = "Making the meme commentary (about a minute)...";
            await System.Threading.Tasks.Task.Run(() => MemeCommentary.Build(iso, data));
            StatusText.Text = "Meme commentary ready. Press Play and score a goal!";
        }
        catch (Exception ex)
        {
            MemeCommentary.Remove(data);
            MessageBox.Show(this, ex.Message, "Could not make the meme commentary", MessageBoxButton.OK,
                            MessageBoxImage.Warning);
            SelectByTag(CommentaryBox, 0);
        }
        finally
        {
            Cursor = null;
            IsEnabled = true;
        }
    }

    /// <summary>Mowing pattern: written into data7 straight away.</summary>
    async void OnMowChosen(object sender, SelectionChangedEventArgs e)
    {
        if (!loaded)
            return;
        var (_, data) = FindGame();
        if (data == null)
            return;
        int pattern = int.Parse((MowBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        if (pattern == MowPattern.Current(data))
            return;
        try
        {
            IsEnabled = false;
            Cursor = System.Windows.Input.Cursors.Wait;
            StatusText.Text = "Cutting the grass...";
            await System.Threading.Tasks.Task.Run(() => MowPattern.Write(data, pattern));
            StatusText.Text = pattern == 0 ? "The game's own mowing patterns are back." : "New mowing pattern ready. Press Play!";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Could not change the mowing pattern", MessageBoxButton.OK,
                            MessageBoxImage.Warning);
            SelectByTag(MowBox, MowPattern.Current(data));
        }
        finally
        {
            Cursor = null;
            IsEnabled = true;
        }
    }

    /// <summary>Custom goal cheer: the player's own sound file.</summary>
    async void OnCheerChosen(object sender, SelectionChangedEventArgs e)
    {
        if (!loaded)
            return;
        var (_, data) = FindGame();
        if (data == null)
            return;
        if ((CheerBox.SelectedItem as ComboBoxItem)?.Tag as string != "1")
        {
            if (GoalCheer.IsReady(data))
            {
                GoalCheer.Remove(data);
                StatusText.Text = "FIFA's own goal cheer is back.";
            }
            return;
        }
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose a sound for after every goal",
            Filter = "Sounds|*.mp3;*.wav;*.m4a;*.wma;*.aac;*.flac|All files|*.*",
        };
        if (dialog.ShowDialog(this) != true)
        {
            SelectByTag(CheerBox, GoalCheer.IsReady(data) ? 1 : 0);
            return;
        }
        string file = dialog.FileName;
        try
        {
            IsEnabled = false;
            Cursor = System.Windows.Input.Cursors.Wait;
            StatusText.Text = "Making your goal cheer...";
            await System.Threading.Tasks.Task.Run(() => GoalCheer.Build(file, data));
            StatusText.Text = "Your goal cheer is ready. Press Play and score!";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Could not make the goal cheer", MessageBoxButton.OK,
                            MessageBoxImage.Warning);
            SelectByTag(CheerBox, GoalCheer.IsReady(data) ? 1 : 0);
        }
        finally
        {
            Cursor = null;
            IsEnabled = true;
        }
    }

    /// <summary>Custom menu sounds: a short one (clicks) and a longer one (select).</summary>
    async void OnMenuSoundsChosen(object sender, SelectionChangedEventArgs e)
    {
        if (!loaded)
            return;
        var (_, data) = FindGame();
        if (data == null)
            return;
        if ((MenuSoundsBox.SelectedItem as ComboBoxItem)?.Tag as string != "1")
        {
            if (MenuSounds.IsReady(data))
            {
                MenuSounds.Remove(data);
                StatusText.Text = "FIFA's own menu sounds are back.";
            }
            return;
        }
        const string filter = "Sounds|*.mp3;*.wav;*.m4a;*.wma;*.aac;*.flac|All files|*.*";
        var first = new Microsoft.Win32.OpenFileDialog { Title = "1 of 2: a SHORT sound for the menu clicks", Filter = filter };
        if (first.ShowDialog(this) != true)
        {
            SelectByTag(MenuSoundsBox, MenuSounds.IsReady(data) ? 1 : 0);
            return;
        }
        var second = new Microsoft.Win32.OpenFileDialog { Title = "2 of 2: a LONGER sound for select", Filter = filter };
        if (second.ShowDialog(this) != true)
        {
            SelectByTag(MenuSoundsBox, MenuSounds.IsReady(data) ? 1 : 0);
            return;
        }
        string shortFile = first.FileName, longFile = second.FileName;
        try
        {
            IsEnabled = false;
            Cursor = System.Windows.Input.Cursors.Wait;
            StatusText.Text = "Making your menu sounds...";
            int n = await System.Threading.Tasks.Task.Run(() => MenuSounds.Build(shortFile, longFile, data));
            StatusText.Text = $"Your menu sounds are ready ({n} of FIFA's menu sounds changed). Press Play!";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Could not make the menu sounds", MessageBoxButton.OK,
                            MessageBoxImage.Warning);
            SelectByTag(MenuSoundsBox, MenuSounds.IsReady(data) ? 1 : 0);
        }
        finally
        {
            Cursor = null;
            IsEnabled = true;
        }
    }

    /// <summary>Custom referee whistle: the player's own sound file.</summary>
    async void OnWhistleChosen(object sender, SelectionChangedEventArgs e)
    {
        if (!loaded)
            return;
        var (_, data) = FindGame();
        if (data == null)
            return;
        if ((WhistleBox.SelectedItem as ComboBoxItem)?.Tag as string != "1")
        {
            if (Whistle.IsReady(data))
            {
                Whistle.Remove(data);
                StatusText.Text = "FIFA's own whistle is back.";
            }
            return;
        }
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose a sound for the referee's whistle",
            Filter = "Sounds|*.mp3;*.wav;*.m4a;*.wma;*.aac;*.flac|All files|*.*",
        };
        if (dialog.ShowDialog(this) != true)
        {
            SelectByTag(WhistleBox, Whistle.IsReady(data) ? 1 : 0);
            return;
        }
        string file = dialog.FileName;
        try
        {
            IsEnabled = false;
            Cursor = System.Windows.Input.Cursors.Wait;
            StatusText.Text = "Making your whistle...";
            await System.Threading.Tasks.Task.Run(() => Whistle.Build(file, data));
            StatusText.Text = "Your whistle is ready. Press Play and listen to the referee!";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Could not make the whistle", MessageBoxButton.OK,
                            MessageBoxImage.Warning);
            SelectByTag(WhistleBox, Whistle.IsReady(data) ? 1 : 0);
        }
        finally
        {
            Cursor = null;
            IsEnabled = true;
        }
    }

    void OnCrowdChosen(object sender, SelectionChangedEventArgs e)
    {
        string? tag = (CrowdBox.SelectedItem as ComboBoxItem)?.Tag as string;
        if (loaded && tag is "2" or "3")
        {
            ChooseFifaCrowd(tag == "3");
            return;
        }
        if (!loaded || tag != "1")
            return;
        var (_, data) = FindGame();
        if (data == null || File.Exists(PesCrowd.OutputPath(data)))
            return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Open your PES 6 (Xbox 360) disc image",
            Filter = "Xbox 360 disc image (*.iso)|*.iso|All files|*.*",
        };
        if (dialog.ShowDialog(this) != true)
        {
            SelectByTag(CrowdBox, 0);
            return;
        }
        try
        {
            Cursor = System.Windows.Input.Cursors.Wait;
            StatusText.Text = "Making the PES 6 crowd sound...";
            PesCrowd.Build(dialog.FileName, data);
            StatusText.Text = "PES 6 crowd ready. Press Play.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Could not make the PES 6 crowd", MessageBoxButton.OK,
                            MessageBoxImage.Warning);
            SelectByTag(CrowdBox, 0);
        }
        finally
        {
            Cursor = null;
        }
    }

    /// <summary>
    /// The FIFA 2005 fans are made from the player's own crowd pictures zip
    /// ("Crowd (Day)") and go in data7; choosing FIFA takes them out again.
    /// </summary>
    void OnFansChosen(object sender, SelectionChangedEventArgs e)
    {
        if (!loaded)
            return;
        var (_, data) = FindGame();
        if (data == null)
            return;
        bool want = (FansBox.SelectedItem as ComboBoxItem)?.Tag as string == "1";
        if (want == CrowdLook.IsOn(data))
            return;
        string? zip = null;
        if (want)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Open the FIFA Soccer 2005 \"Crowd (Day)\" pictures zip",
                Filter = "Zip file (*.zip)|*.zip|All files|*.*",
            };
            if (dialog.ShowDialog(this) != true)
            {
                SelectByTag(FansBox, 0);
                return;
            }
            zip = dialog.FileName;
        }
        try
        {
            Cursor = System.Windows.Input.Cursors.Wait;
            if (zip != null)
            {
                StatusText.Text = "Making the FIFA 2005 fans...";
                CrowdLook.Build(zip, data);
                StatusText.Text = "FIFA 2005 fans ready. Press Play.";
            }
            else
            {
                CrowdLook.Remove(data);
                StatusText.Text = "FIFA's own fans are back.";
            }
        }
        catch (Exception ex)
        {
            string message = ex is IOException ? "Close the game first, then choose again." : ex.Message;
            MessageBox.Show(this, message, "Could not change the fans", MessageBoxButton.OK, MessageBoxImage.Warning);
            SelectByTag(FansBox, CrowdLook.IsOn(data) ? 1 : 0);
        }
        finally
        {
            Cursor = null;
        }
    }

    /// <summary>
    /// The FIFA 2005 crowd is made from the player's own crowd sound zip, once,
    /// into the game files folder (fifa2005_local).
    /// </summary>
    void ChooseFifaCrowd(bool stadium)
    {
        var (_, data) = FindGame();
        if (data == null || File.Exists(FifaCrowd.OutputPath(data, stadium)))
            return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = stadium ? "Open the FIFA Soccer 2005 \"Crowds (Stadium Version)\" zip"
                            : "Open the FIFA Soccer 2005 \"Crowds (Normal)\" zip",
            Filter = "Zip file (*.zip)|*.zip|All files|*.*",
        };
        if (dialog.ShowDialog(this) != true)
        {
            SelectByTag(CrowdBox, 0);
            return;
        }
        try
        {
            Cursor = System.Windows.Input.Cursors.Wait;
            StatusText.Text = "Making the FIFA 2005 crowd sound...";
            FifaCrowd.Build(dialog.FileName, data, stadium);
            StatusText.Text = "FIFA 2005 crowd ready. Press Play.";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Could not use the FIFA 2005 crowd", MessageBoxButton.OK,
                            MessageBoxImage.Warning);
            SelectByTag(CrowdBox, 0);
        }
        finally
        {
            Cursor = null;
        }
    }

    void OnModeChanged(object sender, RoutedEventArgs e)
    {
        if (WindowSizeBox != null)
            WindowSizeBox.IsEnabled = WindowRadio.IsChecked == true;
    }

    void OnUpscalingChanged(object sender, RoutedEventArgs e)
    {
        if (SharpnessSlider != null)
            SharpnessSlider.IsEnabled = UpBilinear.IsChecked != true;
    }

    void OnGlowStrengthChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (GlowText != null)
            GlowText.Text = $"{(int)e.NewValue}%";
    }

    void OnGlowChosen(object sender, SelectionChangedEventArgs e)
    {
        if (!loaded || (BallGlowBox.SelectedItem as ComboBoxItem)?.Tag as string != "8")
            return;
        int c = settings.BallGlowColor;
        using var dialog = new System.Windows.Forms.ColorDialog
        {
            FullOpen = true,
            Color = System.Drawing.Color.FromArgb((c >> 16) & 255, (c >> 8) & 255, c & 255),
        };
        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            settings.BallGlowColor = dialog.Color.R << 16 | dialog.Color.G << 8 | dialog.Color.B;
    }

    void OnMotionBlurChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (MotionBlurText != null)
            MotionBlurText.Text = MotionBlurSlider.Value > 0 ? $"{(int)MotionBlurSlider.Value}%" : "Off";
    }

    void OnSharpnessChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (SharpnessText != null)
            SharpnessText.Text = $"{(int)SharpnessSlider.Value}%";
    }

    /// <summary>Finds fifa08.exe and the game files: player package layout first, then the dev tree.</summary>
    (string? exe, string? data) FindGame()
    {
        string here = AppContext.BaseDirectory;
        string[] exeCandidates =
        {
            settings.GameExe,
            Path.Combine(here, "bin", "fifa08.exe"),
            Path.Combine(here, "fifa08.exe"),
            // Dev tree: the XenonRecomp build (straight wrists) before the ReXGlue one.
            Path.GetFullPath(Path.Combine(here, "..", "..", "..", "..", "game", "out", "build", "xenon-release", "fifa08.exe")),
            Path.GetFullPath(Path.Combine(here, "..", "..", "..", "..", "game", "out", "build", "win-amd64-release", "fifa08.exe")),
        };
        string[] dataCandidates =
        {
            settings.GameData,
            Path.Combine(here, "Game"),
            Path.GetFullPath(Path.Combine(here, "..", "..", "..", "..", "game", "assets")),
        };
        string? exe = exeCandidates.FirstOrDefault(p => !string.IsNullOrEmpty(p) && File.Exists(p));
        string? data = dataCandidates.FirstOrDefault(p => !string.IsNullOrEmpty(p) && File.Exists(Path.Combine(p, "default.xex")));
        return (exe, data);
    }

    void UpdateStatus()
    {
        var (exe, data) = FindGame();
        if (exe == null)
            StatusText.Text = "fifa08.exe not found next to the launcher.";
        else if (data == null)
            StatusText.Text = "Game files not found: open your FIFA 08 ISO, or choose the folder with your disc files (the one with default.xex).";
        else
            StatusText.Text = $"Game files: {data}";
        PlayButton.IsEnabled = exe != null && data != null;
        GoalNetsButton.IsEnabled = data != null;
    }

    void OnGoalNets(object sender, RoutedEventArgs e)
    {
        var (_, data) = FindGame();
        if (data == null)
            return;
        try
        {
            new GoalNetWindow(settings, data) { Owner = this }.ShowDialog();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Could not open the goal net editor", MessageBoxButton.OK,
                            MessageBoxImage.Error);
        }
    }

    /// <summary>"My picture..." asks for the picture each time it is picked.</summary>
    void OnBallColorChosen(object sender, SelectionChangedEventArgs e)
    {
        if (!loaded || BallColorBox.SelectedItem is not ComboBoxItem { Tag: int color } || !BallTexture.IsPicture(color))
            return;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose a picture for the ball",
            Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif|All files|*.*",
        };
        if (dialog.ShowDialog(this) == true)
            settings.BallPicture = dialog.FileName;
        else if (settings.BallPicture.Length == 0)
            SelectByTag(BallColorBox, 0);
    }

    int adPreviewStrip;
    BitmapSource? adPreviewBoard;

    /// <summary>Shows one ad of the chosen boards in the launcher.</summary>
    void ShowAdPreview()
    {
        adPreviewBoard = AdBoards.Preview(FindGame().data, settings.AdPicture);
        adPreviewStrip = 0;
        ShowAdStrip();
    }

    void ShowAdStrip()
    {
        if (adPreviewBoard == null)
        {
            AdPreview.Source = null;
            return;
        }
        int h = adPreviewBoard.PixelHeight / 8;
        AdPreview.Source = new CroppedBitmap(adPreviewBoard, new Int32Rect(0, (adPreviewStrip % 8) * h, adPreviewBoard.PixelWidth, h));
    }

    void OnAdNext(object sender, RoutedEventArgs e)
    {
        adPreviewStrip = (adPreviewStrip + 1) % 8;
        ShowAdStrip();
    }

    /// <summary>"My picture..." on the ad boards asks for the picture; "Original" forgets it.</summary>
    void OnAdChosen(object sender, SelectionChangedEventArgs e)
    {
        if (!loaded)
            return;
        string tag = (AdBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0";
        try
        {
            OnAdChosenInner(tag);
        }
        finally
        {
            ShowAdPreview();
        }
    }

    void OnAdChosenInner(string tag)
    {
        if (tag == "6")
        {
            settings.AdPicture = AdBoards.SponsorPrefix + SponsorsBox.Text.Trim();
            return;
        }
        if (tag != "1" && tag != "5")
        {
            settings.AdPicture = tag == "2" ? AdBoards.Christmas : tag == "3" ? AdBoards.Games : tag == "4" ? AdBoards.AnimBall : "";
            return;
        }
        bool gif = tag == "5";
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = gif ? "Choose a GIF for the ad boards (8 of its frames play in a loop)"
                        : "Choose a picture for the ad boards (wide pictures fit best)",
            Filter = gif ? "GIF animations|*.gif" : "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif|All files|*.*",
        };
        if (dialog.ShowDialog(this) == true)
            settings.AdPicture = (gif ? AdBoards.AnimPrefix : "") + dialog.FileName;
        else
        {
            settings.AdPicture = "";
            SelectByTag(AdBox, 0);
        }
    }

    bool ChristmasOn => settings.ChristmasLook == 1 || settings.ChristmasLook == 0 && DateTime.Now.Month == 12;

    void OnChristmasLook(object sender, RoutedEventArgs e)
    {
        settings.ChristmasLook = ChristmasBox.IsChecked == true ? 1 : 2;
        settings.Save();
        ApplyChristmasLook();
    }

    static void SetColors(bool christmas)
    {
        void Set(string key, string normal, string festive) =>
            Application.Current.Resources[key] = new System.Windows.Media.SolidColorBrush(
                (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(christmas ? festive : normal));
        Set("Bg", "#14171C", "#0F2318");
        Set("Panel", "#1D2128", "#173322");
        Set("Line", "#2C323C", "#2E5A3C");
        Set("Accent", "#E2B33C", "#E0464A");
    }

    readonly System.Windows.Threading.DispatcherTimer snowTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    readonly List<(System.Windows.Shapes.Ellipse flake, double speed, double drift)> flakes = new();

    /// <summary>Christmas colours and falling snow, or the normal look.</summary>
    void ApplyChristmasLook()
    {
        bool on = ChristmasOn;
        ChristmasBox.IsChecked = on;
        SetColors(on);  // the styles use DynamicResource, so this applies at once
        Snow.Children.Clear();
        flakes.Clear();
        snowTimer.Stop();
        if (!on)
            return;
        var rnd = new Random();
        for (int i = 0; i < 70; i++)
        {
            double size = 2 + rnd.NextDouble() * 4;
            var flake = new System.Windows.Shapes.Ellipse
            {
                Width = size, Height = size,
                Fill = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb((byte)(120 + rnd.Next(120)), 255, 255, 255)),
            };
            System.Windows.Controls.Canvas.SetLeft(flake, rnd.NextDouble() * 820);
            System.Windows.Controls.Canvas.SetTop(flake, rnd.NextDouble() * 900);
            Snow.Children.Add(flake);
            flakes.Add((flake, 0.6 + size * 0.25, rnd.NextDouble() * 2 * Math.PI));
        }
        snowTimer.Tick -= MoveSnow;
        snowTimer.Tick += MoveSnow;
        snowTimer.Start();
    }

    void MoveSnow(object? sender, EventArgs e)
    {
        double height = Math.Max(Snow.ActualHeight, 100), width = Math.Max(Snow.ActualWidth, 100);
        double t = Environment.TickCount64 / 1000.0;
        foreach (var (flake, speed, drift) in flakes)
        {
            double y = System.Windows.Controls.Canvas.GetTop(flake) + speed;
            double x = System.Windows.Controls.Canvas.GetLeft(flake) + Math.Sin(t + drift) * 0.4;
            if (y > height)
                y = -6;
            System.Windows.Controls.Canvas.SetTop(flake, y);
            System.Windows.Controls.Canvas.SetLeft(flake, (x + width) % width);
        }
    }

    void OnScoreLogoChosen(object sender, SelectionChangedEventArgs e)
    {
        if (!loaded)
            return;
        string tag = (ScoreLogoBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0";
        if (tag == "0")
        {
            settings.ScoreLogo = settings.ScoreFull = "";
            return;
        }
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = tag == "2" ? "Choose your whole scoreboard picture (284 x 96, or 852 x 288)"
                              : "Choose a logo for the scoreboard (tall pictures fit best)",
            Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif|All files|*.*",
        };
        if (dialog.ShowDialog(this) == true)
        {
            if (tag == "2") { settings.ScoreFull = dialog.FileName; settings.ScoreLogo = ""; }
            else { settings.ScoreLogo = dialog.FileName; settings.ScoreFull = ""; }
        }
        else if (settings.ScoreLogo.Length == 0 && settings.ScoreFull.Length == 0)
            SelectByTag(ScoreLogoBox, 0);
    }

    void OnChannelLogoChosen(object sender, SelectionChangedEventArgs e)
    {
        if (!loaded)
            return;
        if ((ChannelLogoBox.SelectedItem as ComboBoxItem)?.Tag as string != "1")
        {
            settings.ChannelLogo = "";
            return;
        }
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose your channel logo (a PNG with a see-through background looks best)",
            Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif|All files|*.*",
        };
        if (dialog.ShowDialog(this) == true)
            settings.ChannelLogo = dialog.FileName;
        else if (settings.ChannelLogo.Length == 0)
            SelectByTag(ChannelLogoBox, 0);
    }

    /// <summary>
    /// Writes the channel logo for Fifa_ChannelLogo.fx: the picture fitted into
    /// 256 x 256 (aspect kept, see-through around it), and tells the effect the
    /// picture's width / height. False when there is none.
    /// </summary>
    static bool WriteChannelLogo(string exe, string picture)
    {
        string textures = Path.Combine(Path.GetDirectoryName(exe)!, "reshade-shaders", "Textures");
        string target = Path.Combine(textures, "FIFA08_ChannelLogo.png");
        if (picture.Length == 0 || !File.Exists(picture) || !Directory.Exists(Path.GetDirectoryName(textures)!))
            return false;
        Directory.CreateDirectory(textures);
        var source = new BitmapImage();
        source.BeginInit();
        source.CacheOption = BitmapCacheOption.OnLoad;
        source.UriSource = new Uri(picture);
        source.EndInit();
        const int size = 256;
        double scale = Math.Min(size / (double)source.PixelWidth, size / (double)source.PixelHeight);
        double w = source.PixelWidth * scale, h = source.PixelHeight * scale;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            dc.DrawImage(source, new Rect((size - w) / 2, (size - h) / 2, w, h));
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(target))
            encoder.Save(file);
        SetReShadeValue(exe, "Fifa_ChannelLogo.fx", "LogoShape",
                        (source.PixelWidth / (double)source.PixelHeight).ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture));
        return true;
    }

    /// <summary>The game's ReShade preset file (from ReShade.ini), or null without ReShade.</summary>
    static string? ReShadePreset(string exe)
    {
        string dir = Path.GetDirectoryName(exe)!;
        string ini = Path.Combine(dir, "ReShade.ini");
        if (!File.Exists(ini))
            return null;
        string preset = "ReShadePreset.ini";
        foreach (string line in File.ReadAllLines(ini))
            if (line.StartsWith("PresetPath=", StringComparison.OrdinalIgnoreCase) && line.Length > 11)
                preset = line[11..];
        return Path.GetFullPath(Path.Combine(dir, preset));
    }

    /// <summary>Sets one effect setting ([file] key=value) in the ReShade preset.</summary>
    static void SetReShadeValue(string exe, string effectFile, string key, string value)
    {
        string? path = ReShadePreset(exe);
        if (path == null)
            return;
        var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string>();
        int section = lines.FindIndex(l => l.Trim() == $"[{effectFile}]");
        if (section < 0)
        {
            lines.Add("");
            lines.Add($"[{effectFile}]");
            lines.Add($"{key}={value}");
        }
        else
        {
            int end = lines.FindIndex(section + 1, l => l.StartsWith("["));
            if (end < 0)
                end = lines.Count;
            int at = lines.FindIndex(section + 1, end - section - 1, l => l.StartsWith(key + "="));
            if (at >= 0)
                lines[at] = $"{key}={value}";
            else
                lines.Insert(section + 1, $"{key}={value}");
        }
        File.WriteAllLines(path, lines);
    }

    void OnMusicChosen(object sender, SelectionChangedEventArgs e)
    {
        if (!loaded)
            return;
        if ((MusicBox.SelectedItem as ComboBoxItem)?.Tag as string != "1")
        {
            settings.MenuMusic = "";
            return;
        }
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose a song for the menus",
            Filter = "Songs|*.mp3;*.wav;*.m4a;*.wma;*.aac;*.flac|All files|*.*",
        };
        if (dialog.ShowDialog(this) == true)
            settings.MenuMusic = dialog.FileName;
        else if (settings.MenuMusic.Length == 0)
            SelectByTag(MusicBox, 0);
    }

    /// <summary>Puts our ReShade effects next to the game when ReShade is installed there.</summary>
    static void InstallReShadeEffects(string exe)
    {
        string shaders = Path.Combine(Path.GetDirectoryName(exe)!, "reshade-shaders", "Shaders");
        if (!Directory.Exists(shaders))
            return;
        string folder = Path.Combine(shaders, "FIFA08");
        Directory.CreateDirectory(folder);
        var assembly = typeof(MainWindow).Assembly;
        foreach (string name in assembly.GetManifestResourceNames())
        {
            if (!name.StartsWith("reshade.") || !name.EndsWith(".fx"))
                continue;
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            byte[] bytes = memory.ToArray();
            string path = Path.Combine(folder, name["reshade.".Length..]);
            if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
                File.WriteAllBytes(path, bytes);
        }
    }

    /// <summary>
    /// Turns our ReShade effects on or off in the game's ReShade preset (its
    /// "Techniques=" line), so the launcher's choices work without the ReShade menu.
    /// Other effects the player turned on stay as they are.
    /// </summary>
    static void SetReShadeEffects(string exe, Dictionary<string, bool> effects)
    {
        string? path = ReShadePreset(exe);
        if (path == null)
            return;
        var lines = File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string>();
        int at = lines.FindIndex(l => l.StartsWith("Techniques=", StringComparison.OrdinalIgnoreCase));
        var techniques = at >= 0
            ? lines[at][11..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList()
            : new List<string>();
        var before = string.Join(",", techniques);
        foreach (var (name, on) in effects)
        {
            techniques.RemoveAll(t => t.Split('@')[0] == name);
            if (on)
                techniques.Add($"{name}@{name}.fx");
        }
        string joined = string.Join(",", techniques);
        if (joined == before && at >= 0)
            return;
        if (at >= 0)
            lines[at] = "Techniques=" + joined;
        else
            lines.Insert(0, "Techniques=" + joined);
        File.WriteAllLines(path, lines);
    }

    void OnRelax(object sender, RoutedEventArgs e) => new RelaxWindow { Owner = this }.Show();

    /// <summary>Copies the game files out of an Xbox 360 ISO into the Game folder next to the launcher.</summary>
    async void OnOpenIso(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Open your FIFA 08 Xbox 360 disc image",
            Filter = "Xbox 360 disc image (*.iso)|*.iso|All files|*.*",
        };
        if (dialog.ShowDialog(this) != true)
            return;

        XboxIso iso;
        try
        {
            iso = new XboxIso(dialog.FileName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Could not open the ISO", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        using (iso)
        {
            if (!iso.Files.Any(f => f.Path.Equals("default.xex", StringComparison.OrdinalIgnoreCase)) ||
                !iso.Files.Any(f => f.Path.Equals("data0.big", StringComparison.OrdinalIgnoreCase)))
            {
                MessageBox.Show(this, "This disc image is not FIFA 08 for Xbox 360.", "Wrong game",
                                MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string target = Path.Combine(AppContext.BaseDirectory, "Game");
            long free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(target))!).AvailableFreeSpace;
            if (free < iso.TotalSize + (200L << 20))
            {
                MessageBox.Show(this, $"The game needs {iso.TotalSize / 1e9:0.0} GB of free space on that drive, " +
                                      $"there is {free / 1e9:0.0} GB.", "Not enough space",
                                MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            copying = new CancellationTokenSource();
            SetBusy(true);
            var progress = new Progress<double>(p =>
                StatusText.Text = $"Copying the game files out of the ISO... {p * 100:0}% (this takes a few minutes)");
            try
            {
                var token = copying.Token;
                await Task.Run(() => iso.ExtractTo(target, progress, token));
                settings.GameData = target;
                settings.Save();
                UpdateStatus();
                StatusText.Text = $"Done! Game files copied to {target}. Press Play.";
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                UpdateStatus();
                MessageBox.Show(this, ex.Message, "Could not copy the game files", MessageBoxButton.OK,
                                MessageBoxImage.Error);
            }
            finally
            {
                copying = null;
                SetBusy(false);
            }
        }
    }

    void SetBusy(bool busy)
    {
        OpenIsoButton.IsEnabled = ChooseFolderButton.IsEnabled = !busy;
        if (busy)
            PlayButton.IsEnabled = GoalNetsButton.IsEnabled = false;
        else if (IsLoaded)
            UpdateStatusButtons();
    }

    void UpdateStatusButtons()
    {
        var (exe, data) = FindGame();
        PlayButton.IsEnabled = exe != null && data != null;
        GoalNetsButton.IsEnabled = data != null;
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        copying?.Cancel();  // a half copy has no default.xex, so it is not taken for the game
        base.OnClosing(e);
    }

    void OnChooseGameFolder(object sender, RoutedEventArgs e)
    {
        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Choose the folder with your FIFA 08 disc files (the one with default.xex)",
            UseDescriptionForTitle = true,
        };
        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
            return;
        if (!File.Exists(Path.Combine(dialog.SelectedPath, "default.xex")))
        {
            MessageBox.Show(this, "That folder has no default.xex. Choose the folder with your FIFA 08 disc files.",
                            "Game files not found", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        settings.GameData = dialog.SelectedPath;
        settings.Save();
        UpdateStatus();
    }

    void OnPlay(object sender, RoutedEventArgs e)
    {
        SaveFromControls();
        var (exe, data) = FindGame();
        if (exe == null || data == null)
        {
            UpdateStatus();
            return;
        }
        try
        {
            InstallReShadeEffects(exe);
            SetReShadeEffects(exe, new()
            {
                ["Fifa_GoalSnow"] = settings.GoalParty && settings.GoalPartyStyle is 1 or 3,
                ["Fifa_Fireworks"] = settings.GoalParty && settings.GoalPartyStyle is 2 or 3,
                ["Fifa_Disco"] = settings.Disco,
                ["Fifa_Weather"] = settings.Weather is >= 1 and <= 4,
                ["Fifa_Snow"] = settings.Weather == 5,
                ["Fifa_ChannelLogo"] = WriteChannelLogo(exe, settings.ChannelLogo),
            });
            if (settings.Weather is >= 1 and <= 4)
                SetReShadeValue(exe, "Fifa_Weather.fx", "Kind", (settings.Weather - 1).ToString());
        }
        catch (Exception)
        {
            // ReShade effects are a bonus: never stop the game for them
        }
        string score = $"{settings.ScoreColor}|{settings.ScoreLogo}|{settings.ScoreFull}";
        if (score != settings.ScoreWritten)
        {
            try
            {
                StatusText.Text = "Painting the scoreboard...";
                Scoreboard.WriteMod(data, settings.ScoreColor, settings.ScoreLogo, settings.ScoreFull);
                settings.ScoreWritten = score;
                settings.Save();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Could not change the scoreboard", MessageBoxButton.OK,
                                MessageBoxImage.Warning);
            }
        }
        if (settings.AdPicture != settings.AdPictureWritten)
        {
            try
            {
                StatusText.Text = "Putting up your ad boards...";
                AdBoards.WriteMod(data, settings.AdPicture);
                settings.AdPictureWritten = settings.AdPicture;
                settings.Save();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Could not change the ad boards", MessageBoxButton.OK,
                                MessageBoxImage.Warning);
            }
        }
        if (settings.BallColor != settings.BallColorWritten ||
            BallTexture.IsPicture(settings.BallColor) && settings.BallPicture != settings.BallPictureWritten)
        {
            try
            {
                StatusText.Text = "Painting the balls...";
                Cursor = System.Windows.Input.Cursors.Wait;
                BallTexture.WriteMod(data, settings.BallColor, settings.BallPicture);
                settings.BallColorWritten = settings.BallColor;
                settings.BallPictureWritten = settings.BallPicture;
                settings.Save();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Could not change the ball color", MessageBoxButton.OK,
                                MessageBoxImage.Warning);
            }
            finally
            {
                Cursor = null;
            }
        }
        if (settings.BallShape != settings.BallShapeWritten)
        {
            try
            {
                StatusText.Text = "Shaping the balls...";
                BallShape.WriteMod(data, settings.BallShape);
                settings.BallShapeWritten = settings.BallShape;
                settings.Save();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Could not change the ball shape", MessageBoxButton.OK,
                                MessageBoxImage.Warning);
            }
        }
        if (settings.RefereeColor != settings.RefereeColorWritten)
        {
            try
            {
                StatusText.Text = "Painting the referee kits...";
                RefereeKit.WriteMod(data, settings.RefereeColor);
                settings.RefereeColorWritten = settings.RefereeColor;
                settings.Save();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Could not change the referee kit", MessageBoxButton.OK,
                                MessageBoxImage.Warning);
            }
        }
        if (settings.PitchTheme != settings.PitchThemeWritten)
        {
            try
            {
                StatusText.Text = "Painting the pitch...";
                BallTexture.WritePitchMod(data, settings.PitchTheme);
                settings.PitchThemeWritten = settings.PitchTheme;
                settings.Save();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Could not change the pitch", MessageBoxButton.OK,
                                MessageBoxImage.Warning);
            }
        }
        var info = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false };
        foreach (var arg in settings.GameArguments(data))
            info.ArgumentList.Add(arg);
        try
        {
            Process.Start(info);
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Could not start FIFA 08", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
