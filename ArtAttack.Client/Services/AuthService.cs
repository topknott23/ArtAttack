using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ArtAttack.Shared.Models;
using Microsoft.JSInterop;

namespace ArtAttack.Client.Services;

public class AuthService
{
    private readonly HttpClient _http;
    private readonly IJSRuntime _js;
    private const string StorageKey = "artattack_auth_session";

    public AuthResponse? CurrentUser { get; private set; }
    public bool IsAuthenticated => CurrentUser is not null && !string.IsNullOrEmpty(CurrentUser.Token);
    public bool IsInitialized { get; private set; }

    public event Action? OnAuthStateChanged;

    public AuthService(HttpClient http, IJSRuntime js)
    {
        _http = http;
        _js = js;
    }

    public async Task InitializeAsync()
    {
        if (IsInitialized) return;
        try
        {
            var json = await _js.InvokeAsync<string?>("artAttackWebGL.storageGet", StorageKey);
            if (!string.IsNullOrWhiteSpace(json))
            {
                var saved = JsonSerializer.Deserialize<AuthResponse>(json);
                if (saved is not null && !string.IsNullOrWhiteSpace(saved.Token))
                {
                    CurrentUser = saved;
                    ApplyAuthHeader(saved.Token);
                    await RefreshProfileAsync();
                }
            }
        }
        catch
        {
            await LogoutAsync();
        }
        finally
        {
            IsInitialized = true;
            OnAuthStateChanged?.Invoke();
        }
    }

    public async Task<(bool Ok, string? Error)> RegisterAsync(string username, string password)
    {
        var resp = await _http.PostAsJsonAsync("api/auth/register", new RegisterRequest(username, password));
        if (!resp.IsSuccessStatusCode)
        {
            var err = await TryReadErrorAsync(resp) ?? "Registration failed.";
            return (false, err);
        }

        var auth = await resp.Content.ReadFromJsonAsync<AuthResponse>();
        if (auth is null) return (false, "Invalid server response.");

        await SetSessionAsync(auth);
        return (true, null);
    }

    public async Task<(bool Ok, string? Error)> LoginAsync(string username, string password)
    {
        var resp = await _http.PostAsJsonAsync("api/auth/login", new LoginRequest(username, password));
        if (!resp.IsSuccessStatusCode)
            return (false, "Invalid username or password.");

        var auth = await resp.Content.ReadFromJsonAsync<AuthResponse>();
        if (auth is null) return (false, "Invalid server response.");

        await SetSessionAsync(auth);
        return (true, null);
    }

    public async Task<UserProfileDto?> RefreshProfileAsync()
    {
        if (!IsAuthenticated) return null;
        var resp = await _http.GetAsync("api/auth/me");
        if (!resp.IsSuccessStatusCode)
        {
            if (resp.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                await LogoutAsync();
            return null;
        }

        var profile = await resp.Content.ReadFromJsonAsync<UserProfileDto>();
        if (profile is not null && CurrentUser is not null)
        {
            CurrentUser = CurrentUser with
            {
                Credits = profile.Credits,
                TotalWins = profile.TotalWins
            };
            await PersistSessionAsync(CurrentUser);
            OnAuthStateChanged?.Invoke();
        }
        return profile;
    }

    public async Task UpdateCreditsAsync(int newCredits)
    {
        if (CurrentUser is null) return;
        CurrentUser = CurrentUser with { Credits = newCredits };
        await PersistSessionAsync(CurrentUser);
        OnAuthStateChanged?.Invoke();
    }

    public async Task LogoutAsync()
    {
        CurrentUser = null;
        _http.DefaultRequestHeaders.Authorization = null;
        try { await _js.InvokeVoidAsync("artAttackWebGL.storageRemove", StorageKey); } catch { }
        OnAuthStateChanged?.Invoke();
    }

    private async Task SetSessionAsync(AuthResponse auth)
    {
        CurrentUser = auth;
        ApplyAuthHeader(auth.Token);
        await PersistSessionAsync(auth);
        OnAuthStateChanged?.Invoke();
    }

    private void ApplyAuthHeader(string token)
    {
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    private async Task PersistSessionAsync(AuthResponse auth)
    {
        var json = JsonSerializer.Serialize(auth);
        await _js.InvokeVoidAsync("artAttackWebGL.storageSet", StorageKey, json);
    }

    private static async Task<string?> TryReadErrorAsync(HttpResponseMessage resp)
    {
        try
        {
            var doc = await resp.Content.ReadFromJsonAsync<JsonElement>();
            if (doc.TryGetProperty("error", out var err))
                return err.GetString();
        }
        catch { }
        return null;
    }
}
