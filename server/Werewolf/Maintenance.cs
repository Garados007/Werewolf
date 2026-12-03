using System.Runtime.InteropServices;
using Werewolf.Game;

namespace Werewolf;

/// <summary>
/// Graceful shutdown. On <c>SIGTERM</c> (sent by <c>docker stop</c> and <c>docker compose up</c>
/// when a container is replaced) the server enters maintenance mode instead of quitting at once:
/// it accepts no new lobbies, games or websockets, tells pronto and all clients, and quits when
/// the last websocket is closed or after <see cref="DrainTimeout"/>. Docker must wait at least
/// that long before it kills the process (<c>stop_grace_period</c> in the compose file).
/// </summary>
internal static class Maintenance
{
    /// <summary>
    /// The time running games get to finish before all websockets are closed.
    /// </summary>
    public static TimeSpan DrainTimeout { get; set; } = TimeSpan.FromMinutes(30);

    private static int entered;

    // keep the registration alive, otherwise the handler is removed by the garbage collector
    private static PosixSignalRegistration? sigTerm;

    public static void RegisterShutdownSignal()
    {
        sigTerm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
        {
            // a second SIGTERM doesn't skip the drain; use SIGKILL to quit at once
            context.Cancel = true;
            if (!Enter("server update"))
                Serilog.Log.Information("SIGTERM received, already in maintenance mode");
        });
    }

    /// <summary>
    /// Enter maintenance mode. Returns false if the server is already in maintenance mode.
    /// </summary>
    public static bool Enter(string? reason)
    {
        if (Interlocked.Exchange(ref entered, 1) == 1)
            return false;

        Serilog.Log.Information("Enter maintenance mode (reason: {reason}), quit in {timeout} at the latest",
            reason, DrainTimeout);

        Program.MaintenanceMode = true;
        Program.ForcedShutdown = DateTime.UtcNow + DrainTimeout;

        // tell pronto now, so it sends new players to other servers
        try { GameController.Pronto?.SendUpdate(); }
        catch (Exception e) { Serilog.Log.Warning(e, "Cannot send the maintenance state to pronto"); }

        // quits at once if nobody is connected
        GameController.Current.BroadcastEvent(new Game.Events.EnterMaintenance()
        {
            Reason = reason,
            ForcedShutdown = Program.ForcedShutdown,
        });

        _ = Task.Run(async () =>
        {
            await Task.Delay(DrainTimeout).CAF();
            Serilog.Log.Information("Drain timeout reached, close all websockets");
            try
            {
                await Task.WhenAny(
                    Task.Delay(TimeSpan.FromSeconds(10)),
                    GameController.Current.CloseAllWsConnectionsBecauseOfRestart()
                ).CAF();
            }
            catch (TaskCanceledException) { }
            Program.CloseServer();
        });
        return true;
    }
}
