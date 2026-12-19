using System;
using Sc.Game.Telemetry.V1;

namespace ShakerRouter.Telemetry;

/// <summary>
/// Turns each telemetry frame into effect values and thumps on a <see cref="TelemetryFeed"/>.
/// Keeps the previous frame's state so it can spot events: touchdown, a shield drop, gear locking.
/// Runs on the telemetry thread only.
/// </summary>
internal sealed class TelemetryMapper
{
    private readonly TelemetryFeed _feed;

    private readonly int _speed = Idx("speed"), _gforce = Idx("gforce"), _boost = Idx("boost"), _boostKick = Idx("boost_kick"),
        _atmo = Idx("atmo"), _stickShaker = Idx("stick_shaker"),
        _ffPitch = Idx("ff_pitch"), _ffRoll = Idx("ff_roll"), _ffYaw = Idx("ff_yaw"),
        _ffLateral = Idx("ff_lateral"), _ffLongitudinal = Idx("ff_longitudinal"), _ffVertical = Idx("ff_vertical"),
        _touchdown = Idx("touchdown"), _gearMotor = Idx("gear_motor"), _gearLock = Idx("gear_lock"),
        _recoil = Idx("recoil"), _hit = Idx("hit"), _shieldHit = Idx("shield_hit"), _hullDamage = Idx("hull_damage"),
        _missile = Idx("missile_warning"), _proximity = Idx("proximity"), _countermeasure = Idx("countermeasure"),
        _engines = Idx("engines"), _qtSpool = Idx("qt_spool"), _qtTravel = Idx("qt_travel"), _qtJump = Idx("qt_jump"),
        _heartbeat = Idx("heartbeat"), _seat = Idx("seat"), _death = Idx("death");

    // Previous frame state for edge detection. Null / -1 = unknown, so the first frame never fires a thump.
    private string? _vehicleClass;
    private bool? _wasLanded;
    private float _lastVsi;
    private bool? _boostWasEngaged;
    private bool? _gearWasMoving;
    private bool? _hitWasLit;
    private float _lastShield = -1f;
    private float _lastHealth = -1f;
    private long _lastCountermeasures = -1;
    private QuantumTravelState? _lastQt;

    public TelemetryMapper(TelemetryFeed feed) => _feed = feed;

    private static int Idx(string id) => TelemetrySignals.IndexOf(id);

    /// <summary>Forget the previous frame, e.g. after a reconnect.</summary>
    public void Reset()
    {
        _vehicleClass = null;
        _wasLanded = null;
        _lastVsi = 0;
        _boostWasEngaged = null;
        _gearWasMoving = null;
        _hitWasLit = null;
        _lastShield = -1f;
        _lastHealth = -1f;
        _lastCountermeasures = -1;
        _lastQt = null;
        _feed.Clear();
    }

    public void Apply(TelemetryStreamResponse frame)
    {
        // Character events come first: they matter even in menus and loading.
        if (frame.Events != null)
        {
            foreach (var e in frame.Events.Events)
            {
                switch (e.Type)
                {
                    case GameEvent.Types.GameEventType.ActorDead:
                        _feed.Trigger(_death, 1f);
                        break;
                    case GameEvent.Types.GameEventType.ActorDowned:
                        _feed.Trigger(_death, 0.7f);
                        break;
                    case GameEvent.Types.GameEventType.ActorEnterSeat:
                    case GameEvent.Types.GameEventType.ActorLeaveSeat:
                        _feed.Trigger(_seat, 0.6f);
                        break;
                }
            }
        }

        // Paused or not in the world: nothing continuous should play.
        bool live = frame.Game == null || (frame.Game.State == GameState.InGame && !frame.Game.MenuOpen);
        if (!live)
        {
            _feed.Clear();
            return;
        }

        ApplyActor(frame.Actor);
        ApplyForceFeedback(frame.ForceFeedback);
        ApplyVehicle(frame.Vehicle?.State);
        ApplyWeapons(frame.Weapons);
    }

    private void ApplyActor(ActorFrame? actor)
    {
        float hr = actor?.Vitals?.HeartRate ?? 0f;
        if (hr > 20f)
        {
            // Felt at rest, strong when it races: 0.3 at 70 bpm up to 1.0 at 180 bpm.
            _feed.SetValue(_heartbeat, 0.3f + 0.7f * Math.Clamp((hr - 70f) / 110f, 0f, 1f));
            _feed.SetRate(_heartbeat, hr / 60f);
        }
        else
        {
            _feed.SetValue(_heartbeat, 0f);
        }
    }

    private void ApplyForceFeedback(ForceFeedbackFrame? ff)
    {
        _feed.SetValue(_recoil, ff?.Gunfire ?? 0f);
        _feed.SetValue(_stickShaker, ff?.StickShaker ?? 0f);
        _feed.SetValue(_ffPitch, Axis(ff?.Angular?.X));
        _feed.SetValue(_ffRoll, Axis(ff?.Angular?.Y));
        _feed.SetValue(_ffYaw, Axis(ff?.Angular?.Z));
        _feed.SetValue(_ffLateral, Axis(ff?.Linear?.X));
        _feed.SetValue(_ffLongitudinal, Axis(ff?.Linear?.Y));
        _feed.SetValue(_ffVertical, Axis(ff?.Linear?.Z));
    }

    private static float Axis(AxisFeedback? a) => a == null ? 0f : Math.Max(a.Resistance, a.Damping);

    private void ApplyVehicle(VehicleState? v)
    {
        if (v == null)
        {
            // On foot: clear every ship value and forget the ship so re-entering doesn't fire thumps.
            foreach (int i in new[] { _speed, _gforce, _boost, _atmo, _gearMotor, _missile, _proximity, _engines, _qtSpool, _qtTravel })
                _feed.SetValue(i, 0f);
            _vehicleClass = null;
            _wasLanded = null;
            _boostWasEngaged = null;
            _gearWasMoving = null;
            _hitWasLit = null;
            _lastShield = -1f;
            _lastHealth = -1f;
            _lastQt = null;
            return;
        }

        if (v.ClassName != _vehicleClass)
        {
            // New ship: don't compare its state with the last one's.
            _vehicleClass = v.ClassName;
            _wasLanded = null;
            _boostWasEngaged = null;
            _gearWasMoving = null;
            _hitWasLit = null;
            _lastShield = -1f;
            _lastHealth = -1f;
            _lastQt = null;
        }

        var flight = v.Flight;
        var inst = flight?.Instruments;
        float speed = inst?.Speed ?? 0f;

        _feed.SetValue(_speed, speed / 1000f);
        _feed.SetValue(_gforce, inst?.GMeter != null ? Math.Abs(inst.GMeter.Current) / 9f : 0f);
        _feed.SetValue(_boost, inst?.Boost?.Output ?? 0f);
        // ~1.2 kg/m³ is sea level on Earth-like planets. Full buffet at sea level and 250 m/s.
        _feed.SetValue(_atmo, inst == null ? 0f : (inst.AtmosphericDensity / 1.2f) * (speed / 250f));

        bool engaged = inst?.Boost?.Engaged ?? false;
        if (_boostWasEngaged == false && engaged) _feed.Trigger(_boostKick, 0.8f);
        _boostWasEngaged = engaged;

        // Touchdown: scale by how fast we were coming down just before.
        var state = flight?.State;
        if (state != null)
        {
            bool landed = state.IsLanded;
            if (_wasLanded == false && landed)
                _feed.Trigger(_touchdown, Math.Clamp(0.35f + Math.Abs(_lastVsi) / 8f, 0f, 1f));
            _wasLanded = landed;

            bool moving = IsMoving(state.HasGear ? state.Gear : null) ||
                          IsMoving(state.HasVtol ? state.Vtol : null) ||
                          IsMoving(state.HasTransformation ? state.Transformation : null);
            _feed.SetValue(_gearMotor, moving ? 0.5f : 0f);
            if (_gearWasMoving == true && !moving) _feed.Trigger(_gearLock, 0.6f);
            _gearWasMoving = moving;
        }
        else
        {
            _feed.SetValue(_gearMotor, 0f);
        }
        _lastVsi = inst?.VerticalSpeedIndicator ?? 0f;

        // Warning lamps.
        var ann = v.Annunciators;
        bool hitLit = ann != null && IsLit(ann.Hit);
        if (_hitWasLit == false && hitLit) _feed.Trigger(_hit, 1f);
        _hitWasLit = ann == null ? null : hitLit;
        _feed.SetValue(_missile, ann != null && IsLit(ann.Misl) ? 0.7f : 0f);
        _feed.SetValue(_proximity, ann != null && IsLit(ann.Prox) ? 0.5f : 0f);

        // Shield and hull drops.
        if (v.Shields != null)
        {
            float level = v.Shields.Level;
            float drop = _lastShield < 0f ? 0f : _lastShield - level;
            if (drop > 0.002f) _feed.Trigger(_shieldHit, Math.Clamp(0.3f + drop * 8f, 0f, 1f));
            _lastShield = level;
        }
        else
        {
            _lastShield = -1f;
        }

        if (v.HasHealth)
        {
            float drop = _lastHealth < 0f ? 0f : _lastHealth - v.Health;
            if (drop > 0.001f) _feed.Trigger(_hullDamage, Math.Clamp(0.5f + drop * 10f, 0f, 1f));
            _lastHealth = v.Health;
        }
        else
        {
            _lastHealth = -1f;
        }

        _feed.SetValue(_engines, v.Power != null && v.Power.Engines ? 0.25f : 0f);

        // Quantum drive.
        var qt = v.QuantumTravel;
        if (qt != null)
        {
            var now = qt.State;
            _feed.SetValue(_qtSpool, now == QuantumTravelState.Aligning ? Math.Max(qt.SpoolRatio, qt.CalibrationRatio) : 0f);
            _feed.SetValue(_qtTravel, now == QuantumTravelState.Traveling ? 0.6f : 0f);
            if (_lastQt != null && _lastQt != QuantumTravelState.Traveling && now == QuantumTravelState.Traveling)
                _feed.Trigger(_qtJump, 1f);
            else if (_lastQt == QuantumTravelState.Traveling && now != QuantumTravelState.Traveling)
                _feed.Trigger(_qtJump, 0.6f);
            _lastQt = now;
        }
        else
        {
            _feed.SetValue(_qtSpool, 0f);
            _feed.SetValue(_qtTravel, 0f);
            _lastQt = null;
        }
    }

    private void ApplyWeapons(WeaponsFrame? weapons)
    {
        if (weapons == null || weapons.Countermeasures.Count == 0)
        {
            _lastCountermeasures = -1;
            return;
        }

        long total = 0;
        foreach (var c in weapons.Countermeasures) total += c.Amount;
        if (_lastCountermeasures >= 0 && total < _lastCountermeasures) _feed.Trigger(_countermeasure, 0.7f);
        _lastCountermeasures = total;
    }

    private static bool IsMoving(VehicleComponentDeploymentState? s) =>
        s == VehicleComponentDeploymentState.Deploying || s == VehicleComponentDeploymentState.Retracting;

    private static bool IsLit(VehicleAnnunciator.Types.AnnunciatorState s) =>
        s is VehicleAnnunciator.Types.AnnunciatorState.MinorFlashing
          or VehicleAnnunciator.Types.AnnunciatorState.MinorOn
          or VehicleAnnunciator.Types.AnnunciatorState.MajorFlashing
          or VehicleAnnunciator.Types.AnnunciatorState.MajorOn;
}
