using System.IO.Pipes;
using System.Windows;

namespace NpsPilot.Services;

/// <summary>One NPS Pilot window per user; another launch asks the running app to show itself.</summary>
public sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\NpsPilot.SingleInstance";
    private const string PipeName = "NpsPilot.Activate";
    private Mutex? _mutex;
    private readonly bool _ownsMutex;
    private CancellationTokenSource? _cts;
    private Task? _listener;

    public event Action? ActivateRequested;

    public SingleInstance()
    {
        _mutex = new Mutex(true, MutexName, out _ownsMutex);
        if (_ownsMutex) StartListener();
    }

    public bool IsFirst => _ownsMutex;

    public void ActivateExisting()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(800);
            client.WriteByte(1);
            client.Flush();
        }
        catch
        {
            // The old process may still be starting; nothing else to do.
        }
    }

    private void StartListener()
    {
        _cts = new CancellationTokenSource();
        _listener = Task.Run(async () =>
        {
            while (_cts is { IsCancellationRequested: false })
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync(_cts.Token).ConfigureAwait(false);
                    if (server.ReadByte() >= 0)
                    {
                        await Application.Current.Dispatcher.BeginInvoke(
                            () => ActivateRequested?.Invoke());
                    }
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch
                {
                    // Retry a new pipe instance; a crashed client must not stop the listener.
                }
            }
        });
    }

    public void Dispose()
    {
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Wait(300); } catch { }
        _cts?.Dispose();
        if (_ownsMutex)
        {
            try { _mutex?.ReleaseMutex(); } catch { }
        }
        _mutex?.Dispose();
        _mutex = null;
    }
}
