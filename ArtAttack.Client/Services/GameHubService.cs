using ArtAttack.Shared.Models;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.SignalR.Client;

namespace ArtAttack.Client.Services;

public class GameHubService : IAsyncDisposable
{
    private readonly NavigationManager _nav;
    private readonly AuthService _auth;
    private HubConnection? _hub;
    private string? _connectedToken;

    public bool IsConnected => _hub?.State == HubConnectionState.Connected;
    public List<RoomSummaryDto> LobbyRooms { get; private set; } = new();
    public RoomStateDto? CurrentRoom { get; private set; }

    public event Action<List<RoomSummaryDto>>? OnLobbyUpdated;
    public event Action<RoomStateDto>? OnRoomStateUpdated;
    public event Action<Guid, DrawingStroke>? OnStrokeAdded;
    public event Action<Guid, CanvasSnapshot>? OnCanvasReplaced;
    public event Action<RoomPhase, int>? OnTimerTick;
    public event Action<int>? OnCreditsUpdated;

    public GameHubService(NavigationManager nav, AuthService auth)
    {
        _nav = nav;
        _auth = auth;
    }

    public async Task EnsureConnectedAsync()
    {
        if (!_auth.IsAuthenticated || _auth.CurrentUser is null)
            return;

        if (_hub is not null && _hub.State == HubConnectionState.Connected && _connectedToken == _auth.CurrentUser.Token)
            return;

        await DisconnectAsync();

        var token = _auth.CurrentUser.Token;
        _connectedToken = token;

        _hub = new HubConnectionBuilder()
            .WithUrl(_nav.ToAbsoluteUri("/hubs/game"), options =>
            {
                options.AccessTokenProvider = () => Task.FromResult<string?>(token);
            })
            .WithAutomaticReconnect()
            .Build();

        _hub.On<List<RoomSummaryDto>>("LobbyUpdated", rooms =>
        {
            LobbyRooms = rooms;
            OnLobbyUpdated?.Invoke(rooms);
        });

        _hub.On<RoomStateDto>("RoomStateUpdated", state =>
        {
            CurrentRoom = state;
            OnRoomStateUpdated?.Invoke(state);
        });

        _hub.On<Guid, DrawingStroke>("StrokeAdded", (drawerId, stroke) =>
        {
            if (CurrentRoom is not null)
            {
                var canvas = CurrentRoom.Canvases.FirstOrDefault(c => c.DrawerId == drawerId);
                if (canvas is not null && !canvas.Strokes.Any(s => s.StrokeId == stroke.StrokeId))
                {
                    canvas.Strokes.Add(stroke);
                }
            }
            OnStrokeAdded?.Invoke(drawerId, stroke);
        });

        _hub.On<Guid, CanvasSnapshot>("CanvasReplaced", (drawerId, snapshot) =>
        {
            if (CurrentRoom is not null)
            {
                var idx = CurrentRoom.Canvases.FindIndex(c => c.DrawerId == drawerId);
                if (idx >= 0) CurrentRoom.Canvases[idx] = snapshot;
            }
            OnCanvasReplaced?.Invoke(drawerId, snapshot);
        });

        _hub.On<RoomPhase, int>("TimerTick", (phase, secs) =>
        {
            if (CurrentRoom is not null)
            {
                CurrentRoom.Phase = phase;
                CurrentRoom.SecondsRemaining = secs;
            }
            OnTimerTick?.Invoke(phase, secs);
        });

        _hub.On<int>("CreditsUpdated", async newCredits =>
        {
            await _auth.UpdateCreditsAsync(newCredits);
            OnCreditsUpdated?.Invoke(newCredits);
        });

        await _hub.StartAsync();
        await RefreshLobbyAsync();
    }

    public async Task RefreshLobbyAsync()
    {
        if (!IsConnected || _hub is null) return;
        LobbyRooms = await _hub.InvokeAsync<List<RoomSummaryDto>>("GetLobbyRooms");
        OnLobbyUpdated?.Invoke(LobbyRooms);
    }

    public async Task<RoomActionResult> CreateRoomAsync(CreateRoomRequest req, ParticipantRole role)
    {
        await EnsureConnectedAsync();
        if (_hub is null) return RoomActionResult.Fail("Sign in to create a room.");
        var res = await _hub.InvokeAsync<RoomActionResult>("CreateRoom", req, role);
        await HandleActionResultAsync(res);
        return res;
    }

    public async Task<RoomActionResult> JoinRoomAsync(string roomCode, ParticipantRole role)
    {
        await EnsureConnectedAsync();
        if (_hub is null) return RoomActionResult.Fail("Sign in to join a room.");
        var res = await _hub.InvokeAsync<RoomActionResult>("JoinRoom", roomCode, role);
        await HandleActionResultAsync(res);
        return res;
    }

    public async Task<RoomActionResult> SwitchRoleAsync(string roomCode, ParticipantRole newRole)
    {
        if (_hub is null) return RoomActionResult.Fail("Not connected.");
        var res = await _hub.InvokeAsync<RoomActionResult>("SwitchRole", roomCode, newRole);
        await HandleActionResultAsync(res);
        return res;
    }

    public async Task LeaveRoomAsync()
    {
        if (_hub is not null && IsConnected)
            await _hub.InvokeAsync("LeaveRoom");
        CurrentRoom = null;
    }

    public async Task<RoomActionResult> StartRoundAsync(string roomCode)
    {
        if (_hub is null) return RoomActionResult.Fail("Not connected.");
        var res = await _hub.InvokeAsync<RoomActionResult>("StartRound", roomCode);
        await HandleActionResultAsync(res);
        return res;
    }

    public async Task<RoomActionResult> EndDrawingEarlyAsync(string roomCode)
    {
        if (_hub is null) return RoomActionResult.Fail("Not connected.");
        var res = await _hub.InvokeAsync<RoomActionResult>("EndDrawingEarly", roomCode);
        await HandleActionResultAsync(res);
        return res;
    }

    public async Task<RoomActionResult> NextRoundAsync(string roomCode)
    {
        if (_hub is null) return RoomActionResult.Fail("Not connected.");
        var res = await _hub.InvokeAsync<RoomActionResult>("NextRound", roomCode);
        await HandleActionResultAsync(res);
        return res;
    }

    public async Task SendStrokeAsync(string roomCode, DrawingStroke stroke)
    {
        if (_hub is not null && IsConnected)
            await _hub.SendAsync("SendStroke", roomCode, stroke);
    }

    public async Task UndoStrokeAsync(string roomCode)
    {
        if (_hub is not null && IsConnected)
            await _hub.SendAsync("UndoStroke", roomCode);
    }

    public async Task ClearCanvasAsync(string roomCode)
    {
        if (_hub is not null && IsConnected)
            await _hub.SendAsync("ClearCanvas", roomCode);
    }

    public async Task SetCanvasBackgroundAsync(string roomCode, string hex)
    {
        if (_hub is not null && IsConnected)
            await _hub.SendAsync("SetCanvasBackground", roomCode, hex);
    }

    public async Task<RoomActionResult> CastVoteAsync(string roomCode, Guid drawerId)
    {
        if (_hub is null) return RoomActionResult.Fail("Not connected.");
        var res = await _hub.InvokeAsync<RoomActionResult>("CastVote", roomCode, drawerId);
        await HandleActionResultAsync(res);
        return res;
    }

    private async Task HandleActionResultAsync(RoomActionResult res)
    {
        if (res.Success && res.Room is not null)
        {
            CurrentRoom = res.Room;
            OnRoomStateUpdated?.Invoke(res.Room);
        }
        if (res.UpdatedCredits.HasValue)
        {
            await _auth.UpdateCreditsAsync(res.UpdatedCredits.Value);
        }
    }

    public async Task DisconnectAsync()
    {
        if (_hub is not null)
        {
            try { await _hub.DisposeAsync(); } catch { }
            _hub = null;
        }
        _connectedToken = null;
        CurrentRoom = null;
    }

    public ValueTask DisposeAsync() => new(DisconnectAsync());
}
