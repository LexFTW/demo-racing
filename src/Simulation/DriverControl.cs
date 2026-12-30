using System.Collections.Generic;
using System;
using DemoRacing.Domain;

namespace DemoRacing.Simulation;

/// <summary>How hard the driver is pushing: trades pace against tyre wear and temperature.</summary>
public enum DriverMode { Conserve, Normal, Push }

/// <summary>What a driver (AI or the player's pit wall) sees when deciding.</summary>
public sealed record DriverContext(
	RaceCarState Car,
	DriverAbilities Abilities,
	double GapAhead,
	double GapBehind,
	int LapsRemaining,
	int TotalLaps,
	bool Caution)
{
	/// <summary>Water on the track now, and expected in about a lap and a half (forecast).</summary>
	public double Wetness { get; init; }
	/// <summary>What the regulation allows: refuelling, tyre changes, KERS, DRS.</summary>
	public RaceRules Rules { get; init; } = RaceRules.Default;
	/// <summary>The car's race engineer and pit crew.</summary>
	public CarCrew Crew { get; init; } = CarCrew.Average;
	public double WetnessSoon { get; init; }
	/// <summary>Rain has fallen this race: the two dry compounds rule no longer applies.</summary>
	public bool WetRace { get; init; }
}

/// <summary>A driver's decisions for the next tick.</summary>
public readonly record struct DriverDecision(DriverMode Mode, bool Pit, TyreCompound NextCompound, EnergyMode Energy = EnergyMode.Balanced, bool FuelSave = false);

/// <summary>
/// The single seam between "who drives" and the simulation: rule-based AI, the player's orders, or later a
/// networked human all plug in here. The simulation never second-guesses the decision.
/// </summary>
public interface IDriverController
{
	DriverDecision Decide(DriverContext context);
}

/// <summary>Rule-based race driver: attacks and defends when close, protects the tyres otherwise, pits on wear.</summary>
public sealed class AiDriverController : IDriverController
{
	public DriverDecision Decide(DriverContext c)
	{
		var spec = TyreModel.Spec(c.Car.TyreCompound);
		double aggression = c.Abilities.Aggression / 100.0;
		bool hot = c.Car.TyreTemp > spec.WindowHigh + 5;
		bool tyresOk = c.Car.TyreWear < TyreModel.StopThreshold - 0.08 && c.Car.TyreTemp < spec.WindowHigh + 2;

		var mode = DriverMode.Normal;
		if (hot) mode = DriverMode.Conserve;
		else if (tyresOk && (c.GapAhead < 0.6 + 0.8 * aggression || c.GapBehind < 0.5 + 0.6 * aggression)) mode = DriverMode.Push;
		else if (c.GapAhead > 3 && c.GapBehind > 3 && c.Car.TyreWear > 0.35) mode = DriverMode.Conserve;
		if (c.Caution) mode = DriverMode.Normal;

		// Short of fuel: lift and coast until the numbers add up again (and no attacking meanwhile).
		bool save = FuelModel.SaveNeeded(c.Car, c.LapsRemaining);
		if (save && mode == DriverMode.Push) mode = DriverMode.Normal;
		return new DriverDecision(mode, WantsPit(c), NextCompound(c), ChooseEnergy(c), save);
	}

	/// <summary>
	/// Battery use: save it when it runs low, spend it to attack or defend when there is enough, empty it
	/// over the last laps, balanced otherwise.
	/// </summary>
	public static EnergyMode ChooseEnergy(DriverContext c)
	{
		double battery = c.Car.Battery;
		double aggression = c.Abilities.Aggression / 100.0;
		if (c.Rules.Hybrid == HybridKind.None) return EnergyMode.Balanced;
		// The KERS fills up every lap: all of it to attack or defend, spread over the lap otherwise.
		if (c.Rules.Hybrid == HybridKind.Kers)
			return !c.Caution && (c.GapAhead < 0.6 + 0.3 * aggression || c.GapBehind < 0.6) ? EnergyMode.Boost : EnergyMode.Balanced;
		if (c.Caution) return EnergyMode.Harvest;
		if (battery < 0.2) return EnergyMode.Harvest;
		if (c.LapsRemaining <= 2 && battery > 0.1) return EnergyMode.Boost;
		if (c.LapsRemaining <= 5 && battery > 0.45) return EnergyMode.Boost;
		bool fight = c.GapAhead < 0.9 + 0.5 * aggression || c.GapBehind < 0.7;
		if (fight && battery > 0.35) return EnergyMode.Boost;
		if (battery < 0.4 && c.GapBehind > 1.5) return EnergyMode.Harvest;
		return EnergyMode.Balanced;
	}

	/// <summary>Laps before the end by which a car that hasn't stopped yet must do so (two dry compounds rule).</summary>
	public const int MandatoryStopBy = 4;

	/// <summary>
	/// The wetness a driver plans for: a track getting wetter is judged on the forecast (box before it's
	/// too late), a drying one on what it is now (slicks only once there is a dry line).
	/// </summary>
	public static double PlanningWetness(DriverContext c) =>
		c.WetnessSoon > c.Wetness ? Math.Max(c.Wetness, c.WetnessSoon) : Math.Max(c.WetnessSoon, c.Wetness * 0.9);

	/// <summary>The tyre the conditions call for (the dry choice when slicks are quicker).</summary>
	public static TyreCompound WeatherTarget(DriverContext c) =>
		WeatherModel.Best(PlanningWetness(c), WeatherModel.IsWetTyre(c.Car.TyreCompound) || c.WetRace
			? TyreModel.ChooseFor(c.LapsRemaining, c.TotalLaps)
			: c.Car.TyreCompound);

	/// <summary>
	/// Is the car on the wrong tyre for the conditions badly enough to stop? The time a lap gained over the
	/// next few laps must pay for the stop; <paramref name="boldness"/> scales that bar (gamblers stay out longer).
	/// </summary>
	public static bool WeatherStopDue(DriverContext c, double boldness = 1)
	{
		if (c.LapsRemaining <= 1) return false;
		var target = WeatherTarget(c);
		var current = c.Car.TyreCompound;
		if (target == current) return false;
		// Between dry compounds the weather has no say (that's the normal strategy).
		if (!WeatherModel.IsWetTyre(target) && !WeatherModel.IsWetTyre(current)) return false;
		double gain = WeatherModel.GainPerLap(current, target, PlanningWetness(c));
		double laps = Math.Min(c.LapsRemaining - 1, 6);
		return gain * laps > StrategyPlanner.PitLossSeconds * boldness;
	}

	/// <summary>Per-driver appetite for staying out on the wrong tyre (0.6 = boxes early, 2 = gambles a few laps).</summary>
	public static double Boldness(DriverContext c)
	{
		int h = 0;
		foreach (char ch in c.Car.DriverId) h = h * 31 + ch;
		return 0.6 + (Math.Abs(h) % 100) / 100.0 * 1.4;
	}

	/// <summary>Compound for the next stint: the rain tyre if the conditions want one; otherwise the dry
	/// choice, and the first stop must switch compound (two dry compounds rule, waived in a wet race).</summary>
	public static TyreCompound NextCompound(DriverContext c)
	{
		var weather = WeatherModel.WetCompoundFor(PlanningWetness(c));
		if (weather is { } wet) return wet;
		if (!c.Rules.TyreChanges && !WeatherModel.IsWetTyre(c.Car.TyreCompound)) return c.Car.TyreCompound;
		var next = TyreModel.ChooseFor(c.LapsRemaining, c.TotalLaps);
		if (c.Rules.TwoCompounds && !c.WetRace && !c.Car.UsedWetTyres && c.Car.PitStopCount == 0 && next == c.Car.TyreCompound)
			next = next == TyreCompound.Soft ? TyreCompound.Medium : TyreCompound.Soft;
		return next;
	}

	/// <summary>Pit for the conditions; on wear; early for a cheap stop under caution; the mandatory stop before
	/// the end (dry races only); never in the last two laps for tyres alone.</summary>
	public static bool WantsPit(DriverContext c, bool weather = true)
	{
		if (weather && WeatherStopDue(c, Boldness(c) * c.Crew.WeatherBoldness)) return true;
		bool dryRule = c.Rules.TwoCompounds && !c.WetRace && !c.Car.UsedWetTyres;
		if (dryRule && c.Car.PitStopCount == 0 && c.LapsRemaining <= MandatoryStopBy && c.LapsRemaining > 1) return true;
		if (FuelStopDue(c)) return true;
		if (c.LapsRemaining <= 2) return false;
		// A broken wing: in for a new nose (worth it with a few laps left).
		if (c.Car.Damage >= 0.4 && c.LapsRemaining > 4) return true;
		double wear = c.Car.TyreWear;
		// One set for the race: only a destroyed tyre comes off (and a cheap refuelling behind the safety car).
		if (!c.Rules.TyreChanges)
			return wear >= DestroyedTyre || c.Caution && c.Rules.Refuelling && c.Car.FuelToLap > 0 && c.Car.FuelToLap - c.Car.Lap < 8;
		// Near the end, stay out if the tyres will last (worn but not over the cliff) to the flag.
		double perLap = c.Car.TyreAge > 0.5 ? wear / c.Car.TyreAge : 0;
		bool lastsToFlag = wear + perLap * c.LapsRemaining < 0.97;
		if (wear >= TyreModel.StopThreshold && !lastsToFlag) return true;
		if (c.Caution && wear >= 0.4 && !lastsToFlag) return true;
		// Behind the safety car the fuel for the rest of the race goes in cheaper too.
		if (c.Caution && c.Rules.Refuelling && c.Car.FuelToLap > 0 && c.Car.FuelToLap - c.Car.Lap < 6) return true;
		return false;
	}

	/// <summary>Wear at which a dry tyre is changed even when the regulation allows a single set.</summary>
	public const double DestroyedTyre = 0.95;

	/// <summary>With refuelling: this lap is the one the fuel was meant for, or the last one it lasts.</summary>
	public static bool FuelStopDue(DriverContext c) =>
		c.Rules.Refuelling && c.LapsRemaining > 1 && (c.Car.FuelToLap > 0 && c.Car.Lap >= c.Car.FuelToLap && FuelModel.Margin(c.Car, c.LapsRemaining, true) < 0
			|| FuelModel.MustRefuel(c.Car, c.LapsRemaining));
}

/// <summary>Player-controlled car: driving mode and box calls come from the pit wall (the HUD).
/// Without a call the team follows the default plan (stop when the tyres are worn, mandatory stop).</summary>
public sealed class PlayerDriverController : IDriverController
{
	public DriverMode Mode { get; set; } = DriverMode.Normal;
	public bool PitRequested { get; set; }
	public TyreCompound? RequestedCompound { get; set; }
	public EnergyMode Energy { get; set; } = EnergyMode.Balanced;
	/// <summary>The player's order to save fuel (it stays on until he lifts it).</summary>
	public bool FuelSave { get; set; }
	/// <summary>
	/// The player's strategy (stops in order). With a plan the car boxes on the planned laps for the planned
	/// tyres instead of when the engineer thinks the tyres are done (except to save a destroyed tyre).
	/// Null: the engineer's default calls.
	/// </summary>
	public List<PlannedStop>? Plan { get; set; }

	/// <summary>Nobody at this pit wall (an online manager who isn't there or lost the connection): the AI runs
	/// the car, on the manager's plan while it stays dry.</summary>
	public bool Auto { get; private set; }
	private readonly AiDriverController _ai = new();

	/// <summary>Hands the car to the AI, or back. The manager's standing orders are dropped (he comes back to a
	/// calm car), not his plan nor a stop he had already called.</summary>
	public void SetAuto(bool auto)
	{
		if (Auto == auto) return;
		Auto = auto;
		Mode = DriverMode.Normal;
		Energy = EnergyMode.Balanced;
		FuelSave = false;
	}

	public DriverDecision Decide(DriverContext c)
	{
		if (!Auto) return Manual(c);
		var ai = _ai.Decide(c);
		bool rain = c.WetRace || c.Car.UsedWetTyres || WeatherModel.IsWetTyre(AiDriverController.WeatherTarget(c));
		if (Plan == null || rain) return ai with { Pit = ai.Pit || PitRequested };
		var plan = Manual(c);
		return ai with { Pit = plan.Pit || c.Car.Damage >= 0.4 && ai.Pit, NextCompound = plan.NextCompound };
	}

	private DriverDecision Manual(DriverContext c)
	{
		bool dryRule = c.Rules.TwoCompounds && !c.WetRace && !c.Car.UsedWetTyres;
		bool mandatory = dryRule && c.Car.PitStopCount == 0 && c.LapsRemaining <= AiDriverController.MandatoryStopBy - 1 && c.LapsRemaining > 1;
		PlannedStop? planned = Plan != null && c.Car.PitStopCount < Plan.Count ? Plan[c.Car.PitStopCount] : null;
		bool planDue = planned != null && c.Car.Lap >= planned.Lap && c.LapsRemaining > 1;
		// Nor a car that would run dry on the way round when it could take fuel.
		bool rescue = c.Car.TyreWear >= 0.93 && c.LapsRemaining > 2 || c.Rules.Refuelling && c.LapsRemaining > 1 && FuelModel.MustRefuel(c.Car, c.LapsRemaining);
		// No weather assist for the player: the car comes in when he says (his call, his plan, a destroyed tyre,
		// the mandatory stop), never because it rains, and it gets the tyre he chose, slicks in a downpour
		// included. The radio and the weather panel tell him; the decision is his.
		bool pit = Plan != null
			? PitRequested || planDue || rescue || (mandatory && planned == null)
			: PitRequested || mandatory || AiDriverController.WantsPit(c, weather: false);
		// The tyre: the one he asked for, else the plan's next stop, else the engineer's suggestion.
		PlannedStop? nextPlanned = Plan != null && c.Car.PitStopCount < Plan.Count ? Plan[c.Car.PitStopCount] : null;
		var compound = RequestedCompound ?? nextPlanned?.Compound ?? AiDriverController.NextCompound(c);
		if (dryRule && !WeatherModel.IsWetTyre(compound) && c.Car.PitStopCount == 0 && compound == c.Car.TyreCompound)
			compound = compound == TyreCompound.Soft ? TyreCompound.Medium : TyreCompound.Soft;
		return new DriverDecision(c.Caution ? DriverMode.Normal : Mode, pit, compound, c.Caution ? EnergyMode.Harvest : Energy, FuelSave);
	}

	/// <summary>Called by the simulation once the stop has happened.</summary>
	public void PitDone() => PitRequested = false;
}
