using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using NAudio.CoreAudioApi;
using ShakerRouter.Audio;
using ShakerRouter.Models;
using ShakerRouter.Telemetry;

namespace ShakerRouter.Services;

public static class DeviceService
{
    public static List<OutputDeviceInfo> ListOutputs()
    {
        var list = new List<OutputDeviceInfo>();
        using var enumerator = new MMDeviceEnumerator();

        string defaultId = string.Empty;
        try { defaultId = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console).ID; } catch { }

        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            try
            {
                var mix = device.AudioClient.MixFormat;
                list.Add(new OutputDeviceInfo
                {
                    Id = device.ID,
                    Name = device.FriendlyName,
                    Channels = mix.Channels,
                    SampleRate = mix.SampleRate,
                    ChannelMask = DeviceFormatInfo.ReadChannelMask(mix),
                    IsDefault = device.ID == defaultId,
                });
            }
            catch
            {
                // Device in a weird state (exclusive-locked by another app, driver issue). Skip it.
            }
        }

        return list.OrderBy(d => d.IsDefault).ThenBy(d => d.Name).ToList();
    }

    /// <summary>The device games render to. Its channel count decides what Star Citizen outputs.</summary>
    public static DefaultDeviceInfo? GetDefault()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console);
            return new DefaultDeviceInfo
            {
                Id = device.ID,
                Name = device.FriendlyName,
                Channels = device.AudioClient.MixFormat.Channels,
            };
        }
        catch
        {
            return null;
        }
    }
}

public static class ProcessService
{
    public const string DefaultTarget = "StarCitizen";

    /// <summary>Windowed processes, sorted, with Star Citizen pinned first even when not running.</summary>
    public static List<string> ListCandidates()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int self = Environment.ProcessId;

        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.Id != self && p.MainWindowHandle != IntPtr.Zero)
                    names.Add(p.ProcessName);
            }
            catch
            {
                // access denied on some system processes
            }
            finally
            {
                p.Dispose();
            }
        }

        names.Remove(DefaultTarget);
        var list = names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        list.Insert(0, DefaultTarget);
        return list;
    }
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly string _path;

    public SettingsStore()
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ShakerRouter");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "settings.json");
    }

    public string FilePath => _path;

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(_path))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path), Options) ?? new AppSettings();
        }
        catch
        {
            // Corrupt file: back it up and start fresh rather than crash.
            try { File.Copy(_path, _path + ".bad", true); } catch { }
        }
        return new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        try
        {
            string tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(settings, Options));
            File.Move(tmp, _path, true);
        }
        catch
        {
            // Non-fatal. Settings just won't persist this time.
        }
    }

    public static string ProfileKey(string deviceId, SourceLayout layout) => $"{deviceId}|{layout}";

    public static RoutingProfileDto ToDto(RoutingSnapshot s) => new()
    {
        OutputChannels = s.OutputChannels,
        Matrix = (float[])s.Matrix.Clone(),
        Gains = (float[])s.Gains.Clone(),
        InputGains = (float[])s.InputGains.Clone(),
        LowPass = (bool[])s.LowPassEnabled.Clone(),
        Cutoffs = (double[])s.Cutoffs.Clone(),
        Muted = (bool[])s.Muted.Clone(),
        HighPass = (bool[])s.HighPassEnabled.Clone(),
        HighPassCutoffs = (double[])s.HighPassCutoffs.Clone(),
        PresetIds = (string[])s.PresetIds.Clone(),
    };

    private static T[] Filled<T>(int n, T value)
    {
        var a = new T[n];
        Array.Fill(a, value);
        return a;
    }

    /// <summary>Returns null if the stored profile doesn't fit the device anymore.</summary>
    public static RoutingSnapshot? FromDto(RoutingProfileDto d, int outputChannels)
    {
        int n = outputChannels;
        if (d.OutputChannels != n) return null;
        if (d.Matrix.Length != RoutingSnapshot.MaxInputs * n || d.Gains.Length != n ||
            d.LowPass.Length != n || d.Cutoffs.Length != n || d.Muted.Length != n)
            return null;

        // Profiles saved before per-channel levels existed have no InputGains: default to 100%.
        float[] inputGains;
        if (d.InputGains != null && d.InputGains.Length == RoutingSnapshot.MaxInputs)
        {
            inputGains = (float[])d.InputGains.Clone();
        }
        else
        {
            inputGains = new float[RoutingSnapshot.MaxInputs];
            Array.Fill(inputGains, 1f);
        }

        return new RoutingSnapshot
        {
            OutputChannels = n,
            Matrix = (float[])d.Matrix.Clone(),
            Gains = (float[])d.Gains.Clone(),
            InputGains = inputGains,
            LowPassEnabled = (bool[])d.LowPass.Clone(),
            Cutoffs = (double[])d.Cutoffs.Clone(),
            Muted = (bool[])d.Muted.Clone(),
            HighPassEnabled = d.HighPass is { } hp && hp.Length == n ? (bool[])hp.Clone() : new bool[n],
            HighPassCutoffs = d.HighPassCutoffs is { } hc && hc.Length == n ? (double[])hc.Clone() : Filled(n, RoutingSnapshot.DefaultHighPassHz),
            PresetIds = d.PresetIds is { } ids && ids.Length == n ? Array.ConvertAll(ids, x => x ?? string.Empty) : Filled(n, string.Empty),
            // Telemetry routes are saved separately (TelemetryProfiles); Router.Load keeps the live ones.
            TelemetryMatrix = new float[TelemetrySignals.Count * n],
            TelemetryGains = Filled(TelemetrySignals.Count, 1f),
        };
    }
}

/// <summary>
/// Starting routes per source layout. Assumes the first three output jacks feed the
/// left, right and center transducers (TT25 pucks left/right, BST-1 seat).
/// Use the test signals to confirm, then remap or change presets.
/// </summary>
public static class DefaultProfiles
{
    // Input rows (fixed slot order from the capture).
    private const int FL = 0, FR = 1, C = 2, LFE = 3, RL = 4, RR = 5, SL = 6, SR = 7;

    public static RoutingSnapshot Create(SourceLayout layout, int outputChannels)
    {
        var s = RoutingSnapshot.CreateDefault(outputChannels);
        if (outputChannels < 1) return s;

        int left = 0;
        int right = outputChannels >= 2 ? 1 : 0;
        int center = outputChannels >= 3 ? 2 : -1;

        void Route(int input, int output, float weight)
        {
            if (output >= 0) s.Matrix[input * outputChannels + output] = weight;
        }

        switch (layout)
        {
            case SourceLayout.Surround71:
                // Sides carry guns and impacts; rears carry engines.
                Route(FL, left, 1f); Route(SL, left, 1f);
                Route(FR, right, 1f); Route(SR, right, 1f);
                Route(RL, center, 1f); Route(RR, center, 1f); Route(LFE, center, 1f);
                break;

            case SourceLayout.Surround51:
                // 5.1 has one surround pair. Engines and side guns share it, so the center gets half of each.
                Route(FL, left, 1f); Route(SL, left, 1f);
                Route(FR, right, 1f); Route(SR, right, 1f);
                Route(LFE, center, 1f); Route(SL, center, 0.5f); Route(SR, center, 0.5f);
                break;

            default:
                // Stereo: left/right only. Center gets a mono sum.
                Route(FL, left, 1f);
                Route(FR, right, 1f);
                Route(FL, center, 0.5f); Route(FR, center, 0.5f);
                break;
        }

        // Starting transducers: pucks on the side jacks, a BST-1 in the seat.
        // Change them per column in the app; this only sets the starting point.
        ApplyPreset(s, left, TransducerPresets.Find("dayton-tt25"));
        if (right != left) ApplyPreset(s, right, TransducerPresets.Find("dayton-tt25"));
        if (center >= 0) ApplyPreset(s, center, TransducerPresets.Find("dayton-bst1"));
        return s;
    }

    private static void ApplyPreset(RoutingSnapshot s, int output, TransducerPreset p)
    {
        if (output < 0 || output >= s.OutputChannels) return;
        s.PresetIds[output] = p.Id;
        s.LowPassEnabled[output] = p.LowPass;
        s.Cutoffs[output] = p.LowPassHz;
        s.HighPassEnabled[output] = p.HighPass;
        s.HighPassCutoffs[output] = p.HighPassHz;
    }
}

/// <summary>Saving, loading and default routes for the telemetry matrix.</summary>
public static class TelemetryProfiles
{
    public static TelemetryProfileDto ToDto(RoutingSnapshot s)
    {
        var dto = new TelemetryProfileDto { OutputChannels = s.OutputChannels };
        for (int g = 0; g < TelemetrySignals.Count; g++)
        {
            string id = TelemetrySignals.All[g].Id;
            var row = new float[s.OutputChannels];
            Array.Copy(s.TelemetryMatrix, g * s.OutputChannels, row, 0, s.OutputChannels);
            dto.Routes[id] = row;
            dto.Levels[id] = s.TelemetryGains[g];
        }
        return dto;
    }

    /// <summary>Returns false when the stored profile doesn't fit the device anymore.</summary>
    public static bool TryFromDto(TelemetryProfileDto? d, int outputChannels, out float[] matrix, out float[] gains)
    {
        int n = outputChannels;
        matrix = new float[TelemetrySignals.Count * n];
        gains = new float[TelemetrySignals.Count];
        Array.Fill(gains, 1f);
        if (d == null || d.OutputChannels != n) return false;

        for (int g = 0; g < TelemetrySignals.Count; g++)
        {
            string id = TelemetrySignals.All[g].Id;
            if (d.Routes.TryGetValue(id, out var row) && row != null && row.Length == n)
                for (int o = 0; o < n; o++) matrix[g * n + o] = Math.Clamp(row[o], 0f, 2f);
            if (d.Levels.TryGetValue(id, out float level))
                gains[g] = Math.Clamp(level, 0f, 2f);
        }
        return true;
    }

    /// <summary>
    /// Starting routes. Like the audio defaults, assumes jacks 1 and 2 are the left and right
    /// shakers and jack 3 is the seat. Combat goes left and right, the ship goes to the seat,
    /// and big events hit everything.
    /// </summary>
    public static void CreateDefault(int outputChannels, out float[] matrix, out float[] gains)
    {
        int n = outputChannels;
        matrix = new float[TelemetrySignals.Count * n];
        gains = new float[TelemetrySignals.Count];
        Array.Fill(gains, 1f);
        if (n < 1) return;

        int left = 0;
        int right = n >= 2 ? 1 : 0;
        int center = n >= 3 ? 2 : -1;

        var m = matrix;
        void Route(string id, int output, float weight)
        {
            int g = TelemetrySignals.IndexOf(id);
            if (g >= 0 && output >= 0) m[g * n + output] = Math.Max(m[g * n + output], weight);
        }
        void Sides(string id, float w) { Route(id, left, w); Route(id, right, w); }
        void Seat(string id, float w)
        {
            if (center >= 0) Route(id, center, w);
            else Sides(id, w);
        }
        void All(string id, float w) { Sides(id, w); Seat(id, w); }

        foreach (var id in new[] { "recoil", "hit", "shield_hit", "countermeasure", "stick_shaker", "missile_warning" })
            Sides(id, 1f);
        Sides("proximity", 0.6f);
        Sides("ff_roll", 0.6f);
        Sides("ff_lateral", 0.6f);

        foreach (var id in new[] { "gforce", "boost", "boost_kick", "atmo", "engines", "qt_spool", "qt_travel", "gear_motor", "gear_lock", "seat" })
            Seat(id, 1f);
        foreach (var id in new[] { "ff_pitch", "ff_yaw", "ff_longitudinal", "ff_vertical" })
            Seat(id, 0.6f);

        foreach (var id in new[] { "touchdown", "hull_damage", "qt_jump", "death" })
            All(id, 1f);

        // Speed and heartbeat play all the time, so they start off. Turn them on if you like them.
    }
}

/// <summary>Keeps a pasted telemetry passphrase encrypted for the current Windows user (DPAPI).</summary>
public static class PassphraseStore
{
    private static readonly byte[] Entropy = System.Text.Encoding.UTF8.GetBytes("ShakerRouter.Telemetry");

    public static string? Protect(string? passphrase)
    {
        if (string.IsNullOrEmpty(passphrase)) return null;
        try
        {
            var bytes = System.Security.Cryptography.ProtectedData.Protect(
                System.Text.Encoding.UTF8.GetBytes(passphrase), Entropy, System.Security.Cryptography.DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(bytes);
        }
        catch
        {
            return null;
        }
    }

    public static string? Unprotect(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return null;
        try
        {
            var bytes = System.Security.Cryptography.ProtectedData.Unprotect(
                Convert.FromBase64String(stored), Entropy, System.Security.Cryptography.DataProtectionScope.CurrentUser);
            return PassphraseLocator.Clean(System.Text.Encoding.UTF8.GetString(bytes));
        }
        catch
        {
            return null; // other user or machine: fall back to the game profile
        }
    }
}
