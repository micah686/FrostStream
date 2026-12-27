using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Memory;

namespace WebAPI.Auth;

internal sealed class HouseholdAccount
{
    public const string Id = "household";
    public static readonly HouseholdAccount Instance = new();
}

// The framework's WebAuthn verifier needs a user lookup, but there is only one household account.
// All credential mutations go through the same revision check as other authentication changes.
internal sealed class HouseholdPasskeyStore(BrowserSettingsStore settings) : IUserPasskeyStore<HouseholdAccount>
{
    private UserPasskeyInfo? Find(byte[] id) => settings.Current.Passkeys
        .SingleOrDefault(key => key.CredentialId.AsSpan().SequenceEqual(id));

    public Task<IList<UserPasskeyInfo>> GetPasskeysAsync(HouseholdAccount user, CancellationToken ct) =>
        Task.FromResult<IList<UserPasskeyInfo>>(settings.Current.Passkeys);
    public Task<HouseholdAccount?> FindByPasskeyIdAsync(byte[] credentialId, CancellationToken ct) =>
        Task.FromResult(Find(credentialId) == null ? null : HouseholdAccount.Instance);
    public Task<UserPasskeyInfo?> FindPasskeyAsync(HouseholdAccount user, byte[] credentialId, CancellationToken ct)
    {
        // Assertion verification updates the counter on this object. Isolate it from the live snapshot.
        var key = Find(credentialId);
        return Task.FromResult(key == null ? null : JsonSerializer.Deserialize<UserPasskeyInfo>(JsonSerializer.Serialize(key)));
    }

    public Task<HouseholdAccount?> FindByIdAsync(string id, CancellationToken ct) =>
        Task.FromResult(id == HouseholdAccount.Id ? HouseholdAccount.Instance : null);
    public Task<string> GetUserIdAsync(HouseholdAccount user, CancellationToken ct) => Task.FromResult(HouseholdAccount.Id);
    public Task<string?> GetUserNameAsync(HouseholdAccount user, CancellationToken ct) => Task.FromResult<string?>(HouseholdAccount.Id);
    public Task<string?> GetNormalizedUserNameAsync(HouseholdAccount user, CancellationToken ct) => Task.FromResult<string?>("HOUSEHOLD");
    public Task<HouseholdAccount?> FindByNameAsync(string name, CancellationToken ct) => FindByIdAsync(name.ToLowerInvariant(), ct);
    public Task SetNormalizedUserNameAsync(HouseholdAccount user, string? name, CancellationToken ct) => throw new NotSupportedException();
    public Task SetUserNameAsync(HouseholdAccount user, string? name, CancellationToken ct) => throw new NotSupportedException();
    public Task<IdentityResult> CreateAsync(HouseholdAccount user, CancellationToken ct) => throw new NotSupportedException();
    public Task<IdentityResult> UpdateAsync(HouseholdAccount user, CancellationToken ct) => throw new NotSupportedException();
    public Task<IdentityResult> DeleteAsync(HouseholdAccount user, CancellationToken ct) => throw new NotSupportedException();
    public Task AddOrUpdatePasskeyAsync(HouseholdAccount user, UserPasskeyInfo key, CancellationToken ct) => throw new NotSupportedException();
    public Task RemovePasskeyAsync(HouseholdAccount user, byte[] id, CancellationToken ct) => throw new NotSupportedException();
    public void Dispose() { }
}

internal sealed class HouseholdPasskeys(IPasskeyHandler<HouseholdAccount> handler, IMemoryCache cache)
{
    private const string Cookie = "fs_challenge";
    private sealed record Challenge(string State, bool Enroll, Guid Revision)
    {
        public int Consumed;
    }

    public async Task<string> BeginAsync(HttpContext context, BrowserSettings settings, bool enroll)
    {
        string json;
        string? state;
        if (enroll)
        {
            var options = await handler.MakeCreationOptionsAsync(new PasskeyUserEntity
            {
                Id = HouseholdAccount.Id, Name = "household", DisplayName = "FrostStream household"
            }, context);
            json = options.CreationOptionsJson;
            state = options.AttestationState;
        }
        else
        {
            var options = await handler.MakeRequestOptionsAsync(HouseholdAccount.Instance, context);
            json = options.RequestOptionsJson;
            state = options.AssertionState;
        }
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var ttl = TimeSpan.FromMinutes(3);
        cache.Set(id, new Challenge(state ?? throw new InvalidOperationException("Missing WebAuthn state."), enroll, settings.Revision), ttl);
        context.Response.Cookies.Append(Cookie, id, new CookieOptions
        {
            HttpOnly = true, Secure = context.Request.IsHttps, SameSite = SameSiteMode.Strict, Path = "/api/auth", MaxAge = ttl
        });
        return json;
    }

    public async Task<UserPasskeyInfo?> FinishAsync(HttpContext context, BrowserSettings settings, bool enroll, string json)
    {
        if (context.Request.Cookies[Cookie] is not { } id ||
            !cache.TryGetValue<Challenge>(id, out var challenge) || challenge == null ||
            challenge.Enroll != enroll || challenge.Revision != settings.Revision ||
            Interlocked.Exchange(ref challenge.Consumed, 1) != 0) return null;
        cache.Remove(id);
        if (enroll)
        {
            var result = await handler.PerformAttestationAsync(new()
            {
                HttpContext = context, CredentialJson = json, AttestationState = challenge.State
            });
            return result.Succeeded ? result.Passkey : null;
        }
        var assertion = await handler.PerformAssertionAsync(new()
        {
            HttpContext = context, CredentialJson = json, AssertionState = challenge.State
        });
        return assertion.Succeeded ? assertion.Passkey : null;
    }
}
