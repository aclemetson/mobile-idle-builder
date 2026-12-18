using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace MobileIdleBuilder
{
    /// <summary>Sends one HTTP request; the answer comes back as (status, error). Status 0 = no answer (network).</summary>
    public interface IStudioTransport
    {
        void Send(string method, string url, string bearerToken, string jsonBody, Action<long, string> done);
    }

    /// <summary>The real transport: UnityWebRequest, completed through its operation callback (no coroutine host).</summary>
    public sealed class UnityWebStudioTransport : IStudioTransport
    {
        const int TimeoutSeconds = 20;

        public void Send(string method, string url, string bearerToken, string jsonBody, Action<long, string> done)
        {
            UnityWebRequest req;
            try
            {
                req = new UnityWebRequest(url, method) { downloadHandler = new DownloadHandlerBuffer(), timeout = TimeoutSeconds };
                if (jsonBody != null)
                {
                    req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(jsonBody)) { contentType = "application/json" };
                }
                if (!string.IsNullOrEmpty(bearerToken)) req.SetRequestHeader("Authorization", "Bearer " + bearerToken);
            }
            catch (Exception ex)
            {
                done(0, ex.Message);
                return;
            }
            req.SendWebRequest().completed += _ =>
            {
                long status = req.result == UnityWebRequest.Result.ConnectionError ? 0 : req.responseCode;
                string error = req.result == UnityWebRequest.Result.Success ? null : req.error;
                req.Dispose();
                done(status, error);
            };
        }
    }

    /// <summary>
    /// Our own event store (live balance loop step 3, #864): every event, studio-only ones included, goes to
    /// <c>POST /api/telemetry</c> on the studio site (src/telemetry.js in the site repo), which stores it in Cloudflare D1.
    ///
    /// Events wait in a queue that is kept on disk (<see cref="FileName"/>), so a closed app or a phone with no signal
    /// loses nothing. The queue goes out in batches of up to <see cref="MaxBatch"/>: every <see cref="SendEverySeconds"/> s,
    /// at <see cref="SendAtCount"/> events, and when the app goes to the background. A batch that got no answer is sent
    /// again with the same id, which the site stores once. The player's UGS access token says who sent it: the site
    /// checks Unity's signature, so the player id never travels in the body.
    ///
    /// Started and stopped by <see cref="TelemetryService"/> under the same rules as Unity Analytics (analytics.enabled
    /// and the player's consent), plus its own switch analytics.studio.enabled. Never throws.
    /// </summary>
    public sealed class StudioSink : IAnalyticsSink
    {
        public const string FileName = "telemetry_queue.jsonl";
        internal const int MaxQueued = 3000;         // about a week of play offline; the oldest go first past it
        internal const int MaxBatch = 200;
        internal const int SendAtCount = 100;
        internal const float SendEverySeconds = 300f;
        internal const float FirstRetrySeconds = 60f;
        internal const float MaxRetrySeconds = 1800f;

        readonly IStudioTransport _transport;
        readonly string _url;
        readonly Func<string> _token;
        readonly List<string> _queue = new();

        bool   _collecting;
        bool   _sending;
        bool   _sendRequested;
        float  _now;
        float  _nextSendAt = SendEverySeconds;
        float  _retryDelay;
        int    _inflightCount;        // the first N queued events make up the batch in flight (or waiting to be retried)
        string _inflightBatch;
        bool   _dirty;

        // Counters for 'analytics status'.
        int    _sentEvents, _sentBatches, _failedTries, _dropped;
        long   _lastStatus = -1;

        public StudioSink(IStudioTransport transport, string url, Func<string> token)
        {
            _transport = transport;
            _url       = url;
            _token     = token;
            Load();
        }

        static string QueuePath => Path.Combine(LocalSaveService.SaveDirectory, FileName);

        internal int Queued => _queue.Count;

        // ── IAnalyticsSink ────────────────────────────────────────────────────

        public bool StartCollection()
        {
            _collecting = true;
            _nextSendAt = _now + 5f;   // whatever an earlier session left waits only a few seconds
            return !string.IsNullOrEmpty(_url);
        }

        /// <summary>Consent withdrawn: nothing more is taken or sent, and what was still waiting is thrown away.</summary>
        public bool StopCollection()
        {
            _collecting = false;
            Clear();
            return true;
        }

        public bool RecordEvent(string eventName, IDictionary<string, object> parameters)
        {
            if (!_collecting || string.IsNullOrEmpty(eventName)) return false;
            try
            {
                _queue.Add(EventLine(Guid.NewGuid().ToString("N"), GameClock.UtcNow, eventName, parameters));
                if (_queue.Count > MaxQueued)
                {
                    int over = _queue.Count - MaxQueued;
                    int fromInflight = Math.Min(over, _inflightCount);
                    _inflightCount -= fromInflight;
                    if (fromInflight > 0) _inflightBatch = null;
                    _queue.RemoveRange(0, over);
                    _dropped += over;
                }
                _dirty = true;
                if (_queue.Count >= SendAtCount) _sendRequested = true;
                return true;
            }
            catch (Exception ex)
            {
                GameLogger.Warning($"[Telemetry] studio event '{eventName}' not queued: {ex.Message}");
                return false;
            }
        }

        /// <summary>Saves the queue and sends a batch now (the app is going to the background or quitting).</summary>
        public bool Flush()
        {
            Save();
            if (_collecting) _sendRequested = true;
            Pump();
            return true;
        }

        public string Describe() =>
            $"Studio store: {(_collecting ? "collecting" : "off")}, {_queue.Count} queued, {_sentEvents} sent in {_sentBatches} batch(es), " +
            $"{_failedTries} failed tries, {_dropped} dropped, last answer {(_lastStatus < 0 ? "none" : _lastStatus.ToString())}" +
            (_retryDelay > 0f ? $", next try in {Mathf.Max(0f, _nextSendAt - _now):0} s" : "");

        // ── Sending ───────────────────────────────────────────────────────────

        /// <summary>Called every frame with real time since startup.</summary>
        public void Tick(float now)
        {
            _now = now;
            if (_collecting && _now >= _nextSendAt) _sendRequested = true;
            Pump();
        }

        void Pump()
        {
            if (!_sendRequested || _sending || !_collecting) return;
            if (_retryDelay > 0f && _now < _nextSendAt) return;   // backing off: a flush doesn't hammer a failing server
            _sendRequested = false;
            _nextSendAt = _now + SendEverySeconds;
            if (_queue.Count == 0) return;

            string token = SafeToken();
            if (string.IsNullOrEmpty(token)) { Retry(0); return; }   // not signed in yet

            if (_inflightCount == 0 || _inflightBatch == null)
            {
                _inflightCount = Math.Min(MaxBatch, _queue.Count);
                _inflightBatch = BatchId(_queue, _inflightCount);
            }
            string body = BatchBody(_inflightBatch, Application.version, PlatformName(Application.platform),
                                    GameDataPackService.ActiveVersion, _queue, _inflightCount);
            _sending = true;
            _transport.Send("POST", _url, token, body, OnAnswer);
        }

        void OnAnswer(long status, string error)
        {
            _sending = false;
            _lastStatus = status;
            if (status >= 200 && status < 300)
            {
                _sentEvents += _inflightCount;
                _sentBatches++;
                Take(_inflightCount);
                _retryDelay = 0f;
                if (_queue.Count >= SendAtCount) { _sendRequested = true; _nextSendAt = _now; }
                Save();
                return;
            }
            if (status == 400 || status == 413)
            {
                // The site will never take this batch: drop it rather than block everything behind it.
                GameLogger.Warning($"[Telemetry] studio store refused a batch of {_inflightCount} ({status}); dropping it.");
                _dropped += _inflightCount;
                Take(_inflightCount);
                Save();
                return;
            }
            _failedTries++;
            GameLogger.Debug($"[Telemetry] studio batch not sent ({status} {error}); retrying later.");
            Retry(status);
        }

        void Take(int count)
        {
            _queue.RemoveRange(0, Math.Min(count, _queue.Count));
            _inflightCount = 0;
            _inflightBatch = null;
            _dirty = true;
        }

        void Retry(long status)
        {
            _retryDelay = _retryDelay <= 0f ? FirstRetrySeconds : Mathf.Min(MaxRetrySeconds, _retryDelay * 2f);
            if (status == 401) _retryDelay = FirstRetrySeconds;   // the SDK refreshes the token within the hour
            _nextSendAt = _now + _retryDelay;
        }

        string SafeToken()
        {
            try { return _token?.Invoke(); }
            catch (Exception) { return null; }
        }

        /// <summary>Forgets every queued event (account deleted or local data wiped) and the file that holds them.</summary>
        public void Clear()
        {
            _queue.Clear();
            _inflightCount = 0;
            _inflightBatch = null;
            _dirty = false;
            DeleteFile();
        }

        // ── Disk ──────────────────────────────────────────────────────────────

        void Load()
        {
            try
            {
                if (!File.Exists(QueuePath)) return;
                foreach (var line in File.ReadAllLines(QueuePath))
                    if (line.StartsWith("{\"id\":\"", StringComparison.Ordinal) && line.EndsWith("}", StringComparison.Ordinal))
                        _queue.Add(line);
                if (_queue.Count > MaxQueued) _queue.RemoveRange(0, _queue.Count - MaxQueued);
            }
            catch (Exception ex)
            {
                GameLogger.Warning($"[Telemetry] studio queue unreadable, starting empty: {ex.Message}");
                _queue.Clear();
            }
        }

        void Save()
        {
            if (!_dirty) return;
            try
            {
                Directory.CreateDirectory(LocalSaveService.SaveDirectory);
                if (_queue.Count == 0) { DeleteFile(); _dirty = false; return; }
                string tmp = QueuePath + ".tmp";
                File.WriteAllLines(tmp, _queue);
                if (File.Exists(QueuePath)) File.Delete(QueuePath);
                File.Move(tmp, QueuePath);
                _dirty = false;
            }
            catch (Exception ex)
            {
                GameLogger.Warning($"[Telemetry] studio queue not saved: {ex.Message}");
            }
        }

        static void DeleteFile()
        {
            try { if (File.Exists(QueuePath)) File.Delete(QueuePath); }
            catch (Exception ex) { GameLogger.Warning($"[Telemetry] studio queue not deleted: {ex.Message}"); }
        }

        // ── Account deletion ──────────────────────────────────────────────────

        /// <summary>
        /// Deletes everything the studio store holds for the signed-in player. Null = done (or the store isn't there:
        /// a 404 means the site has no telemetry route, so nothing was ever stored); otherwise the error.
        /// </summary>
        public static Task<string> DeleteRemoteAsync(IStudioTransport transport, string url, string token)
        {
            var done = new TaskCompletionSource<string>();
            if (string.IsNullOrEmpty(url)) { done.SetResult(null); return done.Task; }
            if (string.IsNullOrEmpty(token)) { done.SetResult("not signed in"); return done.Task; }
            try
            {
                transport.Send("DELETE", url, token, null, (status, error) =>
                    done.TrySetResult(status is >= 200 and < 300 or 404 ? null
                        : $"analytics data: {(status == 0 ? error ?? "no connection" : "HTTP " + status)}"));
            }
            catch (Exception ex)
            {
                done.TrySetResult($"analytics data: {ex.Message}");
            }
            return done.Task;
        }

        // ── JSON (no JSON library in the game; the shapes are fixed and small) ──

        /// <summary>One queued event: <c>{"id","t","name","p"}</c>. The player id is left out: the site takes it from the token.</summary>
        internal static string EventLine(string id, DateTime utc, string name, IDictionary<string, object> parameters)
        {
            var sb = new StringBuilder(256);
            sb.Append("{\"id\":\"").Append(id).Append("\",\"t\":\"")
              .Append(utc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture))
              .Append("\",\"name\":");
            AppendString(sb, name);
            sb.Append(",\"p\":{");
            bool first = true;
            if (parameters != null)
            {
                foreach (var kv in parameters)
                {
                    if (kv.Key == "player_id" || kv.Value == null) continue;
                    if (!first) sb.Append(',');
                    first = false;
                    AppendString(sb, kv.Key);
                    sb.Append(':');
                    AppendValue(sb, kv.Value);
                }
            }
            sb.Append("}}");
            return sb.ToString();
        }

        internal static string BatchBody(string batchId, string app, string platform, int pack, IList<string> lines, int count)
        {
            var sb = new StringBuilder(count * 300 + 128);
            sb.Append("{\"batch\":\"").Append(batchId).Append("\",\"app\":");
            AppendString(sb, app ?? "");
            sb.Append(",\"platform\":\"").Append(platform).Append("\",\"pack\":")
              .Append(pack.ToString(CultureInfo.InvariantCulture)).Append(",\"events\":[");
            for (int i = 0; i < count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(lines[i]);
            }
            sb.Append("]}");
            return sb.ToString();
        }

        /// <summary>A batch of one, for the Settings > Telemetry test event, which goes past the queue.</summary>
        internal static string SingleEventBody(string line)
        {
            var lines = new[] { line };
            return BatchBody(BatchId(lines, 1), Application.version, PlatformName(Application.platform),
                             GameDataPackService.ActiveVersion, lines, 1);
        }

        /// <summary>Same events, same id: a batch rebuilt after a restart still matches the copy the site may hold.</summary>
        internal static string BatchId(IList<string> lines, int count)
        {
            var ids = new StringBuilder(count * 33);
            for (int i = 0; i < count; i++) ids.Append(lines[i], 7, Math.Min(32, lines[i].Length - 7)).Append(',');
            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(ids.ToString()));
            var hex = new StringBuilder(64);
            foreach (byte b in hash) hex.Append(b.ToString("x2"));
            return hex.ToString();
        }

        internal static string PlatformName(RuntimePlatform p) => p switch
        {
            RuntimePlatform.Android      => "android",
            RuntimePlatform.IPhonePlayer => "ios",
            RuntimePlatform.WindowsEditor or RuntimePlatform.OSXEditor or RuntimePlatform.LinuxEditor => "editor",
            _ => "other",
        };

        static void AppendValue(StringBuilder sb, object v)
        {
            switch (v)
            {
                case bool b:     sb.Append(b ? "true" : "false"); break;
                case string s:   AppendString(sb, s); break;
                case int i:      sb.Append(i.ToString(CultureInfo.InvariantCulture)); break;
                case long l:     sb.Append(l.ToString(CultureInfo.InvariantCulture)); break;
                case float f:    AppendNumber(sb, f); break;
                case double d:   AppendNumber(sb, d); break;
                case DateTime t: AppendString(sb, t.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture)); break;
                default:
                    if (v is IConvertible c && v.GetType().IsPrimitive)
                        AppendNumber(sb, c.ToDouble(CultureInfo.InvariantCulture));
                    else
                        AppendString(sb, Convert.ToString(v, CultureInfo.InvariantCulture));
                    break;
            }
        }

        static void AppendNumber(StringBuilder sb, double d)
        {
            if (double.IsNaN(d) || double.IsInfinity(d)) d = 0d;
            sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
        }

        static void AppendString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s ?? "")
            {
                switch (c)
                {
                    case '"':  sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20 || c == (char)0x2028 || c == (char)0x2029) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
