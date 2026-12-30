using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace DemoRacing.Online;

/// <summary>
/// The game server, as the screens see it. One method per endpoint of the web client
/// (<c>src/shared/api</c>), with the same routes in <see cref="HttpGameApi"/>. Today the game runs on
/// <see cref="LocalGameApi"/> (the same rules, on the phone); when the API is back online the screens
/// switch to <see cref="HttpGameApi"/> without changes.
/// </summary>
public interface IGameApi
{
    /// <summary>True when the server lives on this device (no other managers can join).</summary>
    bool IsLocal { get; }

    // Leagues
    Task<ApiResult<LeagueResponse>> CreateLeague(CreateLeagueRequest request);                    // POST /leagues
    Task<ApiResult<List<LeagueResponse>>> GetLeagues(string? playerId);                          // GET  /leagues?playerId=
    Task<ApiResult<List<LeagueCardResponse>>> GetLeagueCards(string playerId);                   // GET  /leagues/cards?playerId=
    Task<ApiResult<VersionResponse>> GetVersion();                                               // GET  /version
    Task<ApiResult<LiveFrame>> GetLive(string leagueId);                                         // GET  /leagues/{id}/live
    Task<ApiResult<bool>> SendLiveCommand(string leagueId, LiveCommand cmd);                     // POST /league-teams/{id}/{teamId}/live
    Task<ApiResult<RaceLobbyResponse>> GetRaceLobby(string leagueId);                            // GET  /leagues/{id}/race-lobby
    Task<ApiResult<RaceLobbyResponse>> EnterRaceLobby(string leagueId, RaceLobbyRequest req);    // POST /league-teams/{id}/{teamId}/race-lobby
    Task<ApiResult<List<DriverAuctionResponse>>> CloseAuctionRound(string leagueId);             // POST /leagues/{id}/test/auction-round (local and test leagues)
    Task<ApiResult<List<StaffAuctionResponse>>> CloseStaffAuctions(string leagueId, string? leagueTeamId, string? leagueStaffId); // POST /leagues/{id}/test/staff-auctions (local and test leagues)
    Task<ApiResult<TimelineResponse>> BringRaceForward(string leagueId, string? leagueTeamId, int minutes); // POST /leagues/{id}/test/race-soon (test leagues)
    Task<ApiResult<LeagueResponse>> GetLeague(string leagueId);                                  // GET  /leagues/{id}
    Task<ApiResult<List<ParticipantResponse>>> GetParticipants(string leagueId);                 // GET  /leagues/{id}/participants
    Task<ApiResult<LeagueResponse>> AddParticipant(string leagueId, AddParticipantRequest req);  // POST /leagues/{id}/participants
    Task<ApiResult<LeagueResponse>> JoinByCode(AddParticipantRequest req);                       // POST /leagues/join (the code finds the league)
    Task<ApiResult<LeagueResponse>> StartLeague(string leagueId);
    /// <summary>Deletes a league and everything in it. Only on the device (offline leagues); online it is refused.</summary>
    Task<ApiResult<bool>> DeleteLeague(string leagueId);                                // POST /leagues/{id}/start
    Task<ApiResult<List<LeagueDriverResponse>>> GetLeagueDrivers(string leagueId);               // GET  /leagues/{id}/drivers
    Task<ApiResult<LeagueDriverResponse>> TrainDriver(string leagueId, string driverId, TrainDriverRequest req); // POST /leagues/{id}/drivers/{driverId}/train

    // Teams
    Task<ApiResult<List<TeamResponse>>> GetTeams();                                              // GET  /teams
    Task<ApiResult<List<LeagueTeamResponse>>> GetLeagueTeams(string leagueId);                   // GET  /league-teams/{leagueId}
    Task<ApiResult<LeagueTeamResponse>> AssignPlayer(string leagueId, string leagueTeamId, string playerId); // POST .../assign-player

    // Staff
    Task<ApiResult<List<LeagueStaffMarketItemResponse>>> GetStaffMarket(string leagueId);        // GET  /leagues/{id}/staff
    Task<ApiResult<List<LeagueStaffMarketItemResponse>>> GenerateStaff(string leagueId);         // POST /leagues/{id}/staff/generate
    Task<ApiResult<List<StaffMemberResponse>>> GetStaffCatalog();                                // GET  /staff
    Task<ApiResult<StaffChangeResponse>> FireStaff(string leagueId, string leagueTeamId, string leagueStaffId); // DELETE .../staff/{id}
    Task<ApiResult<StaffNegotiationResponse>> OpenNegotiation(string leagueId, string leagueTeamId, string leagueStaffId); // POST .../negotiations
    Task<ApiResult<ProposalResponse>> Propose(string leagueId, string leagueTeamId, string negotiationId, ProposalRequest request); // POST .../proposals

    // Driver auctions
    Task<ApiResult<List<DriverAuctionResponse>>> GetDriverAuctions(string leagueId, string? leagueTeamId); // GET  /leagues/{id}/driver-auctions
    Task<ApiResult<List<DriverAuctionResponse>>> GenerateDriverAuctions(string leagueId);        // POST /leagues/{id}/driver-auctions/generate
    Task<ApiResult<DriverAuctionResponse>> PlaceBid(string leagueId, string leagueTeamId, string auctionId, long amount); // POST .../bids

    // Season
    Task<ApiResult<SeasonResponse>> GetSeason(string leagueId);                                  // GET  /leagues/{id}/season
    Task<ApiResult<RaceReportResponse>> SubmitRaceResult(string leagueId, RaceResultRequest req); // POST /leagues/{id}/races

    // Car development
    Task<ApiResult<List<LeagueCarResponse>>> GetLeagueCars(string leagueId);                    // GET  /leagues/{id}/cars
    Task<ApiResult<SponsorsResponse>> GetSponsors(string leagueId, string leagueTeamId);        // GET  /leagues/{id}/teams/{teamId}/sponsors
    Task<ApiResult<SponsorsResponse>> SetSponsorTarget(string leagueId, string leagueTeamId, SponsorTargetRequest req); // PUT /leagues/{id}/teams/{teamId}/sponsor-target
    Task<ApiResult<LeagueTeamResponse>> SetLivery(string leagueId, string leagueTeamId, SetLiveryRequest req); // PUT /leagues/{id}/teams/{teamId}/livery
    Task<ApiResult<LeagueTeamResponse>> SetWeekendPlan(string leagueId, string leagueTeamId, WeekendPlanRequest req); // PUT /leagues/{id}/teams/{teamId}/weekend-plan
    Task<ApiResult<LeagueTeamResponse>> SetTyreAllocation(string leagueId, string leagueTeamId, TyreAllocationRequest req); // PUT /leagues/{id}/teams/{teamId}/tyres

    // «Cronómetro a ciegas»: who negotiates first (see LocalGameApi.BlindTimer).
    Task<ApiResult<BlindTimerChallengeResponse>> GetBlindTimer(string leagueId, string negotiationId, string? leagueTeamId); // GET /leagues/{id}/blind-timer/{negotiationId}?leagueTeamId=
    Task<ApiResult<BlindTimerChallengeResponse>> SetBlindTimerTarget(string leagueId, string negotiationId, int targetMs); // PUT /leagues/{id}/blind-timer/{negotiationId} (creator)
    Task<ApiResult<BlindTimerAttemptResponse>> SubmitBlindTimer(string leagueId, string leagueTeamId, string negotiationId, BlindTimerAttemptRequest request); // POST /league-teams/{id}/{teamId}/blind-timer/{negotiationId}
    Task<ApiResult<List<BlindTimerAttemptResponse>>> GetNegotiationPriority(string leagueId, string negotiationId); // GET /leagues/{id}/blind-timer/{negotiationId}/priority

    // Staff auctions (see LocalGameApi.StaffAuctions).
    Task<ApiResult<List<StaffAuctionResponse>>> GetStaffAuctions(string leagueId, string? leagueTeamId); // GET /leagues/{id}/staff-auctions?leagueTeamId=
    Task<ApiResult<PreseasonResponse>> GetPreseason(string leagueId, string leagueTeamId);                          // GET /league-teams/{id}/{teamId}/preseason
    Task<ApiResult<PreseasonResponse>> SetPreseason(string leagueId, string leagueTeamId, PreseasonRequest request); // PUT /league-teams/{id}/{teamId}/preseason
    Task<ApiResult<RaceReportViewResponse>> GetRaceReport(string leagueId, string leagueTeamId, int? round = null);   // GET /league-teams/{id}/{teamId}/race-report?round=
    Task<ApiResult<FuelSuppliersResponse>> GetFuelSuppliers(string leagueId, string leagueTeamId);                    // GET /league-teams/{id}/{teamId}/fuel-supplier
    Task<ApiResult<FuelSuppliersResponse>> SetFuelSupplier(string leagueId, string leagueTeamId, FuelSupplierRequest request); // PUT /league-teams/{id}/{teamId}/fuel-supplier
    Task<ApiResult<StaffAuctionResponse>> PlaceStaffBid(string leagueId, string leagueTeamId, string leagueStaffId, StaffBidRequest request); // POST /league-teams/{id}/{teamId}/staff/{staffId}/bid
    Task<ApiResult<DriverMarketResponse>> GetDriverMarket(string leagueId, string leagueTeamId);              // GET  /leagues/{id}/teams/{teamId}/driver-market
    Task<ApiResult<DriverMarketResponse>> SignFreeAgent(string leagueId, string leagueTeamId, SignFreeAgentRequest req); // POST /leagues/{id}/teams/{teamId}/free-agents
    Task<ApiResult<DriverMarketResponse>> OfferForDriver(string leagueId, string leagueTeamId, TransferOfferRequest req); // POST /leagues/{id}/teams/{teamId}/transfers
    Task<ApiResult<DriverMarketResponse>> RespondTransfer(string leagueId, string leagueTeamId, string transferId, RespondTransferRequest req); // POST /leagues/{id}/teams/{teamId}/transfers/{transferId}/respond
    Task<ApiResult<DriverMarketResponse>> WithdrawTransfer(string leagueId, string leagueTeamId, string transferId); // DELETE /leagues/{id}/teams/{teamId}/transfers/{transferId}
    Task<ApiResult<SponsorsResponse>> SignSponsor(string leagueId, string leagueTeamId, SignSponsorRequest req); // POST /leagues/{id}/teams/{teamId}/sponsors
    Task<ApiResult<DevelopmentResponse>> GetDevelopment(string leagueId, string leagueTeamId);   // GET  /league-teams/{leagueId}/{leagueTeamId}/development
    Task<ApiResult<DevelopmentResponse>> StartDesign(string leagueId, string leagueTeamId, DesignRequest req); // POST .../development/designs
    Task<ApiResult<DevelopmentResponse>> FitPart(string leagueId, string leagueTeamId, string partId, int slot); // POST .../development/parts/{partId}/fit
    Task<ApiResult<DevelopmentResponse>> RepairPart(string leagueId, string leagueTeamId, string partId);       // POST .../development/parts/{partId}/repair
    Task<ApiResult<DevelopmentResponse>> ChooseSpecialty(string leagueId, string leagueTeamId, string facility, SpecialtyRequest req); // POST .../development/facilities/{facility}/specialty
    Task<ApiResult<DevelopmentResponse>> UpgradeFacility(string leagueId, string leagueTeamId, string facility);  // POST .../development/facilities/{facility}/upgrade
    Task<ApiResult<DevelopmentResponse>> InvestPrep(string leagueId, string leagueTeamId, PrepRequest req);    // POST .../development/prep

    // Eras
    Task<ApiResult<EraResponse>> GetEra(string leagueId, string? leagueTeamId);                  // GET  /leagues/{id}/era?leagueTeamId=
    Task<ApiResult<EraResponse>> VoteEra(string leagueId, EraVoteRequest req);                   // POST /leagues/{id}/era/votes
    Task<ApiResult<EraResponse>> VoteRule(string leagueId, RuleVoteRequest req);                 // POST /leagues/{id}/rules/votes

    // League calendar (days)
    Task<ApiResult<TimelineResponse>> GetTimeline(string leagueId, string? leagueTeamId);        // GET  /leagues/{id}/timeline?leagueTeamId=
    Task<ApiResult<TimelineResponse>> AdvanceTime(string leagueId, string? leagueTeamId);        // POST /leagues/{id}/time/advance

    // Team messages: situations before and after a Grand Prix, each with choices.
    Task<ApiResult<List<TeamMessageResponse>>> GetMessages(string leagueId, string leagueTeamId);                              // GET  /league-teams/{id}/{teamId}/messages
    Task<ApiResult<TeamMessageResponse>> AnswerMessage(string leagueId, string leagueTeamId, string messageId, AnswerMessageRequest req); // POST /league-teams/{id}/{teamId}/messages/{messageId}/answer
    Task<ApiResult<TeamMessageResponse>> ProposeRaise(string leagueId, string leagueTeamId, string messageId, RaiseProposalRequest req); // POST /league-teams/{id}/{teamId}/messages/{messageId}/raise

    // Driver contracts: the screen, and offers in the contract window (drivers choose every midnight).
    Task<ApiResult<AcademyResponse>> GetAcademy(string leagueId, string leagueTeamId);                       // GET    /leagues/{id}/teams/{teamId}/academy
    Task<ApiResult<AcademyResponse>> AcademyAction(string leagueId, string leagueTeamId, AcademyActionRequest req); // POST /leagues/{id}/teams/{teamId}/academy
    Task<ApiResult<ContractsResponse>> GetContracts(string leagueId, string leagueTeamId);                   // GET    /leagues/{id}/teams/{teamId}/contracts
    Task<ApiResult<ContractsResponse>> MakeDriverOffer(string leagueId, string leagueTeamId, DriverOfferRequest req); // POST /leagues/{id}/teams/{teamId}/contracts/offers
    Task<ApiResult<ContractsResponse>> WithdrawDriverOffer(string leagueId, string leagueTeamId, string offerId); // DELETE /leagues/{id}/teams/{teamId}/contracts/offers/{offerId}
}

/// <summary>Live league events (participants joining, bids, auction rounds). WebSocket <c>/ws/leagues/{id}</c> online.</summary>
public interface ILeagueRealtime
{
    event Action<RealtimeMessage>? MessageReceived;
    void Connect(string leagueId);
    void Disconnect();
    /// <summary>Called every frame by the client so socket implementations can poll.</summary>
    void Poll() { }
}

/// <summary>
/// What only the on-device server can do: the things other managers and the server clock do online
/// (fill empty seats, end an auction round, move the league to its next phase).
/// </summary>
public interface ILocalServerControls
{
    Task<ApiResult<List<ParticipantResponse>>> FillWithBots(string leagueId);
    Task<ApiResult<List<DriverAuctionResponse>>> AdvanceAuctionRound(string leagueId);
    Task<ApiResult<LeagueResponse>> AdvanceLeagueStage(string leagueId);
}

/// <summary>The signed-in manager.</summary>
public sealed class UserSession
{
    public string UserId { get; set; } = "";
    public string FullName { get; set; } = "";
    public string Email { get; set; } = "";
    public string Avatar { get; set; } = "";
}

/// <summary>Sign-in. Local profile today; Supabase Auth (Google) when the project is back up.</summary>
public interface IAuthService
{
    UserSession? Current { get; }
    Task<ApiResult<UserSession>> SignIn(string displayName);
    void SignOut();
}
