namespace GymAnnouncer.Core.Interfaces;

public interface IClock
{
    DateTimeOffset UtcNow { get; }
    DateTimeOffset LocalNow { get; }
    Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken);
}
