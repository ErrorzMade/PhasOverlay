using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace PhasOverlay
{
    /// <summary>What PhasOverlay shows in Discord. Never carries a ghost name, confirmed evidence or a Link room code.</summary>
    public sealed record PresenceActivity(string Details, string State, DateTime? EndsAt, bool Hunt, int PartySize, string Summary);

    /// <summary>Discord Rich Presence over Discord's local IPC pipe. Only shows while Phasmophobia is
    /// running, and all pipe work happens on its own thread so the overlay loop never waits on Discord.</summary>
    public sealed class DiscordPresence : IDisposable
    {
        public const string ClientId = "1558614379597922405";
        private const string ProjectUrl = "https://github.com/ErrorzMade/PhasOverlay";
        private const int PartyMax = 8;

        // Discord allows about five activity updates every 20 seconds.
        private static readonly TimeSpan MinSendGap = TimeSpan.FromSeconds(4);
        private static readonly TimeSpan GameCheckGap = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan ReconnectGap = TimeSpan.FromSeconds(20);

        private readonly CancellationTokenSource _cts = new();
        private readonly SemaphoreSlim _wake = new(0);
        private readonly string _partyId = Guid.NewGuid().ToString("N");
        private readonly object _gate = new();
        private PresenceActivity? _wanted;

        private NamedPipeClientStream? _pipe;
        private DateTime _nextConnect = DateTime.MinValue;
        private string? _sentJson;
        private DateTime _lastSend = DateTime.MinValue;

        private int _gamePid;
        private DateTime _gameStartedUtc;
        private DateTime _nextGameCheck = DateTime.MinValue;

        public DiscordPresence()
        {
            Task.Run(() => RunAsync(_cts.Token));
        }

        public static bool IsConfigured => !string.IsNullOrEmpty(ClientId);

        public void Set(PresenceActivity activity)
        {
            lock (_gate)
            {
                if (activity == _wanted) return;
                _wanted = activity;
            }
            _wake.Release();
        }

        public void Dispose()
        {
            _cts.Cancel();
            _wake.Release();
        }

        private async Task RunAsync(CancellationToken ct)
        {
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    await _wake.WaitAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
                    await StepAsync(ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { AppLog.Error("Discord status stopped", ex); }
            finally
            {
                await ClearAndCloseAsync().ConfigureAwait(false);
            }
        }

        private async Task StepAsync(CancellationToken ct)
        {
            bool gameRunning = CheckGame();
            PresenceActivity? wanted;
            lock (_gate) wanted = _wanted;

            if (!gameRunning || wanted == null)
            {
                if (_pipe != null && _sentJson != "null") await SendAsync(null, ct).ConfigureAwait(false);
                Disconnect();
                return;
            }

            string json = BuildActivity(wanted).ToJsonString();
            if (json == _sentJson) return;
            if (DateTime.UtcNow - _lastSend < MinSendGap) return;
            if (_pipe == null && !await ConnectAsync(ct).ConfigureAwait(false)) return;
            await SendAsync(json, ct).ConfigureAwait(false);
        }

        private bool CheckGame()
        {
            if (DateTime.UtcNow < _nextGameCheck) return _gamePid != 0;
            _nextGameCheck = DateTime.UtcNow + GameCheckGap;

            if (_gamePid != 0)
            {
                try
                {
                    using var p = Process.GetProcessById(_gamePid);
                    if (!p.HasExited && p.ProcessName.Equals("Phasmophobia", StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch { }
                _gamePid = 0;
            }

            var found = Process.GetProcessesByName("Phasmophobia");
            try
            {
                if (found.Length == 0) return false;
                _gamePid = found[0].Id;
                try { _gameStartedUtc = found[0].StartTime.ToUniversalTime(); }
                catch { _gameStartedUtc = DateTime.UtcNow; }
                return true;
            }
            finally
            {
                foreach (var p in found) p.Dispose();
            }
        }

        private JsonObject BuildActivity(PresenceActivity a)
        {
            var timestamps = a.EndsAt is DateTime end
                ? new JsonObject { ["end"] = new DateTimeOffset(end).ToUnixTimeSeconds() }
                : new JsonObject { ["start"] = new DateTimeOffset(_gameStartedUtc).ToUnixTimeSeconds() };

            var assets = new JsonObject { ["large_image"] = "logo", ["large_text"] = a.Summary };
            if (a.Hunt)
            {
                assets["small_image"] = "hunt";
                assets["small_text"] = "Hunt in progress";
            }

            var activity = new JsonObject
            {
                ["type"] = 0,
                ["details"] = a.Details,
                ["state"] = a.State,
                ["timestamps"] = timestamps,
                ["assets"] = assets,
                ["buttons"] = new JsonArray(new JsonObject { ["label"] = "Get PhasOverlay", ["url"] = ProjectUrl }),
            };
            if (a.PartySize > 0)
                activity["party"] = new JsonObject
                {
                    ["id"] = _partyId,
                    ["size"] = new JsonArray(Math.Min(a.PartySize, PartyMax), PartyMax),
                };
            return activity;
        }

        private async Task<bool> ConnectAsync(CancellationToken ct)
        {
            if (DateTime.UtcNow < _nextConnect) return false;
            _nextConnect = DateTime.UtcNow + ReconnectGap;

            for (int i = 0; i < 10; i++)
            {
                var pipe = new NamedPipeClientStream(".", $"discord-ipc-{i}", PipeDirection.InOut, PipeOptions.Asynchronous);
                try
                {
                    await pipe.ConnectAsync(250, ct).ConfigureAwait(false);
                    var hello = new JsonObject { ["v"] = 1, ["client_id"] = ClientId };
                    await WriteFrameAsync(pipe, 0, hello.ToJsonString(), ct).ConfigureAwait(false);
                    var (op, body) = await ReadFrameAsync(pipe, ct).ConfigureAwait(false);
                    if (op == 1 && body.Contains("\"READY\"", StringComparison.Ordinal))
                    {
                        _pipe = pipe;
                        _sentJson = null;
                        AppLog.Info("Discord status connected");
                        return true;
                    }
                    AppLog.Info($"Discord refused the status handshake (op {op})");
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { pipe.Dispose(); throw; }
                catch { }
                pipe.Dispose();
            }
            return false;
        }

        private async Task SendAsync(string? activityJson, CancellationToken ct)
        {
            if (_pipe == null) return;
            var args = new JsonObject
            {
                ["pid"] = Environment.ProcessId,
                ["activity"] = activityJson == null ? null : JsonNode.Parse(activityJson),
            };
            var frame = new JsonObject
            {
                ["cmd"] = "SET_ACTIVITY",
                ["args"] = args,
                ["nonce"] = Guid.NewGuid().ToString(),
            };
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                await WriteFrameAsync(_pipe, 1, frame.ToJsonString(), timeout.Token).ConfigureAwait(false);
                while (true)
                {
                    var (op, body) = await ReadFrameAsync(_pipe, timeout.Token).ConfigureAwait(false);
                    if (op == 3) { await WriteFrameAsync(_pipe, 4, body, timeout.Token).ConfigureAwait(false); continue; }
                    if (op == 2) throw new IOException("Discord closed the connection");
                    if (body.Contains("\"ERROR\"", StringComparison.Ordinal))
                        AppLog.Info("Discord rejected a status update: " + body);
                    break;
                }
                _sentJson = activityJson ?? "null";
                _lastSend = DateTime.UtcNow;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch
            {
                Disconnect();
            }
        }

        private async Task ClearAndCloseAsync()
        {
            try
            {
                if (_pipe != null && _sentJson != null && _sentJson != "null")
                    await SendAsync(null, CancellationToken.None).ConfigureAwait(false);
            }
            catch { }
            Disconnect();
        }

        private void Disconnect()
        {
            _pipe?.Dispose();
            _pipe = null;
            _sentJson = null;
        }

        private static async Task WriteFrameAsync(Stream pipe, int opcode, string json, CancellationToken ct)
        {
            byte[] body = Encoding.UTF8.GetBytes(json);
            byte[] frame = new byte[8 + body.Length];
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(0, 4), opcode);
            BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4, 4), body.Length);
            body.CopyTo(frame, 8);
            await pipe.WriteAsync(frame, ct).ConfigureAwait(false);
            await pipe.FlushAsync(ct).ConfigureAwait(false);
        }

        private static async Task<(int Op, string Body)> ReadFrameAsync(Stream pipe, CancellationToken ct)
        {
            byte[] header = new byte[8];
            await pipe.ReadExactlyAsync(header, ct).ConfigureAwait(false);
            int op = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(0, 4));
            int len = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4, 4));
            if (len < 0 || len > 64 * 1024) throw new IOException("Bad Discord frame");
            byte[] body = new byte[len];
            await pipe.ReadExactlyAsync(body, ct).ConfigureAwait(false);
            return (op, Encoding.UTF8.GetString(body));
        }
    }
}
