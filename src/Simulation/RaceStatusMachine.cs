using System.Collections.Generic;

namespace DemoRacing.Simulation;

/// <summary>State pattern for the race flag status, with an explicit transition table.</summary>
public sealed class RaceStatusMachine
{
    private static readonly Dictionary<RaceStatus, RaceStatus[]> AllowedTransitions = new()
    {
        [RaceStatus.Formation] = new[] { RaceStatus.Racing, RaceStatus.RedFlag },
        [RaceStatus.Racing] = new[] { RaceStatus.Yellow, RaceStatus.SafetyCar, RaceStatus.Vsc, RaceStatus.RedFlag, RaceStatus.Finished },
        [RaceStatus.Yellow] = new[] { RaceStatus.Racing, RaceStatus.SafetyCar, RaceStatus.Vsc, RaceStatus.RedFlag, RaceStatus.Finished },
        [RaceStatus.SafetyCar] = new[] { RaceStatus.Racing, RaceStatus.RedFlag, RaceStatus.Finished }, // races can end under the SC
        [RaceStatus.Vsc] = new[] { RaceStatus.Racing, RaceStatus.SafetyCar, RaceStatus.RedFlag, RaceStatus.Finished },
        [RaceStatus.RedFlag] = new[] { RaceStatus.Racing, RaceStatus.Finished },
        [RaceStatus.Finished] = System.Array.Empty<RaceStatus>(),
    };

    public RaceStatusMachine(RaceStatus initial = RaceStatus.Formation) => Status = initial;

    public RaceStatus Status { get; private set; }

    public bool CanTransitionTo(RaceStatus next) => System.Array.IndexOf(AllowedTransitions[Status], next) >= 0;

    public bool TransitionTo(RaceStatus next)
    {
        if (!CanTransitionTo(next)) return false;
        Status = next;
        return true;
    }
}
