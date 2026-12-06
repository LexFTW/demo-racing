using System;
using System.Threading.Tasks;

namespace DemoRacing.Online;

/// <summary>Realtime for the on-device server: messages come straight from <see cref="LocalGameApi"/>.</summary>
public sealed class LocalRealtime : ILeagueRealtime
{
    private readonly LocalGameApi _api;
    private string? _leagueId;

    public LocalRealtime(LocalGameApi api)
    {
        _api = api;
        _api.Published += OnPublished;
    }

    public event Action<RealtimeMessage>? MessageReceived;

    public void Connect(string leagueId) => _leagueId = leagueId;
    public void Disconnect() => _leagueId = null;

    private void OnPublished(string leagueId, RealtimeMessage message)
    {
        if (leagueId == _leagueId) MessageReceived?.Invoke(message);
    }
}

/// <summary>
/// Local sign-in: a display name and a stable id on this phone. Supabase Auth (Google) replaces it
/// online; the rest of the game only sees <see cref="UserSession"/>.
/// </summary>
public sealed class LocalAuthService : IAuthService
{
    private readonly LocalGameApi _api;
    private readonly Func<string?> _loadUserId;
    private readonly Action<string?> _saveUserId;

    public LocalAuthService(LocalGameApi api, Func<string?> loadUserId, Action<string?> saveUserId)
    {
        _api = api;
        _loadUserId = loadUserId;
        _saveUserId = saveUserId;
        if (_loadUserId() is { Length: > 0 } id && _api.Snapshot.Users.Find(u => u.Id == id) is { } user)
            Current = new UserSession { UserId = id, FullName = user.FullName };
    }

    public UserSession? Current { get; private set; }

    public Task<ApiResult<UserSession>> SignIn(string displayName)
    {
        string name = (displayName ?? "").Trim();
        if (name.Length < 2) return Task.FromResult(ApiResult<UserSession>.Fail("ValidationError", "Escribe un nombre de al menos 2 letras"));
        string id = _loadUserId() is { Length: > 0 } existing ? existing : Guid.NewGuid().ToString();
        Current = _api.RegisterUser(id, name);
        _saveUserId(id);
        return Task.FromResult(ApiResult<UserSession>.Ok(Current));
    }

    /// <summary>Signing out keeps the id, so the same manager (and their leagues) comes back on sign-in.</summary>
    public void SignOut() => Current = null;
}
