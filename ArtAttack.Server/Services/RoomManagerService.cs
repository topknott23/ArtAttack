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
    private const int VoterCreditReward = 1;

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
                   .ThenByDescending(r => r.CurrentDrawers + r.CurrentVoters)
                   .ToList();
    }

    public async Task<RoomActionResult> CreateRoomAsync(
        Guid userId,
        string username,
        string connectionId,
        CreateRoomRequest req,
        ParticipantRole creatorRole)
    {
        var maxDrawers = Math.Clamp(req.MaxDrawers, 2, 6);
        var maxVoters = Math.Clamp(req.MaxVoters, 1, 20);
        var drawSeconds = Math.Clamp(req.DrawSeconds, 30, 300);
        var voteSeconds = Math.Clamp(req.VoteSeconds, 15, 120);
        var creditCost = Math.Clamp(req.EntryCreditCost, 1, 5);
        var roomName = string.IsNullOrWhiteSpace(req.Name) ? $"{username}'s Arena" : req.Name.Trim();
        if (roomName.Length > 48) roomName = roomName[..48];

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ArtAttackDbContext>();
        var user = await db.Users.FindAsync(userId);
        if (user is null) return RoomActionResult.Fail("User account not found.");

        if (creatorRole == ParticipantRole.Drawer && user.Credits < creditCost)
        {
            return RoomActionResult.Fail(
                $"You need at least {creditCost} credit(s) to join as a Drawer (you have {user.Credits}). Join or host as a Voter to earn credits!");
        }

        // Remove from any previous room
        await LeaveCurrentRoomAsync(connectionId);

        var code = GenerateRoomCode();
        var room = new GameRoom
        {
            RoomCode = code,
            Name = roomName,
            HostUserId = userId,
            MaxDrawers = maxDrawers,
            MaxVoters = maxVoters,
            DrawSeconds = drawSeconds,
            VoteSeconds = voteSeconds,
            EntryCreditCost = creditCost,
            FixedCategoryId = req.FixedCategoryId,
            Phase = RoomPhase.Waiting
        };

        room.Participants.Add(new RoomParticipant
        {
            UserId = userId,
            Username = user.Username,
            ConnectionId = connectionId,
            Role = creatorRole,
            Credits = user.Credits
        });

        _rooms[code] = room;
        _connections[connectionId] = (userId, code);

        await _hubContext.Groups.AddToGroupAsync(connectionId, GroupName(code));
        await BroadcastLobbyUpdatedAsync();

        RoomStateDto state;
        lock (room.SyncLock) state = room.ToStateDto();
        return RoomActionResult.Ok(state, user.Credits);
    }

    public async Task<RoomActionResult> JoinRoomAsync(
        Guid userId,
        string username,
        string connectionId,
        string roomCode,
        ParticipantRole requestedRole)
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

        // Check if already in another room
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
                existing.Credits = user.Credits;
                state = room.ToStateDto();
            }
            else
            {
                if (requestedRole == ParticipantRole.Drawer)
                {
                    if (room.Phase != RoomPhase.Waiting)
                        return RoomActionResult.Fail("A round is already in progress. Join as a Voter to watch and vote!");

                    var currentDrawers = room.Participants.Count(p => p.Role == ParticipantRole.Drawer);
                    if (currentDrawers >= room.MaxDrawers)
                        return RoomActionResult.Fail("All Drawer slots are full. Join as a Voter instead!");

                    if (user.Credits < room.EntryCreditCost)
                        return RoomActionResult.Fail(
                            $"Not enough credits! Drawing costs {room.EntryCreditCost} credit(s), and you have {user.Credits}. Join as a Voter to earn +1 credit!");
                }
                else
                {
                    var currentVoters = room.Participants.Count(p => p.Role == ParticipantRole.Voter);
                    if (currentVoters >= room.MaxVoters)
                        return RoomActionResult.Fail("All Voter slots in this room are full.");
                }

                room.Participants.Add(new RoomParticipant
                {
                    UserId = userId,
                    Username = user.Username,
                    ConnectionId = connectionId,
                    Role = requestedRole,
                    Credits = user.Credits
                });

                state = room.ToStateDto();
            }
        }

        _connections[connectionId] = (userId, roomCode);
        await _hubContext.Groups.AddToGroupAsync(connectionId, GroupName(roomCode));
        await BroadcastRoomStateAsync(room);
        await BroadcastLobbyUpdatedAsync();

        return RoomActionResult.Ok(state, user.Credits);
    }

    public async Task<RoomActionResult> SwitchRoleAsync(Guid userId, string roomCode, ParticipantRole newRole)
    {
        if (!_rooms.TryGetValue(roomCode.Trim().ToUpperInvariant(), out var room))
            return RoomActionResult.Fail("Room not found.");

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ArtAttackDbContext>();
        var user = await db.Users.FindAsync(userId);
        if (user is null) return RoomActionResult.Fail("User not found.");

        RoomStateDto state;
        lock (room.SyncLock)
        {
            if (room.Phase != RoomPhase.Waiting)
                return RoomActionResult.Fail("You can only switch roles between rounds.");

            var participant = room.Participants.FirstOrDefault(p => p.UserId == userId);
            if (participant is null)
                return RoomActionResult.Fail("You are not in this room.");

            participant.Credits = user.Credits;
            if (participant.Role == newRole)
                return RoomActionResult.Ok(room.ToStateDto(), user.Credits);

            if (newRole == ParticipantRole.Drawer)
            {
                if (room.Participants.Count(p => p.Role == ParticipantRole.Drawer) >= room.MaxDrawers)
                    return RoomActionResult.Fail("Drawer slots are full.");

                if (user.Credits < room.EntryCreditCost)
                    return RoomActionResult.Fail(
                        $"You need {room.EntryCreditCost} credit(s) to become a Drawer (you have {user.Credits}). Vote in a round to earn credits!");
            }
            else
            {
                if (room.Participants.Count(p => p.Role == ParticipantRole.Voter) >= room.MaxVoters)
                    return RoomActionResult.Fail("Voter slots are full.");
            }

            participant.Role = newRole;
            state = room.ToStateDto();
        }

        await BroadcastRoomStateAsync(room);
        await BroadcastLobbyUpdatedAsync();
        return RoomActionResult.Ok(state, user.Credits);
    }

    public async Task<RoomActionResult> StartRoundAsync(Guid requesterId, string roomCode)
    {
        if (!_rooms.TryGetValue(roomCode.Trim().ToUpperInvariant(), out var room))
            return RoomActionResult.Fail("Room not found.");

        List<Guid> drawerIds;
        int entryCost;
        int? fixedCategoryId;

        lock (room.SyncLock)
        {
            if (room.HostUserId != requesterId)
                return RoomActionResult.Fail("Only the room host can start the round.");

            if (room.Phase != RoomPhase.Waiting)
                return RoomActionResult.Fail("A round is already running.");

            var drawers = room.Participants.Where(p => p.Role == ParticipantRole.Drawer).ToList();
            var voters = room.Participants.Where(p => p.Role == ParticipantRole.Voter).ToList();

            if (drawers.Count < 2)
                return RoomActionResult.Fail("At least 2 Drawers are required to start a competition!");

            if (voters.Count < 1)
                return RoomActionResult.Fail("At least 1 Voter is required to judge the drawings!");

            drawerIds = drawers.Select(d => d.UserId).ToList();
            entryCost = room.EntryCreditCost;
            fixedCategoryId = room.FixedCategoryId;
        }

        // Validate & deduct credits + select random category/theme from Supabase
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ArtAttackDbContext>();

        var dbDrawers = await db.Users.Where(u => drawerIds.Contains(u.Id)).ToListAsync();
        var brokeDrawer = dbDrawers.FirstOrDefault(u => u.Credits < entryCost);
        if (brokeDrawer is not null)
        {
            return RoomActionResult.Fail(
                $"{brokeDrawer.Username} doesn't have enough credits ({brokeDrawer.Credits}/{entryCost}) to draw. They should switch to Voter first.");
        }

        // Pick category and theme prompt
        var categoriesQuery = db.Categories.Include(c => c.Themes).AsQueryable();
        if (fixedCategoryId.HasValue)
            categoriesQuery = categoriesQuery.Where(c => c.Id == fixedCategoryId.Value);

        var categories = await categoriesQuery.ToListAsync();
        if (categories.Count == 0)
            categories = await db.Categories.Include(c => c.Themes).ToListAsync();

        var selectedCategory = categories[Random.Shared.Next(categories.Count)];
        var selectedTheme = selectedCategory.Themes.Count > 0
            ? selectedCategory.Themes[Random.Shared.Next(selectedCategory.Themes.Count)].Prompt
            : "Draw something unforgettable!";

        // Deduct credits atomically
        foreach (var u in dbDrawers)
        {
            u.Credits -= entryCost;
            u.TotalMatchesDrawn += 1;
        }
        await db.SaveChangesAsync();

        var creditLookup = dbDrawers.ToDictionary(u => u.Id, u => u.Credits);

        RoomStateDto state;
        List<(string ConnectionId, int Credits)> creditNotifications;
        lock (room.SyncLock)
        {
            room.RoundNumber++;
            room.Phase = RoomPhase.Drawing;
            room.PhaseEndsAtUtc = DateTime.UtcNow.AddSeconds(room.DrawSeconds);
            room.CategoryId = selectedCategory.Id;
            room.CategoryName = selectedCategory.Name;
            room.CategoryIcon = selectedCategory.Icon;
            room.CategoryAccentColor = selectedCategory.AccentColor;
            room.ThemePrompt = selectedTheme;
            room.LastResult = null;
            room.Votes.Clear();
            room.Canvases.Clear();

            foreach (var p in room.Participants)
            {
                p.HasVoted = false;
                if (creditLookup.TryGetValue(p.UserId, out var updated))
                    p.Credits = updated;

                if (p.Role == ParticipantRole.Drawer)
                {
                    room.Canvases[p.UserId] = new CanvasSnapshot
                    {
                        DrawerId = p.UserId,
                        DisplayName = p.Username,
                        BackgroundHex = "#FFFFFF",
                        Strokes = new List<DrawingStroke>()
                    };
                }
            }

            // Prepare deterministic anonymous order for voting
            room.VotingOrder = room.Canvases.Keys.OrderBy(_ => Random.Shared.Next()).ToList();
            creditNotifications = room.Participants
                .Where(x => creditLookup.ContainsKey(x.UserId))
                .Select(x => (x.ConnectionId, creditLookup[x.UserId]))
                .ToList();
            state = room.ToStateDto();
        }

        // Push individual credit updates to drawers
        foreach (var (connId, newBalance) in creditNotifications)
        {
            await _hubContext.Clients.Client(connId)
                .SendAsync("CreditsUpdated", newBalance);
        }

        await BroadcastRoomStateAsync(room);
        await BroadcastLobbyUpdatedAsync();

        var requesterCredits = creditLookup.TryGetValue(requesterId, out var rc) ? rc : (int?)null;
        return RoomActionResult.Ok(state, requesterCredits);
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

    public async Task<RoomActionResult> NextRoundAsync(Guid requesterId, string roomCode)
    {
        if (!_rooms.TryGetValue(roomCode.Trim().ToUpperInvariant(), out var room))
            return RoomActionResult.Fail("Room not found.");

        RoomStateDto state;
        lock (room.SyncLock)
        {
            if (room.HostUserId != requesterId)
                return RoomActionResult.Fail("Only the host can start the next lobby.");

            room.Phase = RoomPhase.Waiting;
            room.PhaseEndsAtUtc = null;
            room.CategoryId = null;
            room.CategoryName = null;
            room.CategoryIcon = null;
            room.ThemePrompt = null;
            room.Votes.Clear();
            room.Canvases.Clear();
            foreach (var p in room.Participants)
                p.HasVoted = false;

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
        string? voterConnectionId = null;

        lock (room.SyncLock)
        {
            if (room.Phase != RoomPhase.Voting)
                return RoomActionResult.Fail("Voting is not currently open.");

            var voter = room.Participants.FirstOrDefault(p => p.UserId == voterUserId);
            if (voter is null || voter.Role != ParticipantRole.Voter)
                return RoomActionResult.Fail("Only Voters can cast a vote in this round.");

            if (voter.HasVoted)
                return RoomActionResult.Fail("You already cast your vote for this round!");

            if (!room.Canvases.ContainsKey(targetDrawerId))
                return RoomActionResult.Fail("Selected drawing was not found.");

            room.Votes[voterUserId] = targetDrawerId;
            voter.HasVoted = true;
            voterConnectionId = voter.ConnectionId;

            var voters = room.Participants.Where(p => p.Role == ParticipantRole.Voter).ToList();
            allVoted = voters.Count > 0 && voters.All(v => v.HasVoted);
        }

        // Award +1 Credit to the voter in Supabase immediately!
        int newCredits = 0;
        using (var scope = _scopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ArtAttackDbContext>();
            var user = await db.Users.FindAsync(voterUserId);
            if (user is not null)
            {
                user.Credits += VoterCreditReward;
                user.TotalVotesCast += 1;
                await db.SaveChangesAsync();
                newCredits = user.Credits;
            }
        }

        lock (room.SyncLock)
        {
            var voter = room.Participants.FirstOrDefault(p => p.UserId == voterUserId);
            if (voter is not null) voter.Credits = newCredits;
        }

        if (voterConnectionId is not null)
        {
            await _hubContext.Clients.Client(voterConnectionId)
                .SendAsync("CreditsUpdated", newCredits);
        }

        if (allVoted)
        {
            await FinalizeRoundAsync(room);
        }
        else
        {
            await BroadcastRoomStateAsync(room);
        }

        RoomStateDto state;
        lock (room.SyncLock) state = room.ToStateDto();
        return RoomActionResult.Ok(state, newCredits);
    }

    public async Task LeaveCurrentRoomAsync(string connectionId)
    {
        if (!_connections.TryRemove(connectionId, out var info)) return;
        if (!_rooms.TryGetValue(info.RoomCode, out var room)) return;

        bool removeRoom = false;
        lock (room.SyncLock)
        {
            room.Participants.RemoveAll(p => p.ConnectionId == connectionId || p.UserId == info.UserId);
            if (room.Participants.Count == 0)
            {
                removeRoom = true;
            }
            else if (room.HostUserId == info.UserId)
            {
                room.HostUserId = room.Participants[0].UserId;
            }
        }

        await _hubContext.Groups.RemoveFromGroupAsync(connectionId, GroupName(info.RoomCode));

        if (removeRoom)
        {
            _rooms.TryRemove(info.RoomCode, out _);
        }
        else
        {
            await BroadcastRoomStateAsync(room);
        }

        await BroadcastLobbyUpdatedAsync();
    }

    public async Task TickAllRoomsAsync()
    {
        var now = DateTime.UtcNow;
        var roomsToBroadcast = new List<GameRoom>();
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
                        roomsToBroadcast.Add(room);
                        lobbyChanged = true;
                    }
                    else
                    {
                        roomsToBroadcast.Add(room);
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
                        roomsToBroadcast.Add(room);
                    }
                }
            }
        }

        foreach (var room in roomsToBroadcast)
        {
            int secs;
            RoomPhase phase;
            lock (room.SyncLock)
            {
                secs = room.GetSecondsRemaining();
                phase = room.Phase;
            }

            if (lobbyChanged)
            {
                await BroadcastRoomStateAsync(room);
            }
            else
            {
                await _hubContext.Clients.Group(GroupName(room.RoomCode))
                    .SendAsync("TimerTick", phase, secs);
            }
        }

        foreach (var room in roomsToFinalize)
        {
            await FinalizeRoundAsync(room);
        }

        if (lobbyChanged)
        {
            await BroadcastLobbyUpdatedAsync();
        }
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
        string categoryIcon;
        string themePrompt;
        string roomCode;
        string roomName;
        int totalVoters;
        Dictionary<Guid, CanvasSnapshot> canvases;
        Dictionary<Guid, int> voteCounts;

        lock (room.SyncLock)
        {
            if (room.Phase != RoomPhase.Voting) return;

            room.Phase = RoomPhase.Results;
            room.PhaseEndsAtUtc = null;

            categoryId = room.CategoryId ?? 1;
            categoryName = room.CategoryName ?? "General";
            categoryIcon = room.CategoryIcon ?? "🎨";
            themePrompt = room.ThemePrompt ?? "";
            roomCode = room.RoomCode;
            roomName = room.Name;
            totalVoters = room.Votes.Count;

            canvases = room.Canvases.ToDictionary(kv => kv.Key, kv => CloneCanvas(kv.Value));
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
                Votes = votes,
                Rank = rank,
                IsWinner = isWinner,
                PointsEarned = points,
                Canvas = canvas
            });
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
                ThemePrompt = themePrompt,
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
            _logger.LogError(ex, "Failed to persist match results to Supabase for room {RoomCode}", roomCode);
        }

        var resultDto = new RoundResultDto
        {
            MatchId = matchId,
            CategoryId = categoryId,
            CategoryName = categoryName,
            CategoryIcon = categoryIcon,
            ThemePrompt = themePrompt,
            Rankings = rankings,
            WinnerPointsAwarded = WinnerPoints,
            VoterCreditsAwarded = VoterCreditReward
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
        lock (room.SyncLock)
        {
            dto = room.ToStateDto();
        }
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
        public ParticipantRole Role { get; set; }
        public bool HasVoted { get; set; }
        public int Credits { get; set; }
    }

    private class GameRoom
    {
        public object SyncLock { get; } = new();
        public string RoomCode { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public Guid HostUserId { get; set; }
        public RoomPhase Phase { get; set; } = RoomPhase.Waiting;
        public int MaxDrawers { get; set; } = 2;
        public int MaxVoters { get; set; } = 4;
        public int DrawSeconds { get; set; } = 90;
        public int VoteSeconds { get; set; } = 30;
        public int EntryCreditCost { get; set; } = 1;
        public int RoundNumber { get; set; }
        public int? FixedCategoryId { get; set; }
        public int? CategoryId { get; set; }
        public string? CategoryName { get; set; }
        public string? CategoryIcon { get; set; }
        public string? CategoryAccentColor { get; set; }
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
            CurrentDrawers = Participants.Count(p => p.Role == ParticipantRole.Drawer),
            MaxDrawers = MaxDrawers,
            CurrentVoters = Participants.Count(p => p.Role == ParticipantRole.Voter),
            MaxVoters = MaxVoters,
            EntryCreditCost = EntryCreditCost,
            DrawSeconds = DrawSeconds,
            CategoryName = CategoryName,
            CategoryIcon = CategoryIcon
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
                        anon.DisplayName = $"Mystery Artist #{idx++}";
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
                MaxDrawers = MaxDrawers,
                MaxVoters = MaxVoters,
                DrawSeconds = DrawSeconds,
                VoteSeconds = VoteSeconds,
                EntryCreditCost = EntryCreditCost,
                SecondsRemaining = GetSecondsRemaining(),
                RoundNumber = RoundNumber,
                FixedCategoryId = FixedCategoryId,
                CategoryId = CategoryId,
                CategoryName = CategoryName,
                CategoryIcon = CategoryIcon,
                CategoryAccentColor = CategoryAccentColor,
                ThemePrompt = ThemePrompt,
                Participants = Participants.Select(p => new RoomParticipantDto
                {
                    UserId = p.UserId,
                    Username = p.Username,
                    Role = p.Role,
                    HasVoted = p.HasVoted,
                    IsHost = p.UserId == HostUserId,
                    Credits = p.Credits
                }).ToList(),
                Canvases = canvasesList,
                LastResult = LastResult
            };
        }
    }
}
