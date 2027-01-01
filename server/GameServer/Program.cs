using System.Text.Json;
using DemoRacing.Online;
using DemoRacing.Server;

// The online league server. Same routes as HttpGameApi (and the web's src/shared/api), same JSON
// envelope { isSuccess, value, error }. Configuration (environment variables):
//   SUPABASE_URL, SUPABASE_ANON_KEY       sign-in check (GET /auth/v1/user)
//   SUPABASE_SERVICE_ROLE_KEY             storage in public.game_server_state; without it, STATE_FILE
//   STATE_FILE                            development store (default league_server.json)
//   AUTH_DEV=1                            accept X-Dev-User (local runs only, never in production)
//   LEAGUE_TIME_ZONE                      default Europe/Madrid
//   PUBLIC_URL                            this server's address (Google sign-in comes back to it)
//   PORT                                  default 8080
//   FIREBASE_SERVICE_ACCOUNT, FIREBASE_CONFIG   phone notifications (see FirebasePush); without them, none
//   RELEASES_REPO                         GitHub repo whose releases carry the app (default LexFTW/demo-racing)

var builder = WebApplication.CreateBuilder(args);
string? Env(string k) => Environment.GetEnvironmentVariable(k) is { Length: > 0 } v ? v : null;
// Features switched off by default (see FeatureFlags): FEATURE_BLIND_TIMER=1 turns the stopwatch on.
DemoRacing.Online.FeatureFlags.BlindTimer = Env("FEATURE_BLIND_TIMER") is "1" or "true";

string? supabaseUrl = Env("SUPABASE_URL");
string? serviceKey = Env("SUPABASE_SERVICE_ROLE_KEY");
ILocalStore store = supabaseUrl != null && serviceKey != null
    ? new SupabaseStore(supabaseUrl, serviceKey)
    : new FileStore(Env("STATE_FILE") ?? "league_server.json");
// The real drivers: the backend's (ROSTER_URL), cached for 12 h in ROSTER_CACHE, with the bundled
// data/drivers.json (ROSTER_FILE) when the backend can't be reached. Checked every hour: new drivers join
// every league as free agents.
string rosterFile = Env("ROSTER_FILE") ?? Path.Combine(AppContext.BaseDirectory, "data", "drivers.json");
string rosterCache = Env("ROSTER_CACHE") ?? Path.Combine(Path.GetTempPath(), "roster_cache.json");
string rosterUrl = Env("ROSTER_URL") ?? RosterSource.DefaultUrl;
string? bundledRoster = File.Exists(rosterFile) ? File.ReadAllText(rosterFile) : null;
await RosterSource.Refresh(rosterCache, rosterUrl);
RosterSource.Apply(RosterSource.Cached(rosterCache), bundledRoster);
var zone = TimeZoneInfo.FindSystemTimeZoneById(Env("LEAGUE_TIME_ZONE") ?? "Europe/Madrid");

builder.Services.AddSingleton(new GameHost(store, zone));
builder.Services.AddSingleton(new RosterSettings(rosterCache, rosterUrl, bundledRoster));
if (supabaseUrl != null && serviceKey != null) builder.Services.AddSingleton(new TemplateSource(supabaseUrl, serviceKey));
// The real staff (Supabase's staff_members): read before the leagues load, then every five minutes.
StaffSource? staffSource = supabaseUrl != null && serviceKey != null ? new StaffSource(supabaseUrl, serviceKey) : null;
if (staffSource != null)
{
    builder.Services.AddSingleton(staffSource);
    if (await staffSource.Load() is { Count: > 0 } realStaff) LocalGameApi.UseRealStaff(realStaff);
}
// The regulations, the sporting proposals and what presses for a change (Supabase's reglamentos, normas and reglamento_presion).
if (supabaseUrl != null && serviceKey != null) builder.Services.AddSingleton(new RulebookSource(supabaseUrl, serviceKey));
builder.Services.AddSingleton(new SupabaseAuth(supabaseUrl, Env("SUPABASE_ANON_KEY"), Env("AUTH_DEV") == "1"));
builder.Services.AddSingleton(sp => new Releases(Env("RELEASES_REPO") ?? "LexFTW/demo-racing", sp.GetRequiredService<ILoggerFactory>().CreateLogger("Releases")));
builder.Services.AddHostedService<LeagueClock>();
builder.Services.AddHostedService<LiveRaceLoop>();
builder.Services.AddSingleton(sp => new FirebasePush(Env("FIREBASE_SERVICE_ACCOUNT"), Env("FIREBASE_CONFIG"), Env("FCM_URL"), sp.GetRequiredService<ILoggerFactory>().CreateLogger("Push")));
builder.Services.AddHostedService<PushLoop>();
builder.WebHost.UseUrls($"http://0.0.0.0:{Env("PORT") ?? "8080"}");

var app = builder.Build();
// The state goes to Supabase behind the requests (see SupabaseStore); what is pending is written on shutdown.
if (store is SupabaseStore supabaseStore)
{
    var stopWriter = new CancellationTokenSource();
    var writer = Task.Run(() => supabaseStore.RunWriter(stopWriter.Token, e => app.Logger.LogError(e, "Saving the state failed")));
    app.Lifetime.ApplicationStopping.Register(() => { stopWriter.Cancel(); writer.Wait(TimeSpan.FromSeconds(15)); });
}
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(30) });

// An app on another protocol can't play online: it is told to update (GET /version says where).
// Sign-in, /health, /version and the staff admin API stay open.
app.Use(async (ctx, next) =>
{
    string path = ctx.Request.Path.Value ?? "";
    // /staff/members is the admin API for the staff kept in Supabase (tools, not the game): no app version needed.
    bool open = path is "/health" or "/version" || path.StartsWith("/auth/") || path.StartsWith("/staff/members") || path.StartsWith("/admin/");
    string sent = ctx.Request.Headers[GameVersion.Header].ToString();
    if (!open && (!int.TryParse(sent, out int protocol) || protocol != GameVersion.Protocol))
    {
        await Fail(GameVersion.UpgradeRequired, "Hay una versión nueva del juego: actualízalo para jugar online", 426).ExecuteAsync(ctx);
        return;
    }
    await next();
});

var host = app.Services.GetRequiredService<GameHost>();
var auth = app.Services.GetRequiredService<SupabaseAuth>();
var api = host.Api;

// ---------- Plumbing ----------

static IResult Reply<T>(ApiResult<T> r) =>
    Results.Json(r, Json.Options, statusCode: r.IsSuccess ? 200 : r.Error?.HttpStatus is >= 400 and < 600 ? r.Error.HttpStatus : 400);

static IResult Fail(string name, string message, int status) => Reply(ApiResult<object>.Fail(name, message, status));

static async Task<T> Body<T>(HttpContext ctx) where T : new()
{
    if (ctx.Request.ContentLength is 0) return new T();
    try { return await JsonSerializer.DeserializeAsync<T>(ctx.Request.Body, Json.Options) ?? new T(); }
    catch (JsonException) { return new T(); }
}

// Every call is signed in; the manager is registered (name for the participant lists) on the way.
async Task<IResult> Signed(HttpContext ctx, Func<Caller, Task<IResult>> run)
{
    var caller = await auth.Resolve(ctx);
    if (caller == null) return Fail("Unauthorized", "Inicia sesión", 401);
    return await host.Run(async () =>
    {
        api.RegisterUser(caller.UserId, caller.FullName, caller.Avatar);
        return await run(caller);
    });
}

// Calls on a team: only its manager.
Task<IResult> AsTeam(HttpContext ctx, string leagueId, string leagueTeamId, Func<Caller, Task<IResult>> run) =>
    Signed(ctx, async c => await host.Owns(c.UserId, leagueId, leagueTeamId)
        ? await run(c)
        : Fail("Forbidden", "Ese equipo no es tuyo", 403));

// Calls on a whole league: only its creator.
Task<IResult> AsOwner(HttpContext ctx, string leagueId, Func<Caller, Task<IResult>> run) =>
    Signed(ctx, async c =>
    {
        var l = await api.GetLeague(leagueId);
        if (!l.IsSuccess) return Reply(l);
        return l.Value!.OwnerId == c.UserId ? await run(c) : Fail("Forbidden", "Solo el creador de la liga puede hacerlo", 403);
    });

// Test tools: only the creator of a test league.
Task<IResult> AsTester(HttpContext ctx, string leagueId, Func<Caller, Task<IResult>> run) =>
    Signed(ctx, async c =>
    {
        var l = await api.GetLeague(leagueId);
        if (!l.IsSuccess) return Reply(l);
        if (!l.Value!.TestMode) return Fail("Forbidden", "En una liga online el tiempo y los resultados los lleva el servidor", 403);
        return l.Value.OwnerId == c.UserId ? await run(c) : Fail("Forbidden", "Solo el creador de la liga de pruebas puede hacerlo", 403);
    });

string? Q(HttpContext ctx, string k) => ctx.Request.Query.TryGetValue(k, out var v) && !string.IsNullOrEmpty(v) ? v.ToString() : null;

app.MapGet("/health", () => Results.Ok(new { ok = true }));
var releases = app.Services.GetRequiredService<Releases>();
app.MapGet("/version", async () => Reply(ApiResult<VersionResponse>.Ok(await releases.Latest())));

// Google sign-in: the browser hands the code back here and the game collects it (see AuthRelay).
if (supabaseUrl != null)
    AuthRelay.Map(app, supabaseUrl, Env("PUBLIC_URL") ?? "https://demo-racing-league-server.onrender.com");

// ---------- Phone notifications ----------

var push = app.Services.GetRequiredService<FirebasePush>();
app.MapGet("/push/config", () => push.Ready ? Reply(ApiResult<PushConfigResponse>.Ok(push.Config!)) : Fail("Unavailable", "El servidor todavía no envía notificaciones", 503));
app.MapPost("/push/devices", Task<IResult> (HttpContext ctx) => Signed(ctx, async c => Reply(await api.RegisterDevice(c.UserId, await Body<PushDeviceRequest>(ctx)))));
app.MapPost("/push/devices/remove", Task<IResult> (HttpContext ctx) => Signed(ctx, async c => Reply(await api.RemoveDevice(c.UserId, (await Body<PushDeviceRequest>(ctx)).Token))));
// "Probar" in the game's settings: one to each of your own phones.
app.MapPost("/push/test", async (HttpContext ctx) =>
{
    if (!push.Ready) return Fail("Unavailable", "El servidor todavía no envía notificaciones", 503);
    var caller = await auth.Resolve(ctx);
    if (caller == null) return Fail("Unauthorized", "Inicia sesión", 401);
    var tokens = await host.Run(() => Task.FromResult(api.DevicesOf(caller.UserId)));
    if (tokens.Count == 0) return Fail("NotFound", "Este móvil no está registrado", 404);
    await push.SendAll(host, new[] { new LocalGameApi.OutgoingPush(tokens, "", PushKind.Race, "Las notificaciones funcionan", "Así te avisaremos de las carreras, las piezas y las obras.", null, "test", null) }, true, ctx.RequestAborted);
    return Reply(ApiResult<bool>.Ok(true));
});

// ---------- Leagues ----------

app.MapPost("/leagues", Task<IResult> (HttpContext ctx) => Signed(ctx, async c =>
{
    var req = await Body<CreateLeagueRequest>(ctx);
    req.OwnerId = c.UserId;
    return Reply(await api.CreateLeague(req));
}));
app.MapGet("/leagues", Task<IResult> (HttpContext ctx) => Signed(ctx, async c => Reply(await api.GetLeagues(Q(ctx, "playerId")))));
app.MapGet("/leagues/cards", Task<IResult> (HttpContext ctx) => Signed(ctx, async c => Reply(await api.GetLeagueCards(Q(ctx, "playerId") ?? ""))));
app.MapGet("/leagues/{id}", (HttpContext ctx, string id) => Signed(ctx, async _ => Reply(await api.GetLeague(id))));
app.MapGet("/leagues/{id}/participants", (HttpContext ctx, string id) => Signed(ctx, async _ => Reply(await api.GetParticipants(id))));
app.MapPost("/leagues/{id}/participants", (HttpContext ctx, string id) => Signed(ctx, async c =>
{
    var req = await Body<AddParticipantRequest>(ctx);
    req.PlayerId = c.UserId;   // you can only join yourself
    return Reply(await api.AddParticipant(id, req));
}));
app.MapPost("/leagues/join", Task<IResult> (HttpContext ctx) => Signed(ctx, async c =>
{
    var req = await Body<AddParticipantRequest>(ctx);
    req.PlayerId = c.UserId;
    if (string.IsNullOrWhiteSpace(req.JoinCode)) return Fail("ValidationError", "Escribe el código de invitación", 400);
    return Reply(await api.JoinByCode(req));
}));
app.MapPost("/leagues/{id}/start", (HttpContext ctx, string id) => AsOwner(ctx, id, async _ => Reply(await api.StartLeague(id))));
app.MapGet("/leagues/{id}/drivers", (HttpContext ctx, string id) => Signed(ctx, async _ => Reply(await api.GetLeagueDrivers(id))));
app.MapPost("/leagues/{id}/drivers/{driverId}/train", (HttpContext ctx, string id, string driverId) => Signed(ctx, async c =>
{
    var req = await Body<TrainDriverRequest>(ctx);
    return await host.Owns(c.UserId, id, req.LeagueTeamId)
        ? Reply(await api.TrainDriver(id, driverId, req))
        : Fail("Forbidden", "Ese equipo no es tuyo", 403);
}));

// ---------- Teams ----------

app.MapGet("/teams", Task<IResult> (HttpContext ctx) => Signed(ctx, async _ => Reply(await api.GetTeams())));
app.MapGet("/league-teams/{id}", (HttpContext ctx, string id) => Signed(ctx, async _ => Reply(await api.GetLeagueTeams(id))));
app.MapPost("/league-teams/{id}/{teamId}/assign-player", (HttpContext ctx, string id, string teamId) =>
    Signed(ctx, async c => Reply(await api.AssignPlayer(id, teamId, c.UserId))));   // you pick a team for yourself

// ---------- Staff ----------

app.MapGet("/leagues/{id}/staff", (HttpContext ctx, string id) => Signed(ctx, async _ => Reply(await api.GetStaffMarket(id))));
app.MapPost("/leagues/{id}/staff/generate", (HttpContext ctx, string id) => AsOwner(ctx, id, async _ => Reply(await api.GenerateStaff(id))));
app.MapGet("/staff", Task<IResult> (HttpContext ctx) => Signed(ctx, async _ => Reply(await api.GetStaffCatalog())));

// The real staff in Supabase (staff_members), to read and edit without a release. Writes need the
// X-Admin-Key header equal to the server's ADMIN_KEY; every change reaches the catalog and the leagues at once.
string? adminKey = Env("ADMIN_KEY");
IResult? NotAdmin(HttpContext ctx) =>
    staffSource == null ? Fail("Unavailable", "El servidor no tiene Supabase configurado", 503)
    : adminKey == null ? Fail("Unavailable", "Configura ADMIN_KEY en el servidor para editar el personal", 503)
    : ctx.Request.Headers["X-Admin-Key"].ToString() != adminKey ? Fail("Forbidden", "Falta la clave de administración (X-Admin-Key)", 403)
    : null;
async Task ReloadStaff()
{
    if (staffSource != null && await staffSource.Load() is { } list)
        await host.Run(() => { LocalGameApi.UseRealStaff(list); return Task.FromResult(api.SyncStaffCatalog()); });
}
app.MapGet("/staff/members", async (HttpContext ctx) =>
{
    if (staffSource == null) return Fail("Unavailable", "El servidor no tiene Supabase configurado", 503);
    bool all = Q(ctx, "all") == "1";
    return await staffSource.All(!all) is { } rows ? Results.Json(rows, Json.Options) : Fail("Unavailable", "No se ha podido leer staff_members", 502);
});
app.MapPost("/staff/members", async (HttpContext ctx) =>
{
    if (NotAdmin(ctx) is { } no) return no;
    var row = await Body<StaffSource.Row>(ctx);
    if (string.IsNullOrWhiteSpace(row.Identity.LastName) || !StaffRole.All.Contains(row.Role)) return Fail("Invalid", "Hacen falta identity.lastName y un role válido", 400);
    StaffSource.CompleteStats(row);
    if (row.BaseStats.Count == 0) return Fail("Invalid", "Da baseStats o un overall para generarlas", 400);
    var (created, error) = await staffSource!.Create(row);
    if (created == null) return Fail("Invalid", error ?? "No se ha podido crear", 400);
    // New people keep their id for good: the leagues know them by it.
    if (created.CatalogId == null) { created.CatalogId = $"staff-db-{created.Id}"; await staffSource.Update(created.Id!, created); }
    await ReloadStaff();
    return Results.Json(created, Json.Options, statusCode: 201);
});
app.MapPut("/staff/members/{id}", async (HttpContext ctx, string id) =>
{
    if (NotAdmin(ctx) is { } no) return no;
    var row = await Body<StaffSource.Row>(ctx);
    StaffSource.CompleteStats(row);
    var current = (await staffSource!.All(false))?.FirstOrDefault(r => r.Id == id);
    if (current == null) return Fail("NotFound", "No existe ese miembro", 404);
    row.CatalogId ??= current.CatalogId;
    var (updated, error) = await staffSource.Update(id, row);
    if (updated == null) return Fail("Invalid", error ?? "No se ha podido guardar", 400);
    await ReloadStaff();
    return Results.Json(updated, Json.Options);
});
// Admin: delete online leagues with everything in them (teams, drivers, parts, messages, races, history…).
// DELETE /admin/leagues deletes them all; DELETE /admin/leagues/{id}, one. Needs X-Admin-Key. No undo.
IResult? NotAdminKey(HttpContext ctx) =>
    adminKey == null ? Fail("Unavailable", "Configura ADMIN_KEY en el servidor", 503)
    : ctx.Request.Headers["X-Admin-Key"].ToString() != adminKey ? Fail("Forbidden", "Falta la clave de administración (X-Admin-Key)", 403)
    : null;
app.MapDelete("/admin/leagues", async (HttpContext ctx) =>
{
    if (NotAdminKey(ctx) is { } no) return no;
    var deleted = await host.Run(async () =>
    {
        var names = new List<string>();
        foreach (var l in (await api.GetLeagues(null)).Value ?? new())
            if ((await api.DeleteLeague(l.Id)).IsSuccess) names.Add(l.Name);
        return names;
    });
    return Results.Json(new { deleted = deleted.Count, leagues = deleted }, Json.Options);
});
app.MapDelete("/admin/leagues/{id}", async (HttpContext ctx, string id) =>
{
    if (NotAdminKey(ctx) is { } no) return no;
    return Reply(await host.Run(() => api.DeleteLeague(id)));
});
app.MapDelete("/staff/members/{id}", async (HttpContext ctx, string id) =>
{
    if (NotAdmin(ctx) is { } no) return no;
    var (deleted, error) = await staffSource!.Delete(id);
    if (deleted == null) return Fail("NotFound", error ?? "No existe ese miembro", 404);
    await ReloadStaff();
    return Results.Json(deleted, Json.Options);
});
app.MapDelete("/league-teams/{id}/{teamId}/staff/{staffId}", (HttpContext ctx, string id, string teamId, string staffId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.FireStaff(id, teamId, staffId))));
app.MapPost("/league-teams/{id}/{teamId}/staff/{staffId}/negotiations", (HttpContext ctx, string id, string teamId, string staffId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.OpenNegotiation(id, teamId, staffId))));
app.MapPost("/league-teams/{id}/{teamId}/negotiations/{negotiationId}/proposals", (HttpContext ctx, string id, string teamId, string negotiationId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.Propose(id, teamId, negotiationId, await Body<ProposalRequest>(ctx)))));

// ---------- Driver auctions ----------

app.MapGet("/leagues/{id}/driver-auctions", (HttpContext ctx, string id) => Signed(ctx, async c =>
{
    // Your own bids are only shown to you.
    string? teamId = Q(ctx, "leagueTeamId");
    if (teamId != null && !await host.Owns(c.UserId, id, teamId)) teamId = null;
    return Reply(await api.GetDriverAuctions(id, teamId));
}));
app.MapPost("/leagues/{id}/driver-auctions/generate", (HttpContext ctx, string id) => AsOwner(ctx, id, async _ => Reply(await api.GenerateDriverAuctions(id))));
app.MapPost("/league-teams/{id}/{teamId}/driver-auctions/{auctionId}/bids", (HttpContext ctx, string id, string teamId, string auctionId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.PlaceBid(id, teamId, auctionId, (await Body<PlaceBidRequest>(ctx)).Amount))));

// ---------- Season ----------

app.MapGet("/leagues/{id}/season", (HttpContext ctx, string id) => Signed(ctx, async _ => Reply(await api.GetSeason(id))));
// Online the Grand Prix is the server's: a result sent by a phone is not accepted (a GP nobody raced is
// simulated by the league clock the next day; the live GP comes later).
// Test leagues: the creator's phone sends the result, to try the whole Grand Prix.
app.MapPost("/leagues/{id}/races", (HttpContext ctx, string id) => AsTester(ctx, id, async _ =>
    Reply(await api.SubmitRaceResult(id, await Body<RaceResultRequest>(ctx)))));

// ---------- Cars, sponsors, market, development ----------

app.MapGet("/leagues/{id}/cars", (HttpContext ctx, string id) => Signed(ctx, async _ => Reply(await api.GetLeagueCars(id))));
app.MapGet("/leagues/{id}/teams/{teamId}/sponsors", (HttpContext ctx, string id, string teamId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.GetSponsors(id, teamId))));
app.MapPost("/leagues/{id}/teams/{teamId}/sponsors", (HttpContext ctx, string id, string teamId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.SignSponsor(id, teamId, await Body<SignSponsorRequest>(ctx)))));
// ---------- «Cronómetro a ciegas»: negotiation priority ----------

app.MapGet("/leagues/{id}/blind-timer/{negotiationId}", (HttpContext ctx, string id, string negotiationId) => Signed(ctx, async c =>
{
    // A team's own attempt is only shown to its manager.
    string? teamId = Q(ctx, "leagueTeamId");
    if (teamId != null && !await host.Owns(c.UserId, id, teamId)) teamId = null;
    return Reply(await api.GetBlindTimer(id, negotiationId, teamId));
}));
app.MapPut("/leagues/{id}/blind-timer/{negotiationId}", (HttpContext ctx, string id, string negotiationId) =>
    AsOwner(ctx, id, async _ => Reply(await api.SetBlindTimerTarget(id, negotiationId, (await Body<BlindTimerTargetRequest>(ctx)).TargetMs))));
app.MapPost("/league-teams/{id}/{teamId}/blind-timer/{negotiationId}", (HttpContext ctx, string id, string teamId, string negotiationId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.SubmitBlindTimer(id, teamId, negotiationId, await Body<BlindTimerAttemptRequest>(ctx)))));
app.MapGet("/leagues/{id}/staff-auctions", (HttpContext ctx, string id) => Signed(ctx, async c =>
{
    // Whether a team has played the stopwatch is only shown to its manager.
    string? teamId = Q(ctx, "leagueTeamId");
    if (teamId != null && !await host.Owns(c.UserId, id, teamId)) teamId = null;
    return Reply(await api.GetStaffAuctions(id, teamId));
}));
app.MapGet("/league-teams/{id}/{teamId}/preseason", (HttpContext ctx, string id, string teamId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.GetPreseason(id, teamId))));
app.MapPut("/league-teams/{id}/{teamId}/preseason", (HttpContext ctx, string id, string teamId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.SetPreseason(id, teamId, await Body<PreseasonRequest>(ctx)))));
app.MapGet("/league-teams/{id}/{teamId}/race-report", (HttpContext ctx, string id, string teamId, int? round) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.GetRaceReport(id, teamId, round))));
app.MapGet("/league-teams/{id}/{teamId}/fuel-supplier", (HttpContext ctx, string id, string teamId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.GetFuelSuppliers(id, teamId))));
app.MapPut("/league-teams/{id}/{teamId}/fuel-supplier", (HttpContext ctx, string id, string teamId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.SetFuelSupplier(id, teamId, await Body<FuelSupplierRequest>(ctx)))));
app.MapPost("/league-teams/{id}/{teamId}/staff/{staffId}/bid", (HttpContext ctx, string id, string teamId, string staffId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.PlaceStaffBid(id, teamId, staffId, await Body<StaffBidRequest>(ctx)))));
app.MapGet("/leagues/{id}/blind-timer/{negotiationId}/priority", (HttpContext ctx, string id, string negotiationId) =>
    Signed(ctx, async _ => Reply(await api.GetNegotiationPriority(id, negotiationId))));

app.MapPut("/leagues/{id}/teams/{teamId}/sponsor-target", (HttpContext ctx, string id, string teamId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.SetSponsorTarget(id, teamId, await Body<SponsorTargetRequest>(ctx)))));
app.MapPut("/leagues/{id}/teams/{teamId}/tyres", (HttpContext ctx, string id, string teamId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.SetTyreAllocation(id, teamId, await Body<TyreAllocationRequest>(ctx)))));
app.MapPut("/leagues/{id}/teams/{teamId}/weekend-plan", (HttpContext ctx, string id, string teamId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.SetWeekendPlan(id, teamId, await Body<WeekendPlanRequest>(ctx)))));
app.MapPut("/leagues/{id}/teams/{teamId}/livery", (HttpContext ctx, string id, string teamId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.SetLivery(id, teamId, await Body<SetLiveryRequest>(ctx)))));
app.MapGet("/leagues/{id}/teams/{teamId}/driver-market", (HttpContext ctx, string id, string teamId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.GetDriverMarket(id, teamId))));
app.MapPost("/leagues/{id}/teams/{teamId}/free-agents", (HttpContext ctx, string id, string teamId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.SignFreeAgent(id, teamId, await Body<SignFreeAgentRequest>(ctx)))));
app.MapPost("/leagues/{id}/teams/{teamId}/transfers", (HttpContext ctx, string id, string teamId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.OfferForDriver(id, teamId, await Body<TransferOfferRequest>(ctx)))));
app.MapPost("/leagues/{id}/teams/{teamId}/transfers/{transferId}/respond", (HttpContext ctx, string id, string teamId, string transferId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.RespondTransfer(id, teamId, transferId, await Body<RespondTransferRequest>(ctx)))));
app.MapDelete("/leagues/{id}/teams/{teamId}/transfers/{transferId}", (HttpContext ctx, string id, string teamId, string transferId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.WithdrawTransfer(id, teamId, transferId))));

// ---------- Team messages ----------

app.MapGet("/league-teams/{id}/{teamId}/messages", (HttpContext ctx, string id, string teamId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.GetMessages(id, teamId))));
app.MapPost("/league-teams/{id}/{teamId}/messages/{messageId}/answer", (HttpContext ctx, string id, string teamId, string messageId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.AnswerMessage(id, teamId, messageId, await Body<AnswerMessageRequest>(ctx)))));
app.MapPost("/league-teams/{id}/{teamId}/messages/{messageId}/raise", (HttpContext ctx, string id, string teamId, string messageId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.ProposeRaise(id, teamId, messageId, await Body<RaiseProposalRequest>(ctx)))));

// ---------- Driver contracts ----------

app.MapGet("/leagues/{id}/teams/{teamId}/academy", (HttpContext ctx, string id, string teamId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.GetAcademy(id, teamId))));
app.MapPost("/leagues/{id}/teams/{teamId}/academy", (HttpContext ctx, string id, string teamId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.AcademyAction(id, teamId, await Body<AcademyActionRequest>(ctx)))));
app.MapGet("/leagues/{id}/teams/{teamId}/contracts", (HttpContext ctx, string id, string teamId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.GetContracts(id, teamId))));
app.MapPost("/leagues/{id}/teams/{teamId}/contracts/offers", (HttpContext ctx, string id, string teamId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.MakeDriverOffer(id, teamId, await Body<DriverOfferRequest>(ctx)))));
app.MapDelete("/leagues/{id}/teams/{teamId}/contracts/offers/{offerId}", (HttpContext ctx, string id, string teamId, string offerId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.WithdrawDriverOffer(id, teamId, offerId))));

const string Dev = "/league-teams/{id}/{teamId}/development";
app.MapGet(Dev, (HttpContext ctx, string id, string teamId) => AsTeam(ctx, id, teamId, async _ => Reply(await api.GetDevelopment(id, teamId))));
app.MapPost(Dev + "/designs", (HttpContext ctx, string id, string teamId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.StartDesign(id, teamId, await Body<DesignRequest>(ctx)))));
app.MapPost(Dev + "/parts/{partId}/fit", (HttpContext ctx, string id, string teamId, string partId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.FitPart(id, teamId, partId, (await Body<FitPartRequest>(ctx)).Slot))));
app.MapPost(Dev + "/parts/{partId}/repair", (HttpContext ctx, string id, string teamId, string partId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.RepairPart(id, teamId, partId))));
app.MapPost(Dev + "/facilities/{facility}/upgrade", (HttpContext ctx, string id, string teamId, string facility) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.UpgradeFacility(id, teamId, facility))));
app.MapPost(Dev + "/facilities/{facility}/specialty", (HttpContext ctx, string id, string teamId, string facility) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.ChooseSpecialty(id, teamId, facility, await Body<SpecialtyRequest>(ctx)))));
app.MapPost(Dev + "/prep", (HttpContext ctx, string id, string teamId) =>
    AsTeam(ctx, id, teamId, async _ => Reply(await api.InvestPrep(id, teamId, await Body<PrepRequest>(ctx)))));

// ---------- Eras and the calendar ----------

app.MapGet("/leagues/{id}/era", (HttpContext ctx, string id) => Signed(ctx, async c =>
{
    string? teamId = Q(ctx, "leagueTeamId");
    if (teamId != null && !await host.Owns(c.UserId, id, teamId)) teamId = null;
    return Reply(await api.GetEra(id, teamId));
}));
app.MapPost("/leagues/{id}/era/votes", (HttpContext ctx, string id) => Signed(ctx, async c =>
{
    var req = await Body<EraVoteRequest>(ctx);
    return await host.Owns(c.UserId, id, req.LeagueTeamId)
        ? Reply(await api.VoteEra(id, req))
        : Fail("Forbidden", "Ese equipo no es tuyo", 403);
}));
app.MapPost("/leagues/{id}/rules/votes", (HttpContext ctx, string id) => Signed(ctx, async c =>
{
    var req = await Body<RuleVoteRequest>(ctx);
    return await host.Owns(c.UserId, id, req.LeagueTeamId)
        ? Reply(await api.VoteRule(id, req))
        : Fail("Forbidden", "Ese equipo no es tuyo", 403);
}));
app.MapGet("/leagues/{id}/timeline", (HttpContext ctx, string id) => Signed(ctx, async c =>
{
    string? teamId = Q(ctx, "leagueTeamId");
    if (teamId != null && !await host.Owns(c.UserId, id, teamId)) teamId = null;
    return Reply(await api.GetTimeline(id, teamId));
}));
// Online the server keeps the time: no skipping days (but in test leagues, by their creator).
app.MapPost("/leagues/{id}/time/advance", (HttpContext ctx, string id) => AsTester(ctx, id, async _ =>
    Reply(await api.AdvanceTime(id, Q(ctx, "leagueTeamId")))));
app.MapPost("/leagues/{id}/test/auction-round", (HttpContext ctx, string id) => AsTester(ctx, id, async _ =>
    Reply(await api.CloseAuctionRound(id))));
app.MapPost("/leagues/{id}/test/staff-auctions", (HttpContext ctx, string id) => AsTester(ctx, id, async _ =>
    Reply(await api.CloseStaffAuctions(id, Q(ctx, "leagueTeamId"), Q(ctx, "leagueStaffId")))));
app.MapPost("/leagues/{id}/test/race-soon", (HttpContext ctx, string id) => AsTester(ctx, id, async _ =>
    Reply(await api.BringRaceForward(id, Q(ctx, "leagueTeamId"), LocalGameApi.TestRaceMinutes))));

// ---------- Race day ----------

app.MapGet("/leagues/{id}/live", (HttpContext ctx, string id) => Signed(ctx, async _ =>
{
    var r = await api.GetLive(id);
    return Results.Json(r, LiveJson.Options, statusCode: r.IsSuccess ? 200 : 404);
}));
app.MapPost("/league-teams/{id}/{teamId}/live", (HttpContext ctx, string id, string teamId) =>
    AsTeam(ctx, id, teamId, async _ =>
    {
        var cmd = await Body<LiveCommand>(ctx);
        cmd.LeagueTeamId = teamId;
        return Reply(await api.SendLiveCommand(id, cmd));
    }));
app.MapGet("/leagues/{id}/race-lobby", (HttpContext ctx, string id) => Signed(ctx, async _ => Reply(await api.GetRaceLobby(id))));
app.MapPost("/league-teams/{id}/{teamId}/race-lobby", (HttpContext ctx, string id, string teamId) =>
    AsTeam(ctx, id, teamId, async _ =>
    {
        var req = await Body<RaceLobbyRequest>(ctx);
        req.LeagueTeamId = teamId;
        return Reply(await api.EnterRaceLobby(id, req));
    }));

// ---------- Realtime ----------

app.Map("/ws/leagues/{id}", async (HttpContext ctx, string id) =>
{
    if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
    var caller = await auth.Resolve(ctx);
    if (caller == null) { ctx.Response.StatusCode = 401; return; }
    var league = await host.Run(() => api.GetLeague(id));
    if (!league.IsSuccess || !league.Value!.Players.Contains(caller.UserId)) { ctx.Response.StatusCode = 403; return; }
    using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
    await host.Serve(id, socket, ctx.RequestAborted);
});

app.Run();
