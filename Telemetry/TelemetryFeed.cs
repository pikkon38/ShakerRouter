using System.Threading;

namespace ShakerRouter.Telemetry;

/// <summary>
/// The latest telemetry, handed from the network thread to the audio thread.
/// One writer (the telemetry client), one reader (the effect synth). Lock free: each slot is
/// written and read with Volatile, and a thump is a sequence number that only goes up.
/// </summary>
public sealed class TelemetryFeed
{
    private readonly float[] _values = new float[TelemetrySignals.Count];
    private readonly float[] _rates = new float[TelemetrySignals.Count];
    private readonly int[] _triggerSeq = new int[TelemetrySignals.Count];
    private readonly float[] _triggerStrength = new float[TelemetrySignals.Count];
    private int _testSignal = -1;

    public int Count => TelemetrySignals.Count;

    /// <summary>Sets a Rumble, Pulse or Heartbeat value, 0 to 1.</summary>
    public void SetValue(int signal, float value)
    {
        if ((uint)signal < (uint)_values.Length)
            Volatile.Write(ref _values[signal], value < 0f ? 0f : value > 1f ? 1f : value);
    }

    /// <summary>Sets a live repeat rate in Hz (the heartbeat). 0 means use the signal's own rate.</summary>
    public void SetRate(int signal, float hz)
    {
        if ((uint)signal < (uint)_rates.Length) Volatile.Write(ref _rates[signal], hz);
    }

    /// <summary>Fires a Thump with a strength of 0 to 1.</summary>
    public void Trigger(int signal, float strength)
    {
        if ((uint)signal >= (uint)_triggerSeq.Length) return;
        Volatile.Write(ref _triggerStrength[signal], strength < 0f ? 0f : strength > 1f ? 1f : strength);
        Interlocked.Increment(ref _triggerSeq[signal]);
    }

    /// <summary>Drops every continuous value to zero, e.g. when the game stops sending.</summary>
    public void Clear()
    {
        for (int i = 0; i < _values.Length; i++)
        {
            Volatile.Write(ref _values[i], 0f);
            Volatile.Write(ref _rates[i], 0f);
        }
    }

    public float GetValue(int signal) => Volatile.Read(ref _values[signal]);
    public float GetRate(int signal) => Volatile.Read(ref _rates[signal]);
    public int GetTriggerSeq(int signal) => Volatile.Read(ref _triggerSeq[signal]);
    public float GetTriggerStrength(int signal) => Volatile.Read(ref _triggerStrength[signal]);

    /// <summary>The row whose Test button is on, or -1. The synth plays it at full strength.</summary>
    public int TestSignal
    {
        get => Volatile.Read(ref _testSignal);
        set => Volatile.Write(ref _testSignal, value);
    }
}
