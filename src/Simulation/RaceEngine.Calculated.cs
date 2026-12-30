using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;

namespace DemoRacing.Simulation;

/// <summary>One lap of a calculated race, for the progress shown while it is worked out.</summary>
public sealed record SimulatedLap(int Lap, IReadOnlyList<string> Order, double Wetness, string? News);

/// <summary>
/// The calculated race: "Simular" doesn't run the race behind the scenes, it works out the rest of it lap by
/// lap with the same models the race uses. Each car's lap time comes from its base pace (car, driver, setup),
/// the tyres (compound, wear and temperature through <see cref="TyreModel"/>), the water on the track (the
/// session's own weather, stepped lap by lap: showers, drying, the compound that suits it), the driver's
/// mode, the engineer's chemistry and a little noise from the driver's consistency. The drivers decide
/// as they would on track (the same controllers; the player's cars follow their plan, and the team calls
/// them in for the weather as a strategist would). Pit stops cost the pit lane plus the crew's stationary
/// time, from the car's weekend sets. Overtaking needs a real pace advantage (more on a street circuit),
/// mistakes and crashes come more often in the wet and on the wrong tyre, the league's mechanical failures
/// strike at their distance, and a crash brings out the safety car (the field closes up, stops get cheap).
/// At the end the classification is written into the cars, as if the race had been run.
/// </summary>
public sealed partial class RaceEngine
{
	private const double SimPassMargin = 0.35;     // seconds a lap a car needs over the one ahead to get by
	private const double SimStreetMargin = 1.1;
	/// <summary>Getting by without DRS or Overtake Mode takes more of an advantage; with the DRS, less.</summary>
	private double SimAidMargin => Rules.Overtake switch { OvertakeAid.None => 1.45, OvertakeAid.Drs => 0.85, _ => 1 };
	private const double SimHeldGap = 0.95;         // a car held up crosses the line this far behind
	private const int SimSafetyCarLaps = 3;
	private const double SimSafetyCarPace = 1.35;   // laps behind the safety car take this much longer

	private sealed class SimCar
	{
		public required RaceCarState Car;
		/// <summary>Race time at which it crossed the line last (relative to the start of the calculation).</summary>
		public double T;
		/// <summary>Laps completed.</summary>
		public int Done;
		public bool Out;
		public bool Finished;
		public double LastLapTime;
		/// <summary>When it crossed the line at the end of each lap from here, and each lap's time.</summary>
		public List<double> Cross = new();
		public List<double> Laps = new();
		public int StartDone;
		/// <summary>Went into the pits at the end of this lap (the car behind isn't held up by it).</summary>
		public bool Pitted;
		/// <summary>Where it was on the road when this lap began.</summary>
		public double LapStartT;
		/// <summary>Laps completed when it ran out of fuel.</summary>
		public int? DryAfter;
		public required SeededRandom Rng;
	}

	/// <summary>
	/// Works the rest of the race out lap by lap and finishes it (practice and qualifying still run their clock
	/// quickly). Returns each lap's order and weather, for the progress on screen.
	/// </summary>
	public IReadOnlyList<SimulatedLap> SimulateCalculated()
	{
		if (_session != null || IsFinished) { SimulateToEnd(); return Array.Empty<SimulatedLap>(); }
		bool standing = _status.Status == RaceStatus.Formation || _elapsed < 5;
		if (_status.Status == RaceStatus.Formation) LightsOut();
		var frames = new List<SimulatedLap>();
		int total = _config.TotalLaps;
		double lapBase = RaceOrderCalculator.BaseLapSeconds * _carSimulator.LapScale;
		double start = _elapsed;
		var rng = _rng.Fork();

		// Where everyone is now: the order and the gaps (a car part-way round has that bit of the lap left).
		_order.Recompute(_cars);
		var field = _cars.OrderBy(c => c.Position).Select(c => new SimCar
		{
			Car = c, Rng = rng.Fork(), Out = c.Retired, Finished = c.Status == CarStatus.Finished,
			// Laps completed, and when it last crossed the line (a car still behind it on the grid crosses it in a moment).
			Done = Math.Max(0, c.Lap - 1), StartDone = Math.Max(0, c.Lap - 1),
			T = c.Retired ? 0 : -(RaceMath.RaceDistance(c) - Math.Max(0, c.Lap - 1)) * lapBase,
		}).ToList();
		foreach (var s in field) { s.Car.PitLane = false; s.Car.PitRequested = false; s.Car.Limping = false; }

		int scLaps = _status.Status == RaceStatus.SafetyCar ? SimSafetyCarLaps : 0;
		int guard = 0;
		while (field.Any(s => !s.Out && !s.Finished) && guard++ < total + 5)
		{
			bool sc = scLaps > 0;
			string? news = null;
			// The weather moves on by a lap of the leader's.
			var lead = field.Where(s => !s.Out && !s.Finished).OrderByDescending(s => s.Done).ThenBy(s => s.T).First();
			double wet = _weather.Wetness, soon = _weather.WetnessIn(1.5 * RaceOrderCalculator.BaseLapSeconds);
			int running = field.Count(s => !s.Out && !s.Finished);

			// On the road: laps completed first, then who crossed the line first.
			var road = field.Where(s => !s.Out && !s.Finished).OrderByDescending(s => s.Done).ThenBy(s => s.T).ToList();
			foreach (var x in road) x.LapStartT = x.T;
			SimCar? ahead = null;
			bool crashed = false;
			for (int i = 0; i < road.Count; i++)
			{
				var s = road[i];
				s.Pitted = false;
				var car = s.Car;
				// Where it is, for whoever decides by the lap (the plan, the fuel).
				(car.Lap, car.Progress) = (s.Done + 1, 0);
				var ability = _carSimulator.AbilitiesOf(car.CarId);
				var crew = _config.CrewOf(car.CarId);
				int lapsLeft = Math.Max(0, total - s.Done);
				var behind = i + 1 < road.Count ? road[i + 1] : null;

				// The driver decides as on track (mode, and whether to stop at the end of this lap).
				var ctx = new DriverContext(car, Drivers.Get(car.DriverId).Abilities,
					GapAhead: ahead == null ? double.PositiveInfinity : Math.Max(0, s.T - ahead.LapStartT),
					GapBehind: behind == null ? double.PositiveInfinity : Math.Max(0, behind.T - s.T),
					LapsRemaining: lapsLeft, TotalLaps: total, Caution: sc)
				{ Wetness = wet, WetnessSoon = soon, WetRace = _weather.EverWet, Crew = crew, Rules = Rules };
				FollowPlan(car);
				var d = _controllers[car.CarId].Decide(ctx);
				bool pit = d.Pit;
				var next = d.NextCompound;
				// The player isn't on the pit wall: the team calls the car in when the weather turns.
				if (_playerControllers.ContainsKey(car.CarId) && AiDriverController.WeatherStopDue(ctx, crew.WeatherBoldness))
				{
					pit = true;
					next = AiDriverController.WeatherTarget(ctx);
				}
				car.Mode = sc ? DriverMode.Normal : d.Mode;
				car.Energy = d.Energy;
				// Fuel: the driver's call, and the team's for the player's cars when it won't reach the flag.
				car.FuelSave = d.FuelSave || _playerControllers.ContainsKey(car.CarId) && FuelModel.SaveNeeded(car, lapsLeft);

				// The lap: tyres through the lap in steps, then the time.
				double pace = _carSimulator.BasePaceOf(car.CarId) * crew.ChemistryPace * car.SetupFactor * _carSimulator.TrackGrip
					* (car.Mode switch { DriverMode.Push => 1.007, DriverMode.Conserve => 0.991, _ => 1.0 })
					* FuelModel.PaceFactor(car);
				if (wet > 0.05) pace *= 1 + 0.01 * Math.Min(1, wet) * (ability.Adaptability - 50) / 50.0;
				double lap = 0;
				const int steps = 6;
				for (int k = 0; k < steps; k++)
				{
					double grip = TyreModel.Grip(car, wet);
					double part = lapBase / Math.Max(0.6, pace * grip) / steps;
					lap += part;
					TyreModel.Update(car, part, car.Mode, 0, sc, 1.0 / steps, total, ability.TyreManagement, 1, wet, _tyres.WearFactor(car.TyreCompound, _trackTemp) * RulesWear * FuelModel.WearFactor(car), _trackTemp);
					_tyres.Drive(car.TeamId, car.TyreCompound, 1.0 / steps, false);
				}
				lap += s.Rng.Noise(lap * 0.0035 * (1.4 - ability.Consistency / 100.0));
				if (standing && s.Cross.Count == 0) lap += 2.5 + 0.06 * (car.GridPosition - 1) - 0.8 * (ability.Starts - 50) / 50.0;   // standing start
				if (sc) lap = Math.Max(lap, lapBase * SimSafetyCarPace);

				// Mistakes and crashes: more in the wet, on the wrong tyre and when pushing.
				double risk = WeatherModel.MistakeFactor(car.TyreCompound, wet) * (1.5 - ability.Consistency / 100.0) * (car.Mode == DriverMode.Push ? 1.3 : 1);
				if (!sc && s.Rng.Next() < 0.009 * risk)
				{
					car.Mistakes++;
					lap += 1.2 + 3.2 * s.Rng.Next();
				}
				if (!sc && s.Rng.Next() < 0.0005 * risk * risk * (s.Done == 0 ? 4 : 1))
				{
					Retire(s, $"{ShortName(car)} se sale y abandona", null);
					news ??= $"Accidente de {ShortName(car)}: coche de seguridad";
					crashed = true;
					continue;
				}
				FuelModel.Burn(car, 1, sc);
				// Dry: it stops out there (whether it would still have been racing is settled at the flag:
				// a lapped car takes the flag a lap early).
				if (car.FuelPerLap > 0 && car.Fuel <= 0 && s.DryAfter == null) s.DryAfter = s.Done;
				if (s.DryAfter != null) lap += 600;
				// The league's mechanical failures, at their distance.
				if (_config.Failures != null && _config.Failures.TryGetValue(car.CarId, out var f) && s.Done + 1 >= f.AtDistance)
				{
					car.FailedPart = f.Part;
					Retire(s, $"{ShortName(car)} abandona por avería ({f.PartName.ToLowerInvariant()})", null);
					news ??= $"Avería de {ShortName(car)}";
					if (rng.Next() < StopOnTrackChance) crashed = true;
					continue;
				}

				double end = s.T + lap;
				// Lapping backmarkers costs a little time now and then (much more on a narrow street circuit).
				int backmarkers = road.Count(x => x.Done < s.Done);
				if (backmarkers > 0 && s.Rng.Next() < Math.Min(0.8, 0.15 * backmarkers)) lap += (_carSimulator.Street ? 2.2 : 0.4) * (0.5 + s.Rng.Next());
				// Getting by the car ahead on the same lap takes a real pace advantage; lapped cars let it by.
				if (ahead != null && !ahead.Pitted && ahead.Done == s.Done + 1 && end < ahead.T + SimHeldGap)
				{
					double margin = (_carSimulator.Street ? SimStreetMargin : SimPassMargin) * SimAidMargin * (1.3 - ability.Racecraft / 200.0);
					bool passes = !sc && LapGain(s, ahead, lap) > margin && rng.Next() < 0.55 + 0.35 * (ability.Racecraft - 50) / 50.0;
					if (passes)
					{
						car.Overtakes++;
						end = Math.Min(end, ahead.T - 0.2);
					}
					else end = Math.Max(end, ahead.T + SimHeldGap + 0.2 * rng.Next());
				}
				s.LastLapTime = lap;
				s.T = end;
				s.Done++;
				s.Cross.Add(end);
				s.Laps.Add(lap);
				// Everyone runs the full distance here; who was lapped is worked out at the flag.
				if (s.Done >= total)
				{
					s.Finished = true;
					continue;
				}

				// The stop, at the end of the lap.
				if (pit && lapsLeft > 1)
				{
					car.NextCompound = next;
					double still = crew.StationarySeconds(rng.Next(), rng.Next(), rng.Next(), false, false);
					if (Rules.Refuelling)
					{
						// The lap is over: the fuel for the ones after it.
						car.Lap = s.Done + 1;
						double kg = FuelToTake(car);
						car.Fuel += kg;
						_carSimulator.LastRefuel[car.CarId] = kg;
						still = Math.Max(still, FuelModel.RefuelSeconds(kg));
					}
					double loss = StrategyPlanner.PitLossSeconds - 2.4 + still;
					s.T += sc ? loss * 0.55 : loss;
					FitFromPool(car, next);
					car.PitStopCount++;
					s.Pitted = true;
					Emit(RaceEventType.PitStop, $"{ShortName(car)} para en boxes (vuelta {s.Done}): {(!Rules.TyreChanges && car.TyreAge > 1 ? "repostaje" : $"neumático {CompoundName(car.TyreCompound)}")}", car.CarId);
					_previousStops[car.CarId] = car.PitStopCount;
					if (_playerControllers.TryGetValue(car.CarId, out var p)) p.PitDone();
				}
				ahead = s;
			}

			// The weather and race control for the lap that's gone.
			double leaderLap = Math.Max(lapBase * 0.8, lead.LastLapTime);
			if (_weather.Update(leaderLap, running) is { } w) { news ??= w; Emit(RaceEventType.StatusChanged, w); }
			_carSimulator.TrackWetness = _weather.Wetness;
			_trackTemp = _weather.TrackTemp(Track.TimeOfDay);
			_tyres.Wash(leaderLap, _weather.Wetness);
			if (scLaps > 0 && --scLaps == 0) Emit(RaceEventType.StatusChanged, "Se retira el coche de seguridad");
			if (crashed && scLaps == 0)
			{
				scLaps = SimSafetyCarLaps;
				Emit(RaceEventType.StatusChanged, "Coche de seguridad en pista");
				// Behind the safety car the field closes up.
				var queue = field.Where(x => !x.Out && !x.Finished).OrderByDescending(x => x.Done).ThenBy(x => x.T).ToList();
				for (int i = 1; i < queue.Count; i++)
					if (queue[i].Done == queue[0].Done) queue[i].T = Math.Min(queue[i].T, queue[i - 1].T + 0.8);
			}
			int shown = field.Max(x => x.Done);
			frames.Add(new SimulatedLap(Math.Min(total, shown),
				field.Where(x => !x.Out).OrderByDescending(x => x.Done).ThenBy(x => x.T).Concat(field.Where(x => x.Out)).Select(x => x.Car.CarId).ToList(),
				_weather.Wetness, news));
		}

		// The flag: the leader after the last lap, then everyone the next time they cross the line
		// (a car more than a lap behind by then is a lap down).
		// Out of fuel before taking the flag: it stopped on the circuit.
		foreach (var s in field.Where(s => !s.Out && s.DryAfter != null && s.Cross.Count > 0))
		{
			double f0 = field.Where(x => !x.Out && x.Done >= total && x.DryAfter == null).Select(x => x.Cross[total - 1 - x.StartDone]).DefaultIfEmpty(double.MaxValue).Min();
			int k0 = s.Cross.FindIndex(t => t >= f0 - 1e-9);
			if (k0 < 0 || s.StartDone + k0 + 1 > s.DryAfter)
			{
				Retire(s, $"¡{ShortName(s.Car)} se queda sin gasolina y se para en la pista!", null);
				frames.Add(new SimulatedLap(total, frames.Count > 0 ? frames[^1].Order : Array.Empty<string>(), _weather.Wetness, $"{ShortName(s.Car)} se queda sin gasolina"));
			}
		}
		var classified = field.Where(s => !s.Out && s.Cross.Count > 0).ToList();
		double flag = classified.Count == 0 ? 0 : classified.Where(s => s.Done >= total).Select(s => s.Cross[total - 1 - s.StartDone]).DefaultIfEmpty(classified.Min(s => s.T)).Min();
		foreach (var s in classified)
		{
			int k = s.Cross.FindIndex(t => t >= flag - 1e-9);
			if (k < 0) k = s.Cross.Count - 1;
			s.Done = s.StartDone + k + 1;
			s.T = s.Cross[k];
			var best = s.Laps.Take(k + 1).Where(l => l > 0).DefaultIfEmpty(0).Min();
			if (best > 0 && (s.Car.BestLap <= 0 || best < s.Car.BestLap)) s.Car.BestLap = best;
			s.Car.LastLap = s.Laps[k];
		}
		// The classification, written into the cars as if the race had been run.
		var order = field.Where(s => !s.Out).OrderByDescending(s => s.Done).ThenBy(s => s.T).ToList();
		int finish = 0;
		foreach (var s in order)
		{
			var c = s.Car;
			c.Status = CarStatus.Finished;
			c.FinishOrder = ++finish;
			c.FinishTime = start + s.T;
			c.Lap = s.Done + 1;
			c.Progress = 0;
			c.Speed = 0;
		}
		_elapsed = start + (order.Count > 0 ? order.Max(s => s.T) : 0);
		_order.Recompute(_cars);
		UpdateStewards(true);
		ApplyPenalties();
		_status.TransitionTo(RaceStatus.Finished);
		Emit(RaceEventType.RaceFinished, "¡Bandera a cuadros!");
		IsRunning = false;
		Publish(total);
		return frames;
	}

	/// <summary>How much quicker a car's lap is than the one ahead's last.</summary>
	private static double LapGain(SimCar s, SimCar ahead, double lap) => ahead.LastLapTime > 0 ? ahead.LastLapTime - lap : 0;

	private void Retire(SimCar s, string message, string? part)
	{
		s.Out = true;
		s.Car.Retired = true;
		s.Car.Status = CarStatus.Retired;
		s.Car.Speed = 0;
		_retiredCarIds.Add(s.Car.CarId);
		Emit(RaceEventType.StatusChanged, message, s.Car.CarId);
	}
}
