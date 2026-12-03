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
	bool Caution);

/// <summary>A driver's decisions for the next tick.</summary>
public readonly record struct DriverDecision(DriverMode Mode, bool Pit, TyreCompound NextCompound, EnergyMode Energy = EnergyMode.Balanced);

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

		return new DriverDecision(mode, WantsPit(c), NextCompound(c), ChooseEnergy(c));
	}

	/// <summary>
	/// Battery use: save it when it runs low, spend it to attack or defend when there is enough, empty it
	/// over the last laps, balanced otherwise.
	/// </summary>
	public static EnergyMode ChooseEnergy(DriverContext c)
	{
		double battery = c.Car.Battery;
		double aggression = c.Abilities.Aggression / 100.0;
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

	/// <summary>Compound for the next stint; the first stop must switch compound (two dry compounds rule).</summary>
	public static TyreCompound NextCompound(DriverContext c)
	{
		var next = TyreModel.ChooseFor(c.LapsRemaining, c.TotalLaps);
		if (c.Car.PitStopCount == 0 && next == c.Car.TyreCompound)
			next = next == TyreCompound.Soft ? TyreCompound.Medium : TyreCompound.Soft;
		return next;
	}

	/// <summary>Pit on wear; pit early for a cheap stop under caution; the mandatory stop before the end; never in the last two laps.</summary>
	public static bool WantsPit(DriverContext c)
	{
		if (c.Car.PitStopCount == 0 && c.LapsRemaining <= MandatoryStopBy && c.LapsRemaining > 1) return true;
		if (c.LapsRemaining <= 2) return false;
		double wear = c.Car.TyreWear;
		// Near the end, stay out if the tyres will last (worn but not over the cliff) to the flag.
		double perLap = c.Car.TyreAge > 0.5 ? wear / c.Car.TyreAge : 0;
		bool lastsToFlag = wear + perLap * c.LapsRemaining < 0.97;
		if (wear >= TyreModel.StopThreshold && !lastsToFlag) return true;
		if (c.Caution && wear >= 0.4 && !lastsToFlag) return true;
		return false;
	}
}

/// <summary>Player-controlled car: driving mode and box calls come from the pit wall (the HUD).
/// Without a call the team follows the default plan (stop when the tyres are worn, mandatory stop).</summary>
public sealed class PlayerDriverController : IDriverController
{
	public DriverMode Mode { get; set; } = DriverMode.Normal;
	public bool PitRequested { get; set; }
	public TyreCompound? RequestedCompound { get; set; }
	public EnergyMode Energy { get; set; } = EnergyMode.Balanced;
	/// <summary>
	/// The player's strategy (stops in order). With a plan the car boxes on the planned laps for the planned
	/// tyres instead of when the engineer thinks the tyres are done (except to save a destroyed tyre).
	/// Null: the engineer's default calls.
	/// </summary>
	public List<PlannedStop>? Plan { get; set; }

	public DriverDecision Decide(DriverContext c)
	{
		bool mandatory = c.Car.PitStopCount == 0 && c.LapsRemaining <= AiDriverController.MandatoryStopBy - 1 && c.LapsRemaining > 1;
		PlannedStop? planned = Plan != null && c.Car.PitStopCount < Plan.Count ? Plan[c.Car.PitStopCount] : null;
		bool planDue = planned != null && c.Car.Lap >= planned.Lap && c.LapsRemaining > 1;
		bool rescue = c.Car.TyreWear >= 0.93 && c.LapsRemaining > 2;
		bool pit = Plan != null
			? PitRequested || planDue || rescue || (mandatory && planned == null)
			: PitRequested || mandatory || AiDriverController.WantsPit(c);
		var compound = RequestedCompound ?? (planDue && planned != null ? planned.Compound : AiDriverController.NextCompound(c));
		if (c.Car.PitStopCount == 0 && compound == c.Car.TyreCompound) compound = compound == TyreCompound.Soft ? TyreCompound.Medium : TyreCompound.Soft;
		return new DriverDecision(c.Caution ? DriverMode.Normal : Mode, pit, compound, c.Caution ? EnergyMode.Harvest : Energy);
	}

	/// <summary>Called by the simulation once the stop has happened.</summary>
	public void PitDone() => PitRequested = false;
}
