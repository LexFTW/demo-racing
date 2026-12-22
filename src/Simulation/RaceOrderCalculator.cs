using System.Collections.Generic;
using System.Linq;

namespace DemoRacing.Simulation;

/// <summary>
/// Computes race order from actual race distance (laps + lap progress) and derives
/// gap-to-leader / gap-to-car-ahead. Retired cars go to the back; finishers on the same lap are
/// classified in the order they took the flag.
/// </summary>
public sealed class RaceOrderCalculator
{
    /// <summary>Reference lap time (seconds), used to convert distance gaps into time gaps.</summary>
    public const double BaseLapSeconds = 92;

    public void Recompute(IReadOnlyList<RaceCarState> cars)
    {
        // OrderBy is stable, matching JavaScript's Array.prototype.sort.
        var sorted = cars
            .OrderBy(c => c.Retired ? 1 : 0)
            .ThenByDescending(RaceMath.RaceDistance)
            // Cars that finished on the same lap: in the order they crossed the line.
            .ThenBy(c => c.FinishOrder == 0 ? int.MaxValue : c.FinishOrder)
            .ToList();

        double leaderDistance = RaceMath.RaceDistance(sorted[0]);

        for (int index = 0; index < sorted.Count; index++)
        {
            var car = sorted[index];
            car.Position = index + 1;
            if (car.Retired)
            {
                car.GapToLeader = double.PositiveInfinity;
                car.GapToCarAhead = double.PositiveInfinity;
                continue;
            }

            double distance = RaceMath.RaceDistance(car);
            car.GapToLeader = (leaderDistance - distance) * BaseLapSeconds;
            var ahead = index > 0 ? sorted[index - 1] : null;
            car.GapToCarAhead = index == 0 || ahead!.Retired ? 0 : (RaceMath.RaceDistance(ahead) - distance) * BaseLapSeconds;
            // Past the flag the distance stops counting (the car is parked on the line): the gaps are the
            // times at which they took the flag, on the same lap.
            var leader = sorted[0];
            if (car.Status == CarStatus.Finished && leader.Status == CarStatus.Finished && car.Lap == leader.Lap)
                car.GapToLeader = car.FinishTime + car.PenaltySeconds - (leader.FinishTime + leader.PenaltySeconds);
            if (ahead != null && car.Status == CarStatus.Finished && ahead.Status == CarStatus.Finished && car.Lap == ahead.Lap)
                car.GapToCarAhead = car.FinishTime + car.PenaltySeconds - (ahead.FinishTime + ahead.PenaltySeconds);
        }
    }
}
