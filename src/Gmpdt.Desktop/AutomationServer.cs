// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using PaintClone.Mcp;

namespace PaintClone
{
    /// <summary>Serves the same JSON protocol as the Windows automation pipe, on Unix domain sockets.</summary>
    internal sealed class AutomationServer : IDisposable
    {
        private static readonly UTF8Encoding Utf8 = new(false);
        private static readonly byte[] LineEnd = [(byte)'\n'];
        private static readonly TimeSpan ReplyTimeout = TimeSpan.FromSeconds(30);

        private readonly MainWindow window;
        private readonly CancellationTokenSource stop = new();
        private readonly Task worker;
        private int disposed;

        public AutomationServer(MainWindow window)
        {
            this.window = window;
            worker = Task.Run(Run);
        }

        private async Task Run()
        {
            string endpoint = "paintclone.editor." + Environment.ProcessId;
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    using var pipe = new NamedPipeServerStream(endpoint, PipeDirection.InOut, 1,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await pipe.WaitForConnectionAsync(stop.Token).ConfigureAwait(false);
                    using var reader = new StreamReader(pipe, Utf8, false, 4096, true);
                    object result;
                    try
                    {
                        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                        deadline.CancelAfter(TimeSpan.FromSeconds(10));
                        string line = await new BoundedLineReader(reader, 2_000_000).ReadLineAsync(deadline.Token).ConfigureAwait(false);
                        if (line == null) continue;
                        using var message = JsonDocument.Parse(line);
                        string name = message.RootElement.GetProperty("name").GetString();
                        var args = message.RootElement.GetProperty("arguments");
                        if (args.ValueKind != JsonValueKind.Object)
                            throw new ArgumentException("Arguments must be an object.");
                        var value = await Dispatcher.UIThread.InvokeAsync(() =>
                        {
                            stop.Token.ThrowIfCancellationRequested();
                            return window.ExecuteAutomation(name, args);
                        });
                        result = new { ok = true, value };
                    }
                    catch (OperationCanceledException) when (!stop.IsCancellationRequested) { continue; }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        result = new { ok = false, error = ex.Message };
                    }
                    try
                    {
                        await WriteReplyAsync(pipe, result, ReplyTimeout, stop.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!stop.IsCancellationRequested)
                    {
                        // A timed-out response only closes this session. The next client can connect.
                    }
                }
                catch (OperationCanceledException) { return; }
                catch (IOException)
                {
                    try { await Task.Delay(100, stop.Token).ConfigureAwait(false); }
                    catch (OperationCanceledException) { return; }
                }
            }
        }

        internal static async Task WriteReplyAsync(Stream output, object reply, TimeSpan timeout, CancellationToken stopToken)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stopToken);
            deadline.CancelAfter(timeout);
            deadline.Token.ThrowIfCancellationRequested();
            // Write directly to the pipe. A buffered text writer could try to flush again
            // on disposal after a canceled write, delaying the next session.
            await output.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(reply).AsMemory(), deadline.Token)
                .ConfigureAwait(false);
            await output.WriteAsync(LineEnd.AsMemory(), deadline.Token).ConfigureAwait(false);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            stop.Cancel();
            _ = worker.ContinueWith(completed =>
            {
                _ = completed.Exception;
                stop.Dispose();
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }
}
