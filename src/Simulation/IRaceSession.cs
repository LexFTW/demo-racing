using System;
using System.Collections.Generic;

namespace DemoRacing.Simulation;

/// <summary>
/// What the race scene needs from a session of the weekend: <see cref="RaceEngine"/> when the phone runs it,
/// or a live weekend run by the server (the same cars for every manager), which the phone only shows and
/// sends orders to.
/// </summary>
public interface IRaceSession
{
    event Action<RaceSnapshot>? SnapshotPublished;
    event Action<RaceEvent>? EventRaised;
    bool IsRunning { get; }
    bool IsFinished { get; }
    bool InIntermission { get; }
    int Speed { get; }
    /// <summary>A live weekend: nobody pauses, speeds up or skips it.</summary>
    bool IsLive { get; }

    void Start();
    void Pause();
    void Resume();
    void SetSpeed(int speed);
    void Tick();
    void SimulateToEnd(int maxTicks = 200000);
    void ContinueSession();
    void PublishPreview();

    IReadOnlyList<string> Classification();
    IReadOnlyDictionary<string, double> SetupByCar();
    IReadOnlyDictionary<string, IReadOnlyList<TyreSet>>? TyreSetsByCar();
    IReadOnlyList<RaceCarState> PlayerCars();
    /// <summary>Pre-race strategy choices for one car (its engineer's tyre life, the sets it has), quickest first.</summary>
    List<StrategyOption> StrategyOptions(string carId);

    (DriverMode Mode, bool PitRequested)? PlayerOrders(string carId);
    EnergyMode? PlayerEnergy(string carId);
    IReadOnlyList<PlannedStop>? Strategy(string carId);
    IReadOnlyList<TyreSet> TyreSets(string carId);
    OutLapPrep OutLapPrep(string carId);

    void SetDriverMode(string carId, DriverMode mode);
    void RequestPit(string carId, bool request, TyreCompound? compound = null);
    void SetEnergyMode(string carId, EnergyMode mode);
    /// <summary>The fuel load (before the start) and the order to save fuel.</summary>
    bool SetFuelLoad(string carId, FuelLoad load);
    void SetFuelSave(string carId, bool save);
    /// <summary>Team orders: priority for this car over its teammate (false = no orders).</summary>
    void SetPriority(string carId, bool priority);
    /// <summary>A car under investigation gives the place back to the car it hit (the stewards then drop it).</summary>
    bool GiveBackPosition(string carId);
    void SetStrategy(string carId, IReadOnlyList<PlannedStop> stops);
    bool SetStartingTyre(string carId, TyreCompound compound);
    bool SendOut(string carId, TyreCompound compound, bool newSet = true);
    bool CallIn(string carId);
    void SetOutLapPrep(string carId, OutLapPrep prep);
    bool SetSetup(string carId, CarSetup setup);
}
