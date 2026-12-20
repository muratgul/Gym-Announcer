using GymAnnouncer.Core.Models;

namespace GymAnnouncer.Core.Services;

public enum WorkoutPhase
{
    Idle,
    Prepare,
    Work,
    Rest,
    Finished
}

public sealed class WorkoutTimerState
{
    public bool IsRunning { get; init; }
    public WorkoutPhase Phase { get; init; }
    public int CurrentRound { get; init; }
    public int TotalRounds { get; init; }
    public int RemainingSeconds { get; init; }
}

/// <summary>
/// HIIT / Interval workout timer state machine that emits audio cue events for Prepare/Work/Rest/Finish.
/// </summary>
public sealed class WorkoutTimerService : IDisposable
{
    private CancellationTokenSource? _cts;
    private Task? _loopTask;

    public WorkoutPhase Phase { get; private set; } = WorkoutPhase.Idle;
    public int CurrentRound { get; private set; }
    public int TotalRounds { get; private set; }
    public int RemainingSeconds { get; private set; }
    public bool IsRunning => _loopTask != null && !_loopTask.IsCompleted;

    public event EventHandler<WorkoutTimerState>? StateChanged;
    public event EventHandler<WorkoutPhase>? PhaseCueTriggered;

    public void Start(WorkoutTimerConfig config)
    {
        Stop();

        var rounds = Math.Max(1, config.Rounds);
        var prepareSec = Math.Max(0, config.PrepareSeconds);
        var workSec = Math.Max(1, config.WorkSeconds);
        var restSec = Math.Max(0, config.RestSeconds);

        TotalRounds = rounds;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        _loopTask = Task.Run(async () =>
        {
            try
            {
                if (prepareSec > 0)
                    await RunPhaseAsync(WorkoutPhase.Prepare, 0, prepareSec, ct);

                for (int r = 1; r <= rounds; r++)
                {
                    if (ct.IsCancellationRequested) break;
                    await RunPhaseAsync(WorkoutPhase.Work, r, workSec, ct);

                    if (r < rounds && restSec > 0 && !ct.IsCancellationRequested)
                        await RunPhaseAsync(WorkoutPhase.Rest, r, restSec, ct);
                }

                if (!ct.IsCancellationRequested)
                {
                    Phase = WorkoutPhase.Finished;
                    RemainingSeconds = 0;
                    RaiseStateChanged();
                    PhaseCueTriggered?.Invoke(this, WorkoutPhase.Finished);
                }
            }
            catch (OperationCanceledException)
            {
                // Stopped normally
            }
            finally
            {
                if (Phase != WorkoutPhase.Finished)
                {
                    Phase = WorkoutPhase.Idle;
                    RemainingSeconds = 0;
                    RaiseStateChanged();
                }
            }
        }, ct);
    }

    private async Task RunPhaseAsync(WorkoutPhase phase, int round, int seconds, CancellationToken ct)
    {
        Phase = phase;
        CurrentRound = round;
        RemainingSeconds = seconds;
        RaiseStateChanged();
        PhaseCueTriggered?.Invoke(this, phase);

        for (int s = seconds; s > 0; s--)
        {
            RemainingSeconds = s;
            RaiseStateChanged();
            await Task.Delay(1000, ct);
        }
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        Phase = WorkoutPhase.Idle;
        CurrentRound = 0;
        RemainingSeconds = 0;
        RaiseStateChanged();
    }

    public WorkoutTimerState GetSnapshot() => new()
    {
        IsRunning = IsRunning,
        Phase = Phase,
        CurrentRound = CurrentRound,
        TotalRounds = TotalRounds,
        RemainingSeconds = RemainingSeconds
    };

    private void RaiseStateChanged() => StateChanged?.Invoke(this, GetSnapshot());

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
    }
}
