using System.Security.Claims;
using ArtAttack.Server.Services;
using ArtAttack.Shared.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace ArtAttack.Server.Hubs;

[Authorize]
public class GameHub : Hub
{
    private readonly RoomManagerService _rooms;

    public GameHub(RoomManagerService rooms)
    {
        _rooms = rooms;
    }

    private (Guid UserId, string Username) GetCurrentUser()
    {
        var idClaim = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier);
        var nameClaim = Context.User?.FindFirstValue(ClaimTypes.Name) ?? "Artist";
        if (!Guid.TryParse(idClaim, out var userId))
            throw new HubException("Invalid authentication token.");
        return (userId, nameClaim);
    }

    public List<RoomSummaryDto> GetLobbyRooms() => _rooms.GetLobbyRooms();

    public Task<RoomActionResult> CreateRoom(CreateRoomRequest request)
    {
        var (userId, username) = GetCurrentUser();
        return _rooms.CreateRoomAsync(userId, username, Context.ConnectionId, request);
    }

    public Task<RoomActionResult> JoinRoom(string roomCode)
    {
        var (userId, username) = GetCurrentUser();
        return _rooms.JoinRoomAsync(userId, username, Context.ConnectionId, roomCode);
    }

    public Task<RoomActionResult> SyncRoomState(string roomCode)
    {
        var (userId, _) = GetCurrentUser();
        return _rooms.SyncRoomStateAsync(userId, Context.ConnectionId, roomCode);
    }

    public Task LeaveRoom() => _rooms.LeaveCurrentRoomAsync(Context.ConnectionId);

    public Task<RoomActionResult> StartNextRound(string roomCode)
    {
        var (userId, _) = GetCurrentUser();
        return _rooms.StartNextRoundAsync(userId, roomCode);
    }

    public Task<RoomActionResult> EndDrawingEarly(string roomCode)
    {
        var (userId, _) = GetCurrentUser();
        return _rooms.EndDrawingEarlyAsync(userId, roomCode);
    }

    public Task<RoomActionResult> ReturnToLobby(string roomCode)
    {
        var (userId, _) = GetCurrentUser();
        return _rooms.ReturnToLobbyAsync(userId, roomCode);
    }

    public Task SendStroke(string roomCode, DrawingStroke stroke)
    {
        var (userId, _) = GetCurrentUser();
        return _rooms.AddStrokeAsync(userId, roomCode, stroke);
    }

    public Task UndoStroke(string roomCode)
    {
        var (userId, _) = GetCurrentUser();
        return _rooms.UndoStrokeAsync(userId, roomCode);
    }

    public Task ClearCanvas(string roomCode)
    {
        var (userId, _) = GetCurrentUser();
        return _rooms.ClearCanvasAsync(userId, roomCode);
    }

    public Task SetCanvasBackground(string roomCode, string colorHex)
    {
        var (userId, _) = GetCurrentUser();
        return _rooms.SetCanvasBackgroundAsync(userId, roomCode, colorHex);
    }

    public Task<RoomActionResult> CastVote(string roomCode, Guid drawerId)
    {
        var (userId, _) = GetCurrentUser();
        return _rooms.CastVoteAsync(userId, roomCode, drawerId);
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        await _rooms.LeaveCurrentRoomAsync(Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }
}
