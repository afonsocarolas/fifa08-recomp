using System;
using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Fifa08Launcher;

/// <summary>
/// A calm break: slowly drifting colours, a breathing guide (in 4 s, hold 4 s,
/// out 6 s) with a growing and shrinking circle, an optional generated ocean
/// sound and a 1/3/5-minute timer. Like AEmulator X's Relax mode.
/// </summary>
public partial class RelaxWindow : Window
{
    static readonly (string text, double seconds, double from, double to)[] Steps =
    {
        ("Breathe in", 4, 0.6, 1.0),
        ("Hold", 4, 1.0, 1.0),
        ("Breathe out", 6, 1.0, 0.6),
    };

    static readonly string[] Messages =
    {
        "You are doing okay. One breath at a time.",
        "Feelings come and go, like waves. This one will pass too.",
        "You matter, and you are not alone.",
        "It's okay to take a break. You deserve rest.",
        "You made a lot of cool things today. Be proud of yourself.",
        "Talking to someone you trust can make heavy things lighter.",
        "Slow breath in... and let it go.",
        "You are stronger than you feel right now.",
        "Tomorrow is a new match.",
    };

    readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(40) };
    readonly DateTime start = DateTime.Now;
    DateTime? endAt;
    SoundPlayer? ocean;

    public RelaxWindow()
    {
        InitializeComponent();
        TimerBox.SelectedIndex = 0;
        tick.Tick += (_, _) => Update();
        tick.Start();
        Closed += (_, _) =>
        {
            tick.Stop();
            ocean?.Stop();
        };
    }

    void Update()
    {
        double t = (DateTime.Now - start).TotalSeconds;

        // Breathing: 14 s cycle.
        double cycle = 0;
        foreach (var s in Steps)
            cycle += s.seconds;
        double inCycle = t % cycle;
        foreach (var s in Steps)
        {
            if (inCycle < s.seconds)
            {
                double f = inCycle / s.seconds;
                double eased = 0.5 - 0.5 * Math.Cos(Math.PI * f);
                double scale = s.from + (s.to - s.from) * eased;
                CircleScale.ScaleX = CircleScale.ScaleY = scale;
                Phase.Text = s.text;
                Count.Text = ((int)Math.Ceiling(s.seconds - inCycle)).ToString();
                break;
            }
            inCycle -= s.seconds;
        }

        // A kind message every 20 s: fades in, stays, fades out.
        double inMessage = t % 20;
        Kind.Text = Messages[(int)(t / 20) % Messages.Length];
        Kind.Opacity = 0.85 * Math.Clamp(Math.Min(inMessage / 2, (20 - inMessage) / 2), 0, 1);

        // Colours drift slowly (a full turn in about two minutes).
        Top.Color = Drift(t / 120.0, 0.35, 0.30);
        Bottom.Color = Drift(t / 120.0 + 0.33, 0.30, 0.28);

        if (endAt is DateTime end)
        {
            var left = end - DateTime.Now;
            if (left <= TimeSpan.Zero)
            {
                endAt = null;
                ocean?.Stop();
                OceanBox.IsChecked = false;
                TimeLeft.Text = "Time's up. Well done.";
            }
            else
                TimeLeft.Text = $"{(int)left.TotalMinutes}:{left.Seconds:00} left";
        }
    }

    /// <summary>A soft colour going round the hue circle.</summary>
    static Color Drift(double turn, double saturation, double value)
    {
        double h = (turn % 1 + 1) % 1 * 6;
        int i = (int)h;
        double f = h - i, p = value * (1 - saturation), q = value * (1 - saturation * f),
               u = value * (1 - saturation * (1 - f));
        var (r, g, b) = i switch
        {
            0 => (value, u, p), 1 => (q, value, p), 2 => (p, value, u),
            3 => (p, q, value), 4 => (u, p, value), _ => (value, p, q),
        };
        return Color.FromRgb((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
    }

    void OnOcean(object sender, RoutedEventArgs e)
    {
        if (OceanBox.IsChecked == true)
        {
            ocean ??= new SoundPlayer(new MemoryStream(OceanWav()));
            ocean.PlayLooping();
        }
        else
            ocean?.Stop();
    }

    void OnTimer(object sender, SelectionChangedEventArgs e)
    {
        int minutes = int.Parse((TimerBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "0");
        endAt = minutes > 0 ? DateTime.Now.AddMinutes(minutes) : null;
        if (minutes == 0 && TimeLeft != null)
            TimeLeft.Text = "In 4 s, hold 4 s, out 6 s. Follow the circle.";
    }

    void OnClose(object sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// 24 s of generated waves: brown noise whose loudness rises and falls
    /// like waves (8 s apart), mono 22 kHz, made to loop without a click.
    /// </summary>
    static byte[] OceanWav()
    {
        const int rate = 22050, seconds = 24, n = rate * seconds;
        var rnd = new Random(7);
        var samples = new short[n];
        double brown = 0;
        for (int i = 0; i < n; i++)
        {
            brown = (brown + (rnd.NextDouble() * 2 - 1) * 0.02) * 0.998;
            double tt = (double)i / rate;
            double wave = 0.35 + 0.65 * Math.Pow(0.5 - 0.5 * Math.Cos(2 * Math.PI * tt / 8), 2);
            samples[i] = (short)Math.Clamp(brown * wave * 3.5 * 32767, short.MinValue, short.MaxValue);
        }
        // Loop seam: fade the last half second into the start.
        int fade = rate / 2;
        for (int i = 0; i < fade; i++)
        {
            double w = (double)i / fade;
            samples[n - fade + i] = (short)(samples[n - fade + i] * (1 - w) + samples[i] * w);
        }
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
        bw.Write(36 + n * 2);
        bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
        bw.Write(16);
        bw.Write((short)1);
        bw.Write((short)1);
        bw.Write(rate);
        bw.Write(rate * 2);
        bw.Write((short)2);
        bw.Write((short)16);
        bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
        bw.Write(n * 2);
        foreach (short s in samples)
            bw.Write(s);
        bw.Flush();
        return ms.ToArray();
    }
}
