using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The Physics world's space sky behind the title screen, drawn into a small texture: the sky shader is far
    /// too heavy for a phone's full resolution. The camera is a child of the title overlay, so it survives into the
    /// game scene with it (DontDestroyOnLoad) and the sky keeps drawing until the overlay goes: when the camera
    /// belonged to the loading scene, the sky went black for the last moments of loading. It carries its own
    /// <see cref="Skybox"/> because the game scene takes over <see cref="RenderSettings.skybox"/> once it is active.
    /// </summary>
    public sealed class TitleSky : MonoBehaviour
    {
        private const float Fov        = 50f;
        private const float BlackHoleY = 0.45f;   // -1 bottom .. 1 top of the screen: above the title
        private const float DriftSpeed = 0.35f;   // degrees per second
        private const int   ShortSide  = 480;     // pixels
        private static readonly Vector3 BlackHoleDir = new(0.42f, -0.30f, 0.86f);   // SpaceSky.shader _BHDir

        private Camera _camera;

        /// <summary>Null when the sky is not available; the title then keeps its plain dark background.</summary>
        public RenderTexture Texture { get; private set; }

        private void Awake()
        {
            var screenCam = FindFirstObjectByType<Camera>();
            var go = new GameObject("TitleSky");
            go.transform.SetParent(transform, false);
            var cam = go.AddComponent<Camera>();
            if (!SpaceBackdrop.Apply(cam, new WorldTheme { backdrop = SpaceBackdrop.BackdropId }))
            {
                Destroy(go);
                return;
            }
            go.AddComponent<Skybox>().material = RenderSettings.skybox;   // Apply just set it to the space sky

            // The skybox is shared by the whole scene: the screen's camera must not draw it at full size as well.
            if (screenCam != null)
            {
                screenCam.clearFlags      = CameraClearFlags.SolidColor;
                screenCam.backgroundColor = Color.black;
            }

            Vector2Int size = SizeFor(Screen.width, Screen.height);
            Texture = new RenderTexture(size.x, size.y, 24) { name = "TitleSky" };

            cam.targetTexture = Texture;
            cam.cullingMask   = 0;
            cam.allowHDR      = false;
            cam.allowMSAA     = false;
            cam.fieldOfView   = Fov;
            float pitch = Mathf.Atan(BlackHoleY * Mathf.Tan(Fov * 0.5f * Mathf.Deg2Rad)) * Mathf.Rad2Deg;
            cam.transform.rotation = Quaternion.LookRotation(BlackHoleDir) * Quaternion.Euler(pitch, 0f, 0f);
            _camera = cam;
        }

        private void Update()
        {
            if (_camera != null) _camera.transform.Rotate(0f, DriftSpeed * Time.unscaledDeltaTime, 0f, Space.Self);
        }

        private void OnDestroy()
        {
            if (_camera != null) Destroy(_camera.gameObject);
            if (Texture == null) return;
            if (_camera != null) _camera.targetTexture = null;
            Texture.Release();
            Destroy(Texture);
        }

        /// <summary>The screen's shape with its short side at most <see cref="ShortSide"/> pixels.</summary>
        internal static Vector2Int SizeFor(int width, int height)
        {
            float scale = Mathf.Min(1f, ShortSide / (float)Mathf.Max(1, Mathf.Min(width, height)));
            return new Vector2Int(Mathf.Max(1, Mathf.RoundToInt(width * scale)), Mathf.Max(1, Mathf.RoundToInt(height * scale)));
        }
    }
}
