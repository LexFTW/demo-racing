using System;
using System.Collections.Generic;
using DemoRacing.Domain;

namespace DemoRacing.Simulation;

/// <summary>
/// Wheel-to-wheel pressure and the mistakes it causes (in the spirit of Motorsport Manager's pressure
/// score and its run-wide / lock-up directors):
/// <list type="bullet">
/// <item>A car within a second behind builds up <see cref="RaceCarState.Pressure"/> on the car ahead, faster
/// the closer it is and the better its racecraft and aggression. At every heavy-braking corner entry the car
/// under pressure may make a mistake; its consistency keeps that down.</item>
/// <item>Attacking has a price too: a car right on the gearbox of a good defender (more so while the
/// defender covers the line or while it is alongside) may lock up or run wide itself; its braking and
/// consistency keep that down.</item>
/// </list>
/// A mistake costs a few tenths (or a second off the track) and pushes the car wide in the corner
/// (<see cref="TrafficModel"/>), which is what opens the door for the pass. Rolls are hashed from car, lap
/// and corner, so races stay deterministic for a given seed without touching the random streams.
/// </summary>
public static class BattleModel
{
    /// <summary>Gap (s) within which the car behind puts pressure on the car ahead.</summary>
    public const double PressureRange = 1.0;
    /// <summary>Gap (s) within which an attacker risks a mistake against the car ahead.</summary>
    public const double AttackRiskRange = 0.6;
    /// <summary>Per-corner solo mistake chance in the wet, per unit of <see cref="WeatherModel.MistakeFactor"/> above 1.</summary>
    public const double WetBase = 0.006;
    /// <summary>Per-corner mistake chance at full pressure for an average-consistency defender.</summary>
    public const double DefenderBase = 0.016;
    /// <summary>Per-corner mistake chance for an average attacker against an average defender.</summary>
    public const double AttackerBase = 0.0035;
    private const double BuildSeconds = 6, ReleaseSeconds = 3;
    private const double CooldownSeconds = 10;

    /// <summary>Duration (simulated s), pace multiplier while it lasts, and extra tyre wear per mistake.</summary>
    public static (double Seconds, double Pace, double Wear) Effect(MistakeKind kind) => kind switch
    {
        MistakeKind.LockUp => (1.4, 0.72, 0.015),
        MistakeKind.RunWide => (2.0, 0.72, 0.004),
        MistakeKind.OffTrack => (2.8, 0.55, 0.006),
        // Round and back on its way: about three seconds lost, and flat-spotted tyres.
        MistakeKind.Spin => (5.0, 0.35, 0.03),
        _ => (0, 1, 0),
    };

    /// <summary>Pace multiplier for a car in the middle of a mistake.</summary>
    /// <summary>
    /// Mistakes against an average driver's: from 1.2x (a rookie) to 0.8x (a veteran), and twice that gap
    /// over the first three laps (the start, a full field, cold tyres).
    /// </summary>
    public static double ExperienceFactor(int experience, int lap)
    {
        double gap = 0.4 * (0.5 - experience / 100.0);
        return 1 + (lap <= 3 ? 2 : 1) * gap;
    }

    public static double PaceFactor(RaceCarState car)
    {
        if (car.Mistake == MistakeKind.None) return car.ContactTime > 0 ? IncidentModel.RubPace : 1;
        var (seconds, pace, _) = Effect(car.Mistake);
        // Ease in and out (a car doesn't lose half its speed in a tenth of a second, and the cars behind
        // need to be able to react): full loss in the middle of the mistake.
        double elapsed = seconds - car.MistakeTime;
        double ramp = Math.Clamp(Math.Min(elapsed, car.MistakeTime) / 0.45, 0, 1);
        return 1 - (1 - pace) * ramp;
    }

    /// <param name="byPosition">Cars in race order (previous tick's positions).</param>
    /// <param name="heavyBraking">Whether a car is in a heavy-braking zone right now.</param>
    /// <param name="calm">Safety car / caution / timed session: no battles, pressure fades.</param>
    /// <param name="wetness">Water on the track: drivers make mistakes on their own too (more on the wrong tyre).</param>
    /// <param name="soloMistakes">Wet solo mistakes allowed (not behind the safety car).</param>
    public static void Update(IReadOnlyList<RaceCarState> byPosition, IReadOnlyDictionary<string, DriverAbilities> abilities,
        Func<RaceCarState, bool> heavyBraking, double dt, bool calm, double wetness = 0, bool soloMistakes = false)
    {
        bool rain = soloMistakes && wetness > 0.05;
        for (int i = 0; i < byPosition.Count; i++)
        {
            var car = byPosition[i];
            if (car.MistakeCooldown > 0) car.MistakeCooldown -= dt;
            if (car.ContactTime > 0) car.ContactTime -= dt;
            if (car.Mistake != MistakeKind.None)
            {
                car.MistakeTime -= dt;
                if (car.MistakeTime <= 0) car.Mistake = MistakeKind.None;
            }
            if (!Racing(car))
            {
                car.Pressure = 0;
                car.InBrakingZone = false;
                continue;
            }

            // Pressure from the car behind.
            var behind = i + 1 < byPosition.Count ? byPosition[i + 1] : null;
            double target = 0;
            if (!calm && behind != null && Racing(behind) && !behind.BlueFlag && car.YieldTo != behind.CarId && behind.GapToCarAhead < PressureRange)
            {
                var b = abilities[behind.CarId];
                double closeness = 1 - behind.GapToCarAhead / PressureRange;
                target = closeness * (0.45 + 0.55 * (b.Racecraft + b.Aggression) / 200.0);
            }
            double rate = target > car.Pressure ? BuildSeconds : ReleaseSeconds;
            car.Pressure += (target - car.Pressure) * (1 - Math.Exp(-dt / rate));

            // Mistakes happen on the way into a corner.
            bool braking = heavyBraking(car);
            bool entry = braking && !car.InBrakingZone;
            car.InBrakingZone = braking;
            if (!entry || (calm && !rain)) continue;
            car.CornerEntry++;
            if (car.Mistake != MistakeKind.None || car.MistakeCooldown > 0) continue;

            var me = abilities[car.CarId];
            double chance = 0;
            bool attacking = false;
            // Rain: anyone can slide off on their own, more so on the wrong tyre and with less consistency.
            // Adaptability: from 1.3x (struggles in the wet) to 0.7x (a rain master).
            if (rain) chance += WetBase * (WeatherModel.MistakeFactor(car.TyreCompound, wetness) - 1) * (1.5 - me.Consistency / 100.0) * (1.3 - 0.6 * me.Adaptability / 100.0);
            // Defending: under pressure from the car behind (more so while it is alongside).
            if (!calm && car.Pressure > 0.05)
            {
                double attackerAlongside = behind != null && behind.Passing && behind.PassTargetId == car.CarId ? 1.3 : 1;
                chance += DefenderBase * car.Pressure * (1.5 - me.Consistency / 100.0) * attackerAlongside;
            }
            // Attacking: right behind a car that defends well.
            var ahead = i > 0 ? byPosition[i - 1] : null;
            bool teamOrder = ahead != null && ahead.Priority && !car.Priority && ahead.TeamId == car.TeamId;
            if (!calm && ahead != null && Racing(ahead) && !car.BlueFlag && !teamOrder && car.GapToCarAhead < AttackRiskRange)
            {
                var d = abilities[ahead.CarId];
                double covering = ahead.Defending ? 1.6 : 1;
                double committed = car.Passing && car.PassTargetId == ahead.CarId ? 1.4 : 1;
                double skill = 1.5 - (me.Braking + me.Consistency) / 200.0;
                double attackChance = AttackerBase * (0.4 + d.Defending / 100.0) * skill * covering * committed;
                attacking = attackChance > chance;
                chance += attackChance;
            }
            // Experience: a veteran makes fewer mistakes (0.8x-1.2x), a rookie most of all on the first laps.
            chance *= ExperienceFactor(me.Experience, car.Lap);
            if (chance <= 0 || Roll(car.CarId, car.Lap, car.CornerEntry, 0) >= chance) continue;

            // Attackers mostly lock up on the brakes; defenders mostly run wide.
            double kind = Roll(car.CarId, car.Lap, car.CornerEntry, 1);
            var mistake = attacking
                ? kind < 0.5 ? MistakeKind.LockUp : kind < 0.85 ? MistakeKind.RunWide : MistakeKind.OffTrack
                : kind < 0.5 ? MistakeKind.RunWide : kind < 0.85 ? MistakeKind.LockUp : MistakeKind.OffTrack;
            var effect = Effect(mistake);
            car.Mistake = mistake;
            car.MistakeTime = effect.Seconds;
            car.MistakeCooldown = CooldownSeconds;
            car.Mistakes++;
            car.TyreWear = Math.Min(1, car.TyreWear + effect.Wear);
        }
    }

    private static bool Racing(RaceCarState c) =>
        !c.Retired && !c.PitLane && !c.InGarage && c.Status == CarStatus.Racing;

    private static double Roll(string carId, int lap, int corner, int salt)
    {
        uint h = 2166136261;
        foreach (char ch in carId + "|" + lap + "|" + corner + "|" + salt) h = (h ^ ch) * 16777619;
        h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
        return h / 4294967296.0;
    }
}
