using System;
using System.Collections.Generic;
using System.Linq;
using static DemoRacing.Simulation.RaceMath;

namespace DemoRacing.Simulation;

/// <summary>
/// Keeps cars from driving through each other. A lightweight version of the car-following +
/// lane-change models used in traffic simulation (IDM / MOBIL): each car gets a lateral lane,
/// can never close to less than a minimum gap on a car it overlaps sideways, and when it is held
/// up it looks for a free lane to pass. Deterministic and cheap (O(n²) on 22 cars), so it stays
/// compatible with seeded replays and a future server-authoritative race.
/// </summary>
public sealed class TrafficModel
{
    /// <summary>Car footprint in track units (10 units per metre): the 3D car is ~2.2 x 1.05 m, plus a visible margin.</summary>
    public const double CarLength = 24;
    public const double CarWidth = 13;
    /// <summary>Real width of the 3D car over its wheels, with no margin: what has to fit inside the white lines.</summary>
    private const double WheelTrack = 11;
    /// <summary>
    /// Sideways overlap below which two cars are in line (one can only follow the other): the width of the
    /// bodywork, so cars side by side never share the same piece of road. A bit further apart they are wheel to
    /// wheel (see <see cref="Touches"/>): they sort themselves out sideways instead of the rear one stopping dead.
    /// </summary>
    public const double InLineWidth = WheelTrack - 0.2;
    /// <summary>Closer than this sideways, and overlapping lengthways, two cars rub wheels.</summary>
    public const double TouchWidth = InLineWidth + 1.2;
    /// <summary>Length of the 3D car, without the margin of <see cref="CarLength"/>.</summary>
    private const double BodyLength = 22.5;
    /// <summary>Simulated seconds two cars have to be apart before they can touch again.</summary>
    private const double TouchRearm = 2.5;
    /// <summary>How quickly the shove of a contact dies out (simulated seconds).</summary>
    private const double ShoveFade = 0.35;
    /// <summary>Minimum centre-to-centre distance behind a car you overlap sideways.</summary>
    public const double MinGap = 27;
    /// <summary>How far ahead a held-up car looks when deciding to pull out.</summary>
    private const double PassTrigger = MinGap + 14;
    /// <summary>Clear space a lane must have (behind / ahead) before a car moves into it.</summary>
    private const double LaneClearBehind = CarLength + 8;
    private const double LaneClearAhead = MinGap + 10;
    /// <summary>Sideways steering speed in track units per simulated second (~1.6 m/s).</summary>
    private const double LateralSpeed = 16;
    /// <summary>Faster sideways speed for a deliberate move (pulling out to pass, covering a line).</summary>
    private const double ManoeuvreSpeed = 22;
    /// <summary>Sideways speed of a car sliding wide after a mistake.</summary>
    private const double MistakeSpeed = 26;
    /// <summary>
    /// How far ahead (units) a car aims along the racing line: about one tick. Any further and it turns in early,
    /// cuts the apex and is already drifting back when it should reach the outside on the way out.
    /// </summary>
    private const double LineLookAhead = 4;
    /// <summary>Attack window behind the defender, in units: further back it's not an attack yet, closer it's alongside.</summary>
    private const double AttackRange = MinGap + 30;
    /// <summary>Default chance a defender covers an attack (decided once per attacker and lap).</summary>
    private const double DefendChance = 0.45;

    /// <summary>Per-driver chance of covering an attack (by car id); defaults to <see cref="DefendChance"/>.</summary>
    public Func<string, double>? DefendChanceOf { get; set; }
    /// <summary>Sideways room always left to a car alongside.</summary>
    private const double Room = CarWidth + 0.5;
    /// <summary>How far ahead (beyond this tick's advance) a car starts reacting to a slower car in its lane.</summary>
    private const double FollowRange = MinGap * 10;
    /// <summary>Time (simulated s) a follower takes to close most of the excess gap: it lifts early instead of braking late.</summary>
    private const double FollowRelaxSeconds = 0.9;
    /// <summary>
    /// Hardest a car slows down because of traffic, in track units per second² (the map is drawn smaller than
    /// the real circuit: at race pace a track unit is about 0.85 m, so this is roughly 3 g).
    /// Lifting behind a slower car is progressive; the minimum gap gives way down to a car length plus a
    /// little rather than stopping a car dead.
    /// </summary>
    private const double TrafficDecel = 35;
    private const double PhysicalGap = CarLength + 1;
    private readonly Dictionary<string, double> _lastRate = new();

    private readonly double _lapLength;
    private readonly double _lane;
    private readonly double _pitSide;
    private readonly double _halfWidth;
    private readonly double[] _curvature;
    private readonly double[] _line;
    private readonly double _lineWidth;

    public TrafficModel(double lapLength, double trackWidth, double pitSide, double[]? curvature = null, double[]? racingLine = null)
    {
        _lapLength = lapLength;
        _curvature = curvature ?? Array.Empty<double>();
        // Three lanes (left / racing line / right), never closer together than a car is wide.
        _lane = LaneOffset(trackWidth);
        _pitSide = pitSide;
        _halfWidth = trackWidth / 2;
        // The line uses the whole road (outer wheels on the white line), the lanes only part of it.
        _lineWidth = LineWidth(trackWidth);
        _line = racingLine ?? (_curvature.Length > 0 ? ComputeRacingLine(_curvature, lapLength, _lineWidth) : Array.Empty<double>());
    }

    private static double LaneOffset(double trackWidth) =>
        Math.Min(Math.Max(trackWidth * 0.3, CarWidth + 1), trackWidth / 2 + 1); // narrow tracks: wheels on the kerbs

    /// <summary>How far from the centre the racing line may go on a road this wide.</summary>
    public static double LineWidth(double trackWidth) => Math.Max(LaneOffset(trackWidth), trackWidth / 2 - WheelTrack / 2);

    public double Lane => _lane;

    /// <summary>Circuit's overtaking difficulty, 0..1 (see TrackDefinition.OvertakingDifficulty).</summary>
    public double OvertakingDifficulty { get; init; } = 0.5;

    /// <summary>Overtake Mode zones: always a chance to pull out there, whatever the difficulty.</summary>
    public IReadOnlyList<DemoRacing.Domain.Track.DrsZone> OvertakeZones { get; init; } = Array.Empty<DemoRacing.Domain.Track.DrsZone>();

    /// <summary>Stretches of the lap (40 per lap) a following car can try to pass in.</summary>
    private const int PassWindows = 40;

    /// <summary>
    /// Whether a car stuck behind another may pull out here: always in an Overtake Mode zone, elsewhere in a
    /// share of the lap's stretches that shrinks with the circuit's difficulty (deterministic per car, rival,
    /// lap and stretch). At difficulty 0.5 about half the stretches; at Monaco (0.95) one or two per lap.
    /// </summary>
    private bool PassOpportunity(RaceCarState car, RaceCarState target)
    {
        // Lapping a backmarker (blue flags): always.
        if (RaceDistance(car) - RaceDistance(target) > 0.5) return true;
        foreach (var z in OvertakeZones)
            if (ProgressInRange(car.Progress, z.Start, z.End)) return true;
        double chance = Math.Clamp(1 - OvertakingDifficulty, 0, 1);
        if (chance >= 1) return true;
        int window = (int)(WrapProgress(car.Progress) * PassWindows);
        return Roll(car.CarId, target.CarId, car.Lap * PassWindows + window) < chance * chance * 1.6;
    }

    /// <summary>Racing-line lateral offset per centre-line sample (positive = inside of a left-curvature bend).</summary>
    public IReadOnlyList<double> RacingLine => _line;

    /// <summary>Racing-line offset at a lap fraction.</summary>
    public double LineAt(double progress) => _line.Length == 0 ? 0 : SampleLoop(_line, WrapProgress(progress));

    /// <summary>
    /// "Out-in-out" racing line. Finds the sideways offset o(s) whose path asks for the least cornering force,
    /// i.e. minimises the sum of w * (path curvature)^2 with |o| within the usable width. The weight w grows from
    /// the way in to the way out of each bend (see <see cref="ExitPriority"/>): the car turns hardest early, clips a
    /// late apex and then unwinds the steering, letting the force carry it out to the far edge under power.
    /// Values tuned for the quickest lap in the speed model over all the circuits. Solved from a coarse loop to a
    /// fine one (long straights would take ages to settle otherwise). Deterministic, once per track.
    /// </summary>
    public static double[] ComputeRacingLine(double[] curvature, double lapLength, double amplitude)
    {
        int n = curvature.Length;
        int finest = Math.Clamp((int)Math.Round(lapLength / LineNodeSpacing), 24, Math.Max(24, n));
        var o = Array.Empty<double>();
        for (int level = 3; level >= 0; level--)
        {
            int m = Math.Max(24, finest >> level);
            o = RelaxLine(LoopResample(curvature, m), LoopResample(o.Length == 0 ? new double[m] : o, m), lapLength / m, amplitude);
        }

        // Back to the track's samples, with a short average to round the corners of the coarse polyline.
        var fine = LoopResample(o, n);
        var smooth = new double[n];
        int w = Math.Max(1, (int)Math.Round(LineNodeSpacing * 0.5 * n / lapLength));
        for (int i = 0; i < n; i++)
        {
            double sum = 0;
            for (int d = -w; d <= w; d++) sum += fine[((i + d) % n + n) % n];
            smooth[i] = Math.Clamp(sum / (2 * w + 1), -amplitude, amplitude);
        }
        return smooth;
    }

    /// <summary>Distance between the points the racing line is solved at, in track units.</summary>
    private const double LineNodeSpacing = 10;
    /// <summary>
    /// How much more a tight radius costs on the way out of a bend than on the way in (0 = the same: a
    /// symmetric line with its apex in the middle). Speed carried out of a bend lasts the whole next straight.
    /// </summary>
    private const double ExitPriority = 0.5;
    /// <summary>
    /// Pull towards the outside of tight bends, where the radius is wider (0 = none, 1 = all of it). In full it
    /// would make cars skirt round hairpins without touching the apex: the longer way costs more than it gains.
    /// </summary>
    private const double RadiusPull = 0.2;
    /// <summary>Distance before / after a point that tells the way in from the way out, in track units.</summary>
    private const double ExitWindow = 50;

    /// <summary>Each point moves further than its own best spot: the loop settles in far fewer rounds (1 = plain descent, below 2 = stable).</summary>
    private const double OverRelaxation = 1.8;

    /// <summary>Projected coordinate descent for <see cref="ComputeRacingLine"/> on one loop of points, from a first guess.</summary>
    private static double[] RelaxLine(double[] k, double[] o, double h, double amplitude)
    {
        int m = k.Length;
        double h2 = h * h;

        // Turning still to come vs. turning already done around each point: -1 on the way in, +1 on the way out.
        int window = Math.Max(1, (int)Math.Round(ExitWindow / h));
        var weight = new double[m];
        for (int j = 0; j < m; j++)
        {
            double behind = 0, ahead = 0;
            for (int d = 1; d <= window; d++)
            {
                double fade = 1 - (double)d / (window + 1);
                behind += Math.Abs(k[((j - d) % m + m) % m]) * fade;
                ahead += Math.Abs(k[(j + d) % m]) * fade;
            }
            weight[j] = Math.Exp(ExitPriority * (behind - ahead) / (behind + ahead + 0.01));
        }

        // Path curvature at j: c_j = k_j + b_j o_j + (o_{j-1} - 2 o_j + o_{j+1}) / h^2.
        var b = new double[m];
        for (int j = 0; j < m; j++) b[j] = RadiusPull * k[j] * k[j];
        double side = 1 / h2;
        var mid = new double[m];
        var bend = new double[m];
        for (int j = 0; j < m; j++) mid[j] = b[j] - 2 / h2;
        for (int j = 0; j < m; j++) bend[j] = (weight[(j - 1 + m) % m] + weight[(j + 1) % m]) * side * side + weight[j] * mid[j] * mid[j];
        for (int iter = 0; iter < 600; iter++)
        {
            double change = 0;
            for (int j = 0; j < m; j++)
            {
                int jm = j == 0 ? m - 1 : j - 1, jp = j == m - 1 ? 0 : j + 1, jmm = jm == 0 ? m - 1 : jm - 1, jpp = jp == m - 1 ? 0 : jp + 1;
                double before = k[jm] + b[jm] * o[jm] + (o[jmm] - 2 * o[jm] + o[j]) / h2;
                double here = k[j] + b[j] * o[j] + (o[jm] - 2 * o[j] + o[jp]) / h2;
                double after = k[jp] + b[jp] * o[jp] + (o[j] - 2 * o[jp] + o[jpp]) / h2;
                double slope = weight[jm] * before * side + weight[j] * here * mid[j] + weight[jp] * after * side;
                double next = Math.Clamp(o[j] - OverRelaxation * slope / bend[j], -amplitude, amplitude);
                change = Math.Max(change, Math.Abs(next - o[j]));
                o[j] = next;
            }
            if (change < 1e-3) break;
        }
        return o;
    }

    /// <summary>Linear resampling of a closed loop of values.</summary>
    private static double[] LoopResample(double[] values, int count)
    {
        int n = values.Length;
        var result = new double[count];
        for (int i = 0; i < count; i++)
        {
            double x = (double)i * n / count;
            int j = (int)Math.Floor(x);
            double t = x - j;
            result[i] = values[j % n] * (1 - t) + values[(j + 1) % n] * t;
        }
        return result;
    }

    /// <summary>Lines the grid up in two staggered columns.</summary>
    public void PlaceGrid(IReadOnlyList<RaceCarState> cars)
    {
        foreach (var car in cars) car.Lateral = car.TargetLateral = car.Position % 2 == 1 ? _lane : -_lane;
    }

    private static bool Ignored(RaceCarState c) => c.Retired || c.PitLane || c.Status == CarStatus.Finished;

    /// <summary>
    /// Forward distance (units) from <paramref name="from"/> to <paramref name="to"/>, measured along their lane:
    /// on the inside of a bend the path is shorter than on the centre line, so cars there are closer than it seems.
    /// </summary>
    private double Ahead(RaceCarState from, RaceCarState to)
    {
        double d = ForwardProgressDistance(from.Progress, to.Progress) * _lapLength;
        if (_curvature.Length == 0) return d;
        double mid = WrapProgress(from.Progress + ForwardProgressDistance(from.Progress, to.Progress) / 2);
        double k = SampleLoop(_curvature, mid);
        double lateral = (from.Lateral + to.Lateral) / 2;
        return d * Math.Clamp(1 - k * lateral, 0.25, 2.0);
    }

    /// <summary>Signed along-track distance (units) of <paramref name="other"/> relative to <paramref name="car"/>, in (-L/2, L/2].</summary>
    private double Relative(RaceCarState car, RaceCarState other)
    {
        double forward = ForwardProgressDistance(car.Progress, other.Progress);
        return forward <= 0.5 ? Ahead(car, other) : -Ahead(other, car);
    }

    /// <summary>
    /// Applies each car's desired advance, clamped so it never closes inside <see cref="MinGap"/> of a car
    /// it overlaps sideways, then updates lane choices. Cars are processed from the front of the race
    /// backwards so everyone reacts to the already-updated position of the car ahead.
    /// </summary>
    /// <returns>The advance actually applied to each car (by car id).</returns>
    public Dictionary<string, double> Apply(IReadOnlyList<RaceCarState> cars, Dictionary<string, double> desired, double dt, bool safetyCar)
    {
        var applied = new Dictionary<string, double>(cars.Count);
        var order = cars.OrderByDescending(RaceDistance).ToList();
        var active = order.Where(c => !Ignored(c)).ToList();
        foreach (var car in active) _lateralBefore[car.CarId] = car.Lateral;

        foreach (var car in order)
        {
            double want = desired.TryGetValue(car.CarId, out var d) ? d : 0;
            if (Ignored(car))
            {
                if (car.PitLane) car.Lateral = car.TargetLateral = _pitSide * _lane;
                car.Passing = car.Defending = false;
                applied[car.CarId] = want;
                car.Progress += want;
                if (dt > 0) _lastRate[car.CarId] = Math.Max(0, want) / dt;
                continue;
            }

            // Nearest car ahead that we overlap sideways.
            double wantUnits = want * _lapLength;
            RaceCarState? blocker = null;
            double blockerGap = double.MaxValue;
            foreach (var other in active)
            {
                if (ReferenceEquals(other, car)) continue;
                if (Math.Abs(other.Lateral - car.Lateral) >= InLineWidth) continue;
                double gap = Ahead(car, other);
                if (gap > 0 && gap < blockerGap && gap <= wantUnits + FollowRange)
                {
                    blocker = other;
                    blockerGap = gap;
                }
            }

            double advance = want;
            bool held = false;
            if (blocker != null)
            {
                double scale = ForwardProgressDistance(car.Progress, blocker.Progress) * _lapLength / blockerGap;
                // Hard limit: never inside MinGap.
                double hard = Math.Max(0, (blockerGap - MinGap) * scale / _lapLength);
                // Soft limit (car-following): match the leader's pace and close only part of the excess gap
                // per tick, so a faster car lifts off progressively instead of slamming into a queue.
                double leaderAdvance = applied.TryGetValue(blocker.CarId, out var la)
                    ? la
                    : desired.GetValueOrDefault(blocker.CarId);
                double relax = 1 - Math.Exp(-dt / FollowRelaxSeconds);
                double gapBefore = Math.Max(0, blockerGap - leaderAdvance * _lapLength / Math.Max(scale, 1e-6));
                double excessUnits = Math.Max(0, gapBefore - MinGap);
                // Close the excess gap no faster than a car can shed that closing speed at a steady lift:
                // closing speed sqrt(2 a d), so a faster car slows down progressively as it arrives.
                double closing = Math.Min(relax * excessUnits / Math.Max(dt, 1e-6), Math.Sqrt(2 * TrafficDecel * 0.8 * excessUnits));
                double soft = Math.Max(0, leaderAdvance) + closing * dt * scale / _lapLength;
                double allowed = Math.Min(hard, soft);
                // No slamming on the brakes: at most TrafficDecel slower than last tick, as long as the cars
                // stay physically clear of each other.
                if (_lastRate.TryGetValue(car.CarId, out var lastRate) && dt > 0)
                {
                    double floor = Math.Min(want, Math.Max(0, lastRate - TrafficDecel / _lapLength * dt) * dt);
                    double physical = Math.Max(0, (blockerGap - PhysicalGap) * scale / _lapLength);
                    if (allowed < floor) allowed = Math.Min(floor, Math.Max(allowed, physical));
                    // Still too close to slow down in time (the other car has just come across): sidestep
                    // to wheel-to-wheel distance if there is room, rather than stopping on the track.
                    // (Only where an overtake is possible at all, or past a car crawling: elsewhere it lifts and queues.)
                    bool crawling = _lastRate.TryGetValue(blocker.CarId, out var blockerRate) && blockerRate < lastRate * 0.6;
                    if (allowed < floor - 1e-9 && (crawling || PassOpportunity(car, blocker)) && Sidestep(car, blocker, active))
                        allowed = floor;
                }
                if (allowed < want)
                {
                    advance = allowed;
                    // Only pull out to pass once actually close behind.
                    held = blockerGap <= wantUnits + PassTrigger;
                }
                // Also "held" when we are about to arrive on its gearbox: time to pull out.
                held |= blockerGap - wantUnits < MinGap + 6;
            }

            car.Progress += advance;
            applied[car.CarId] = advance;
            if (dt > 0) _lastRate[car.CarId] = Math.Max(0, advance) / dt;

            UpdateIntent(car, active, held ? blocker : null, safetyCar);
            Steer(car, active, dt);
        }

        // Safety net: a lane change can still slot a car in just ahead of another in the same tick.
        // Ease the rear car back so no two cars ever share the same piece of tarmac.
        // Repeat (front to back) so a push can cascade down a queue of cars.
        for (int pass = 0; pass < 30; pass++)
        {
            bool moved = false;
            foreach (var rear in active)
            foreach (var front in active)
            {
                if (ReferenceEquals(front, rear) || Math.Abs(front.Lateral - rear.Lateral) >= InLineWidth) continue;
                double gap = Relative(rear, front);
                if (gap <= 0 || gap >= CarLength) continue;
                // Convert the lane distance back to centre-line progress for the push.
            double scale = gap > 1e-6 ? ForwardProgressDistance(rear.Progress, front.Progress) * _lapLength / gap : 1;
            double pushBack = (CarLength - gap + 0.01) * scale / _lapLength;
                rear.Progress -= pushBack;
                applied[rear.CarId] = applied.GetValueOrDefault(rear.CarId) - pushBack;
                moved = true;
            }
            if (!moved) break;
        }

        FindTouches(active, dt);
        return applied;
    }

    /// <summary>
    /// Two cars whose bodywork has just met. <paramref name="Attacker"/> is the one that came across (or ran
    /// into the back of the other); <paramref name="Closing"/> is how fast, in track units per simulated second.
    /// </summary>
    public readonly record struct Touch(RaceCarState Attacker, RaceCarState Victim, bool Rear, double Closing);

    /// <summary>Cars that met in the last tick (once per encounter): <see cref="CarSimulator"/> decides what it did.</summary>
    public List<Touch> Touches { get; } = new();

    private readonly Dictionary<(string, string), double> _touching = new();
    private readonly Dictionary<string, double> _lateralBefore = new();
    private double _time;

    private void FindTouches(List<RaceCarState> active, double dt)
    {
        Touches.Clear();
        _time += dt;
        if (dt <= 0) return;
        for (int i = 0; i < active.Count; i++)
        for (int j = i + 1; j < active.Count; j++)
        {
            RaceCarState front = active[i], rear = active[j];
            double rel = Relative(rear, front);
            if (Math.Abs(rel) > CarLength + 2) continue;
            if (rel < 0) (front, rear, rel) = (rear, front, -rel);
            double lateral = Math.Abs(front.Lateral - rear.Lateral);
            bool side = rel < BodyLength && lateral < TouchWidth;
            double catching = (_lastRate.GetValueOrDefault(rear.CarId) - _lastRate.GetValueOrDefault(front.CarId)) * _lapLength;
            bool back = !side && lateral < InLineWidth * 0.8 && catching > 2;
            if (!side && !back) continue;

            var key = string.CompareOrdinal(front.CarId, rear.CarId) < 0 ? (front.CarId, rear.CarId) : (rear.CarId, front.CarId);
            bool again = _touching.TryGetValue(key, out double last) && _time - last < TouchRearm;
            _touching[key] = _time;
            if (again) continue;
            if (back)
            {
                Touches.Add(new Touch(rear, front, true, catching));
                continue;
            }
            // Side by side: whoever came across the other's way.
            double Towards(RaceCarState a, RaceCarState b) =>
                (a.Lateral - _lateralBefore.GetValueOrDefault(a.CarId, a.Lateral)) / dt * Math.Sign(b.Lateral - a.Lateral);
            double f = Towards(front, rear), r = Towards(rear, front);
            Touches.Add(f > r ? new Touch(front, rear, false, Math.Max(0, f + r)) : new Touch(rear, front, false, Math.Max(0, f + r)));
        }
    }

    private bool Steering(RaceCarState car) => Math.Abs(car.TargetLateral - car.Lateral) > 0.5;

    /// <summary>
    /// Decides where the car wants to be sideways: on the racing line by default, pulled out to one side
    /// while passing, or over to cover an attack when defending. Always leaves room to a car alongside.
    /// </summary>
    private void UpdateIntent(RaceCarState car, List<RaceCarState> active, RaceCarState? heldBy, bool safetyCar)
    {
        if (safetyCar)
        {
            car.Passing = car.Defending = false;
            FollowLine(car, active);
            KeepRoom(car, active);
            return;
        }

        // A mistake in the corner: the car slides wide (onto the kerb, or past it when it goes off).
        if (car.Mistake != MistakeKind.None && _curvature.Length > 0)
        {
            car.Passing = car.Defending = false;
            double k = SampleLoop(_curvature, WrapProgress(car.Progress + 0.004));
            double outside = k >= 0 ? -1 : 1;
            double reach = car.Mistake switch { MistakeKind.OffTrack => _halfWidth + 16, MistakeKind.Spin => _halfWidth + 9, MistakeKind.RunWide => _halfWidth + 7, _ => _lane + 3 };
            car.TargetLateral = outside * reach;
            return;
        }

        // Blue flag (or a team order): no defending, move off the racing line to the side away from the faster car.
        if ((car.BlueFlag || car.YieldTo != null) && active.FirstOrDefault(c => c.CarId == (car.BlueFlag ? car.BlueFlagFor : car.YieldTo)) is { } lapper)
        {
            car.Passing = car.Defending = false;
            bool lapperLeft = lapper.Passing ? lapper.TargetLateral > 0 : lapper.Lateral > car.Lateral;
            car.TargetLateral = lapperLeft ? -_lane : _lane;
            KeepRoom(car, active);
            return;
        }

        // Defending: one move to cover the side the attacker is going for, decided once per attack.
        var attacker = FindAttacker(car, active);
        if (car.Defending && (attacker == null || $"{attacker.CarId}:{car.Lap}" != car.DefenceKey))
            car.Defending = false;
        if (!car.Defending && !car.Passing && attacker != null)
        {
            string key = $"{attacker.CarId}:{car.Lap}";
            if (car.DefenceKey != key)
            {
                car.DefenceKey = key;
                if (Roll(car.CarId, attacker.CarId, car.Lap) < (DefendChanceOf?.Invoke(car.CarId) ?? DefendChance))
                {
                    car.Defending = true;
                    car.TargetLateral = Math.Clamp(attacker.TargetLateral, -_lane, _lane);
                }
            }
        }
        if (car.Defending)
        {
            KeepRoom(car, active);
            return;
        }

        // Passing: stay on the chosen side until clear ahead; switch sides once if the door gets shut.
        if (car.Passing)
        {
            var target = active.FirstOrDefault(c => c.CarId == car.PassTargetId);
            double rel = target == null ? double.MaxValue : Relative(car, target);
            if (target == null || rel < -(CarLength + 4) || rel > AttackRange + 20)
                car.Passing = false;
            else if (!Steering(car) && rel > CarLength * 0.8 && Math.Abs(target.Lateral - car.Lateral) < CarWidth)
                PickPassingSide(car, target, active);
        }
        // Team orders: never attack the teammate who has priority.
        bool holds = heldBy != null && heldBy.Priority && !car.Priority && heldBy.TeamId == car.TeamId;
        if (!car.Passing && heldBy != null && !holds && PassOpportunity(car, heldBy) && PickPassingSide(car, heldBy, active))
        {
            car.Passing = true;
            car.PassTargetId = heldBy.CarId;
        }

        if (!car.Passing) FollowLine(car, active);
        KeepRoom(car, active);
    }

    /// <summary>Back onto the racing line, unless that would mean moving across a car beside or just behind.</summary>
    private void FollowLine(RaceCarState car, List<RaceCarState> active)
    {
        double line = LineAt(car.Progress + LineLookAhead / _lapLength);
        if (Math.Abs(line - car.Lateral) < CarWidth * 0.5 || LaneFreeBeside(car, active, line))
            car.TargetLateral = line;
    }

    /// <summary>Pulls out beside <paramref name="target"/>: prefers the inside of the next bend, then the shorter move.</summary>
    private bool PickPassingSide(RaceCarState car, RaceCarState target, List<RaceCarState> active)
    {
        double bend = 0;
        if (_curvature.Length > 0)
            for (int i = 1; i <= 6; i++) bend += SampleLoop(_curvature, WrapProgress(car.Progress + i * 25 / _lapLength));
        var sides = new[] { target.Lateral + Room, target.Lateral - Room }
            .Select(l => Math.Clamp(l, -_lane, _lane))
            .Where(l => Math.Abs(l - target.Lateral) >= CarWidth && Math.Abs(l - car.TargetLateral) > 0.5)
            .OrderByDescending(l => Math.Sign(l) == Math.Sign(bend) ? 1 : 0)
            .ThenBy(l => Math.Abs(l - car.Lateral));
        foreach (double lane in sides)
        {
            if (!LaneIsClear(car, active, lane, target)) continue;
            car.TargetLateral = lane;
            return true;
        }
        return false;
    }

    /// <summary>A car right behind that is pulling out to pass this one (still behind, not yet alongside).</summary>
    private RaceCarState? FindAttacker(RaceCarState car, List<RaceCarState> active)
    {
        RaceCarState? best = null;
        double bestRel = double.MinValue;
        foreach (var other in active)
        {
            if (!other.Passing || other.PassTargetId != car.CarId) continue;
            double rel = Relative(car, other);
            if (rel > -AttackRange && rel < -CarLength * 0.8 && rel > bestRel)
            {
                best = other;
                bestRel = rel;
            }
        }
        return best;
    }

    /// <summary>Respect: never steer into the space of a car that is alongside (leave it a car's width).</summary>
    private void KeepRoom(RaceCarState car, List<RaceCarState> active)
    {
        double target = car.TargetLateral;
        foreach (var other in active)
        {
            if (ReferenceEquals(other, car) || Math.Abs(Relative(car, other)) >= CarLength + 2) continue;
            if (Math.Abs(other.Lateral - car.Lateral) < CarWidth) continue; // not beside (in line: gap logic handles it)
            target = other.Lateral > car.Lateral ? Math.Min(target, other.Lateral - Room) : Math.Max(target, other.Lateral + Room);
        }
        // On its own line a car may use the road up to the edge; pulling out or covering stays in the lanes.
        double limit = car.Passing || car.Defending || car.BlueFlag || car.YieldTo != null ? _lane : _lineWidth;
        car.TargetLateral = Math.Clamp(target, -limit, limit);
    }

    /// <summary>Deterministic pseudo-random number in [0, 1) from the cars involved and the lap (replay-safe).</summary>
    private static double Roll(string a, string b, int lap)
    {
        uint h = 2166136261;
        foreach (char ch in a + "|" + b + "|" + lap) h = (h ^ ch) * 16777619;
        h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
        return h / 4294967296.0;
    }

    /// <summary>No car beside or just behind in that lane (cars ahead are handled by the gap rule).</summary>
    /// <summary>Moves a car sideways just clear of <paramref name="blocker"/> if nothing else is there.</summary>
    private bool Sidestep(RaceCarState car, RaceCarState blocker, List<RaceCarState> active)
    {
        double away = car.Lateral >= blocker.Lateral ? 1 : -1;
        foreach (double side in new[] { away, -away })
        {
            double lat = blocker.Lateral + side * (InLineWidth + 0.2);
            if (Math.Abs(lat) > _lane + 2) continue;
            bool free = true;
            foreach (var other in active)
            {
                if (ReferenceEquals(other, car) || ReferenceEquals(other, blocker)) continue;
                if (Math.Abs(other.Lateral - lat) >= CarWidth) continue;
                double rel = Relative(car, other);
                if (rel > -CarLength - 2 && rel < CarLength + 2) { free = false; break; }
            }
            if (!free) continue;
            car.Lateral = lat;
            car.TargetLateral = lat;
            return true;
        }
        return false;
    }

    private bool LaneFreeBeside(RaceCarState car, List<RaceCarState> active, double lane)
    {
        foreach (var other in active)
        {
            if (ReferenceEquals(other, car)) continue;
            if (Math.Abs(other.Lateral - lane) >= CarWidth && Math.Abs(other.TargetLateral - lane) >= CarWidth) continue;
            double rel = Relative(car, other);
            // Behind: leave room for a car closing in that lane; ahead: never cut in where we would have to brake hard.
            if (rel > -(LaneClearBehind + 12) && rel < LaneClearAhead) return false;
        }
        return true;
    }

    private bool LaneIsClear(RaceCarState car, List<RaceCarState> active, double lane, RaceCarState? ignore = null)
    {
        foreach (var other in active)
        {
            if (ReferenceEquals(other, car) || ReferenceEquals(other, ignore)) continue;
            // Anyone already in (or heading into) that lane near us blocks it.
            bool inLane = Math.Abs(other.Lateral - lane) < CarWidth || Math.Abs(other.TargetLateral - lane) < CarWidth;
            if (!inLane) continue;
            double rel = Relative(car, other);
            if (rel > -LaneClearBehind && rel < LaneClearAhead) return false;
        }
        return true;
    }

    /// <summary>Moves sideways towards the target lane unless a car alongside is in the way.</summary>
    private void Steer(RaceCarState car, List<RaceCarState> active, double dt)
    {
        double delta = car.TargetLateral - car.Lateral;
        // Knocked sideways by a contact: the driver only gets the car back once the shove has died out.
        bool shoved = Math.Abs(car.Shove) > 2;
        if (!shoved) car.Shove = 0;
        if (Math.Abs(delta) < 1e-6 && !shoved) return;
        double rate = car.Mistake != MistakeKind.None ? MistakeSpeed : car.Passing || car.Defending ? ManoeuvreSpeed : LateralSpeed;
        // On the racing line the car moves across as fast as the line does at its speed: the line swings from
        // edge to edge between bends, and a fixed steering speed would leave the car cutting every corner.
        if (car.Mistake == MistakeKind.None && !car.Passing && !car.Defending && _line.Length > 0
            && _lastRate.TryGetValue(car.CarId, out var progressRate))
        {
            const double ds = 6;
            double ahead = car.Progress + LineLookAhead / _lapLength;
            double slope = (LineAt(ahead + ds / _lapLength) - LineAt(ahead - ds / _lapLength)) / (2 * ds);
            rate = Math.Max(rate, Math.Abs(slope) * progressRate * _lapLength * 1.3);
        }
        double step = Math.Sign(delta) * Math.Min(Math.Abs(delta), rate * dt);
        double next = car.Lateral + step;
        if (shoved)
        {
            next = Math.Clamp(car.Lateral + car.Shove * dt, -_halfWidth - 6, _halfWidth + 6);
            car.Shove *= Math.Exp(-dt / ShoveFade);
        }

        foreach (var other in active)
        {
            if (ReferenceEquals(other, car)) continue;
            double rel = Math.Abs(Relative(car, other));
            if (rel >= MinGap + 8) continue;
            // Alongside: keep a car's width. Just ahead or behind: don't drift into its line (the car behind
            // would suddenly find itself inside the following gap and have to stop).
            double was = Math.Abs(other.Lateral - car.Lateral), would = Math.Abs(other.Lateral - next);
            bool intoLine = was >= InLineWidth && would < InLineWidth;
            bool intoSide = rel < CarLength && was >= CarWidth && would < CarWidth;
            if (intoLine || intoSide)
            {
                // Abort the manoeuvre and stay in the current lane.
                car.TargetLateral = car.Lateral;
                return;
            }
        }
        car.Lateral = next;
    }

    /// <summary>Pairs of cars currently overlapping (for tests and debugging).</summary>
    public int CountOverlaps(IReadOnlyList<RaceCarState> cars)
    {
        var active = cars.Where(c => !Ignored(c)).ToList();
        int count = 0;
        for (int i = 0; i < active.Count; i++)
        for (int j = i + 1; j < active.Count; j++)
        {
            if (Math.Abs(active[i].Lateral - active[j].Lateral) >= InLineWidth) continue;
            if (Math.Abs(Relative(active[i], active[j])) < CarLength) count++;
        }
        return count;
    }
}
