using System;
using System.Threading;
using ShakerRouter.Audio.Dsp;
using ShakerRouter.Telemetry;

namespace ShakerRouter.Audio;

/// <summary>
/// Makes one low frequency signal per telemetry effect, sample by sample, from the latest
/// values on a <see cref="TelemetryFeed"/>. Telemetry arrives about 20 times a second, so every
/// value is smoothed here to avoid steps you can feel. Audio thread only, no allocations.
/// </summary>
public sealed class TelemetrySynth
{
    private readonly TelemetryFeed _feed;
    private readonly TelemetrySignalInfo[] _info;
    private readonly int _count;
    private readonly double _sampleRate;

    // Per effect state.
    private readonly float[] _target;
    private readonly float[] _amp;
    private readonly double[] _phase;
    private readonly double[] _beatPos;     // Pulse/Heartbeat: position in the current beat cycle, 0..1
    private readonly double[] _rate;        // Pulse/Heartbeat: current beats per second
    private readonly double[] _thumpTime;   // Thump: seconds since it fired; < 0 = idle
    private readonly float[] _thumpStrength;
    private readonly int[] _seenSeq;
    private readonly float[] _peakScratch;
    private readonly float[] _peaks;

    private readonly float _smoothRumble;
    private readonly float _smoothPulse;
    private readonly double _dt;

    // Shared rumble-band noise (25-90 Hz), roughly 0.35 RMS.
    private uint _noiseState = 0x2545F491;
    private LowPass24 _noiseLow;
    private HighPass24 _noiseHigh;
    private readonly double _noiseNorm;

    // Test button: play one effect at full strength. Thumps repeat every 1.2 s.
    private int _activeTest = -1;
    private double _testClock;

    public TelemetrySynth(TelemetryFeed feed, double sampleRate)
    {
        _feed = feed;
        _count = TelemetrySignals.Count;
        _info = new TelemetrySignalInfo[_count];
        for (int i = 0; i < _count; i++) _info[i] = TelemetrySignals.All[i];
        _sampleRate = sampleRate;
        _dt = 1.0 / sampleRate;

        _target = new float[_count];
        _amp = new float[_count];
        _phase = new double[_count];
        _beatPos = new double[_count];
        _rate = new double[_count];
        _thumpTime = new double[_count];
        Array.Fill(_thumpTime, -1.0);
        _thumpStrength = new float[_count];
        _seenSeq = new int[_count];
        for (int i = 0; i < _count; i++) _seenSeq[i] = feed.GetTriggerSeq(i); // don't replay old thumps
        _peakScratch = new float[_count];
        _peaks = new float[_count];

        _smoothRumble = OnePole(0.060);
        _smoothPulse = OnePole(0.030);

        _noiseLow.Configure(sampleRate, 90);
        _noiseHigh.Configure(sampleRate, 25);
        _noiseNorm = 0.35 / ((1.0 / Math.Sqrt(3.0)) * Math.Sqrt(65.0 / (sampleRate / 2.0)));
    }

    public int Count => _count;

    /// <summary>Copies each effect's peak level over the last buffer (0..1), for the row meters.</summary>
    public void ReadPeaks(float[] into)
    {
        for (int i = 0; i < into.Length && i < _count; i++) into[i] = Volatile.Read(ref _peaks[i]);
    }

    /// <summary>Call once per audio buffer, before the per-sample calls.</summary>
    public void BeginBlock(int frames)
    {
        int test = _feed.TestSignal;
        if (test != _activeTest)
        {
            _activeTest = test;
            _testClock = 0;
            if (test >= 0 && test < _count && _info[test].Kind == EffectKind.Thump) Fire(test, 1f);
        }

        for (int i = 0; i < _count; i++)
        {
            var kind = _info[i].Kind;
            bool testing = i == _activeTest;

            if (kind == EffectKind.Thump)
            {
                int seq = _feed.GetTriggerSeq(i);
                if (seq != _seenSeq[i])
                {
                    _seenSeq[i] = seq;
                    Fire(i, _feed.GetTriggerStrength(i));
                }
                continue;
            }

            _target[i] = testing ? 1f : _feed.GetValue(i);

            double rate = _info[i].RateHz;
            if (kind == EffectKind.Heartbeat)
            {
                double live = testing ? 1.5 : _feed.GetRate(i);
                rate = live > 0.3 ? live : 1.2;
            }
            _rate[i] = Math.Clamp(rate, 0.3, 30.0);
        }

        // Repeat a thump under test so you can find it by feel.
        if (_activeTest >= 0 && _activeTest < _count && _info[_activeTest].Kind == EffectKind.Thump)
        {
            _testClock += frames * _dt;
            if (_testClock >= 1.2)
            {
                _testClock -= 1.2;
                Fire(_activeTest, 1f);
            }
        }

        Array.Clear(_peakScratch, 0, _count);
    }

    /// <summary>Writes the next sample of every effect into <paramref name="output"/> (length Count).</summary>
    public void Next(float[] output)
    {
        double noise = NextNoise();

        for (int i = 0; i < _count; i++)
        {
            var info = _info[i];
            double y;
            switch (info.Kind)
            {
                case EffectKind.Rumble:
                    y = RumbleSample(i, info, noise);
                    break;
                case EffectKind.Pulse:
                    y = PulseSample(i, info, noise);
                    break;
                case EffectKind.Heartbeat:
                    y = HeartbeatSample(i, info, noise);
                    break;
                default:
                    y = ThumpSample(i, info, noise);
                    break;
            }

            float f = (float)y;
            output[i] = f;
            float a = MathF.Abs(f);
            if (a > _peakScratch[i]) _peakScratch[i] = a;
        }
    }

    /// <summary>Call once per audio buffer, after the per-sample calls.</summary>
    public void EndBlock()
    {
        for (int i = 0; i < _count; i++) Volatile.Write(ref _peaks[i], _peakScratch[i]);
    }

    /// <summary>Zeroes the meters while the synth isn't running.</summary>
    public void ClearPeaks()
    {
        for (int i = 0; i < _count; i++) Volatile.Write(ref _peaks[i], 0f);
    }

    // ------------------------------------------------------------------

    private void Fire(int i, float strength)
    {
        if (strength <= 0f) return;
        // A new hit while one rings: keep the stronger so rapid hits don't get weaker.
        if (_thumpTime[i] >= 0 && _thumpTime[i] < 0.05 && _thumpStrength[i] > strength) return;
        _thumpTime[i] = 0;
        _thumpStrength[i] = strength;
        _phase[i] = 0;
    }

    private double RumbleSample(int i, TelemetrySignalInfo info, double noise)
    {
        _amp[i] += (_target[i] - _amp[i]) * _smoothRumble;
        float amp = _amp[i];
        if (amp < 1e-4f && _target[i] <= 0f) return 0;

        // Pitch rises a little with strength, like an engine spooling up.
        double tone = Osc(i, info.Hz * (1.0 + 0.2 * amp));
        return amp * Mix(tone, noise, info.Noise);
    }

    private double PulseSample(int i, TelemetrySignalInfo info, double noise)
    {
        _amp[i] += (_target[i] - _amp[i]) * _smoothPulse;
        float amp = _amp[i];
        if (amp < 1e-4f && _target[i] <= 0f)
        {
            _beatPos[i] = 0; // start on a beat next time
            return 0;
        }

        double rate = _rate[i];
        double tb = _beatPos[i] / rate; // seconds since this beat started
        if (_beatPos[i] == 0) _phase[i] = 0;
        _beatPos[i] += rate * _dt;
        if (_beatPos[i] >= 1.0) _beatPos[i] = 0;

        double env = Beat(tb, info.Decay);
        return amp * env * Mix(Osc(i, info.Hz), noise, info.Noise);
    }

    private double HeartbeatSample(int i, TelemetrySignalInfo info, double noise)
    {
        _amp[i] += (_target[i] - _amp[i]) * _smoothPulse;
        float amp = _amp[i];
        if (amp < 1e-4f && _target[i] <= 0f)
        {
            _beatPos[i] = 0;
            return 0;
        }

        double rate = _rate[i];
        double tb = _beatPos[i] / rate;
        _beatPos[i] += rate * _dt;
        if (_beatPos[i] >= 1.0) _beatPos[i] = 0;

        // "Lub-dub": a second, softer beat shortly after the first.
        double gap = Math.Min(0.3, 0.35 / rate);
        double env = Beat(tb, info.Decay) + 0.7 * Beat(tb - gap, info.Decay);
        return amp * env * Mix(Osc(i, info.Hz), noise, info.Noise);
    }

    private double ThumpSample(int i, TelemetrySignalInfo info, double noise)
    {
        double t = _thumpTime[i];
        if (t < 0) return 0;
        if (t > info.Decay * 7)
        {
            _thumpTime[i] = -1;
            return 0;
        }

        _thumpTime[i] = t + _dt;
        double hz = info.EndHz + (info.Hz - info.EndHz) * Math.Exp(-t / 0.06);
        double env = (1 - Math.Exp(-t / 0.003)) * Math.Exp(-t / info.Decay) * _thumpStrength[i];
        double tone = Osc(i, hz);
        double grit = noise * Math.Exp(-t / (info.Decay * 0.5));
        return env * ((1 - info.Noise) * tone + info.Noise * 1.6 * grit);
    }

    /// <summary>Fast attack, exponential decay. Zero before the beat starts.</summary>
    private static double Beat(double t, double decay) =>
        t < 0 ? 0 : (1 - Math.Exp(-t / 0.002)) * Math.Exp(-t / decay);

    private static double Mix(double tone, double noise, double noiseShare) =>
        (1 - noiseShare) * tone + noiseShare * 1.6 * noise;

    private double Osc(int i, double hz)
    {
        double v = Math.Sin(_phase[i]);
        _phase[i] += 2.0 * Math.PI * hz * _dt;
        if (_phase[i] >= 2.0 * Math.PI) _phase[i] -= 2.0 * Math.PI;
        return v;
    }

    private double NextNoise()
    {
        uint x = _noiseState;
        x ^= x << 13;
        x ^= x >> 17;
        x ^= x << 5;
        _noiseState = x;
        double white = x / (double)uint.MaxValue * 2.0 - 1.0;
        return _noiseLow.Process(_noiseHigh.Process(white)) * _noiseNorm;
    }

    private float OnePole(double seconds) => (float)(1.0 - Math.Exp(-1.0 / (seconds * _sampleRate)));
}
