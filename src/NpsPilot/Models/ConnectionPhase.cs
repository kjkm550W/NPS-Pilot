namespace NpsPilot.Models;

public enum ConnectionPhase
{
    Disconnected,
    Testing,
    Ready,
    Connecting,
    Online,
    Degraded,
    Error
}
