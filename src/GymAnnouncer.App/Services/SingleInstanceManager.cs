using System.IO;
using System.IO.Pipes;

namespace GymAnnouncer.App.Services;

public sealed class SingleInstanceManager : IDisposable
{
    private const string MutexName = "Global\\GymAnnouncer_SingleInstance_Mutex_v1";
    private const string PipeName = "GymAnnouncer_Activate_Pipe_v1";

    private Mutex? _mutex;
    private CancellationTokenSource? _cts;

    public bool IsPrimaryInstance { get; private set; }
    public event Action? ActivateRequested;

    public bool TryAcquireOrNotifyExisting()
    {
        _mutex = new Mutex(true, MutexName, out bool createdNew);
        IsPrimaryInstance = createdNew;

        if (!createdNew)
        {
            NotifyExistingInstance();
            return false;
        }

        StartPipeServer();
        return true;
    }

    private static void NotifyExistingInstance()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(1000);
            using var writer = new StreamWriter(client);
            writer.WriteLine("SHOW");
            writer.Flush();
        }
        catch
        {
            // Ignore if existing instance is shutting down
        }
    }

    private void StartPipeServer()
    {
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.In);
                    await server.WaitForConnectionAsync(ct);
                    using var reader = new StreamReader(server);
                    var line = await reader.ReadLineAsync(ct);
                    if (line == "SHOW")
                    {
                        ActivateRequested?.Invoke();
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    await Task.Delay(250, ct);
                }
            }
        }, ct);
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        if (IsPrimaryInstance)
        {
            try { _mutex?.ReleaseMutex(); } catch { /* ignore */ }
        }
        _mutex?.Dispose();
    }
}
