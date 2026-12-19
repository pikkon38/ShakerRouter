using System.Collections.Generic;

namespace ShakerRouter.Models;

/// <summary>What the game is rendering, which follows the Windows default device's speaker setup.</summary>
public enum SourceLayout
{
    Stereo,
    Surround51,
    Surround71,
}

public static class SourceLayoutNames
{
    public static string Display(SourceLayout layout) => layout switch
    {
        SourceLayout.Stereo => "Stereo",
        SourceLayout.Surround51 => "5.1",
        _ => "7.1",
    };

    public static SourceLayout FromChannelCount(int channels) =>
        channels >= 8 ? SourceLayout.Surround71 :
        channels >= 4 ? SourceLayout.Surround51 :
        SourceLayout.Stereo;
}

public sealed class OutputDeviceInfo
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required int Channels { get; init; }
    public required int SampleRate { get; init; }
    public required uint ChannelMask { get; init; }
    public bool IsDefault { get; init; }

    public string Display => $"{Name}  ({Channels}ch{(IsDefault ? ", Windows default" : "")})";
    public override string ToString() => Display;
}

public sealed class DefaultDeviceInfo
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required int Channels { get; init; }
    public SourceLayout Layout => SourceLayoutNames.FromChannelCount(Channels);
}

/// <summary>Persisted routing for one output device and one source layout.</summary>
public sealed class RoutingProfileDto
{
    public int OutputChannels { get; set; }
    public float[] Matrix { get; set; } = System.Array.Empty<float>();
    public float[] Gains { get; set; } = System.Array.Empty<float>();
    public float[]? InputGains { get; set; }
    public bool[] LowPass { get; set; } = System.Array.Empty<bool>();
    public double[] Cutoffs { get; set; } = System.Array.Empty<double>();
    public bool[] Muted { get; set; } = System.Array.Empty<bool>();

    // Added in v0.2.1. Missing in older profiles: defaults are filled in on load.
    public bool[]? HighPass { get; set; }
    public double[]? HighPassCutoffs { get; set; }
    public string[]? PresetIds { get; set; }
}

/// <summary>
/// Persisted telemetry routing for one output device. Keyed by effect id (see TelemetrySignals),
/// so effects added in later versions start empty instead of breaking old profiles.
/// </summary>
public sealed class TelemetryProfileDto
{
    public int OutputChannels { get; set; }

    /// <summary>Effect id to one weight per output (0 to 1).</summary>
    public Dictionary<string, float[]> Routes { get; set; } = new();

    /// <summary>Effect id to its level (0 to 2).</summary>
    public Dictionary<string, float> Levels { get; set; } = new();
}

public sealed class AppSettings
{
    public string? OutputDeviceId { get; set; }
    public string ShareMode { get; set; } = "Shared";
    public string TargetProcess { get; set; } = "StarCitizen";
    public string LayoutOverride { get; set; } = "Auto";
    public bool Enabled { get; set; } = true;

    /// <summary>Master volume, 0 to 100 percent. Scales every output on top of the per output gains.</summary>
    public double MasterVolume { get; set; } = 100;
    public double TestToneHz { get; set; } = 45;
    public double TestToneLevel { get; set; } = 50;
    public bool TestTonePulsed { get; set; } = true;
    public string TestSignal { get; set; } = "Gunfire";

    /// <summary>Key: "{deviceId}|{SourceLayout}".</summary>
    public Dictionary<string, RoutingProfileDto> Profiles { get; set; } = new();

    // Added in v0.3.0: telemetry mode.

    /// <summary>"Audio", "Telemetry" or "Both".</summary>
    public string Source { get; set; } = "Audio";

    /// <summary>host:port of the game's telemetry service.</summary>
    public string TelemetryAddress { get; set; } = "127.0.0.1:2942";

    /// <summary>A passphrase pasted by hand, encrypted for this Windows user (DPAPI). Null = read it from the game profile.</summary>
    public string? TelemetryPassphraseProtected { get; set; }

    /// <summary>Key: output device id.</summary>
    public Dictionary<string, TelemetryProfileDto> TelemetryProfiles { get; set; } = new();
}
