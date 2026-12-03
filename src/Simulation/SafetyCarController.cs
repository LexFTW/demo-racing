using DemoRacing.Domain.Track;
using static DemoRacing.Simulation.RaceMath;

namespace DemoRacing.Simulation;

/// <summary>What the safety car imposes on the field each tick.</summary>
/// <param name="Distance">Race distance of the safety car (lap - 1 + progress).</param>
/// <param name="Blocking">True while the safety car is physically on track ahead of the leader.</param>
/// <param name="LeaderPace">Null: the leader follows the SC with the gap rule; otherwise a pace imposed on the leader.</param>
public readonly record struct SafetyCarControl(double Distance, bool Blocking, double? LeaderPace);

/// <summary>
/// Physical safety car: leaves from the pit box, leads the bunched field for 2-3 laps, then
/// turns its lights off, escapes in the final sector and dives into the pits while the leader
/// holds the pack until the line (as in real F1). Direct port of the web demo controller.
/// </summary>
public sealed class SafetyCarController
{
    public const double SafetyCarPaceFactor = 0.4;
    private const double PitPaceFactor = 0.25;
    private const double EscapePaceFactor = 0.85;
    private const double ApproachPaceFactor = 0.7;
    private const double LeaderHoldPaceFactor = 0.3;
    private const double FinalSectorStart = 2.0 / 3.0;
    private const double PaceAccel = 0.05;
    private const double PaceDecel = 0.12;
    private const double EmergeBufferLaps = 0.03;

    /// <summary>Fallback for circuits without a pit lane: a fictitious zone around the line.</summary>
    private static readonly PitLaneDefinition FallbackPitZone = new(0.96, 0.04, 0.0);

    private readonly SeededRandom _rng;
    private readonly PitLaneDefinition _pit;
    private readonly double[] _cornerFactor;

    private double _distance;
    private double _pace;
    private bool _lightsOn;
    private bool _inPitLane;
    private bool _parked;
    private double _plannedLaps = 2;
    private int _crossings;
    private int _greenCrossing = 2;
    private int _lastLeaderLap = 1;
    private double _exitDistance;
    private double _finalSectorStartDistance;
    private double _entryDistance;
    private double _removeDistance;

    public SafetyCarController(SeededRandom rng, PitLaneDefinition? pit, double[] cornerFactor)
    {
        _rng = rng;
        _pit = pit ?? FallbackPitZone;
        _cornerFactor = cornerFactor;
    }

    public SafetyCarPhase Phase { get; private set; } = SafetyCarPhase.Gone;

    public bool Active => Phase != SafetyCarPhase.Gone;

    private double Progress => WrapProgress(_distance);

    public SafetyCarControl Control
    {
        get
        {
            bool blocking = (Phase is SafetyCarPhase.Leading or SafetyCarPhase.Returning) && !_inPitLane && !_parked;
            double? leaderPace = null;
            if (Phase is SafetyCarPhase.InPit or SafetyCarPhase.LeavingPit)
            {
                leaderPace = ApproachPaceFactor;
            }
            else if (Phase == SafetyCarPhase.Returning)
            {
                // The SC escapes: the leader stops following it and slows to hold the pack.
                if (_inPitLane || _parked)
                {
                    leaderPace = LeaderHoldPaceFactor;
                }
                else
                {
                    double t = Smoothstep(FinalSectorProgress());
                    if (t > 0) leaderPace = Lerp(SafetyCarPaceFactor, LeaderHoldPaceFactor, t);
                }
            }
            return new SafetyCarControl(_distance, blocking, leaderPace);
        }
    }

    public void Deploy(RaceCarState leader)
    {
        Phase = SafetyCarPhase.InPit;
        _inPitLane = true;
        _parked = false;
        _lightsOn = true;
        _pace = 0;
        _plannedLaps = 2 + _rng.Next(); // continuous target: 2..3 laps
        _crossings = 0;
        _distance = RaceDistance(leader) + ForwardProgressDistance(leader.Progress, _pit.CenterProgress);
    }

    public SafetyCarOutcome Update(double dt, RaceCarState leader)
    {
        var pit = _pit;
        switch (Phase)
        {
            case SafetyCarPhase.InPit:
            {
                // Re-anchor every tick to its box (the next one ahead of the leader).
                _distance = RaceDistance(leader) + ForwardProgressDistance(leader.Progress, pit.CenterProgress);
                double travel = ForwardProgressDistance(pit.CenterProgress, pit.ExitProgress);
                double leaderToExit = ForwardProgressDistance(leader.Progress, pit.ExitProgress);
                // Laps the leader covers while the SC launches and crosses the pit lane. If the leader is
                // closer than that, the SC would emerge behind it: wait for the next pass.
                double launchSeconds = PitPaceFactor / PaceAccel / 2;
                double needed = (travel / PitPaceFactor * RaceOrderCalculator.BaseLapSeconds + launchSeconds)
                                * (ApproachPaceFactor / RaceOrderCalculator.BaseLapSeconds);
                if (leaderToExit >= needed && leaderToExit <= needed + EmergeBufferLaps)
                {
                    _exitDistance = _distance + travel;
                    Phase = SafetyCarPhase.LeavingPit;
                }
                return SafetyCarOutcome.None;
            }

            case SafetyCarPhase.LeavingPit:
            {
                Advance(dt, PitPaceFactor);
                if (_distance >= _exitDistance)
                {
                    Phase = SafetyCarPhase.Leading;
                    _inPitLane = false;
                    _lastLeaderLap = leader.Lap;
                    _crossings = 0;
                    // Leader line crossing that ends the period: the one closest to plannedLaps since the SC emerged.
                    double x0 = 1 - leader.Progress;
                    _greenCrossing = 1 + (int)System.Math.Max(1, JsRound(_plannedLaps - x0));
                }
                return SafetyCarOutcome.None;
            }

            case SafetyCarPhase.Leading:
            {
                Advance(dt, SafetyCarPaceFactor);
                if (leader.Lap > _lastLeaderLap)
                {
                    _crossings += leader.Lap - _lastLeaderLap;
                    _lastLeaderLap = leader.Lap;
                }
                if (_crossings >= _greenCrossing - 1)
                {
                    // "Safety car in this lap": lights off, straight to the pit entry.
                    _lightsOn = false;
                    double p = Progress;
                    _entryDistance = _distance + ForwardProgressDistance(p, pit.EntryProgress);
                    _removeDistance = _entryDistance + ForwardProgressDistance(pit.EntryProgress, pit.CenterProgress);
                    _finalSectorStartDistance = p >= FinalSectorStart ? _distance : _distance + (FinalSectorStart - p);
                    Phase = SafetyCarPhase.Returning;
                    return SafetyCarOutcome.LightsOff;
                }
                return SafetyCarOutcome.None;
            }

            case SafetyCarPhase.Returning:
            {
                if (!_parked)
                {
                    double target = _inPitLane
                        ? PitPaceFactor
                        : Lerp(SafetyCarPaceFactor, EscapePaceFactor, Smoothstep(FinalSectorProgress()));
                    Advance(dt, target);

                    if (!_inPitLane && _distance >= _entryDistance) _inPitLane = true;
                    if (_distance >= _removeDistance)
                    {
                        _parked = true;
                        _pace = 0;
                    }
                }

                if (leader.Lap > _lastLeaderLap)
                {
                    _lastLeaderLap = leader.Lap;
                    Phase = SafetyCarPhase.Gone;
                    return SafetyCarOutcome.Green; // leader crossed the line: the pack is released
                }
                return SafetyCarOutcome.None;
            }

            default:
                return SafetyCarOutcome.None;
        }
    }

    public SafetyCarState ToSnapshot()
    {
        if (Phase == SafetyCarPhase.Gone || _parked) return SafetyCarState.None;
        return new SafetyCarState(true, Progress, _lightsOn, _inPitLane, Phase);
    }

    /// <summary>Moves the SC pace towards <paramref name="targetPace"/> with limited accel/decel and advances its distance.</summary>
    private void Advance(double dt, double targetPace)
    {
        double maxDelta = (targetPace > _pace ? PaceAccel : PaceDecel) * dt;
        _pace += Clamp(targetPace - _pace, -maxDelta, maxDelta);
        double trackFactor = !_inPitLane && _cornerFactor.Length > 0 ? SampleLoop(_cornerFactor, Progress) : 1;
        _distance += dt / RaceOrderCalculator.BaseLapSeconds * _pace * trackFactor;
    }

    /// <summary>0 before the final sector, rising to 1 at the pit entry.</summary>
    private double FinalSectorProgress()
    {
        double span = System.Math.Max(_entryDistance - _finalSectorStartDistance, 1e-3);
        return Clamp((_distance - _finalSectorStartDistance) / span, 0, 1);
    }
}
