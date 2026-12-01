using System.IO;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;

namespace DailyPlanner;

internal sealed class SingleInstance : IDisposable
{
    readonly Mutex mutex;
    readonly string pipeName;
    readonly CancellationTokenSource cancellation = new();
    readonly bool ownsMutex;

    public bool IsPrimary => ownsMutex;

    public SingleInstance(string identity)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..24];
        pipeName = "DailyPlanner-" + hash;
        mutex = new Mutex(false, "Local\\" + pipeName);
        try { ownsMutex = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { ownsMutex = true; }
    }

    public async Task ListenAsync(Action activate)
    {
        while (!cancellation.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(cancellation.Token).ConfigureAwait(false);
                using var reader = new StreamReader(server);
                if (await reader.ReadLineAsync(cancellation.Token).ConfigureAwait(false) == "activate") activate();
            }
            catch (OperationCanceledException) { return; }
            catch (IOException) { if (!cancellation.IsCancellationRequested) await System.Threading.Tasks.Task.Delay(100, cancellation.Token).ConfigureAwait(false); }
        }
    }

    public bool ActivateExisting()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out);
            client.Connect(1500);
            using var writer = new StreamWriter(client) { AutoFlush = true }; writer.WriteLine("activate"); return true;
        }
        catch (Exception e) when (e is IOException or TimeoutException) { return false; }
    }

    public void Dispose()
    {
        cancellation.Cancel();
        if (ownsMutex) mutex.ReleaseMutex();
        mutex.Dispose();
    }
}
