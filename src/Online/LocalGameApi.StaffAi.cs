using System;
using System.Collections.Generic;
using System.Linq;

namespace DemoRacing.Online;

/// <summary>
/// The computer-run teams in the staff market, on a par with the managers: nobody starts with staff, and the
/// AI wins its people at auction too. For every seat it lacks (two race engineers, a chief per department, a
/// pit crew) it opens an auction on the member it likes best that it can pay, answers when it is outbid (up
/// to what the member is worth to it), and on its negotiating turn it signs at his asking price. Each team
/// values a member its own way (his rating, a taste of its own), so it doesn't chase everyone. Before the
/// preseason a team still short of staff signs whoever is free and affordable, so every car races with a
/// full crew.
/// </summary>
public sealed partial class LocalGameApi
{
    /// <summary>Do the computer-run teams bid in the staff auctions? (tests of the manager rules turn it off).</summary>
    public bool AiStaffBidding { get; set; } = true;

    /// <summary>The most a computer-run team would bid for a member: a few weeks of his salary, more for the good ones.</summary>
    private long AiStaffCeiling(LeagueTeamResponse team, LeagueStaffMarketItemResponse staff)
    {
        int ovr = StaffOverall(staff.Role, staff.Stats);
        double worth = 1.0 + Math.Clamp((ovr - 60) / 22.0, 0, 2.2);
        double taste = 0.8 + Roll(team.Id + staff.StaffId + "taste") * 0.5;
        return (long)(StaffMinBid(staff) * worth * taste / 10_000) * 10_000;
    }

    /// <summary>Seats a team still has to fill for a role (signed members and auctions it is winning count).</summary>
    private int AiStaffNeed(LeagueTeamResponse team, string role, IEnumerable<(LeagueStaffMarketItemResponse Staff, ContestState State)> auctions)
    {
        int have = _s.Staff.Count(x => x.LeagueTeamId == team.Id && x.Role == role);
        int leading = auctions.Count(a => a.Staff.Role == role && a.State.Phase is ContestPhase.Bidding or ContestPhase.Turns
            && a.State.Order.FirstOrDefault()?.LeagueTeamId == team.Id);
        return Math.Max(0, MaxSlots(role) - have - leading);
    }

    /// <summary>Where a new member goes: a free driver seat, or a department without a chief (his specialty first).</summary>
    private StaffAssignment? AiSeat(LeagueTeamResponse team, LeagueStaffMarketItemResponse staff)
    {
        var mine = _s.Staff.Where(x => x.LeagueTeamId == team.Id && x.Role == staff.Role && x.Assignment != null).Select(x => x.Assignment!).ToList();
        if (staff.Role == StaffRole.DepartmentChief)
        {
            var free = Department.All.Where(d => mine.All(a => a.Department != d)).ToList();
            if (free.Count == 0) return null;
            return StaffAssignment.ForDepartment(free.FirstOrDefault(d => KnowsDepartment(staff.StaffId, d)) ?? free[0]);
        }
        if (staff.Role == StaffRole.PitCrew) return mine.Count == 0 ? StaffAssignment.ForDriver(1) : null;
        for (int slot = 1; slot <= 2; slot++)
            if (mine.All(a => a.DriverSlot != slot)) return StaffAssignment.ForDriver(slot);
        return null;
    }

    /// <summary>
    /// How much a computer-run team wants a member for its next seat: his rating, a taste of its own and, for a
    /// chief, a clear preference for one who knows a department it still has to fill.
    /// </summary>
    private double AiStaffAppeal(LeagueTeamResponse team, LeagueStaffMarketItemResponse staff, string salt)
    {
        double score = StaffOverall(staff.Role, staff.Stats) + Roll(team.Id + staff.StaffId + salt) * 12;
        if (staff.Role == StaffRole.DepartmentChief)
        {
            var taken = _s.Staff.Where(x => x.LeagueTeamId == team.Id && x.Role == StaffRole.DepartmentChief).Select(x => x.Assignment?.Department).ToHashSet();
            if (Department.All.Any(d => !taken.Contains(d) && KnowsDepartment(staff.StaffId, d))) score += 20;
        }
        return score;
    }

    /// <summary>Signs a member for a computer-run team at his asking price (paying its winning bid, if any).</summary>
    private bool AiSign(LeagueTeamResponse team, LeagueStaffMarketItemResponse staff)
    {
        if (AiSeat(team, staff) is not { } seat) return false;
        long salary = SuggestedWeeklySalary(StaffOverall(staff.Role, staff.Stats));
        if (team.Finances.StaffPayroll.Remaining < salary) return false;
        ChargeStaffBid(team, staff);
        Sign(team, staff, salary, 1 + (int)(Roll(team.Id + staff.StaffId + "seasons") * 3), seat);
        Publish(team.LeagueId, "StaffSigned", new { leagueStaffId = staff.Id, leagueTeamId = team.Id });
        return true;
    }

    /// <summary>
    /// One pass of the computer-run teams over the staff market: sign on their turn, answer when outbid, open
    /// auctions for the seats still empty. <paramref name="only"/> limits it to one member (an instant answer to
    /// a manager's bid).
    /// </summary>
    private void RunStaffAi(LeagueResponse league, LeagueStaffMarketItemResponse? only = null)
    {
        if (!AiStaffBidding || league.Status is LeagueStatus.Waiting or LeagueStatus.DriverAuction or LeagueStatus.Closed) return;
        var ai = _s.LeagueTeams.Where(t => t.LeagueId == league.Id && IsAiTeam(t)).ToList();
        if (ai.Count == 0) return;
        // The whole market is weighed even for an instant answer (it only joins him if he's among its picks).
        var free = _s.Staff.Where(x => x.LeagueId == league.Id && x.LeagueTeamId == null).ToList();
        bool Acts(LeagueStaffMarketItemResponse s) => only == null || s.Id == only.Id;
        var auctions = free.Select(s => (Staff: s, State: Contest(s))).ToList();
        bool changed = false;

        // Its turn (or nobody's left): sign.
        foreach (var (staff, state) in auctions)
        {
            if (staff.LeagueTeamId != null || !Acts(staff)) continue;
            var turn = state.Phase == ContestPhase.Turns ? ai.FirstOrDefault(t => t.Id == state.CurrentTeamId) : null;
            if (turn != null && AiSign(turn, staff)) changed = true;
        }

        foreach (var team in ai.OrderBy(t => Roll(t.Id + league.CurrentDate)))
        {
            foreach (var role in StaffRole.All)
            {
                var live = auctions.Where(a => a.Staff.LeagueTeamId == null).ToList();
                // Outbid: raise, while he is worth it.
                foreach (var (staff, state) in live.Where(a => a.Staff.Role == role && a.State.Phase == ContestPhase.Bidding && Acts(a.Staff)))
                {
                    var top = state.Order.FirstOrDefault();
                    if (top == null || top.LeagueTeamId == team.Id || state.Order.All(o => o.LeagueTeamId != team.Id)) continue;
                    if (AiStaffNeed(team, role, live) <= 0 && state.Order.All(o => o.LeagueTeamId != team.Id)) continue;
                    long bid = top.Amount + BidStep(top.Amount);
                    if (bid > AiStaffCeiling(team, staff) || bid > team.Finances.Balance) continue;
                    if (PlaceStaffBidCore(team, staff, bid) == null) changed = true;
                }
                // Seats still empty: open (or join) an auction on the one it likes best and can pay.
                int need = AiStaffNeed(team, role, auctions.Where(a => a.Staff.LeagueTeamId == null));
                if (need <= 0) continue;
                var picks = live
                    .Where(a => a.Staff.Role == role && a.State.Phase is ContestPhase.None or ContestPhase.Bidding
                        && a.State.Order.All(o => o.LeagueTeamId != team.Id))
                    .Select(a => (a.Staff, a.State, Ceiling: AiStaffCeiling(team, a.Staff),
                        Next: a.State.Order.FirstOrDefault() is { } t ? t.Amount + BidStep(t.Amount) : StaffMinBid(a.Staff)))
                    .Where(a => a.Next <= a.Ceiling && a.Next <= team.Finances.Balance
                        && SuggestedWeeklySalary(StaffOverall(role, a.Staff.Stats)) <= team.Finances.StaffPayroll.Remaining)
                    .OrderByDescending(a => AiStaffAppeal(team, a.Staff, "pick"))
                    .Take(need).ToList();
                foreach (var p in picks.Where(p => Acts(p.Staff)))
                    if (PlaceStaffBidCore(team, p.Staff, p.Next) == null) changed = true;
                if (picks.Count > 0) auctions = free.Select(s => (Staff: s, State: Contest(s))).ToList();
            }
        }
        if (changed) Commit();
    }

    /// <summary>Before the preseason: the computer-run teams win what they are leading and fill what's left.</summary>
    private void FinishAiStaff(LeagueResponse league)
    {
        if (!AiStaffBidding) return;
        var ai = _s.LeagueTeams.Where(t => t.LeagueId == league.Id && IsAiTeam(t)).ToList();
        foreach (var staff in _s.Staff.Where(x => x.LeagueId == league.Id && x.LeagueTeamId == null).ToList())
        {
            var st = Contest(staff);
            var leader = st.Phase is ContestPhase.Bidding or ContestPhase.Turns ? ai.FirstOrDefault(t => t.Id == (st.CurrentTeamId ?? st.Order.FirstOrDefault()?.LeagueTeamId)) : null;
            if (leader != null) AiSign(leader, staff);
        }
        foreach (var team in ai)
            foreach (var role in StaffRole.All)
                while (_s.Staff.Count(x => x.LeagueTeamId == team.Id && x.Role == role) < MaxSlots(role))
                {
                    var pick = _s.Staff.Where(x => x.LeagueId == league.Id && x.LeagueTeamId == null && x.Role == role && Contest(x).Phase is ContestPhase.None or ContestPhase.Open)
                        .Where(x => SuggestedWeeklySalary(StaffOverall(role, x.Stats)) <= team.Finances.StaffPayroll.Remaining)
                        .OrderByDescending(x => AiStaffAppeal(team, x, "fill")).FirstOrDefault();
                    if (pick == null || !AiSign(team, pick)) break;
                }
    }
}
