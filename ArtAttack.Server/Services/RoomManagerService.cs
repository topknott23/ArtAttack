using System.Collections.Concurrent;
using System.Text.Json;
using ArtAttack.Server.Data;
using ArtAttack.Server.Data.Entities;
using ArtAttack.Server.Hubs;
using ArtAttack.Shared.Models;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace ArtAttack.Server.Services;

public class RoomManagerService
{
    private readonly ConcurrentDictionary<string, GameRoom> _rooms = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (Guid UserId, string RoomCode)> _connections = new();
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IHubContext<GameHub> _hubContext;
    private readonly ILogger<RoomManagerService> _logger;

    private const int WinnerPoints = 25;
    private const int RunnerUpPoints = 10;
    private const int ParticipationPoints = 5;

    public RoomManagerService(
        IServiceScopeFactory scopeFactory,
        IHubContext<GameHub> hubContext,
        ILogger<RoomManagerService> logger)
    {
        _scopeFactory = scopeFactory;
        _hubContext = hubContext;
        _logger = logger;
    }

    public List<RoomSummaryDto> GetLobbyRooms()
    {
        var list = new List<RoomSummaryDto>();
        foreach (var room in _rooms.Values)
        {
            lock (room.SyncLock)
            {
                list.Add(room.ToSummary());
            }
        }
        return list.OrderByDescending(r => r.Phase == RoomPhase.Waiting)
                   .ThenByDescending(r => r.CurrentPlayers)
                   .ToList();
    }

    public async Task<RoomActionResult> CreateRoomAsync(
        Guid userId,
        string username,
        string connectionId,
        CreateRoomRequest req)
    {
        var maxPlayers = Math.Clamp(req.MaxPlayers, 2, 16);
        var totalRounds = Math.Clamp(req.TotalRounds, 1, 12);
        var drawSeconds = Math.Clamp(req.DrawSeconds, 30, 300);
        var voteSeconds = Math.Clamp(req.VoteSeconds, 15, 120);
        var roomName = string.IsNullOrWhiteSpace(req.Name) ? $"{username}'s Room" : req.Name.Trim();
        if (roomName.Length > 48) roomName = roomName[..48];

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ArtAttackDbContext>();
        var user = await db.Users.FindAsync(userId);
        if (user is null) return RoomActionResult.Fail("User account not found.");

        await LeaveCurrentRoomAsync(connectionId);

        var code = GenerateRoomCode();
        var room = new GameRoom
        {
            RoomCode = code,
            Name = roomName,
            HostUserId = userId,
            MaxPlayers = maxPlayers,
            TotalRounds = totalRounds,
            DrawSeconds = drawSeconds,
            VoteSeconds = voteSeconds,
            ThemeMode = req.ThemeMode,
            FixedCategoryId = req.FixedCategoryId,
            Phase = RoomPhase.Waiting
        };

        room.Participants.Add(new RoomParticipant
        {
            UserId = userId,
            Username = user.Username,
            ConnectionId = connectionId,
            JoinOrder = room.NextJoinOrder++
        });

        _rooms[code] = room;
        _connections[connectionId] = (userId, code);

        await _hubContext.Groups.AddToGroupAsync(connectionId, GroupName(code));
        await BroadcastLobbyUpdatedAsync();

        RoomStateDto state;
        lock (room.SyncLock) state = room.ToStateDto();
        return RoomActionResult.Ok(state);
    }

    public async Task<RoomActionResult> JoinRoomAsync(
        Guid userId,
        string username,
        string connectionId,
        string roomCode)
    {
        if (string.IsNullOrWhiteSpace(roomCode))
            return RoomActionResult.Fail("Room code is required.");

        roomCode = roomCode.Trim().ToUpperInvariant();
        if (!_rooms.TryGetValue(roomCode, out var room))
            return RoomActionResult.Fail($"Room '{roomCode}' was not found.");

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ArtAttackDbContext>();
        var user = await db.Users.FindAsync(userId);
        if (user is null) return RoomActionResult.Fail("User account not found.");

        if (_connections.TryGetValue(connectionId, out var prev) &&
            !prev.RoomCode.Equals(roomCode, StringComparison.OrdinalIgnoreCase))
        {
            await LeaveCurrentRoomAsync(connectionId);
        }

        RoomStateDto state;
        lock (room.SyncLock)
        {
            var existing = room.Participants.FirstOrDefault(p => p.UserId == userId);
            if (existing is not null)
            {
                existing.ConnectionId = connectionId;
                state = room.ToStateDto();
            }
            else
            {
                if (room.Participants.Count >= room.MaxPlayers)
                    return RoomActionResult.Fail("This room is full.");

                room.Participants.Add(new RoomParticipant
                {
                    UserId = userId,
                    Username = user.Username,
                    ConnectionId = connectionId,
                    JoinOrder = room.NextJoinOrder++
                });

                state = room.ToStateDto();
            }
        }

        _connections[connectionId] = (userId, roomCode);
        await _hubContext.Groups.AddToGroupAsync(connectionId, GroupName(roomCode));
        await BroadcastRoomStateAsync(room);
        await BroadcastLobbyUpdatedAsync();

        return RoomActionResult.Ok(state);
    }

    public async Task<RoomActionResult> SyncRoomStateAsync(Guid userId, string connectionId, string roomCode)
    {
        if (string.IsNullOrWhiteSpace(roomCode))
            return RoomActionResult.Fail("Room code is required.");

        roomCode = roomCode.Trim().ToUpperInvariant();
        if (!_rooms.TryGetValue(roomCode, out var room))
            return RoomActionResult.Fail("Room not found.");

        RoomStateDto state;
        bool isMember;
        lock (room.SyncLock)
        {
            var participant = room.Participants.FirstOrDefault(p => p.UserId == userId);
            isMember = participant is not null;
            if (participant is not null)
                participant.ConnectionId = connectionId;
            state = room.ToStateDto();
        }

        if (isMember)
        {
            _connections[connectionId] = (userId, roomCode);
            await _hubContext.Groups.AddToGroupAsync(connectionId, GroupName(roomCode));
        }

        return RoomActionResult.Ok(state);
    }

    public async Task<RoomActionResult> StartNextRoundAsync(Guid requesterId, string roomCode)
    {
        if (!_rooms.TryGetValue(roomCode.Trim().ToUpperInvariant(), out var room))
            return RoomActionResult.Fail("Room not found.");

        List<Guid> allPlayerIds;
        int? fixedCategoryId;
        ThemeDistributionMode themeMode;

        lock (room.SyncLock)
        {
            if (room.HostUserId != requesterId)
                return RoomActionResult.Fail("Only the room host can start rounds.");

            if (room.Phase == RoomPhase.Drawing || room.Phase == RoomPhase.Voting)
                return RoomActionResult.Fail("A round is currently in progress.");

            if (room.Participants.Count < 2)
                return RoomActionResult.Fail("Need at least 2 players to start a live room (tip: open a second tab to test solo, or try Quick Draw!).");

            // If previous match finished, start a fresh match cleanly
            if (room.RoundNumber >= room.TotalRounds)
            {
                room.RoundNumber = 0;
                foreach (var p in room.Participants)
                    p.MatchPoints = 0;
            }

            allPlayerIds = room.Participants.Select(p => p.UserId).ToList();
            fixedCategoryId = room.FixedCategoryId;
            themeMode = room.ThemeMode;
        }

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ArtAttackDbContext>();

        var categoriesQuery = db.Categories.Include(c => c.Themes).AsQueryable();
        if (fixedCategoryId.HasValue)
            categoriesQuery = categoriesQuery.Where(c => c.Id == fixedCategoryId.Value);

        var categories = await categoriesQuery.ToListAsync();
        if (categories.Count == 0)
            categories = await db.Categories.Include(c => c.Themes).ToListAsync();

        var selectedCategory = categories[Random.Shared.Next(categories.Count)];
        var shuffledPrompts = selectedCategory.Themes
            .Select(t => t.Prompt)
            .OrderBy(_ => Random.Shared.Next())
            .ToList();
        if (shuffledPrompts.Count == 0)
            shuffledPrompts.Add("Draw something unforgettable.");

        var sharedPrompt = shuffledPrompts[0];

        var dbPlayers = await db.Users.Where(u => allPlayerIds.Contains(u.Id)).ToListAsync();
        foreach (var u in dbPlayers)
            u.TotalMatchesDrawn += 1;
        await db.SaveChangesAsync();

        RoomStateDto state;
        lock (room.SyncLock)
        {
            room.RoundNumber++;
            room.Phase = RoomPhase.Drawing;
            room.PhaseEndsAtUtc = DateTime.UtcNow.AddSeconds(room.DrawSeconds);
            room.CategoryId = selectedCategory.Id;
            room.CategoryName = selectedCategory.Name;
            room.ThemePrompt = themeMode == ThemeDistributionMode.SharedTheme
                ? sharedPrompt
                : $"Individual randomized themes ({selectedCategory.Name})";
            room.LastResult = null;
            room.Votes.Clear();
            room.Canvases.Clear();

            int promptIdx = 0;
            foreach (var p in room.Participants)
            {
                p.HasVoted = false;
                p.AssignedPrompt = themeMode == ThemeDistributionMode.SharedTheme
                    ? sharedPrompt
                    : shuffledPrompts[promptIdx++ % shuffledPrompts.Count];

                room.Canvases[p.UserId] = new CanvasSnapshot
                {
                    DrawerId = p.UserId,
                    DisplayName = p.Username,
                    BackgroundHex = "#FFFFFF",
                    Strokes = new List<DrawingStroke>()
                };
            }

            room.VotingOrder = room.Canvases.Keys.OrderBy(_ => Random.Shared.Next()).ToList();
            state = room.ToStateDto();
        }

        await BroadcastRoomStateAsync(room);
        await BroadcastLobbyUpdatedAsync();
        return RoomActionResult.Ok(state);
    }

    public async Task<RoomActionResult> EndDrawingEarlyAsync(Guid requesterId, string roomCode)
    {
        if (!_rooms.TryGetValue(roomCode.Trim().ToUpperInvariant(), out var room))
            return RoomActionResult.Fail("Room not found.");

        lock (room.SyncLock)
        {
            if (room.HostUserId != requesterId)
                return RoomActionResult.Fail("Only the host can end drawing early.");
            if (room.Phase != RoomPhase.Drawing)
                return RoomActionResult.Fail("Room is not in the Drawing phase.");

            TransitionToVotingLocked(room);
        }

        await BroadcastRoomStateAsync(room);
        await BroadcastLobbyUpdatedAsync();

        RoomStateDto state;
        lock (room.SyncLock) state = room.ToStateDto();
        return RoomActionResult.Ok(state);
    }

    public async Task<RoomActionResult> ReturnToLobbyAsync(Guid requesterId, string roomCode)
    {
        if (!_rooms.TryGetValue(roomCode.Trim().ToUpperInvariant(), out var room))
            return RoomActionResult.Fail("Room not found.");

        RoomStateDto state;
        lock (room.SyncLock)
        {
            if (room.HostUserId != requesterId)
                return RoomActionResult.Fail("Only the host can return to the lobby.");

            room.Phase = RoomPhase.Waiting;
            room.PhaseEndsAtUtc = null;
            room.CategoryId = null;
            room.CategoryName = null;
            room.ThemePrompt = null;
            room.Votes.Clear();
            room.Canvases.Clear();
            room.LastResult = null;
            room.RoundNumber = 0;

            foreach (var p in room.Participants)
            {
                p.HasVoted = false;
                p.MatchPoints = 0;
                p.AssignedPrompt = null;
            }

            state = room.ToStateDto();
        }

        await BroadcastRoomStateAsync(room);
        await BroadcastLobbyUpdatedAsync();
        return RoomActionResult.Ok(state);
    }

    public async Task AddStrokeAsync(Guid userId, string roomCode, DrawingStroke stroke)
    {
        if (!_rooms.TryGetValue(roomCode.Trim().ToUpperInvariant(), out var room)) return;

        bool accepted = false;
        lock (room.SyncLock)
        {
            if (room.Phase == RoomPhase.Drawing && room.Canvases.TryGetValue(userId, out var canvas))
            {
                if (stroke.Points.Count > 0 && canvas.Strokes.Count < 800)
                {
                    canvas.Strokes.Add(stroke);
                    accepted = true;
                }
            }
        }

        if (accepted)
        {
            await _hubContext.Clients.Group(GroupName(roomCode))
                .SendAsync("StrokeAdded", userId, stroke);
        }
    }

    public async Task UndoStrokeAsync(Guid userId, string roomCode)
    {
        if (!_rooms.TryGetValue(roomCode.Trim().ToUpperInvariant(), out var room)) return;

        CanvasSnapshot? updated = null;
        lock (room.SyncLock)
        {
            if (room.Phase == RoomPhase.Drawing && room.Canvases.TryGetValue(userId, out var canvas))
            {
                if (canvas.Strokes.Count > 0)
                {
                    canvas.Strokes.RemoveAt(canvas.Strokes.Count - 1);
                    updated = CloneCanvas(canvas);
                }
            }
        }

        if (updated is not null)
        {
            await _hubContext.Clients.Group(GroupName(roomCode))
                .SendAsync("CanvasReplaced", userId, updated);
        }
    }

    public async Task ClearCanvasAsync(Guid userId, string roomCode)
    {
        if (!_rooms.TryGetValue(roomCode.Trim().ToUpperInvariant(), out var room)) return;

        CanvasSnapshot? updated = null;
        lock (room.SyncLock)
        {
            if (room.Phase == RoomPhase.Drawing && room.Canvases.TryGetValue(userId, out var canvas))
            {
                canvas.Strokes.Clear();
                updated = CloneCanvas(canvas);
            }
        }

        if (updated is not null)
        {
            await _hubContext.Clients.Group(GroupName(roomCode))
                .SendAsync("CanvasReplaced", userId, updated);
        }
    }

    public async Task SetCanvasBackgroundAsync(Guid userId, string roomCode, string colorHex)
    {
        if (!_rooms.TryGetValue(roomCode.Trim().ToUpperInvariant(), out var room)) return;

        CanvasSnapshot? updated = null;
        lock (room.SyncLock)
        {
            if (room.Phase == RoomPhase.Drawing && room.Canvases.TryGetValue(userId, out var canvas))
            {
                canvas.BackgroundHex = colorHex;
                updated = CloneCanvas(canvas);
            }
        }

        if (updated is not null)
        {
            await _hubContext.Clients.Group(GroupName(roomCode))
                .SendAsync("CanvasReplaced", userId, updated);
        }
    }

    public async Task<RoomActionResult> CastVoteAsync(Guid voterUserId, string roomCode, Guid targetDrawerId)
    {
        if (!_rooms.TryGetValue(roomCode.Trim().ToUpperInvariant(), out var room))
            return RoomActionResult.Fail("Room not found.");

        bool allVoted = false;

        lock (room.SyncLock)
        {
            if (room.Phase != RoomPhase.Voting)
                return RoomActionResult.Fail("Voting is not currently open.");

            var voter = room.Participants.FirstOrDefault(p => p.UserId == voterUserId);
            if (voter is null)
                return RoomActionResult.Fail("You are not in this room.");

            if (voter.HasVoted)
                return RoomActionResult.Fail("You already voted in this round.");

            if (targetDrawerId == voterUserId)
                return RoomActionResult.Fail("You cannot vote for your own drawing.");

            if (!room.Canvases.ContainsKey(targetDrawerId))
                return RoomActionResult.Fail("Selected artwork was not found.");

            room.Votes[voterUserId] = targetDrawerId;
            voter.HasVoted = true;

            allVoted = room.Participants.Count > 0 && room.Participants.All(p => p.HasVoted);
        }

        using (var scope = _scopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ArtAttackDbContext>();
            var user = await db.Users.FindAsync(voterUserId);
            if (user is not null)
            {
                user.TotalVotesCast += 1;
                await db.SaveChangesAsync();
            }
        }

        if (allVoted)
            await FinalizeRoundAsync(room);
        else
            await BroadcastRoomStateAsync(room);

        RoomStateDto state;
        lock (room.SyncLock) state = room.ToStateDto();
        return RoomActionResult.Ok(state);
    }

    public async Task LeaveCurrentRoomAsync(string connectionId)
    {
        if (!_connections.TryRemove(connectionId, out var info)) return;
        if (!_rooms.TryGetValue(info.RoomCode, out var room)) return;

        bool removeRoom = false;
        bool changed = false;
        lock (room.SyncLock)
        {
            // Only remove if this exact connection is still the participant's active connection
            // (prevents a stale dropped socket from kicking a freshly reconnected player).
            var removed = room.Participants.RemoveAll(p => p.ConnectionId == connectionId);
            changed = removed > 0;
            if (room.Participants.Count == 0)
            {
                removeRoom = true;
            }
            else if (changed && room.HostUserId == info.UserId)
            {
                room.HostUserId = room.Participants[0].UserId;
            }
        }

        await _hubContext.Groups.RemoveFromGroupAsync(connectionId, GroupName(info.RoomCode));

        if (removeRoom)
            _rooms.TryRemove(info.RoomCode, out _);
        else if (changed)
            await BroadcastRoomStateAsync(room);

        if (changed || removeRoom)
            await BroadcastLobbyUpdatedAsync();
    }

    public async Task TickAllRoomsAsync()
    {
        var now = DateTime.UtcNow;
        var roomsToBroadcastFull = new List<GameRoom>();
        var roomsToTickOnly = new List<GameRoom>();
        var roomsToFinalize = new List<GameRoom>();
        bool lobbyChanged = false;

        foreach (var room in _rooms.Values)
        {
            lock (room.SyncLock)
            {
                if (room.Phase == RoomPhase.Drawing && room.PhaseEndsAtUtc.HasValue)
                {
                    if (now >= room.PhaseEndsAtUtc.Value)
                    {
                        TransitionToVotingLocked(room);
                        roomsToBroadcastFull.Add(room);
                        lobbyChanged = true;
                    }
                    else
                    {
                        roomsToTickOnly.Add(room);
                    }
                }
                else if (room.Phase == RoomPhase.Voting && room.PhaseEndsAtUtc.HasValue)
                {
                    if (now >= room.PhaseEndsAtUtc.Value)
                    {
                        roomsToFinalize.Add(room);
                        lobbyChanged = true;
                    }
                    else
                    {
                        roomsToTickOnly.Add(room);
                    }
                }
            }
        }

        foreach (var room in roomsToBroadcastFull)
            await BroadcastRoomStateAsync(room);

        foreach (var room in roomsToTickOnly)
        {
            int secs;
            RoomPhase phase;
            lock (room.SyncLock)
            {
                secs = room.GetSecondsRemaining();
                phase = room.Phase;
            }
            await _hubContext.Clients.Group(GroupName(room.RoomCode))
                .SendAsync("TimerTick", phase, secs);
        }

        foreach (var room in roomsToFinalize)
            await FinalizeRoundAsync(room);

        if (lobbyChanged)
            await BroadcastLobbyUpdatedAsync();
    }

    private void TransitionToVotingLocked(GameRoom room)
    {
        room.Phase = RoomPhase.Voting;
        room.PhaseEndsAtUtc = DateTime.UtcNow.AddSeconds(room.VoteSeconds);
        room.Votes.Clear();
        foreach (var p in room.Participants)
            p.HasVoted = false;
    }

    private async Task FinalizeRoundAsync(GameRoom room)
    {
        int categoryId;
        string categoryName;
        string themePrompt;
        string roomCode;
        string roomName;
        int totalVoters;
        bool isFinalRound;
        Dictionary<Guid, CanvasSnapshot> canvases;
        Dictionary<Guid, string> promptsByUser;
        Dictionary<Guid, int> voteCounts;

        lock (room.SyncLock)
        {
            if (room.Phase != RoomPhase.Voting) return;

            room.Phase = RoomPhase.Results;
            room.PhaseEndsAtUtc = null;

            categoryId = room.CategoryId ?? 1;
            categoryName = room.CategoryName ?? "General";
            themePrompt = room.ThemePrompt ?? "";
            roomCode = room.RoomCode;
            roomName = room.Name;
            totalVoters = room.Votes.Count;
            isFinalRound = room.RoundNumber >= room.TotalRounds;

            canvases = room.Canvases.ToDictionary(kv => kv.Key, kv => CloneCanvas(kv.Value));
            promptsByUser = room.Participants.ToDictionary(p => p.UserId, p => p.AssignedPrompt ?? themePrompt);
            voteCounts = room.Canvases.Keys.ToDictionary(id => id, _ => 0);
            foreach (var votedDrawerId in room.Votes.Values)
            {
                if (voteCounts.ContainsKey(votedDrawerId))
                    voteCounts[votedDrawerId]++;
            }
        }

        var ordered = canvases.Values
            .OrderByDescending(c => voteCounts.GetValueOrDefault(c.DrawerId))
            .ThenByDescending(c => c.Strokes.Count)
            .ToList();

        int topVotes = ordered.Count > 0 ? voteCounts.GetValueOrDefault(ordered[0].DrawerId) : 0;
        var rankings = new List<SubmissionResultDto>();

        for (int i = 0; i < ordered.Count; i++)
        {
            var canvas = ordered[i];
            int votes = voteCounts.GetValueOrDefault(canvas.DrawerId);
            bool isWinner = (topVotes > 0 && votes == topVotes) || (topVotes == 0 && i == 0);
            int rank = isWinner ? 1 : i + 1;
            int points = rank == 1 ? WinnerPoints : (rank == 2 ? RunnerUpPoints : ParticipationPoints);

            rankings.Add(new SubmissionResultDto
            {
                DrawerId = canvas.DrawerId,
                DrawerName = canvas.DisplayName,
                PromptDrawn = promptsByUser.GetValueOrDefault(canvas.DrawerId, themePrompt),
                Votes = votes,
                Rank = rank,
                IsWinner = isWinner,
                PointsEarned = points,
                Canvas = canvas
            });
        }

        List<MatchStandingDto> standings;
        lock (room.SyncLock)
        {
            foreach (var r in rankings)
            {
                var p = room.Participants.FirstOrDefault(x => x.UserId == r.DrawerId);
                if (p is not null) p.MatchPoints += r.PointsEarned;
            }

            standings = room.Participants
                .OrderByDescending(p => p.MatchPoints)
                .ThenBy(p => p.JoinOrder)
                .Select((p, idx) => new MatchStandingDto
                {
                    Rank = idx + 1,
                    UserId = p.UserId,
                    Username = p.Username,
                    MatchPoints = p.MatchPoints
                })
                .ToList();
        }

        var matchId = Guid.NewGuid();
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ArtAttackDbContext>();

            var primaryWinner = rankings.FirstOrDefault(r => r.IsWinner);
            var matchRecord = new MatchRecord
            {
                Id = matchId,
                RoomCode = roomCode,
                RoomName = roomName,
                CategoryId = categoryId,
                ThemePrompt = primaryWinner?.PromptDrawn ?? themePrompt,
                WinnerUserId = primaryWinner?.DrawerId,
                WinnerVotes = primaryWinner?.Votes ?? 0,
                TotalDrawers = rankings.Count,
                TotalVoters = totalVoters,
                CompletedAtUtc = DateTime.UtcNow
            };

            foreach (var r in rankings)
            {
                matchRecord.Submissions.Add(new MatchSubmission
                {
                    MatchId = matchId,
                    UserId = r.DrawerId,
                    VotesReceived = r.Votes,
                    Rank = r.Rank,
                    PointsEarned = r.PointsEarned,
                    StrokesJson = JsonSerializer.Serialize(r.Canvas.Strokes)
                });

                var lbEntry = await db.CategoryLeaderboards
                    .FirstOrDefaultAsync(e => e.CategoryId == categoryId && e.UserId == r.DrawerId);

                if (lbEntry is null)
                {
                    lbEntry = new CategoryLeaderboardEntry
                    {
                        CategoryId = categoryId,
                        UserId = r.DrawerId,
                        Points = r.PointsEarned,
                        Wins = r.IsWinner ? 1 : 0,
                        MatchesPlayed = 1,
                        UpdatedAtUtc = DateTime.UtcNow
                    };
                    db.CategoryLeaderboards.Add(lbEntry);
                }
                else
                {
                    lbEntry.Points += r.PointsEarned;
                    if (r.IsWinner) lbEntry.Wins += 1;
                    lbEntry.MatchesPlayed += 1;
                    lbEntry.UpdatedAtUtc = DateTime.UtcNow;
                }

                if (r.IsWinner)
                {
                    var winnerUser = await db.Users.FindAsync(r.DrawerId);
                    if (winnerUser is not null)
                        winnerUser.TotalWins += 1;
                }
            }

            db.Matches.Add(matchRecord);
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to persist round results to Supabase for room {RoomCode}", roomCode);
        }

        var resultDto = new RoundResultDto
        {
            MatchId = matchId,
            CategoryId = categoryId,
            CategoryName = categoryName,
            ThemePrompt = themePrompt,
            Rankings = rankings,
            MatchStandings = standings,
            WinnerPointsAwarded = WinnerPoints,
            IsFinalRound = isFinalRound
        };

        lock (room.SyncLock)
        {
            room.LastResult = resultDto;
        }

        await BroadcastRoomStateAsync(room);
        await BroadcastLobbyUpdatedAsync();
    }

    private async Task BroadcastRoomStateAsync(GameRoom room)
    {
        RoomStateDto dto;
        lock (room.SyncLock) dto = room.ToStateDto();
        await _hubContext.Clients.Group(GroupName(room.RoomCode))
            .SendAsync("RoomStateUpdated", dto);
    }

    private async Task BroadcastLobbyUpdatedAsync()
    {
        var rooms = GetLobbyRooms();
        await _hubContext.Clients.All.SendAsync("LobbyUpdated", rooms);
    }

    private static string GroupName(string roomCode) => $"room:{roomCode.ToUpperInvariant()}";

    private string GenerateRoomCode()
    {
        const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        for (int attempt = 0; attempt < 20; attempt++)
        {
            var code = new string(Enumerable.Range(0, 6)
                .Select(_ => chars[Random.Shared.Next(chars.Length)])
                .ToArray());
            if (!_rooms.ContainsKey(code)) return code;
        }
        return Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
    }

    private static CanvasSnapshot CloneCanvas(CanvasSnapshot src) => new()
    {
        DrawerId = src.DrawerId,
        DisplayName = src.DisplayName,
        BackgroundHex = src.BackgroundHex,
        Strokes = src.Strokes.Select(s => new DrawingStroke
        {
            StrokeId = s.StrokeId,
            ColorHex = s.ColorHex,
            BrushSize = s.BrushSize,
            IsEraser = s.IsEraser,
            Points = s.Points.Select(pt => new StrokePoint(pt.X, pt.Y)).ToList()
        }).ToList()
    };

    private class RoomParticipant
    {
        public Guid UserId { get; set; }
        public string Username { get; set; } = string.Empty;
        public string ConnectionId { get; set; } = string.Empty;
        public bool HasVoted { get; set; }
        public int JoinOrder { get; set; }
        public int MatchPoints { get; set; }
        public string? AssignedPrompt { get; set; }
    }

    private class GameRoom
    {
        public object SyncLock { get; } = new();
        public string RoomCode { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public Guid HostUserId { get; set; }
        public RoomPhase Phase { get; set; } = RoomPhase.Waiting;
        public int MaxPlayers { get; set; } = 8;
        public int TotalRounds { get; set; } = 3;
        public int DrawSeconds { get; set; } = 90;
        public int VoteSeconds { get; set; } = 30;
        public ThemeDistributionMode ThemeMode { get; set; } = ThemeDistributionMode.SharedTheme;
        public int RoundNumber { get; set; }
        public int NextJoinOrder { get; set; }
        public int? FixedCategoryId { get; set; }
        public int? CategoryId { get; set; }
        public string? CategoryName { get; set; }
        public string? ThemePrompt { get; set; }
        public DateTime? PhaseEndsAtUtc { get; set; }
        public List<RoomParticipant> Participants { get; } = new();
        public Dictionary<Guid, CanvasSnapshot> Canvases { get; } = new();
        public List<Guid> VotingOrder { get; set; } = new();
        public Dictionary<Guid, Guid> Votes { get; } = new();
        public RoundResultDto? LastResult { get; set; }

        public int GetSecondsRemaining()
        {
            if (!PhaseEndsAtUtc.HasValue) return 0;
            var diff = (int)Math.Ceiling((PhaseEndsAtUtc.Value - DateTime.UtcNow).TotalSeconds);
            return Math.Max(0, diff);
        }

        public RoomSummaryDto ToSummary() => new()
        {
            RoomCode = RoomCode,
            Name = Name,
            HostName = Participants.FirstOrDefault(p => p.UserId == HostUserId)?.Username ?? "Host",
            Phase = Phase,
            CurrentPlayers = Participants.Count,
            MaxPlayers = MaxPlayers,
            CurrentRound = RoundNumber,
            TotalRounds = TotalRounds,
            DrawSeconds = DrawSeconds,
            ThemeMode = ThemeMode,
            CategoryName = CategoryName
        };

        public RoomStateDto ToStateDto()
        {
            var canvasesList = new List<CanvasSnapshot>();

            if (Phase == RoomPhase.Voting)
            {
                int idx = 1;
                foreach (var drawerId in VotingOrder)
                {
                    if (Canvases.TryGetValue(drawerId, out var c))
                    {
                        var anon = CloneCanvas(c);
                        var prompt = Participants.FirstOrDefault(p => p.UserId == drawerId)?.AssignedPrompt;
                        anon.DisplayName = ThemeMode == ThemeDistributionMode.IndividualRandomThemes && !string.IsNullOrEmpty(prompt)
                            ? $"Entry #{idx++} — {prompt}"
                            : $"Entry #{idx++}";
                        canvasesList.Add(anon);
                    }
                }
            }
            else
            {
                canvasesList = Canvases.Values.Select(CloneCanvas).ToList();
            }

            return new RoomStateDto
            {
                RoomCode = RoomCode,
                Name = Name,
                HostUserId = HostUserId,
                Phase = Phase,
                MaxPlayers = MaxPlayers,
                TotalRounds = TotalRounds,
                RoundNumber = RoundNumber,
                IsMatchComplete = Phase == RoomPhase.Results && RoundNumber >= TotalRounds,
                DrawSeconds = DrawSeconds,
                VoteSeconds = VoteSeconds,
                SecondsRemaining = GetSecondsRemaining(),
                ThemeMode = ThemeMode,
                FixedCategoryId = FixedCategoryId,
                CategoryId = CategoryId,
                CategoryName = CategoryName,
                ThemePrompt = ThemePrompt,
                Participants = Participants.Select(p => new RoomParticipantDto
                {
                    UserId = p.UserId,
                    Username = p.Username,
                    HasVoted = p.HasVoted,
                    IsHost = p.UserId == HostUserId,
                    MatchPoints = p.MatchPoints,
                    AssignedPrompt = p.AssignedPrompt
                }).ToList(),
                Canvases = canvasesList,
                LastResult = LastResult
            };
        }
    }
}
