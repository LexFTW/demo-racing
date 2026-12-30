using System;
using System.Collections.Generic;
using System.Linq;
using DemoRacing.Domain;

namespace DemoRacing.Simulation;

public enum RadioSpeaker { Driver, Engineer }

/// <summary>What answering a radio message does on the pit wall.</summary>
public enum RadioAction { None, BoxThisLap, StayOut, Push, Normal, Conserve, Harvest, GiveBack, BoxForInters, BoxForDry, SaveFuel, StopSavingFuel }

public sealed record RadioReply(string Label, RadioAction Action);

/// <param name="CarId">The player's car the message is about (the driver who talks or is talked to).</param>
/// <param name="Topic">Short tag of what it is about ("tyres", "rain"...), for the HUD and the tests.</param>
public sealed record RadioMessage(string CarId, RadioSpeaker Speaker, string Topic, string Text, IReadOnlyList<RadioReply> Replies)
{
    public static readonly IReadOnlyList<RadioReply> NoReplies = Array.Empty<RadioReply>();
}

/// <summary>
/// Team radio for the player's two cars, F1 Manager style: the drivers report how the car and the tyres
/// feel, the weather, the fights around them and their mistakes; the race engineer calls the safety car,
/// blue flags, the last lap and the result. Some messages ask for a decision (box now or stay out, attack
/// or be patient, look after the tyres) and carry the replies the pit wall can give.
/// Only watches the simulation (it changes nothing); a car never gets more than one message every
/// <see cref="MinGapSeconds"/> unless something urgent happens.
/// </summary>
public sealed class TeamRadio
{
    /// <summary>Simulated seconds between two messages of the same car (urgent ones skip it).</summary>
    public const double MinGapSeconds = 22;
    /// <summary>Simulated seconds between two messages of the team (both cars).</summary>
    public const double TeamGapSeconds = 7;

    private sealed class CarRadio
    {
        public double LastAt = double.NegativeInfinity;
        public int StartPosition;
        public int LastLapSeen;
        public int WearLevel;          // 0 none, 1 dropping, 2 gone (reset on a new set)
        public double LastWear;
        public double HotSeconds;
        public bool HotSaid;
        public double CloseAheadSeconds, CloseBehindSeconds;
        public int AttackSaidLap = -100, DefendSaidLap = -100;
        public int Mistakes;
        public bool DamageSaid;
        public bool BatterySaid;
        public bool FuelShortSaid, FuelOkSaid;
        public string? BlueFor;
        public string? YieldFor;
        public bool LastLapSaid, FinishSaid, RetiredSaid, FirstLapSaid;
        public bool RainSaid, WetCallSaid, DryCallSaid;
        public int PitStops;
        public int OvertakeSaidLap = -100, OvertakenSaidLap = -100;
        public bool EliminatedSaid;
        public double ColdSeconds;
        public bool ColdSaid;
        public bool WasInvestigated;
        public string? HitBy;
        public double PenaltySeen;
        public int WarningsSeen;
        public string? UndercutKey;
        public bool BehindWasInPits;
        public string? BehindId;
    }

    /// <summary>What the regulation allows (what there is to talk about).</summary>
    public RaceRules Rules { get; init; } = RaceRules.Default;

    private readonly string _teamId;
    private readonly uint _seed;
    private readonly int _totalLaps;
    private readonly Dictionary<string, CarRadio> _state = new();
    private readonly List<RadioMessage> _pending = new();
    private double _teamLastAt = double.NegativeInfinity;
    private RaceStatus _lastStatus = RaceStatus.Formation;
    /// <summary>Wettest the track has been this session (the dry-line call only makes sense after real rain).</summary>
    private double _peakWet;

    public TeamRadio(string playerTeamId, uint seed, int totalLaps)
    {
        _teamId = playerTeamId;
        _seed = seed;
        _totalLaps = totalLaps;
    }

    private bool Mine(RaceCarState c) => c.TeamId == _teamId;

    private CarRadio State(RaceCarState c)
    {
        if (!_state.TryGetValue(c.CarId, out var s))
            _state[c.CarId] = s = new CarRadio { StartPosition = c.Position, LastLapSeen = c.Lap, Mistakes = c.Mistakes, PitStops = c.PitStopCount, LastWear = c.TyreWear };
        return s;
    }

    private static string Surname(RaceCarState c) => Drivers.Get(c.DriverId).Name.Split(' ')[^1];

    /// <summary>One of the phrasings, the same one every time for the same car, topic and lap.</summary>
    private string Pick(RaceCarState car, string topic, params string[] options)
    {
        uint h = _seed ^ 0x9e3779b9u;
        foreach (char ch in car.CarId + topic + car.Lap) h = (h ^ ch) * 16777619u;
        return options[(int)(h % (uint)options.Length)];
    }

    private static RadioReply R(string label, RadioAction action) => new(label, action);

    /// <summary>Queues a message if the car (and the team) have been quiet long enough, or if it's urgent.</summary>
    private bool Say(RaceCarState car, double now, RadioSpeaker who, string topic, string text, bool urgent = false, params RadioReply[] replies)
    {
        var s = State(car);
        if (!urgent && (now - s.LastAt < MinGapSeconds || now - _teamLastAt < TeamGapSeconds)) return false;
        s.LastAt = now;
        _teamLastAt = now;
        _pending.Add(new RadioMessage(car.CarId, who, topic, text, replies.Length > 0 ? replies : RadioMessage.NoReplies));
        return true;
    }

    /// <summary>The messages queued since the last call.</summary>
    public List<RadioMessage> Drain()
    {
        var list = new List<RadioMessage>(_pending);
        _pending.Clear();
        return list;
    }

    // ---------- Race ----------

    /// <summary>Watches the player's cars after a race tick.</summary>
    public void Race(IReadOnlyList<RaceCarState> cars, RaceStatus status, double wetness, double now, double dt)
    {
        var byPosition = cars.OrderBy(c => c.Position).ToList();
        bool scStarted = status == RaceStatus.SafetyCar && _lastStatus != RaceStatus.SafetyCar;
        bool vscStarted = status == RaceStatus.Vsc && _lastStatus != RaceStatus.Vsc;
        _lastStatus = status;
        _peakWet = Math.Max(_peakWet, wetness);
        int leaderLap = cars.Where(c => !c.Retired).Select(c => c.Lap).DefaultIfEmpty(1).Max();

        foreach (var car in cars)
        {
            if (!Mine(car)) continue;
            var s = State(car);

            if (car.Retired)
            {
                if (!s.RetiredSaid)
                {
                    s.RetiredSaid = true;
                    Say(car, now, RadioSpeaker.Driver, "retired", Pick(car, "ret", "Lo siento, chicos. Se acabó.", "No puedo seguir, el coche está muerto.", "Fin de la carrera para nosotros. Lo siento."), urgent: true);
                }
                continue;
            }
            if (car.Status == CarStatus.Finished)
            {
                if (!s.FinishSaid)
                {
                    s.FinishSaid = true;
                    int p = car.Position;
                    string text = p == 1 ? "¡VICTORIA! ¡Increíble, increíble trabajo! ¡Ganamos!"
                        : p <= 3 ? $"¡Podio! P{p}. Fantástica carrera, gracias a todos."
                        : p <= 10 ? $"Bandera a cuadros, P{p}. Buen resultado hoy."
                        : $"Bandera a cuadros, P{p}. Analizaremos los datos para la próxima.";
                    Say(car, now, RadioSpeaker.Engineer, "finish", text, urgent: true);
                }
                continue;
            }

            // Safety car / VSC: the engineer calls it (and offers the cheap stop).
            if (scStarted && !car.PitLane)
                Say(car, now, RadioSpeaker.Engineer, "safetycar", Pick(car, "sc", $"{Surname(car)}, safety car, safety car. Box abierto, ¿paramos?", $"Safety car desplegado, {Surname(car)}. Es buen momento para parar, ¿entramos?"),
                    urgent: true, R("BOX ESTA VUELTA", RadioAction.BoxThisLap), R("NOS QUEDAMOS FUERA", RadioAction.StayOut));
            else if (vscStarted)
                Say(car, now, RadioSpeaker.Engineer, "vsc", "Virtual safety car. Respeta el delta, sin adelantar.", urgent: true);

            // Lap completed.
            if (car.Lap != s.LastLapSeen)
            {
                s.LastLapSeen = car.Lap;
                if (car.Lap == 2 && !s.FirstLapSaid)
                {
                    s.FirstLapSaid = true;
                    int gained = s.StartPosition - car.Position;
                    string text = gained >= 2 ? Pick(car, "start", $"¡Buena salida! Hemos ganado {gained} puestos.", $"¡Qué arranque! {gained} posiciones en la primera vuelta.")
                        : gained <= -2 ? Pick(car, "start", $"Mala salida, he perdido {-gained} posiciones.", $"Me han cerrado en la primera curva, {-gained} puestos perdidos.")
                        : Pick(car, "start", $"Salida limpia, rodamos P{car.Position}.", $"Primera vuelta sin problemas, P{car.Position}.");
                    Say(car, now, RadioSpeaker.Driver, "start", text, urgent: true);
                }
                if (car.Lap == _totalLaps && leaderLap == _totalLaps && !s.LastLapSaid)
                {
                    s.LastLapSaid = true;
                    Say(car, now, RadioSpeaker.Engineer, "lastlap", Pick(car, "last", $"Última vuelta, {Surname(car)}. P{car.Position}, ¡tráelo a casa!", $"Última vuelta, P{car.Position}. ¡A por todas, {Surname(car)}!"), urgent: true);
                }
            }

            // Pit stop done: the engineer confirms the new tyres.
            if (car.PitStopCount != s.PitStops)
            {
                s.PitStops = car.PitStopCount;
                s.WearLevel = 0;
                s.HotSaid = false;
                s.DryCallSaid = s.WetCallSaid = false;
                Say(car, now, RadioSpeaker.Engineer, "pitstop", Pick(car, "pit", $"Buena parada. Neumático {CompoundName(car.TyreCompound)}, sales P{car.Position}.", $"Gomas {CompoundPlural(car.TyreCompound)} puestas. Sales P{car.Position}, a apretar."), urgent: true);
            }
            if (car.TyreWear < s.LastWear - 0.2) s.WearLevel = 0; // a fresh set without a counted stop
            s.LastWear = car.TyreWear;
            if (car.PitLane) continue;

            // Mistakes.
            if (car.Mistakes != s.Mistakes)
            {
                s.Mistakes = car.Mistakes;
                string text = car.Mistake == MistakeKind.Spin
                    ? Pick(car, "spin", "¡Me han tocado! He trompeado, sigo.", "¡Contacto! Me ha dado la vuelta el coche.")
                    : car.Mistake == MistakeKind.OffTrack
                    ? Pick(car, "off", "¡Me he salido! Vuelvo a pista.", "¡Fuera! Perdón, perdón.")
                    : Pick(car, "wide", "Me he ido largo, perdón.", "Bloqueo en la frenada, he perdido tiempo.", "Error mío, me he pasado de frenada.");
                Say(car, now, RadioSpeaker.Driver, "mistake", text, urgent: car.Mistake is MistakeKind.OffTrack or MistakeKind.Spin);
            }

            // Damage.
            if (!s.DamageSaid && car.Damage > 0.12)
            {
                s.DamageSaid = true;
                Say(car, now, RadioSpeaker.Driver, "damage", Pick(car, "dmg", "He tocado algo, el coche no gira igual.", "Tengo daños en el alerón, he perdido carga."),
                    urgent: true, R("BOX ESTA VUELTA", RadioAction.BoxThisLap), R("SIGUE FUERA", RadioAction.StayOut));
            }

            if (car.Damage <= 0) s.DamageSaid = false;

            // Race direction: an investigation into a contact we caused, and the verdict.
            if (car.UnderInvestigation && !s.WasInvestigated && cars.FirstOrDefault(c => c.CarId == car.InvestigationWith) is { } other)
            {
                s.WasInvestigated = true;
                bool canGive = !other.Retired && other.Position > car.Position && other.Position - car.Position <= 2;
                if (canGive)
                    Say(car, now, RadioSpeaker.Engineer, "investigation", $"Dirección de carrera investiga el toque con {Surname(other)}. Si le devolvemos la posición, lo dejan estar.",
                        true, R("DEVOLVER POSICIÓN", RadioAction.GiveBack), R("NO, SEGUIMOS", RadioAction.None));
                else
                    Say(car, now, RadioSpeaker.Engineer, "investigation", $"Dirección de carrera investiga el incidente con {Surname(other)}. Esperamos la decisión.", true);
            }
            if (!car.UnderInvestigation && s.WasInvestigated)
            {
                s.WasInvestigated = false;
                if (car.PenaltySeconds <= s.PenaltySeen && car.Warnings <= s.WarningsSeen)
                    Say(car, now, RadioSpeaker.Engineer, "verdict", Pick(car, "nfa", "Sin sanción, seguimos.", "Dirección de carrera lo deja estar. Seguimos."), true);
            }
            if (car.PenaltySeconds > s.PenaltySeen)
            {
                Say(car, now, RadioSpeaker.Engineer, "penalty", $"Nos han puesto {car.PenaltySeconds - s.PenaltySeen:0} segundos de penalización. Hay que abrir hueco con el de detrás.", true);
                s.PenaltySeen = car.PenaltySeconds;
            }
            if (car.Warnings > s.WarningsSeen)
            {
                Say(car, now, RadioSpeaker.Engineer, "warning", "Advertencia de dirección de carrera. Una más y será penalización.", true);
                s.WarningsSeen = car.Warnings;
            }
            // Hit by another car.
            foreach (var hitter in cars.Where(c => c.UnderInvestigation && c.InvestigationWith == car.CarId && c.TeamId != car.TeamId))
                if (s.HitBy != hitter.CarId)
                {
                    s.HitBy = hitter.CarId;
                    Say(car, now, RadioSpeaker.Driver, "hit", Pick(car, "hit", $"¡{Surname(hitter)} me ha dado! Que lo miren.", $"¿Has visto eso? {Surname(hitter)} me ha echado."), true);
                }

            // Weather.
            bool slicks = !WeatherModel.IsWetTyre(car.TyreCompound);
            if (!s.RainSaid && wetness > WeatherModel.InterLimit * 0.55)
            {
                s.RainSaid = true;
                Say(car, now, RadioSpeaker.Driver, "rain", Pick(car, "rain", slicks ? "Empieza a llover, la pista está resbaladiza." : "Llueve más fuerte, menos mal que llevamos gomas de agua.", slicks ? "Gotas en la visera. Esto se pone complicado." : "Ya está lloviendo de verdad. Buena llamada con las gomas."), urgent: true);
            }
            if (slicks && !s.WetCallSaid && wetness >= WeatherModel.InterLimit)
            {
                s.WetCallSaid = true;
                Say(car, now, RadioSpeaker.Engineer, "wetcall", "La pista ya está mojada. ¿Entramos a por intermedios?",
                    urgent: true, R("BOX PARA INTERMEDIOS", RadioAction.BoxForInters), R("SEGUIMOS FUERA", RadioAction.StayOut));
            }
            if (!slicks && !s.DryCallSaid && _peakWet >= WeatherModel.InterLimit && wetness < WeatherModel.InterLimit * 0.8)
            {
                s.DryCallSaid = true;
                Say(car, now, RadioSpeaker.Driver, "drycall", "Se está formando línea seca, estas gomas se destruyen. ¿Secos?",
                    urgent: true, R("BOX PARA SECOS", RadioAction.BoxForDry), R("UNA VUELTA MÁS", RadioAction.StayOut));
            }
            if (wetness < WeatherModel.InterLimit * 0.3) s.RainSaid = false;

            // Tyre wear.
            if (s.WearLevel < 1 && car.TyreWear > (car.TyreCompound == TyreCompound.Hard ? 0.66 : 0.55))
            {
                if (Say(car, now, RadioSpeaker.Driver, "tyres", Pick(car, "wear1", "Los neumáticos empiezan a caer.", "Estoy perdiendo agarre atrás, las gomas bajan.", "Las delanteras empiezan a granular."),
                        false, R("CUIDA LAS GOMAS", RadioAction.Conserve), R("SIGUE ASÍ", RadioAction.None)))
                    s.WearLevel = 1;
            }
            else if (s.WearLevel < 2 && car.TyreWear > 0.75)
            {
                if (Say(car, now, RadioSpeaker.Driver, "tyres", Pick(car, "wear2", "¡No me quedan neumáticos! ¿Paramos?", "Estas gomas están muertas, necesito parar."),
                        true, R("BOX ESTA VUELTA", RadioAction.BoxThisLap), R("AGUANTA", RadioAction.StayOut)))
                    s.WearLevel = 2;
            }

            // Overheating.
            var spec = TyreModel.Spec(car.TyreCompound);
            s.HotSeconds = car.TyreTemp > spec.WindowHigh + 4 ? s.HotSeconds + dt : Math.Max(0, s.HotSeconds - dt);
            if (!s.HotSaid && s.HotSeconds > 8)
            {
                if (Say(car, now, RadioSpeaker.Driver, "overheat", Pick(car, "hot", "Las traseras se están calentando demasiado.", "Temperatura de gomas muy alta, deslizo en cada curva."),
                        false, R("BAJA EL RITMO", RadioAction.Conserve), R("IGNORAR", RadioAction.None)))
                    s.HotSaid = true;
            }

            // Pushing on cold tyres: graining.
            s.ColdSeconds = car.Mode == DriverMode.Push && car.TyreTemp < spec.WindowLow - 6 && car.Status == CarStatus.Racing ? s.ColdSeconds + dt : Math.Max(0, s.ColdSeconds - dt);
            if (!s.ColdSaid && s.ColdSeconds > 6 && !WeatherModel.IsWetTyre(car.TyreCompound))
            {
                if (Say(car, now, RadioSpeaker.Driver, "graining", Pick(car, "cold", "Las gomas están frías y empiezan a granular.", "No consigo temperatura, las delanteras granulan."),
                        false, R("RITMO NORMAL", RadioAction.Normal), R("SIGUE APRETANDO", RadioAction.None)))
                    s.ColdSaid = true;
            }
            if (car.TyreAge < 1) s.ColdSaid = false;

            // Strategy calls: the undercut on the car rivalAhead, and the car rivalBehind trying it on us.
            int lapsLeft = _totalLaps - car.Lap;
            if (status == RaceStatus.Racing && car.Lap > 3 && lapsLeft > StrategyPlanner.MinStint && !car.PitLane && wetness < 0.15)
            {
                var rivalAhead = cars.FirstOrDefault(c => c.Position == car.Position - 1 && !c.Retired);
                if (rivalAhead != null && rivalAhead.TeamId != car.TeamId && !rivalAhead.PitLane && car.TyreWear > 0.3
                    && rivalAhead.TyreWear >= car.TyreWear - 0.05 && car.GapToCarAhead < StrategyPlanner.UndercutGain(rivalAhead.TyreWear, rivalAhead.TyreCompound))
                {
                    string key = $"{rivalAhead.CarId}:{car.PitStopCount}";
                    if (s.UndercutKey != key && Say(car, now, RadioSpeaker.Engineer, "undercut",
                            $"Ventana de undercut sobre {Surname(rivalAhead)}: está a {car.GapToCarAhead:0.0} s con gomas de {rivalAhead.TyreAge:0} vueltas. ¿Paramos?",
                            false, R("BOX ESTA VUELTA", RadioAction.BoxThisLap), R("SEGUIMOS", RadioAction.StayOut)))
                        s.UndercutKey = key;
                }
                var rivalBehind = cars.FirstOrDefault(c => c.Position == car.Position + 1 && !c.Retired);
                bool rivalPits = rivalBehind != null && rivalBehind.TeamId != car.TeamId && rivalBehind.PitLane;
                if (rivalPits && rivalBehind!.CarId == s.BehindId && !s.BehindWasInPits && rivalBehind.GapToCarAhead < 4 && car.TyreWear > 0.3)
                    Say(car, now, RadioSpeaker.Engineer, "overcut",
                        $"{Surname(rivalBehind)} ha entrado en boxes: busca el undercut. ¿Respondemos?",
                        true, R("BOX ESTA VUELTA", RadioAction.BoxThisLap), R("AGUANTA FUERA", RadioAction.StayOut));
                s.BehindWasInPits = rivalPits;
                s.BehindId = rivalBehind?.CarId;
            }

            // Battery.
            if (Rules.Hybrid == HybridKind.Battery && !s.BatterySaid && car.Battery < 0.12 && car.Energy != EnergyMode.Harvest)
            {
                if (Say(car, now, RadioSpeaker.Driver, "battery", "Me quedo sin batería en las rectas.", false, R("MODO RECARGA", RadioAction.Harvest), R("IGNORAR", RadioAction.None)))
                    s.BatterySaid = true;
            }
            if (car.Battery > 0.4) s.BatterySaid = false;

            // Fuel: the engineer does the sums (the order is the player's; nobody saves for him).
            if (car.FuelPerLap > 0 && car.Lap >= 2)
            {
                int left = Math.Max(0, _totalLaps - car.Lap + 1);
                double margin = FuelModel.MarginLaps(car, left);
                if (!s.FuelShortSaid && !car.FuelSave && margin < 0.1 && left > 1)
                {
                    if (Say(car, now, RadioSpeaker.Engineer, "fuel",
                        margin < -0.5 ? car.FuelToLap > 0 ? $"Vamos cortos de gasolina: no llegamos a la parada de la vuelta {car.FuelToLap}. Ahorra o para antes." : "Vamos cortos de gasolina: no llegamos a meta al ritmo de ahora. Hay que ahorrar ya." : "Vamos justos de gasolina. Empieza a levantar antes de frenar.",
                        true, R("AHORRA GASOLINA", RadioAction.SaveFuel), R("SEGUIMOS", RadioAction.None)))
                    { s.FuelShortSaid = true; s.FuelOkSaid = false; }
                }
                else if (car.FuelSave && !s.FuelOkSaid && margin > 0.8)
                {
                    if (Say(car, now, RadioSpeaker.Engineer, "fuel", "Ya tenemos margen de gasolina: puedes dejar de ahorrar.", true,
                        R("A FONDO", RadioAction.StopSavingFuel), R("SIGUE AHORRANDO", RadioAction.None)))
                    { s.FuelOkSaid = true; s.FuelShortSaid = false; }
                }
                if (margin > 0.6 && !car.FuelSave) s.FuelShortSaid = false;
            }

            // Blue flags.
            if (car.BlueFlag && car.BlueFlagFor != null && car.BlueFlagFor != s.BlueFor && cars.FirstOrDefault(c => c.CarId == car.BlueFlagFor) is { } lapper)
            {
                s.BlueFor = car.BlueFlagFor;
                Say(car, now, RadioSpeaker.Engineer, "blueflag", $"Banderas azules, {Surname(car)}. Deja pasar a {Surname(lapper)}.");
            }
            // Team orders.
            if (car.YieldTo != null && car.GiveBackTo == null && car.YieldTo != s.YieldFor && cars.FirstOrDefault(c => c.CarId == car.YieldTo) is { } mate)
            {
                s.YieldFor = car.YieldTo;
                Say(car, now, RadioSpeaker.Engineer, "teamorder", $"{Surname(car)}, orden de equipo: deja pasar a {Surname(mate)}.");
            }
            if (car.YieldTo == null) s.YieldFor = null;

            // Fights: in the slipstream of the car ahead, or under pressure from the one behind.
            if (status != RaceStatus.Racing || car.Lap < 3) { s.CloseAheadSeconds = s.CloseBehindSeconds = 0; continue; }
            int idx = byPosition.IndexOf(car);
            var ahead = idx > 0 ? byPosition[idx - 1] : null;
            var behind = idx + 1 < byPosition.Count ? byPosition[idx + 1] : null;
            s.CloseAheadSeconds = ahead != null && !ahead.Retired && car.GapToCarAhead < 1.0 ? s.CloseAheadSeconds + dt : 0;
            s.CloseBehindSeconds = behind != null && !behind.Retired && !behind.PitLane && behind.GapToCarAhead < 0.8 ? s.CloseBehindSeconds + dt : 0;
            if (ahead != null && s.CloseAheadSeconds > 12 && car.Lap - s.AttackSaidLap >= 5 && !Mine(ahead))
            {
                if (Say(car, now, RadioSpeaker.Driver, "attack", Pick(car, "atk", Rules.Overtake == OvertakeAid.Drs ? $"Estoy en el DRS de {Surname(ahead)}, tengo ritmo para pasarle." : $"Estoy pegado a {Surname(ahead)}, tengo ritmo para pasarle.", $"{Surname(ahead)} va más lento, déjame atacar."),
                        false, R("¡ATACA!", RadioAction.Push), R("PACIENCIA", RadioAction.Normal)))
                    s.AttackSaidLap = car.Lap;
            }
            else if (behind != null && s.CloseBehindSeconds > 12 && car.Lap - s.DefendSaidLap >= 5 && !Mine(behind))
            {
                if (Say(car, now, RadioSpeaker.Engineer, "defend", $"{Surname(behind)} está a {Math.Max(0.1, behind.GapToCarAhead):0.0} s detrás. Defiende la posición.".Replace(',', '.'),
                        false, R("DEFIENDE", RadioAction.Push), R("CUIDA GOMAS", RadioAction.Conserve)))
                    s.DefendSaidLap = car.Lap;
            }
        }
    }

    /// <summary>An overtake confirmed by the engine (winner passed loser). The opening lap is left to the start report.</summary>
    public void Overtake(RaceCarState winner, RaceCarState loser, double now)
    {
        if (winner.Lap < 2) return;
        if (Mine(winner) && !Mine(loser))
        {
            var s = State(winner);
            if (winner.Lap - s.OvertakeSaidLap < 2) return;
            if (Say(winner, now, RadioSpeaker.Driver, "overtake", Pick(winner, "ovt", $"¡Sí! ¡Pasado {Surname(loser)}!", $"¡Toma! Adiós, {Surname(loser)}.", $"Adelantamiento hecho, P{winner.Position}.")))
                s.OvertakeSaidLap = winner.Lap;
        }
        else if (Mine(loser) && !Mine(winner))
        {
            var s = State(loser);
            if (loser.Lap - s.OvertakenSaidLap < 3) return;
            if (Say(loser, now, RadioSpeaker.Driver, "overtaken", Pick(loser, "ovtd", $"{Surname(winner)} me ha pasado, no tenía tracción.", $"No he podido defenderme de {Surname(winner)}.", $"{Surname(winner)} tenía mucha más velocidad en recta.")))
                s.OvertakenSaidLap = loser.Lap;
        }
    }

    // ---------- Practice / qualifying ----------

    /// <summary>A driver's comment from the session (tyres after a qualifying lap, set-up after a run).</summary>
    public void Comment(RaceCarState car, string topic, string text, double now)
    {
        if (Mine(car)) Say(car, now, RadioSpeaker.Driver, topic, text, urgent: true);
    }

    /// <summary>Watches the player's cars in practice and qualifying.</summary>
    public void Timed(IReadOnlyList<RaceCarState> cars, SessionType type, double now)
    {
        foreach (var car in cars)
        {
            if (!Mine(car)) continue;
            var s = State(car);
            if (type == SessionType.Qualifying && car.Eliminated && !s.EliminatedSaid)
            {
                s.EliminatedSaid = true;
                Say(car, now, RadioSpeaker.Engineer, "eliminated", $"Lo siento, nos quedamos fuera. P{car.Position} en la clasificación.", urgent: true);
            }
        }
    }

    private static string CompoundPlural(TyreCompound c) => c switch
    {
        TyreCompound.Soft => "blandas", TyreCompound.Hard => "duras", TyreCompound.Intermediate => "intermedias", TyreCompound.Wet => "de lluvia", _ => "medias",
    };

    private static string CompoundName(TyreCompound c) => c switch
    {
        TyreCompound.Soft => "blando", TyreCompound.Hard => "duro", TyreCompound.Intermediate => "intermedio", TyreCompound.Wet => "de lluvia", _ => "medio",
    };
}
