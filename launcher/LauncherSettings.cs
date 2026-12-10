using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace Fifa08Launcher;

/// <summary>Everything the launcher remembers, saved as launcher.json next to the launcher.</summary>
public sealed class LauncherSettings
{
    public bool Fullscreen { get; set; } = true;
    public string WindowSize { get; set; } = "1280x720";
    public int Monitor { get; set; } = 0;              // 0 = default

    public int RenderScale { get; set; } = 1;          // 1 = 720p (original), 2 = 1440p, 3 = 4K
    public string Upscaling { get; set; } = "fsr";     // bilinear, fsr, cas
    public int Sharpness { get; set; } = 80;           // 0..100
    public int MotionBlur { get; set; } = 0;           // 0..90, share of the previous frame in %

    public int FrameRate { get; set; } = 60;           // 0 = unlimited
    public int ChristmasLook { get; set; } = 0;        // 0 in December, 1 always, 2 never
    public bool FillScreen { get; set; } = false;
    public int ScoreColor { get; set; } = 0;           // Scoreboard.Colors index, 0 = original
    public string ScoreLogo { get; set; } = "";
    public string ScoreFull { get; set; } = "";        // a whole scoreboard picture (overrides colour and logo)        // picture instead of "EA SPORTS" on the scoreboard
    public string ScoreWritten { get; set; } = "0|";   // what data7's scoreboard holds now
    public string MenuMusic { get; set; } = "";        // own song for the menus, "" = FIFA's music
    public bool GoalParty { get; set; } = false;       // party after goals (ReShade effects)
    public int GoalPartyStyle { get; set; } = 1;       // 1 snow, 2 fireworks, 3 both
    public bool Disco { get; set; } = false;           // disco stadium (ReShade effect)
    public int Weather { get; set; } = 0;              // 0 clear, 1 rain, 2 storm, 3 fog, 4 cloudy, 5 snow (ReShade)
    public string ChannelLogo { get; set; } = "";      // picture for the TV channel logo (ReShade effect), "" = off
    public string AntiAlias { get; set; } = "none";     // swap_post_effect: none, fxaa, fxaa_extreme
    public int Anisotropic { get; set; } = 3;          // anisotropic_override: -1 game's own, 3 = 4x .. 5 = 16x
    public int FpsCounter { get; set; } = -1;          // -1 off, 0..3 corner (top left, top right, bottom left, bottom right)
    public int BigHead { get; set; } = 0;              // head size percent, 0 = original
    public string PostColor { get; set; } = "";        // goal post colour RRGGBB, "" = original white
    public int CameraHeight { get; set; } = 0;         // match camera height percent, 0 = original
    public int CameraDistance { get; set; } = 0;       // match camera distance percent, 0 = original
    public int CameraZoom { get; set; } = 0;           // match camera zoom percent, 0 = original
    public int CameraShake { get; set; } = 0;          // 0 off, 1 gentle, 2 medium, 3 strong (handheld camera)
    public int RetroSound { get; set; } = 0;           // 0 off .. 3 very crunchy      // stretch the 16:9 picture over a differently shaped screen
    public int BallSize { get; set; } = 0;             // percent of the original, 0 = original
    public int BallBounce { get; set; } = 0;           // percent of the original bounciness, 0 = original
    public int Gravity { get; set; } = 0;              // percent of the original gravity (17 = Moon), 0 = original
    public int GameSpeed { get; set; } = 0;            // match speed percent, 0 = original
    public bool EndlessMatch { get; set; } = false;    // halves never end (Training mode+)
    public bool GoalText { get; set; } = false;        // big GOOOOL! after goals
    public bool GoalXpError { get; set; } = false;     // silly XP error box after goals
    public bool SunsetMatch { get; set; } = false;     // warm evening tint over matches
    public int PostBonk { get; set; } = 0;             // cartoon bonk on post/bar: 0 off, 1 soft, 2 normal, 3 loud
    public int SaveChicken { get; set; } = 0;          // rubber chicken on keeper saves: 0 off, 1 soft, 2 normal, 3 loud
    public bool Win95Scoreboard { get; set; } = false; // Windows 95 style score window
    public bool ManOfMatch { get; set; } = false;      // trophy card at full time
    public bool BallSparkles { get; set; } = false;    // stars off the ball after hard shots
    public bool PowerShot { get; set; } = false;       // ball on fire after hard shots (look only)
    public int Vuvuzela { get; set; } = 0;             // vuvuzela crowd: 0 off, 1 soft, 2 normal, 3 loud
    public int AdRotate { get; set; } = 0;             // dynamic ad boards: seconds between ad changes, 0 off, -1 after every goal
    public bool AdRandom { get; set; } = false;        // dynamic ad boards: random order
    public string Sponsors { get; set; } = "";         // own sponsors, split by commas
    public int GoalConfetti { get; set; } = 0;         // 0 off, 1 colourful, 2 gold, 3 Olympic colours
    public int GoalSlowMo { get; set; } = 0;           // game speed percent for a few seconds after a goal, 0 = off
    public int Keepers { get; set; } = 0;              // 0 normal, 1 frozen, 2 wandering (Training mode+)
    public int Crowd { get; set; } = 0;                // 0 FIFA's crowd, 1 PES 6's (from the player's ISO), 2/3 FIFA 2005's (from the player's zip)
    public int Commentary { get; set; } = 0;           // 0 FIFA's, 1 meme goal commentary (from the player's Bomba Patch ISO)
    public int PitchTheme { get; set; } = 0;           // 0 normal, 1 ice (slides too), 2 lava, 3 desert, 4 neon, 5 candy, 6 night sky, 7 retro, 8 beach, 9 futsal
    public int PitchThemeWritten { get; set; } = 0;    // the theme data7's grass texture is made for
    public int BallColor { get; set; } = 0;           // BallTexture.Colors index, 0 = original
    public int BallColorWritten { get; set; } = 0;     // the colour the balls in data7 have now
    public int BallShape { get; set; } = 0;            // BallShape.Names index, 0 = round
    public int BallTrail { get; set; } = 0;            // 0 off, 1 fire, 2 rainbow, 3 ice, 4 gold
    public int BallGlow { get; set; } = 0;             // 0 off, 1 white, 2 neon blue, 3 neon green, 4 fire, 5 gold, 6 rainbow, 7 pulsating, 8 custom
    public int BallGlowColor { get; set; } = 0xFF30C8; // custom glow colour, 0xRRGGBB
    public int BallGlowStrength { get; set; } = 100;   // percent, 0-200
    public int NetSound { get; set; } = 0;             // net swish: 0 off, 1 soft, 2 normal, 3 loud
    public int NetMovement { get; set; } = 0;          // 0 FIFA 08, 1 PES 6 (bulge, snap back, wobble)
    public int NetWind { get; set; } = 0;              // net sway: 0 off, 1 light breeze, 2 windy
    public int NetAnim { get; set; } = 0;              // 0 off, 1 scrolling, 2 rainbow, 3 pulse, 4 disco
    public int BallShapeWritten { get; set; } = 0;     // the shape the ball models in data7 have now
    public int RefereeColor { get; set; } = 0;         // RefereeKit.Colors index, 0 = original
    public int RefereeColorWritten { get; set; } = 0;  // the colour the referee kits in data7 have now
    public string BallPicture { get; set; } = "";      // picture file for the "My picture..." ball
    public string BallPictureWritten { get; set; } = "";
    public string AdPicture { get; set; } = "";        // picture on every ad board, "" = original
    public string AdPictureWritten { get; set; } = "";
    public int Beginner { get; set; } = 0;            // steps below Amateur when Amateur is picked, 0 = off

    public int NetWidth { get; set; } = 0;             // goal net size in cm, 0 = original (744)
    public int NetHeight { get; set; } = 0;            // 0 = original (250)
    public int NetDepth { get; set; } = 0;             // 0 = original (229)
    public int NetRoof { get; set; } = 0;              // 0 = original (198)
    public int NetPoleHeight { get; set; } = 0;        // 0 = original (91)
    public int NetPoleBack { get; set; } = 0;          // 0 = original (61)
    public int NetLift { get; set; } = 0;              // box net: back of the roof raised, cm (0 = flat)
    public double NetTightness { get; set; } = 0;         // net tightness (1.01 = original, lower = baggier), 0 = original
    public int NetBounce { get; set; } = 0;               // ball bounce off the net in percent, 0 = original
    public bool NetPesStyle { get; set; } = false;        // old setting (PES 6 style), read once as tightness 0.93 / bounce 30
    public double NetSoftness { get; set; } = 0;          // net shape passes per step, 0 = original (3); fewer = softer
    public string NetTexture { get; set; } = "";       // "" = original, "style:N" or "picture:<file>"

    public string GameExe { get; set; } = "";          // empty = auto-detect
    public string GameData { get; set; } = "";

    static string FilePath => Path.Combine(AppContext.BaseDirectory, "launcher.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static LauncherSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllText(FilePath)) ?? new();
        }
        catch (Exception) { /* broken file: start from defaults */ }
        return new();
    }

    public void Save() => File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));

    /// <summary>Command-line flags for fifa08.exe.</summary>
    public List<string> GameArguments(string gameData)
    {
        var args = new List<string>
        {
            $"--game_data_root={gameData}",
            "--gpu_plugin=xenos",
            "--edram_ownership_no_wrap=true",
            Fullscreen ? "--fullscreen" : "--no-fullscreen",
            $"--resolution_scale={Math.Clamp(RenderScale, 1, 3)}",
            $"--present_effect={Upscaling}",
            "--log_level=info",
            "--log_file=run.log",
        };
        if (!Fullscreen && TryParseSize(WindowSize, out int w, out int h))
        {
            args.Add($"--window_width={w}");
            args.Add($"--window_height={h}");
        }
        if (FillScreen)
            args.Add("--present_letterbox=false");
        if (AntiAlias is "fxaa" or "fxaa_extreme")
            args.Add($"--swap_post_effect={AntiAlias}");
        if (Anisotropic != 3)
            args.Add($"--anisotropic_override={Math.Clamp(Anisotropic, -1, 5)}");
        if (FpsCounter is >= 0 and <= 3)
        {
            args.Add("--fps_counter=true");
            args.Add($"--fps_counter_corner={FpsCounter}");
        }
        if (Monitor > 0)
            args.Add($"--monitor={Monitor}");

        double s = Math.Clamp(Sharpness, 0, 100) / 100.0;
        if (Upscaling == "fsr")
            args.Add(FormattableString.Invariant($"--present_fsr_sharpness_reduction={2.0 * (1.0 - s):0.00}"));
        else if (Upscaling == "cas")
            args.Add(FormattableString.Invariant($"--present_cas_additional_sharpness={s:0.00}"));
        if (MotionBlur > 0)
            args.Add(FormattableString.Invariant($"--motion_blur={Math.Clamp(MotionBlur, 0, 90) / 100.0:0.0}"));

        // Saved as all zero for the original net, else all set.
        if (NetWidth > 0)
        {
            args.Add($"--goalnet_width={NetWidth}");
            args.Add($"--goalnet_height={NetHeight}");
            args.Add($"--goalnet_depth={NetDepth}");
            args.Add($"--goalnet_roof={NetRoof}");
            args.Add($"--goalnet_pole_height={NetPoleHeight}");
            args.Add($"--goalnet_pole_back={NetPoleBack}");
            if (NetLift != 0)
                args.Add($"--goalnet_lift={NetLift}");
        }
        if (NetPesStyle && NetTightness == 0)
            (NetTightness, NetBounce, NetPesStyle) = (0.93, 30, false);
        // "Random" net style: a different one for every match (this Play).
        var (passes, tight, bounce) = NetBounce == GoalNetWindow.RandomBounce
            ? GoalNetWindow.RandomStyle()
            : (NetSoftness, NetTightness, NetBounce);
        if (passes > 0)
            args.Add(FormattableString.Invariant($"--goalnet_iterations={Math.Max(1, passes):0.##}"));
        if (tight > 0)
            args.Add(FormattableString.Invariant($"--goalnet_tightness={tight:0.###}"));
        if (bounce > 0)
            args.Add($"--goalnet_bounce={bounce}");
        if (BallSize > 0 && BallSize != 100)
            args.Add($"--ball_size={Math.Clamp(BallSize, 25, 500)}");
        if (BallBounce > 0 && BallBounce != 100)
            args.Add($"--ball_bounce={Math.Clamp(BallBounce, 10, 200)}");
        if (Gravity > 0 && Gravity != 100)
            args.Add($"--gravity={Math.Clamp(Gravity, 5, 300)}");
        if (GameSpeed > 0 && GameSpeed != 100)
            args.Add($"--game_speed={Math.Clamp(GameSpeed, 25, 200)}");
        if (EndlessMatch)
            args.Add("--endless_match=true");
        if (BallTrail is >= 1 and <= 4)
            args.Add($"--ball_trail={BallTrail}");
        if (BallGlow is >= 1 and <= 8)
        {
            args.Add($"--ball_glow={BallGlow}");
            args.Add($"--ball_glow_strength={Math.Clamp(BallGlowStrength, 0, 200)}");
            if (BallGlow == 8)
                args.Add($"--ball_glow_color={BallGlowColor & 0xFFFFFF}");
        }
        if (NetMovement == 1)
            args.Add("--net_pes=true");
        if (NetSound is >= 1 and <= 3)
            args.Add($"--net_sound={NetSound}");
        if (NetWind is >= 1 and <= 2)
            args.Add($"--net_wind={NetWind}");
        if (NetAnim is >= 1 and <= 4)
            args.Add($"--net_anim={NetAnim}");
        if (AdBoards.IsAnimated(AdPicture))
            args.Add("--ad_anim=8");
        else if (AdRotate is 15 or 30 or 60 or -1)
        {
            args.Add($"--ad_rotate={AdRotate}");
            if (AdRandom)
                args.Add("--ad_random=true");
        }
        if (GoalText)
            args.Add("--goal_text=true");
        if (GoalXpError)
            args.Add("--goal_xp_error=true");
        if (SunsetMatch)
            args.Add("--sunset_match=true");
        if (PostBonk is >= 1 and <= 3)
            args.Add($"--post_bonk={PostBonk}");
        if (SaveChicken is >= 1 and <= 3)
            args.Add($"--save_chicken={SaveChicken}");
        if (Win95Scoreboard)
            args.Add("--win95_scoreboard=true");
        if (ManOfMatch)
            args.Add("--man_of_match=true");
        if (BallSparkles)
            args.Add("--ball_sparkles=true");
        if (PowerShot)
            args.Add("--power_shot=true");
        if (Vuvuzela is >= 1 and <= 3)
            args.Add($"--vuvuzela={Vuvuzela}");
        if (GoalConfetti is >= 1 and <= 3)
            args.Add($"--goal_confetti={GoalConfetti}");
        if (GoalSlowMo is > 0 and < 100)
            args.Add($"--goal_slowmo={GoalSlowMo}");
        if (Keepers is 1 or 2)
            args.Add($"--no_goalkeeper={Keepers}");
        if (PitchTheme == 1)
            args.Add("--ice_pitch=true");
        if (PitchTheme > 0)
            args.Add($"--pitch_theme={Math.Clamp(PitchTheme, 1, 9)}");
        if (Crowd == 1 && File.Exists(PesCrowd.OutputPath(gameData)))
            args.Add($"--crowd_pcm={PesCrowd.OutputPath(gameData)}");
        if (Crowd is 2 or 3 && File.Exists(FifaCrowd.OutputPath(gameData, Crowd == 3)))
            args.Add($"--crowd_pcm={FifaCrowd.OutputPath(gameData, Crowd == 3)}");
        bool meme = Commentary == 1 && MemeCommentary.IsReady(gameData);
        if (meme)
        {
            args.Add($"--speech_dir={MemeCommentary.Folder(gameData)}");
            args.Add($"--xma_marker_dir={MemeCommentary.ClipFolder(gameData)}");
        }
        if (GoalCheer.IsReady(gameData))
            args.Add($"--goal_cheer_pcm={GoalCheer.File(gameData)}");
        // One marker folder for all clips (whistle 900, menu sounds 901/902): the commentary's
        // when it is on, else the whistle's, else the menu sounds'; the other clips are copied in.
        var clips = new List<string>();
        if (Whistle.IsReady(gameData))
            clips.Add(Whistle.ClipFile(gameData));
        clips.AddRange(MenuSounds.ClipFiles(gameData));
        if (clips.Count > 0)
        {
            string markerDir = meme ? MemeCommentary.ClipFolder(gameData)
                             : Whistle.IsReady(gameData) ? Whistle.Folder(gameData) : MenuSounds.Folder(gameData);
            foreach (string clip in clips)
                if (!string.Equals(Path.GetDirectoryName(clip), markerDir, StringComparison.OrdinalIgnoreCase))
                    File.Copy(clip, Path.Combine(markerDir, Path.GetFileName(clip)), true);
            if (!meme)
                args.Add($"--xma_marker_dir={markerDir}");
        }
        if (RetroSound > 0)
            args.Add($"--retro_sound={Math.Clamp(RetroSound, 1, 3)}");
        if (MenuMusic.Length > 0 && File.Exists(MenuMusic))
            args.Add($"--menu_music={MenuMusic}");
        if (BigHead > 0 && BigHead != 100)
            args.Add($"--big_head={Math.Clamp(BigHead, 25, 400)}");
        if (PostColor.Length == 6)
            args.Add($"--goal_post_color={PostColor}");
        if (CameraHeight > 0 && CameraHeight != 100)
            args.Add($"--camera_height={CameraHeight}");
        if (CameraDistance > 0 && CameraDistance != 100)
            args.Add($"--camera_distance={CameraDistance}");
        if (CameraZoom > 0 && CameraZoom != 100)
            args.Add($"--camera_zoom={CameraZoom}");
        if (CameraShake is >= 1 and <= 3)
            args.Add($"--camera_shake={CameraShake}");
        if (GoalParty)
            args.Add("--goal_party=true");
        if (Beginner > 0)
            args.Add($"--difficulty_beginner={Math.Clamp(Beginner, 1, 6)}");

        if (FrameRate <= 0)
        {
            args.Add("--no-vsync");
        }
        else
        {
            args.Add("--vsync");
            args.Add($"--video_mode_refresh_rate={Math.Clamp(FrameRate, 24, 240)}");
        }
        return args;
    }

    public static bool TryParseSize(string text, out int w, out int h)
    {
        w = h = 0;
        var parts = text.Split('x');
        return parts.Length == 2 && int.TryParse(parts[0], out w) && int.TryParse(parts[1], out h);
    }
}
