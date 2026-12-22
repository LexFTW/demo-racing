using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using DemoRacing.Domain;

namespace DemoRacing.Online;

/// <summary>
/// The fuel supplier: each team signs with one of the fuel companies (<see cref="FuelSuppliers"/>), at most
/// three teams each. Free to choose until the season's first race; after that a change pays the break fee.
/// The AI teams sign when the season starts, by their means: the front-runners want power, the rest the money or the green fuel.
/// </summary>
public sealed partial class LocalGameApi
{
    private FuelSuppliers.Supplier SupplierOf(LeagueTeamResponse team) => FuelSuppliers.Get(team.FuelSupplier);

    private int SupplierTeams(string leagueId, string supplierId) =>
        _s.LeagueTeams.Count(t => t.LeagueId == leagueId && t.FuelSupplier == supplierId);

    private bool SeasonUnderway(LeagueResponse league) =>
        league.Status == LeagueStatus.Season && RacesOf(league.Id).Any(r => r.Season == league.SeasonNumber);

    public Task<ApiResult<FuelSuppliersResponse>> GetFuelSuppliers(string leagueId, string leagueTeamId)
    {
        var t = TeamOf(leagueId, leagueTeamId);
        if (t.IsFailure) return Done(ApiResult<FuelSuppliersResponse>.Fail(t.Error!.Name, t.Error.Message, t.Error.HttpStatus));
        var (league, team) = t.Value;
        Sync(leagueId);
        RunAiFuel(league);
        return Done(ApiResult<FuelSuppliersResponse>.Ok(FuelView(league, team)));
    }

    private FuelSuppliersResponse FuelView(LeagueResponse league, LeagueTeamResponse team) => new()
    {
        Current = team.FuelSupplier ?? FuelSuppliers.Standard,
        ChangeFee = SeasonUnderway(league) ? FuelSuppliers.ChangeFee : 0,
        Suppliers = FuelSuppliers.All.Append(FuelSuppliers.StandardFuel).Select(s => new FuelSupplierResponse
        {
            Id = s.Id, Name = s.Name, Tagline = s.Tagline, Effects = FuelSuppliers.Effects(s).ToList(),
            Power = s.Power, Efficiency = s.Efficiency, Reliability = s.Reliability, PerRace = s.PerRace,
            Teams = s.Id == FuelSuppliers.Standard ? 0 : SupplierTeams(league.Id, s.Id),
            MaxTeams = s.Id == FuelSuppliers.Standard ? 0 : FuelSuppliers.MaxTeams,
            Mine = (team.FuelSupplier ?? FuelSuppliers.Standard) == s.Id,
        }).ToList(),
    };

    public Task<ApiResult<FuelSuppliersResponse>> SetFuelSupplier(string leagueId, string leagueTeamId, FuelSupplierRequest request)
    {
        var t = TeamOf(leagueId, leagueTeamId);
        if (t.IsFailure) return Done(ApiResult<FuelSuppliersResponse>.Fail(t.Error!.Name, t.Error.Message, t.Error.HttpStatus));
        var (league, team) = t.Value;
        Sync(leagueId);
        string id = request.SupplierId;
        if (id != FuelSuppliers.Standard && FuelSuppliers.All.All(s => s.Id != id)) return Done(Invalid<FuelSuppliersResponse>("Proveedor desconocido"));
        if ((team.FuelSupplier ?? FuelSuppliers.Standard) == id) return Done(ApiResult<FuelSuppliersResponse>.Ok(FuelView(league, team)));
        if (id != FuelSuppliers.Standard && SupplierTeams(league.Id, id) >= FuelSuppliers.MaxTeams)
            return Done(Conflict<FuelSuppliersResponse>($"{FuelSuppliers.Get(id).Name} ya suministra a {FuelSuppliers.MaxTeams} equipos"));
        if (SeasonUnderway(league))
        {
            if (CanSpend(team, FuelSuppliers.ChangeFee) is { } why) return Done(Conflict<FuelSuppliersResponse>(why));
            team.Finances.Balance -= FuelSuppliers.ChangeFee;
        }
        team.FuelSupplier = id;
        Commit();
        Publish(leagueId, "FuelSupplierChanged", new { leagueTeamId, supplier = id });
        return Done(ApiResult<FuelSuppliersResponse>.Ok(FuelView(league, team)));
    }

    /// <summary>
    /// The AI teams without a contract sign one when the season starts (the managers have the preseason to
    /// choose first): the best placed pick first.
    /// </summary>
    private void RunAiFuel(LeagueResponse league, bool seasonStarts = false)
    {
        if (!seasonStarts && league.Status != LeagueStatus.Season) return;
        var standing = BuildSeason(league).Teams.ToDictionary(x => x.Id, x => x.Position);
        bool changed = false;
        foreach (var team in _s.LeagueTeams.Where(x => x.LeagueId == league.Id && x.FuelSupplier == null && IsAiTeam(x))
                     .OrderBy(x => standing.GetValueOrDefault(x.TeamId, 99)).ThenBy(x => Roll(x.Id + "fuel")))
        {
            int place = standing.GetValueOrDefault(team.TeamId, 6);
            // Front-runners: power; the midfield: balance or reliability; the back: the money.
            var wishes = place <= 3 ? new[] { "VORTEX", "HELION", "DURATEC", "VERDA" }
                : place <= 7 ? new[] { "HELION", "DURATEC", "VERDA", "VORTEX" }
                : new[] { "VERDA", "DURATEC", "HELION", "VORTEX" };
            team.FuelSupplier = wishes.FirstOrDefault(w => SupplierTeams(league.Id, w) < FuelSuppliers.MaxTeams) ?? FuelSuppliers.Standard;
            changed = true;
        }
        if (changed) Commit();
    }
}
