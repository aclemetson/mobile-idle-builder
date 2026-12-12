using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Recorder;
using UnityEditor.Recorder.Encoder;
using UnityEditor.Recorder.Input;
using UnityEngine;
using UnityEngine.Rendering;

namespace MobileIdleBuilder.Capture.Editor
{
    /// <summary>
    /// Records trailer shots in Play mode. Each shot's camera move is the <c>capture</c> block of its segment in the
    /// local timeline (<c>scripts/social/local/trailer.json</c>, content stays local):
    /// <code>"capture": { "keys": [ { "t": 0, "at": [10, 7], "yaw": 20, "pitch": 32, "dist": 14, "fov": 50 }, ... ],
    ///              "h_fov_scale": 0.62, "preroll": 0.5, "settle": false }</code>
    /// Only the camera is recorded (Unity Recorder, camera input), so the HUD never shows; in-world UI (progress bars,
    /// port arrows, floating text, items' fallback icon tiles) is hidden for the take. Each format is a separate
    /// take at 30 fps: <c>scripts/social/out/footage/&lt;shot&gt;_&lt;v|h&gt;.mp4</c>, which video.py picks up.
    /// <para>Call from the MCP <c>execute_code</c> or the menu while playing: <see cref="Record"/>, <see cref="Pose"/>
    /// (hold a frame of the move to check framing), <see cref="Release"/>. Never touches the save.</para>
    /// </summary>
    public static class TrailerCapture
    {
        public const string Timeline = "scripts/social/local/trailer.json";
        public const string FootageDir = "scripts/social/out/footage";
        private const int Fps = 30;

        /// <summary>What the capture is doing, for polling from MCP.</summary>
        public static string Status { get; private set; } = "idle";

        private static TrailerCameraPath _path;
        private static string _format = "v";
        private static float _t0, _holdT = -1f, _duration, _preroll;
        private static readonly Queue<string> _takes = new();
        private static string _shot;
        private static RecorderController _controller;
        private static bool _recording, _hooked;
        private static MonoBehaviour _cameraController;
        private static readonly List<Behaviour> _hidden = new();   // in-world UI switched off for the shot
        private static readonly List<Renderer> _hiddenRenderers = new();
        private static float _savedFov;

        // ── Entry points ──────────────────────────────────────────────────────

        /// <summary>Records <paramref name="shot"/> in each of <paramref name="formats"/> ("vh", "v" or "h"), one after the other.</summary>
        public static string Record(string shot, string formats = "vh")
        {
            if (!EditorApplication.isPlaying) return Status = "error: enter Play mode first";
            if (_recording) return Status = "error: already recording " + _shot;
            var (path, dur, error) = Load(shot);
            if (error != null) return Status = "error: " + error;
            _path = path; _shot = shot; _duration = dur; _holdT = -1f;
            _takes.Clear();
            foreach (char c in formats) if (c == 'v' || c == 'h') _takes.Enqueue(c.ToString());
            if (_takes.Count == 0) return Status = "error: formats must be v, h or vh";
            Hook();
            NextTake();
            return Status;
        }

        /// <summary>Holds the camera at <paramref name="t"/> seconds into <paramref name="shot"/> (framing check; screenshot the Game view).</summary>
        public static string Pose(string shot, float t, string format = "v")
        {
            if (!EditorApplication.isPlaying) return Status = "error: enter Play mode first";
            if (_recording) return Status = "error: recording";
            var (path, _, error) = Load(shot);
            if (error != null) return Status = "error: " + error;
            _path = path; _shot = shot; _format = format; _holdT = Mathf.Max(0f, t);
            Hook();
            return Status = $"posed {shot} at {t:0.0}s ({format})";
        }

        /// <summary>Gives the camera back to the game.</summary>
        public static string Release()
        {
            if (_recording) StopTake(abort: true);
            _takes.Clear();
            Unhook();
            return Status = "idle";
        }

        [MenuItem("Tools/Trailer/Release Camera")]
        private static void ReleaseMenu() => Release();

        // ── Timeline ──────────────────────────────────────────────────────────

        internal static (TrailerCameraPath path, float duration, string error) Load(string shot)
        {
            // trailer.json first, then every other timeline in local/ (one per clip), so a clip's new shots live
            // in its own file; the first segment with this shot and a capture block wins.
            string main = Path.Combine(ProjectRoot, Timeline);
            var files = new List<string>();
            if (File.Exists(main)) files.Add(main);
            string dir = Path.GetDirectoryName(main);
            if (Directory.Exists(dir))
                foreach (var f in Directory.GetFiles(dir, "*.json"))
                    if (!string.Equals(Path.GetFullPath(f), Path.GetFullPath(main), StringComparison.OrdinalIgnoreCase)) files.Add(f);
            if (files.Count == 0) return (null, 0f, $"no timeline in {Path.GetDirectoryName(Timeline)}");
            bool seen = false;
            foreach (var file in files)
            {
                JObject root;
                try { root = JObject.Parse(File.ReadAllText(file)); } catch (Exception) { continue; }
                if (!(root["segments"] is JArray segs)) continue;
                foreach (var seg in segs)
                {
                    if ((string)seg["shot"] != shot) continue;
                    seen = true;
                    if (!(seg["capture"] is JObject cap) || cap["keys"] == null) continue;
                    return (Parse(cap), (float?)seg["dur"] ?? 4f, null);
                }
            }
            return (null, 0f, seen ? $"shot '{shot}' has no capture block with keys" : $"no shot '{shot}' in any timeline");
        }

        /// <summary>Reads a <c>capture</c> block into a camera path (missing fields carry over from the previous key).</summary>
        public static TrailerCameraPath Parse(JObject cap)
        {
            var path = new TrailerCameraPath();
            if (cap["h_fov_scale"] != null) path.LandscapeFovScale = (float)cap["h_fov_scale"];
            path.Aim = (string)cap["aim"];
            path.Settle = cap["settle"] != null && (bool)cap["settle"];
            var prev = new TrailerCameraPath.Key { Pitch = 35f, Dist = 16f, Fov = 50f };
            foreach (var k in cap["keys"] ?? new JArray())
            {
                var key = prev;
                key.T = (float?)k["t"] ?? prev.T;
                if (k["at"] is JArray at && at.Count == 2) key.At = new Vector2((float)at[0], (float)at[1]);
                key.Yaw   = (float?)k["yaw"]   ?? prev.Yaw;
                key.Pitch = (float?)k["pitch"] ?? prev.Pitch;
                key.Dist  = (float?)k["dist"]  ?? prev.Dist;
                key.Fov   = (float?)k["fov"]   ?? prev.Fov;
                path.Keys.Add(key);
                prev = key;
            }
            _preroll = (float?)cap["preroll"] ?? 0.5f;
            return path;
        }

        private static string ProjectRoot => Path.GetDirectoryName(Application.dataPath);

        // ── Takes ─────────────────────────────────────────────────────────────

        private static void NextTake()
        {
            if (_takes.Count == 0)
            {
                Unhook();
                Status = $"done {_shot}";
                Debug.Log($"[TrailerCapture] {Status}");
                return;
            }
            _format = _takes.Dequeue();
            bool portrait = _format == "v";

            var input = new CameraInputSettings
            {
                Source = ImageSource.MainCamera,
                OutputWidth = portrait ? 1080 : 1920,
                OutputHeight = portrait ? 1920 : 1080,
                CaptureUI = false,
                FlipFinalOutput = false,
            };
            StartRecorder(input, $"{_shot}_{_format}");
        }

        /// <summary>
        /// Records the Game view as the player sees it, HUD included, for <paramref name="seconds"/>: for shots whose
        /// subject is a screen of the game (the Cyclotron, the research tree) rather than the world. Portrait
        /// 1080x1920 (the Recorder sets the Game view to it), saved as <c>&lt;shot&gt;.mp4</c>, which video.py uses
        /// for both formats (a segment's <c>"fit": "blur"</c> sets it over a blurred copy in 16:9). The camera is
        /// left to the game; drive the screen yourself while it records.
        /// </summary>
        public static string RecordScreen(string shot, float seconds)
        {
            if (!EditorApplication.isPlaying) return Status = "error: enter Play mode first";
            if (_recording) return Status = "error: already recording " + _shot;
            _shot = shot; _duration = seconds; _preroll = 0f;
            _takes.Clear();
            var input = new GameViewInputSettings { OutputWidth = 1080, OutputHeight = 1920, FlipFinalOutput = false };
            StartRecorder(input, shot);
            return Status;
        }

        private static bool StartRecorder(ImageInputSettings input, string fileName)
        {
            var movie = ScriptableObject.CreateInstance<MovieRecorderSettings>();
            movie.name = fileName;
            movie.Enabled = true;
            movie.EncoderSettings = new CoreEncoderSettings
            {
                Codec = CoreEncoderSettings.OutputCodec.MP4,
                // "High" is about 9 Mbps Baseline, which breaks star fields and grids into blocks; footage is
                // re-encoded by video.py anyway, so record near-lossless.
                EncodingQuality = CoreEncoderSettings.VideoEncodingQuality.Custom,
                EncodingProfile = CoreEncoderSettings.H264EncodingProfile.High,
                TargetBitRate = 80f,
                KeyframeDistance = 30,
            };
            movie.CaptureAudio = false;
            movie.ImageInputSettings = input;
            Directory.CreateDirectory(Path.Combine(ProjectRoot, FootageDir));
            movie.OutputFile = Path.Combine(ProjectRoot, FootageDir, fileName).Replace('\\', '/');

            var settings = ScriptableObject.CreateInstance<RecorderControllerSettings>();
            settings.AddRecorderSettings(movie);
            settings.SetRecordModeToManual();
            settings.FrameRatePlayback = FrameRatePlayback.Constant;
            settings.FrameRate = Fps;
            settings.CapFrameRate = true;

            _controller = new RecorderController(settings);
            _controller.PrepareRecording();
            if (!_controller.StartRecording())
            {
                Status = $"error: Recorder refused to start {fileName}";
                Release();
                return false;
            }
            _recording = true;
            _t0 = Time.time;
            Status = $"recording {fileName}";
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
            return true;
        }

        private static void Tick()
        {
            if (!_recording) { EditorApplication.update -= Tick; return; }
            if (!EditorApplication.isPlaying) { StopTake(abort: true); Unhook(); Status = "error: Play mode ended"; return; }
            if (Time.time - _t0 >= _preroll + _duration + 0.3f) StopTake(abort: false);
        }

        private static void StopTake(bool abort)
        {
            EditorApplication.update -= Tick;
            if (_controller != null && _controller.IsRecording()) _controller.StopRecording();
            _controller = null;
            _recording = false;
            if (!abort) NextTake();
        }

        // ── Camera ────────────────────────────────────────────────────────────

        // Shot time: held for a pose; during a take the camera holds the first key through the preroll.
        private static float ShotTime => _holdT >= 0f ? _holdT : Mathf.Max(0f, Time.time - _t0 - _preroll);

        private static void Hook()
        {
            if (_hooked) return;
            var cam = Camera.main;
            if (cam != null)
            {
                _savedFov = cam.fieldOfView;
                // The game's camera rig updates the brain itself; switched off, the camera is ours.
                _cameraController = UnityEngine.Object.FindAnyObjectByType<CameraController>();
                if (_cameraController != null) _cameraController.enabled = false;
            }
            // Building progress bars are drawn in the world, so the camera would record them.
            foreach (var bars in UnityEngine.Object.FindObjectsByType<BuildingProgressBars>(FindObjectsSortMode.None))
                if (bars.enabled) { bars.enabled = false; _hidden.Add(bars); }
            // So are the arrows on ports that still want a belt (the game toggles their objects, so hide the renderers).
            foreach (var arrow in UnityEngine.Object.FindObjectsByType<PortGroundArrow>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                foreach (var r in arrow.GetComponentsInChildren<Renderer>(true))
                    if (r.enabled) { r.enabled = false; _hiddenRenderers.Add(r); }
            RenderPipelineManager.beginCameraRendering += Apply;
            _hooked = true;
        }

        private static void Unhook()
        {
            if (!_hooked) return;
            RenderPipelineManager.beginCameraRendering -= Apply;
            _hooked = false;
            var cam = Camera.main;
            if (cam != null) cam.fieldOfView = _savedFov;
            if (_cameraController != null) _cameraController.enabled = true;
            _cameraController = null;
            foreach (var b in _hidden) if (b != null) b.enabled = true;
            _hidden.Clear();
            foreach (var r in _hiddenRenderers) if (r != null) r.enabled = true;
            _hiddenRenderers.Clear();
            _holdT = -1f;
        }

        // Text drawn in the world (the "+N" popups over the Demon and fields, colour-blind item labels) comes and goes
        // during a take, so it is hidden every frame: the footage shows the game, never its UI.
        private static void HideWorldText()
        {
            // An item with no 3D look rides as a flat icon tile (ConveyorVisualizer's fallback; every Biology item
            // so far): UI, not the game, so it is left out of the shot too.
            foreach (var r in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
                if (r.enabled && r.gameObject.name == "ConveyorItemTile") { r.enabled = false; _hiddenRenderers.Add(r); }
            foreach (var text in UnityEngine.Object.FindObjectsByType<TMPro.TextMeshPro>(FindObjectsSortMode.None))
            {
                var r = text.GetComponent<Renderer>();
                if (r != null && r.enabled) { r.enabled = false; _hiddenRenderers.Add(r); }
            }
        }

        // SpaceSky.shader turns the whole sky (black hole included) by _SkyTime * _SkySpin about this axis.
        private static readonly Vector3 SkySpinAxis = new(0.15f, 1f, 0.1f);

        /// <summary>The camera yaw and pitch that centre the Physics sky's black hole right now.</summary>
        private static bool SkyBlackHole(out float yaw, out float pitch)
        {
            yaw = pitch = 0f;
            var sky = RenderSettings.skybox;
            if (sky == null || !sky.HasProperty("_BHDir")) return false;
            Vector3 b = sky.GetVector("_BHDir");
            float angle = sky.GetFloat("_SkyTime") * sky.GetFloat("_SkySpin");
            (yaw, pitch) = TrailerCameraPath.AnglesOf(TrailerCameraPath.UnspinSky(b.normalized, SkySpinAxis, angle));
            return true;
        }

        private static void Apply(ScriptableRenderContext _, Camera cam)
        {
            if (_path == null || cam != Camera.main) return;
            HideWorldText();
            var grid = UnityEngine.Object.FindAnyObjectByType<GridRenderer>();
            float cs = grid != null ? grid.CellSize : 1.5f;
            var key = _path.Evaluate(ShotTime);
            if (_path.Aim == "black_hole" && SkyBlackHole(out var aimYaw, out var aimPitch))
            {
                key.Yaw += aimYaw;
                key.Pitch += aimPitch;
            }
            var (pos, rot) = TrailerCameraPath.Place(key, cs);
            if (grid != null) { pos = grid.transform.TransformPoint(pos); rot = grid.transform.rotation * rot; }
            cam.transform.SetPositionAndRotation(pos, rot);
            cam.fieldOfView = _path.FovFor(key, _format);
        }
    }
}
