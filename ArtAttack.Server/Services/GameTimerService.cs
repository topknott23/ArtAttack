namespace ArtAttack.Server.Services;

public class GameTimerService : BackgroundService
{
    private readonly RoomManagerService _roomManager;
    private readonly ILogger<GameTimerService> _logger;

    public GameTimerService(RoomManagerService roomManager, ILogger<GameTimerService> logger)
    {
        _roomManager = roomManager;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await _roomManager.TickAllRoomsAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in GameTimerService tick.");
            }
        }
    }
}
