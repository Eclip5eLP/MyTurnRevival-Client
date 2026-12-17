// REVIVAL: a picture of a battle board as the battle camera sees it, for the map picker.
using UnityEngine;

namespace Revival.Game.Battle
{
    public static class BattleMapPreview
    {
        const int Layer = 31;   // used by nothing else: the preview camera sees only the board on it

        // The battle camera in the board's own space. The battle puts the board at (0, 0, 15) tilted -50 degrees in front of a
        // level camera at (0, 0, -1.5) with a 33 degree field of view (christmas_village/layout.py).
        static readonly Vector3 CameraPosition = new Vector3(0f, 12.64f, -10.61f);
        static readonly Vector3 CameraAngles = new Vector3(50f, 0f, 0f);
        const float FieldOfView = 33f;

        static readonly Vector3 FarAway = new Vector3(0f, -1000f, 0f);

        /// <summary>Renders the board and destroys it, all in this frame, so it is never seen on screen.
        /// The caller releases and destroys the texture.</summary>
        public static RenderTexture Render(GameObject board, int width, int height)
        {
            var stage = new GameObject("RevivalBoardPreview");
            stage.transform.position = FarAway;
            var texture = new RenderTexture(width, height, 24);
            try
            {
                board.transform.SetParent(stage.transform, false);
                foreach (Transform t in board.GetComponentsInChildren<Transform>(true))
                {
                    t.gameObject.layer = Layer;
                }
                var eye = new GameObject("Camera");
                eye.transform.SetParent(stage.transform, false);
                eye.transform.localPosition = CameraPosition;
                eye.transform.localEulerAngles = CameraAngles;
                Camera camera = eye.AddComponent<Camera>();
                camera.enabled = false;
                camera.fieldOfView = FieldOfView;
                camera.nearClipPlane = 0.3f;
                camera.farClipPlane = 200f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                camera.cullingMask = 1 << Layer;
                camera.targetTexture = texture;
                camera.Render();
                camera.targetTexture = null;
            }
            finally
            {
                Object.DestroyImmediate(stage);
            }
            return texture;
        }
    }
}
