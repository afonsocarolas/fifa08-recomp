using System;
using System.IO;

namespace Fifa08Launcher;

/// <summary>
/// The player's own sound after every goal, instead of FIFA's crowd cheer.
/// Any file Windows can play is turned into 48 kHz mono 16-bit (the rate of
/// FIFA's crowd streams) and the game's --goal_cheer_pcm option plays it.
/// </summary>
public static class GoalCheer
{
    const double MaxSeconds = 15;

    public static string Folder(string dataFolder) => Path.Combine(dataFolder, "custom_cheer");
    public static string File(string dataFolder) => Path.Combine(Folder(dataFolder), "cheer_48k_mono.raw");
    public static bool IsReady(string dataFolder) => System.IO.File.Exists(File(dataFolder));

    /// <summary>Makes the custom cheer; throws with a message a player can read.</summary>
    public static void Build(string soundFile, string dataFolder)
    {
        short[] pcm = Whistle.Decode(soundFile, 48000);
        if (pcm.Length == 0)
            throw new InvalidDataException("That sound file could not be read. Try a WAV or MP3 file.");
        if (pcm.Length > 48000 * MaxSeconds)
            pcm = pcm[..(int)(48000 * MaxSeconds)];
        Directory.CreateDirectory(Folder(dataFolder));
        var raw = new byte[pcm.Length * 2];
        Buffer.BlockCopy(pcm, 0, raw, 0, raw.Length);
        System.IO.File.WriteAllBytes(File(dataFolder), raw);
    }

    /// <summary>FIFA's own cheer comes back.</summary>
    public static void Remove(string dataFolder)
    {
        if (Directory.Exists(Folder(dataFolder)))
            Directory.Delete(Folder(dataFolder), recursive: true);
    }
}
