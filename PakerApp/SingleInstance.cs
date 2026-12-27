using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

// Pliki zaznaczone w Eksploratorze trafiają do jednego okna zamiast otwierać ich wiele.
sealed class SingleInstance : IDisposable
{
    readonly Mutex mutex;
    readonly string name;
    readonly CancellationTokenSource stop = new();

    SingleInstance(Mutex mutex, string name) { this.mutex = mutex; this.name = name; }

    public static SingleInstance Claim(string name)
    {
        var mutex = new Mutex(false, @"Local\" + name, out bool created);
        if (created) return new SingleInstance(mutex, name);
        mutex.Dispose();
        return null;
    }

    public void Listen(Action<string> receive) => Task.Run(async () =>
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(stop.Token);
                using var reader = new StreamReader(server, Encoding.UTF8);
                var message = await reader.ReadToEndAsync(stop.Token);
                if (message != "") receive(message);
            }
            catch (OperationCanceledException) { }
            catch (IOException) { await Task.Delay(100); }
        }
    });

    public static bool Send(string name, string message)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(5000);
            var bytes = Encoding.UTF8.GetBytes(message);
            client.Write(bytes);
            return true;
        }
        catch (Exception e) when (e is IOException or TimeoutException or UnauthorizedAccessException) { return false; }
    }

    public void Dispose()
    {
        stop.Cancel();
        mutex.Dispose();
    }
}
