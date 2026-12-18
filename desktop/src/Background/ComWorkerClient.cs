using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BackgroundAutomation;

internal sealed class ComWorkerClient : IDisposable
{
    readonly Process worker;
    readonly StreamReader reader;
    readonly StreamWriter writer;
    readonly string applicationName;
    readonly TimeSpan responseTimeout;
    public bool IsClosed { get; private set; }

    public ComWorkerClient(string applicationName)
        : this(applicationName, WorkerStartInfo(applicationName),
            TimeSpan.FromSeconds(applicationName switch
            {
                WindowFrameWorker.ApplicationName => 3,
                "PowerPoint" or "Excel" or "Word" or "Explorer" => 40,
                _ => 8,
            }))
    {
    }

    internal ComWorkerClient(string applicationName, ProcessStartInfo startInfo, TimeSpan responseTimeout)
    {
        this.applicationName = applicationName;
        this.responseTimeout = responseTimeout;
        worker = Process.Start(startInfo) ?? throw new InvalidOperationException($"Could not start the {applicationName} worker.");
        reader = worker.StandardOutput;
        writer = worker.StandardInput;
        writer.AutoFlush = true;
        worker.BeginErrorReadLine();
    }

    static ProcessStartInfo WorkerStartInfo(string applicationName)
    {
        var info = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = Duet.Wire.Utf8, StandardOutputEncoding = Duet.Wire.Utf8,
        };
        info.ArgumentList.Add("--lang");
        info.ArgumentList.Add(Duet.I18n.Locale);
        if (applicationName == WindowFrameWorker.ApplicationName) info.ArgumentList.Add("--window-frame-worker");
        else
        {
            info.ArgumentList.Add("--office-com-worker");
            info.ArgumentList.Add(applicationName);
        }
        return info;
    }

    public async Task<JsonElement> SendAsync(string action, object args)
    {
        if (IsClosed) throw new InvalidOperationException($"The {applicationName} worker session has closed.");
        using var timeout = new CancellationTokenSource(responseTimeout);
        JsonElement reply;
        try
        {
            string request = JsonSerializer.Serialize(new { action, args });
            await writer.WriteLineAsync(request.AsMemory(), timeout.Token);
            string? response = await reader.ReadLineAsync(timeout.Token);
            if (response == null) throw new EndOfStreamException();
            using var result = JsonDocument.Parse(response);
            reply = result.RootElement.Clone();
            if (reply.ValueKind != JsonValueKind.Object ||
                (reply.TryGetProperty("error", out var error) &&
                    (error.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(error.GetString()))))
                throw new InvalidDataException("Unexpected worker reply.");
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or JsonException or InvalidDataException)
        {
            Dispose();
            throw new InvalidOperationException($"{applicationName} did not confirm the operation. The automation session was closed and the operation was not retried.", e);
        }
        if (reply.TryGetProperty("error", out var operationError))
        {
            var failure = new InvalidOperationException(operationError.GetString());
            if (action == "open" && reply.TryGetProperty("retryOfficeOpen",out var retry) && retry.GetBoolean())
                failure.Data["retryOfficeOpen"] = true;
            throw failure;
        }
        return reply;
    }

    public void Dispose()
    {
        if (IsClosed) return;
        IsClosed = true;
        try { writer.Dispose(); }
        catch (IOException) { }
        finally
        {
            try
            {
                StopIfNeeded(worker);
            }
            finally
            {
                reader.Dispose();
                worker.Dispose();
            }
        }
    }

    static bool StopIfNeeded(Process process)
    {
        if (process.WaitForExit(5000)) return false;
        try { process.Kill(); }
        catch (InvalidOperationException) { }
        process.WaitForExit(1000);
        return true;
    }
}
