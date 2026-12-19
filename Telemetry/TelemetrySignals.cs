using System;
using System.Collections.Generic;

namespace ShakerRouter.Telemetry;

/// <summary>How a telemetry value is turned into something you feel.</summary>
public enum EffectKind
{
    /// <summary>Continuous rumble. Its strength follows the value (0 to 1).</summary>
    Rumble,

    /// <summary>Repeating beats while the value is above zero. The value sets their strength.</summary>
    Pulse,

    /// <summary>A double beat ("lub-dub") at a rate the telemetry sets, like a heartbeat.</summary>
    Heartbeat,

    /// <summary>A one-shot hit fired by an event, such as a touchdown or a hull hit.</summary>
    Thump,
}

/// <summary>One telemetry effect: a matrix row in telemetry mode.</summary>
public sealed class TelemetrySignalInfo
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Group { get; init; }
    public required string Description { get; init; }
    public required EffectKind Kind { get; init; }

    /// <summary>Main frequency in Hz. For a thump, the frequency it starts at.</summary>
    public double Hz { get; init; } = 40;

    /// <summary>Thump only: the frequency it falls to.</summary>
    public double EndHz { get; init; } = 25;

    /// <summary>Pulse only: beats per second.</summary>
    public double RateHz { get; init; } = 8;

    /// <summary>Thump decay or pulse beat decay, in seconds.</summary>
    public double Decay { get; init; } = 0.12;

    /// <summary>Share of band-limited noise mixed into the tone, 0 to 1. Noise makes it feel rough.</summary>
    public double Noise { get; init; } = 0.3;
}

/// <summary>
/// Every telemetry effect, in matrix row order. The order is only for display: saved routes
/// are keyed by <see cref="TelemetrySignalInfo.Id"/>, so rows can be added or moved later.
/// </summary>
public static class TelemetrySignals
{
    public static readonly IReadOnlyList<TelemetrySignalInfo> All = new List<TelemetrySignalInfo>
    {
        // ---- Flight ----
        new() { Id = "speed", Group = "Flight", Name = "Speed", Kind = EffectKind.Rumble, Hz = 32, Noise = 0.45,
                Description = "Rumble that grows with ship speed (full at 1,000 m/s)." },
        new() { Id = "gforce", Group = "Flight", Name = "G-force", Kind = EffectKind.Rumble, Hz = 26, Noise = 0.25,
                Description = "Rumble that grows with the G you pull (full at 9 G)." },
        new() { Id = "boost", Group = "Flight", Name = "Afterburner", Kind = EffectKind.Rumble, Hz = 38, Noise = 0.5,
                Description = "Rumble while boost runs. Follows the boost output." },
        new() { Id = "boost_kick", Group = "Flight", Name = "Boost kick", Kind = EffectKind.Thump, Hz = 55, EndHz = 30, Decay = 0.18,
                Description = "A kick when you engage the afterburner." },
        new() { Id = "atmo", Group = "Flight", Name = "Atmosphere buffet", Kind = EffectKind.Rumble, Hz = 24, Noise = 0.85,
                Description = "Rough buffeting from flying fast through thick air." },
        new() { Id = "stick_shaker", Group = "Flight", Name = "Stall warning", Kind = EffectKind.Pulse, Hz = 30, RateHz = 14, Decay = 0.05, Noise = 0.1,
                Description = "The game's stick shaker: fast beats near a stall or other danger." },

        // ---- Force feedback (the game's own axis feedback values) ----
        new() { Id = "ff_pitch", Group = "Force feedback", Name = "Pitch", Kind = EffectKind.Rumble, Hz = 30, Noise = 0.2,
                Description = "Pitch axis force feedback (largest of resistance and damping)." },
        new() { Id = "ff_roll", Group = "Force feedback", Name = "Roll", Kind = EffectKind.Rumble, Hz = 34, Noise = 0.2,
                Description = "Roll axis force feedback. Try it on your left and right shakers." },
        new() { Id = "ff_yaw", Group = "Force feedback", Name = "Yaw", Kind = EffectKind.Rumble, Hz = 38, Noise = 0.2,
                Description = "Yaw axis force feedback." },
        new() { Id = "ff_lateral", Group = "Force feedback", Name = "Strafe left/right", Kind = EffectKind.Rumble, Hz = 42, Noise = 0.2,
                Description = "Lateral thrust force feedback." },
        new() { Id = "ff_longitudinal", Group = "Force feedback", Name = "Strafe fwd/back", Kind = EffectKind.Rumble, Hz = 46, Noise = 0.2,
                Description = "Forward and back thrust force feedback." },
        new() { Id = "ff_vertical", Group = "Force feedback", Name = "Strafe up/down", Kind = EffectKind.Rumble, Hz = 50, Noise = 0.2,
                Description = "Vertical thrust force feedback." },

        // ---- Landing ----
        new() { Id = "touchdown", Group = "Landing", Name = "Touchdown", Kind = EffectKind.Thump, Hz = 45, EndHz = 22, Decay = 0.3, Noise = 0.5,
                Description = "A thud when the ship lands. Harder landings hit harder." },
        new() { Id = "gear_motor", Group = "Landing", Name = "Gear moving", Kind = EffectKind.Rumble, Hz = 48, Noise = 0.35,
                Description = "Motor hum while the landing gear, VTOL or transformation moves." },
        new() { Id = "gear_lock", Group = "Landing", Name = "Gear locked", Kind = EffectKind.Thump, Hz = 60, EndHz = 40, Decay = 0.08, Noise = 0.2,
                Description = "A clunk when the gear finishes moving." },

        // ---- Combat ----
        new() { Id = "recoil", Group = "Combat", Name = "Gun recoil", Kind = EffectKind.Pulse, Hz = 50, RateHz = 11, Decay = 0.04, Noise = 0.35,
                Description = "Punchy beats while your weapons fire. Follows the game's recoil value." },
        new() { Id = "hit", Group = "Combat", Name = "Taking hits", Kind = EffectKind.Thump, Hz = 50, EndHz = 28, Decay = 0.2, Noise = 0.5,
                Description = "A hit when the ship's HIT warning lamp lights." },
        new() { Id = "shield_hit", Group = "Combat", Name = "Shield damage", Kind = EffectKind.Thump, Hz = 42, EndHz = 30, Decay = 0.15, Noise = 0.4,
                Description = "A hit each time your shields drop. Bigger drops hit harder." },
        new() { Id = "hull_damage", Group = "Combat", Name = "Hull damage", Kind = EffectKind.Thump, Hz = 40, EndHz = 20, Decay = 0.45, Noise = 0.6,
                Description = "A heavy hit each time the ship's health drops." },
        new() { Id = "missile_warning", Group = "Combat", Name = "Missile warning", Kind = EffectKind.Pulse, Hz = 55, RateHz = 4, Decay = 0.08, Noise = 0.05,
                Description = "Steady beats while a missile is inbound." },
        new() { Id = "proximity", Group = "Combat", Name = "Proximity warning", Kind = EffectKind.Pulse, Hz = 45, RateHz = 2.5, Decay = 0.1, Noise = 0.05,
                Description = "Slow beats while the proximity warning is on." },
        new() { Id = "countermeasure", Group = "Combat", Name = "Countermeasure", Kind = EffectKind.Thump, Hz = 65, EndHz = 45, Decay = 0.07, Noise = 0.3,
                Description = "A pop each time a flare or chaff charge fires." },

        // ---- Ship systems ----
        new() { Id = "engines", Group = "Ship", Name = "Engines on", Kind = EffectKind.Rumble, Hz = 30, Noise = 0.4,
                Description = "Low idle hum while the engines are powered." },
        new() { Id = "qt_spool", Group = "Ship", Name = "Quantum spool", Kind = EffectKind.Rumble, Hz = 36, Noise = 0.3,
                Description = "Builds up while the quantum drive spools and aligns." },
        new() { Id = "qt_travel", Group = "Ship", Name = "Quantum travel", Kind = EffectKind.Rumble, Hz = 22, Noise = 0.6,
                Description = "Deep rumble while in quantum travel." },
        new() { Id = "qt_jump", Group = "Ship", Name = "Quantum jump/exit", Kind = EffectKind.Thump, Hz = 40, EndHz = 18, Decay = 0.6, Noise = 0.5,
                Description = "A big hit when quantum travel starts, and a lighter one when it ends." },

        // ---- Character ----
        new() { Id = "heartbeat", Group = "Character", Name = "Heartbeat", Kind = EffectKind.Heartbeat, Hz = 40, Decay = 0.09, Noise = 0.05,
                Description = "Your character's heart rate. Gets stronger as it climbs." },
        new() { Id = "seat", Group = "Character", Name = "Seat in/out", Kind = EffectKind.Thump, Hz = 45, EndHz = 30, Decay = 0.12, Noise = 0.3,
                Description = "A bump when you sit down in or leave a seat." },
        new() { Id = "death", Group = "Character", Name = "Downed or dead", Kind = EffectKind.Thump, Hz = 35, EndHz = 15, Decay = 0.9, Noise = 0.6,
                Description = "A long heavy hit when your character goes down or dies." },
    };

    public static int Count => All.Count;

    private static readonly Dictionary<string, int> IndexById = BuildIndex();

    private static Dictionary<string, int> BuildIndex()
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < All.Count; i++) map[All[i].Id] = i;
        return map;
    }

    /// <summary>Row index for an id, or -1.</summary>
    public static int IndexOf(string id) => IndexById.TryGetValue(id, out int i) ? i : -1;
}
