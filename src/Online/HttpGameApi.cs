using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace DemoRacing.Online;

/// <summary>
/// The real server (Fastify API): same routes and envelopes as the web client. Network failures and
/// non-JSON answers come back as failed results, never as exceptions, so screens handle one path.
/// </summary>
public sealed class HttpGameApi : IGameApi
{
    private readonly HttpClient _http;

    public HttpGameApi(string baseUrl, Func<string?>? accessToken = null)
    {
        _http = new HttpClient { BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/"), Timeout = TimeSpan.FromSeconds(10) };
        AccessToken = accessToken;
    }

    /// <summary>Supabase session token for the Authorization header, once auth is online.</summary>
    public Func<string?>? AccessToken { get; set; }

    public bool IsLocal => false;

    private static string E(string s) => Uri.EscapeDataString(s);

    private async Task<ApiResult<T>> Send<T>(HttpMethod method, string path, object? body = null, JsonSerializerOptions? options = null)
    {
        try
        {
            using var request = new HttpRequestMessage(method, path.TrimStart('/'));
            request.Headers.Add(GameVersion.Header, GameVersion.Protocol.ToString());
            if (AccessToken?.Invoke() is { Length: > 0 } token)
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (body != null || method == HttpMethod.Post)
                request.Content = new StringContent(JsonSerializer.Serialize(body ?? new { }, Json.Options), Encoding.UTF8, "application/json");
            using var response = await _http.SendAsync(request).ConfigureAwait(false);
            string text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(text))
                return ApiResult<T>.Fail("EmptyResponse", $"HTTP {(int)response.StatusCode}", (int)response.StatusCode);
            var result = JsonSerializer.Deserialize<ApiResult<T>>(text, options ?? Json.Options);
            if (result == null) return ApiResult<T>.Fail("InvalidResponse", "Respuesta vacía", (int)response.StatusCode);
            return result.IsSuccess || result.Error != null
                ? result
                : ApiResult<T>.Fail("HttpError", $"HTTP {(int)response.StatusCode}", (int)response.StatusCode);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            return ApiResult<T>.Fail("NetworkError", "No se puede conectar con el servidor: " + e.Message, 0);
        }
    }

    public Task<ApiResult<LeagueResponse>> CreateLeague(CreateLeagueRequest request) => Send<LeagueResponse>(HttpMethod.Post, "/leagues", request);
    public Task<ApiResult<VersionResponse>> GetVersion() => Send<VersionResponse>(HttpMethod.Get, "/version");
    public Task<ApiResult<PushConfigResponse>> GetPushConfig() => Send<PushConfigResponse>(HttpMethod.Get, "/push/config");
    public Task<ApiResult<bool>> RegisterDevice(PushDeviceRequest req) => Send<bool>(HttpMethod.Post, "/push/devices", req);
    public Task<ApiResult<bool>> RemoveDevice(string token) => Send<bool>(HttpMethod.Post, "/push/devices/remove", new PushDeviceRequest { Token = token });
    public Task<ApiResult<bool>> SendTestPush() => Send<bool>(HttpMethod.Post, "/push/test");
    public Task<ApiResult<LiveFrame>> GetLive(string leagueId) => Send<LiveFrame>(HttpMethod.Get, $"/leagues/{E(leagueId)}/live", null, LiveJson.Options);
    public Task<ApiResult<bool>> SendLiveCommand(string leagueId, LiveCommand cmd) =>
        Send<bool>(HttpMethod.Post, $"/league-teams/{E(leagueId)}/{E(cmd.LeagueTeamId)}/live", cmd);
    public Task<ApiResult<RaceLobbyResponse>> GetRaceLobby(string leagueId) => Send<RaceLobbyResponse>(HttpMethod.Get, $"/leagues/{E(leagueId)}/race-lobby");
    public Task<ApiResult<RaceLobbyResponse>> EnterRaceLobby(string leagueId, RaceLobbyRequest req) =>
        Send<RaceLobbyResponse>(HttpMethod.Post, $"/league-teams/{E(leagueId)}/{E(req.LeagueTeamId)}/race-lobby", req);
    public Task<ApiResult<List<DriverAuctionResponse>>> CloseAuctionRound(string leagueId) =>
        Send<List<DriverAuctionResponse>>(HttpMethod.Post, $"/leagues/{E(leagueId)}/test/auction-round");
    public Task<ApiResult<List<StaffAuctionResponse>>> CloseStaffAuctions(string leagueId, string? leagueTeamId, string? leagueStaffId) =>
        Send<List<StaffAuctionResponse>>(HttpMethod.Post, $"/leagues/{E(leagueId)}/test/staff-auctions?leagueTeamId={E(leagueTeamId ?? "")}&leagueStaffId={E(leagueStaffId ?? "")}");
    public Task<ApiResult<TimelineResponse>> BringRaceForward(string leagueId, string? leagueTeamId, int minutes) =>
        Send<TimelineResponse>(HttpMethod.Post, $"/leagues/{E(leagueId)}/test/race-soon?minutes={minutes}{(leagueTeamId == null ? "" : $"&leagueTeamId={E(leagueTeamId)}")}");
    public Task<ApiResult<List<LeagueCardResponse>>> GetLeagueCards(string playerId) =>
        Send<List<LeagueCardResponse>>(HttpMethod.Get, $"/leagues/cards?playerId={E(playerId)}");
    public Task<ApiResult<List<LeagueResponse>>> GetLeagues(string? playerId) =>
        Send<List<LeagueResponse>>(HttpMethod.Get, playerId == null ? "/leagues" : $"/leagues?playerId={E(playerId)}");
    public Task<ApiResult<LeagueResponse>> GetLeague(string leagueId) => Send<LeagueResponse>(HttpMethod.Get, $"/leagues/{E(leagueId)}");
    public Task<ApiResult<List<ParticipantResponse>>> GetParticipants(string leagueId) => Send<List<ParticipantResponse>>(HttpMethod.Get, $"/leagues/{E(leagueId)}/participants");
    public Task<ApiResult<LeagueResponse>> AddParticipant(string leagueId, AddParticipantRequest req) => Send<LeagueResponse>(HttpMethod.Post, $"/leagues/{E(leagueId)}/participants", req);
    public Task<ApiResult<LeagueResponse>> JoinByCode(AddParticipantRequest req) => Send<LeagueResponse>(HttpMethod.Post, "/leagues/join", req);
    public Task<ApiResult<bool>> DeleteLeague(string leagueId) =>
        Task.FromResult(ApiResult<bool>.Fail("Forbidden", "Las ligas online no se pueden borrar desde el juego", 403));
    public Task<ApiResult<LeagueResponse>> StartLeague(string leagueId) => Send<LeagueResponse>(HttpMethod.Post, $"/leagues/{E(leagueId)}/start");
    public Task<ApiResult<List<LeagueDriverResponse>>> GetLeagueDrivers(string leagueId) => Send<List<LeagueDriverResponse>>(HttpMethod.Get, $"/leagues/{E(leagueId)}/drivers");
    public Task<ApiResult<LeagueDriverResponse>> TrainDriver(string leagueId, string driverId, TrainDriverRequest req) => Send<LeagueDriverResponse>(HttpMethod.Post, $"/leagues/{E(leagueId)}/drivers/{E(driverId)}/train", req);

    public Task<ApiResult<List<TeamResponse>>> GetTeams() => Send<List<TeamResponse>>(HttpMethod.Get, "/teams");
    public Task<ApiResult<List<LeagueTeamResponse>>> GetLeagueTeams(string leagueId) => Send<List<LeagueTeamResponse>>(HttpMethod.Get, $"/league-teams/{E(leagueId)}");
    public Task<ApiResult<LeagueTeamResponse>> AssignPlayer(string leagueId, string leagueTeamId, string playerId) =>
        Send<LeagueTeamResponse>(HttpMethod.Post, $"/league-teams/{E(leagueId)}/{E(leagueTeamId)}/assign-player", new { playerId });

    public Task<ApiResult<List<LeagueStaffMarketItemResponse>>> GetStaffMarket(string leagueId) => Send<List<LeagueStaffMarketItemResponse>>(HttpMethod.Get, $"/leagues/{E(leagueId)}/staff");
    public Task<ApiResult<List<LeagueStaffMarketItemResponse>>> GenerateStaff(string leagueId) => Send<List<LeagueStaffMarketItemResponse>>(HttpMethod.Post, $"/leagues/{E(leagueId)}/staff/generate");
    public Task<ApiResult<List<StaffMemberResponse>>> GetStaffCatalog() => Send<List<StaffMemberResponse>>(HttpMethod.Get, "/staff");
    public Task<ApiResult<StaffChangeResponse>> FireStaff(string leagueId, string leagueTeamId, string leagueStaffId) =>
        Send<StaffChangeResponse>(HttpMethod.Delete, $"/league-teams/{E(leagueId)}/{E(leagueTeamId)}/staff/{E(leagueStaffId)}");
    public Task<ApiResult<StaffNegotiationResponse>> OpenNegotiation(string leagueId, string leagueTeamId, string leagueStaffId) =>
        Send<StaffNegotiationResponse>(HttpMethod.Post, $"/league-teams/{E(leagueId)}/{E(leagueTeamId)}/staff/{E(leagueStaffId)}/negotiations");
    public Task<ApiResult<ProposalResponse>> Propose(string leagueId, string leagueTeamId, string negotiationId, ProposalRequest request) =>
        Send<ProposalResponse>(HttpMethod.Post, $"/league-teams/{E(leagueId)}/{E(leagueTeamId)}/negotiations/{E(negotiationId)}/proposals", request);

    public Task<ApiResult<List<DriverAuctionResponse>>> GetDriverAuctions(string leagueId, string? leagueTeamId) =>
        Send<List<DriverAuctionResponse>>(HttpMethod.Get, $"/leagues/{E(leagueId)}/driver-auctions" + (leagueTeamId == null ? "" : $"?leagueTeamId={E(leagueTeamId)}"));
    public Task<ApiResult<List<DriverAuctionResponse>>> GenerateDriverAuctions(string leagueId) => Send<List<DriverAuctionResponse>>(HttpMethod.Post, $"/leagues/{E(leagueId)}/driver-auctions/generate");
    public Task<ApiResult<DriverAuctionResponse>> PlaceBid(string leagueId, string leagueTeamId, string auctionId, long amount) =>
        Send<DriverAuctionResponse>(HttpMethod.Post, $"/league-teams/{E(leagueId)}/{E(leagueTeamId)}/driver-auctions/{E(auctionId)}/bids",
            new PlaceBidRequest { Amount = amount, IdempotencyKey = Guid.NewGuid().ToString() });

    public Task<ApiResult<SeasonResponse>> GetSeason(string leagueId) => Send<SeasonResponse>(HttpMethod.Get, $"/leagues/{E(leagueId)}/season");
    public Task<ApiResult<RaceReportResponse>> SubmitRaceResult(string leagueId, RaceResultRequest req) =>
        Send<RaceReportResponse>(HttpMethod.Post, $"/leagues/{E(leagueId)}/races", req);

    private static string Dev(string leagueId, string leagueTeamId) => $"/league-teams/{E(leagueId)}/{E(leagueTeamId)}/development";
    public Task<ApiResult<List<LeagueCarResponse>>> GetLeagueCars(string leagueId) => Send<List<LeagueCarResponse>>(HttpMethod.Get, $"/leagues/{E(leagueId)}/cars");
    public Task<ApiResult<SponsorsResponse>> GetSponsors(string leagueId, string leagueTeamId) => Send<SponsorsResponse>(HttpMethod.Get, $"/leagues/{E(leagueId)}/teams/{E(leagueTeamId)}/sponsors");
    public Task<ApiResult<SponsorsResponse>> SetSponsorTarget(string leagueId, string leagueTeamId, SponsorTargetRequest req) => Send<SponsorsResponse>(HttpMethod.Put, $"/leagues/{E(leagueId)}/teams/{E(leagueTeamId)}/sponsor-target", req);
    public Task<ApiResult<LeagueTeamResponse>> SetTyreAllocation(string leagueId, string leagueTeamId, TyreAllocationRequest req) => Send<LeagueTeamResponse>(HttpMethod.Put, $"/leagues/{E(leagueId)}/teams/{E(leagueTeamId)}/tyres", req);

    public Task<ApiResult<BlindTimerChallengeResponse>> GetBlindTimer(string leagueId, string negotiationId, string? leagueTeamId) =>
        Send<BlindTimerChallengeResponse>(HttpMethod.Get, $"/leagues/{E(leagueId)}/blind-timer/{E(negotiationId)}" + (leagueTeamId == null ? "" : $"?leagueTeamId={E(leagueTeamId)}"));
    public Task<ApiResult<BlindTimerChallengeResponse>> SetBlindTimerTarget(string leagueId, string negotiationId, int targetMs) =>
        Send<BlindTimerChallengeResponse>(HttpMethod.Put, $"/leagues/{E(leagueId)}/blind-timer/{E(negotiationId)}", new BlindTimerTargetRequest { TargetMs = targetMs });
    public Task<ApiResult<BlindTimerAttemptResponse>> SubmitBlindTimer(string leagueId, string leagueTeamId, string negotiationId, BlindTimerAttemptRequest request) =>
        Send<BlindTimerAttemptResponse>(HttpMethod.Post, $"/league-teams/{E(leagueId)}/{E(leagueTeamId)}/blind-timer/{E(negotiationId)}", request);
    public Task<ApiResult<List<StaffAuctionResponse>>> GetStaffAuctions(string leagueId, string? leagueTeamId) =>
        Send<List<StaffAuctionResponse>>(HttpMethod.Get, $"/leagues/{E(leagueId)}/staff-auctions" + (leagueTeamId == null ? "" : $"?leagueTeamId={E(leagueTeamId)}"));
    public Task<ApiResult<PreseasonResponse>> GetPreseason(string leagueId, string leagueTeamId) =>
        Send<PreseasonResponse>(HttpMethod.Get, $"/league-teams/{E(leagueId)}/{E(leagueTeamId)}/preseason");
    public Task<ApiResult<PreseasonResponse>> SetPreseason(string leagueId, string leagueTeamId, PreseasonRequest request) =>
        Send<PreseasonResponse>(HttpMethod.Put, $"/league-teams/{E(leagueId)}/{E(leagueTeamId)}/preseason", request);
    public Task<ApiResult<RaceReportViewResponse>> GetRaceReport(string leagueId, string leagueTeamId, int? round = null) =>
        Send<RaceReportViewResponse>(HttpMethod.Get, $"/league-teams/{E(leagueId)}/{E(leagueTeamId)}/race-report" + (round is { } r ? $"?round={r}" : ""));
    public Task<ApiResult<FuelSuppliersResponse>> GetFuelSuppliers(string leagueId, string leagueTeamId) =>
        Send<FuelSuppliersResponse>(HttpMethod.Get, $"/league-teams/{E(leagueId)}/{E(leagueTeamId)}/fuel-supplier");
    public Task<ApiResult<FuelSuppliersResponse>> SetFuelSupplier(string leagueId, string leagueTeamId, FuelSupplierRequest request) =>
        Send<FuelSuppliersResponse>(HttpMethod.Put, $"/league-teams/{E(leagueId)}/{E(leagueTeamId)}/fuel-supplier", request);
    public Task<ApiResult<StaffAuctionResponse>> PlaceStaffBid(string leagueId, string leagueTeamId, string leagueStaffId, StaffBidRequest request) =>
        Send<StaffAuctionResponse>(HttpMethod.Post, $"/league-teams/{E(leagueId)}/{E(leagueTeamId)}/staff/{E(leagueStaffId)}/bid", request);
    public Task<ApiResult<List<BlindTimerAttemptResponse>>> GetNegotiationPriority(string leagueId, string negotiationId) =>
        Send<List<BlindTimerAttemptResponse>>(HttpMethod.Get, $"/leagues/{E(leagueId)}/blind-timer/{E(negotiationId)}/priority");
    public Task<ApiResult<LeagueTeamResponse>> SetWeekendPlan(string leagueId, string leagueTeamId, WeekendPlanRequest req) => Send<LeagueTeamResponse>(HttpMethod.Put, $"/leagues/{E(leagueId)}/teams/{E(leagueTeamId)}/weekend-plan", req);
    public Task<ApiResult<LeagueTeamResponse>> SetLivery(string leagueId, string leagueTeamId, SetLiveryRequest req) => Send<LeagueTeamResponse>(HttpMethod.Put, $"/leagues/{E(leagueId)}/teams/{E(leagueTeamId)}/livery", req);
    public Task<ApiResult<DriverMarketResponse>> GetDriverMarket(string leagueId, string leagueTeamId) => Send<DriverMarketResponse>(HttpMethod.Get, $"/leagues/{E(leagueId)}/teams/{E(leagueTeamId)}/driver-market");
    public Task<ApiResult<DriverMarketResponse>> SignFreeAgent(string leagueId, string leagueTeamId, SignFreeAgentRequest req) => Send<DriverMarketResponse>(HttpMethod.Post, $"/leagues/{E(leagueId)}/teams/{E(leagueTeamId)}/free-agents", req);
    public Task<ApiResult<DriverMarketResponse>> OfferForDriver(string leagueId, string leagueTeamId, TransferOfferRequest req) => Send<DriverMarketResponse>(HttpMethod.Post, $"/leagues/{E(leagueId)}/teams/{E(leagueTeamId)}/transfers", req);
    public Task<ApiResult<DriverMarketResponse>> RespondTransfer(string leagueId, string leagueTeamId, string transferId, RespondTransferRequest req) => Send<DriverMarketResponse>(HttpMethod.Post, $"/leagues/{E(leagueId)}/teams/{E(leagueTeamId)}/transfers/{E(transferId)}/respond", req);
    public Task<ApiResult<DriverMarketResponse>> WithdrawTransfer(string leagueId, string leagueTeamId, string transferId) => Send<DriverMarketResponse>(HttpMethod.Delete, $"/leagues/{E(leagueId)}/teams/{E(leagueTeamId)}/transfers/{E(transferId)}");
    public Task<ApiResult<SponsorsResponse>> SignSponsor(string leagueId, string leagueTeamId, SignSponsorRequest req) => Send<SponsorsResponse>(HttpMethod.Post, $"/leagues/{E(leagueId)}/teams/{E(leagueTeamId)}/sponsors", req);
    public Task<ApiResult<DevelopmentResponse>> GetDevelopment(string leagueId, string leagueTeamId) => Send<DevelopmentResponse>(HttpMethod.Get, Dev(leagueId, leagueTeamId));
    public Task<ApiResult<DevelopmentResponse>> StartDesign(string leagueId, string leagueTeamId, DesignRequest req) =>
        Send<DevelopmentResponse>(HttpMethod.Post, Dev(leagueId, leagueTeamId) + "/designs", req);
    public Task<ApiResult<DevelopmentResponse>> FitPart(string leagueId, string leagueTeamId, string partId, int slot) =>
        Send<DevelopmentResponse>(HttpMethod.Post, Dev(leagueId, leagueTeamId) + $"/parts/{E(partId)}/fit", new FitPartRequest { Slot = slot });
    public Task<ApiResult<DevelopmentResponse>> RepairPart(string leagueId, string leagueTeamId, string partId) =>
        Send<DevelopmentResponse>(HttpMethod.Post, Dev(leagueId, leagueTeamId) + $"/parts/{E(partId)}/repair");
    public Task<ApiResult<DevelopmentResponse>> ChooseSpecialty(string leagueId, string leagueTeamId, string facility, SpecialtyRequest req) =>
        Send<DevelopmentResponse>(HttpMethod.Post, Dev(leagueId, leagueTeamId) + $"/facilities/{E(facility)}/specialty", req);
    public Task<ApiResult<DevelopmentResponse>> UpgradeFacility(string leagueId, string leagueTeamId, string facility) =>
        Send<DevelopmentResponse>(HttpMethod.Post, Dev(leagueId, leagueTeamId) + $"/facilities/{E(facility)}/upgrade");
    public Task<ApiResult<DevelopmentResponse>> InvestPrep(string leagueId, string leagueTeamId, PrepRequest req) =>
        Send<DevelopmentResponse>(HttpMethod.Post, Dev(leagueId, leagueTeamId) + "/prep", req);
    public Task<ApiResult<EraResponse>> GetEra(string leagueId, string? leagueTeamId) =>
        Send<EraResponse>(HttpMethod.Get, $"/leagues/{E(leagueId)}/era" + (leagueTeamId == null ? "" : $"?leagueTeamId={E(leagueTeamId)}"));
    public Task<ApiResult<EraResponse>> VoteEra(string leagueId, EraVoteRequest req) => Send<EraResponse>(HttpMethod.Post, $"/leagues/{E(leagueId)}/era/votes", req);
    public Task<ApiResult<EraResponse>> VoteRule(string leagueId, RuleVoteRequest req) => Send<EraResponse>(HttpMethod.Post, $"/leagues/{E(leagueId)}/rules/votes", req);
    public Task<ApiResult<List<TeamMessageResponse>>> GetMessages(string leagueId, string leagueTeamId) =>
        Send<List<TeamMessageResponse>>(HttpMethod.Get, $"/league-teams/{E(leagueId)}/{E(leagueTeamId)}/messages");
    public Task<ApiResult<TeamMessageResponse>> AnswerMessage(string leagueId, string leagueTeamId, string messageId, AnswerMessageRequest req) =>
        Send<TeamMessageResponse>(HttpMethod.Post, $"/league-teams/{E(leagueId)}/{E(leagueTeamId)}/messages/{E(messageId)}/answer", req);
    public Task<ApiResult<TeamMessageResponse>> ProposeRaise(string leagueId, string leagueTeamId, string messageId, RaiseProposalRequest req) =>
        Send<TeamMessageResponse>(HttpMethod.Post, $"/league-teams/{E(leagueId)}/{E(leagueTeamId)}/messages/{E(messageId)}/raise", req);
    public Task<ApiResult<AcademyResponse>> GetAcademy(string leagueId, string leagueTeamId) =>
        Send<AcademyResponse>(HttpMethod.Get, $"/leagues/{E(leagueId)}/teams/{E(leagueTeamId)}/academy");
    public Task<ApiResult<AcademyResponse>> AcademyAction(string leagueId, string leagueTeamId, AcademyActionRequest req) =>
        Send<AcademyResponse>(HttpMethod.Post, $"/leagues/{E(leagueId)}/teams/{E(leagueTeamId)}/academy", req);
    public Task<ApiResult<ContractsResponse>> GetContracts(string leagueId, string leagueTeamId) =>
        Send<ContractsResponse>(HttpMethod.Get, $"/leagues/{E(leagueId)}/teams/{E(leagueTeamId)}/contracts");
    public Task<ApiResult<ContractsResponse>> MakeDriverOffer(string leagueId, string leagueTeamId, DriverOfferRequest req) =>
        Send<ContractsResponse>(HttpMethod.Post, $"/leagues/{E(leagueId)}/teams/{E(leagueTeamId)}/contracts/offers", req);
    public Task<ApiResult<ContractsResponse>> WithdrawDriverOffer(string leagueId, string leagueTeamId, string offerId) =>
        Send<ContractsResponse>(HttpMethod.Delete, $"/leagues/{E(leagueId)}/teams/{E(leagueTeamId)}/contracts/offers/{E(offerId)}");
    public Task<ApiResult<TimelineResponse>> GetTimeline(string leagueId, string? leagueTeamId) =>
        Send<TimelineResponse>(HttpMethod.Get, $"/leagues/{E(leagueId)}/timeline" + (leagueTeamId == null ? "" : $"?leagueTeamId={E(leagueTeamId)}"));
    public Task<ApiResult<TimelineResponse>> AdvanceTime(string leagueId, string? leagueTeamId) =>
        Send<TimelineResponse>(HttpMethod.Post, $"/leagues/{E(leagueId)}/time/advance" + (leagueTeamId == null ? "" : $"?leagueTeamId={E(leagueTeamId)}"));
}
