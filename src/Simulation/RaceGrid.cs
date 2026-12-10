using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;

namespace DemoRacing.Simulation;

/// <summary>Creates the starting grid: the qualifying order when given, else a seeded shuffle.</summary>
public static class RaceGrid
{
	/// <param name="slotLaps">Distance (in laps) between consecutive grid slots. 0 stacks every car on the line.</param>
	public static List<RaceCarState> Create(SeededRandom rng, double slotLaps = 0, IReadOnlyList<string>? order = null)
	{
		var shuffled = Drivers.All.ToList();
		for (int i = shuffled.Count - 1; i > 0; i--)
		{
			int j = (int)System.Math.Floor(rng.Next() * (i + 1));
			(shuffled[i], shuffled[j]) = (shuffled[j], shuffled[i]);
		}
		if (order != null)
		{
			// Qualifying order; anyone missing (shouldn't happen) keeps the shuffled order at the back.
            var rank = order.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i);
            shuffled = shuffled.OrderBy(d => rank.TryGetValue(d.Id, out int r) ? r : int.MaxValue).ToList();
        }

        return shuffled.Select((driver, gridIndex) =>
        {
            var team = Teams.Get(driver.TeamId);
            return new RaceCarState
            {
                CarId = driver.Id,
                TeamId = team.Id,
                DriverId = driver.Id,
                Position = gridIndex + 1,
                // Staggered grid behind the line: pole sits on it, the rest start on "lap 0".
                Lap = gridIndex == 0 || slotLaps <= 0 ? 1 : 0,
                Progress = gridIndex == 0 || slotLaps <= 0 ? 0 : 1 - gridIndex * slotLaps,
                Pace = Teams.CarPerformanceOf(driver.Id, team.Id) * (1 + (driver.Skill - 1) * Drivers.SkillScale),
            };
        }).ToList();
    }
}
