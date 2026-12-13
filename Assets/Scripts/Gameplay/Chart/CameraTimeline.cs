using System.Collections.Generic;
using UnityEngine;

namespace Arcade.Gameplay.Chart
{
    internal static class CameraTimeline
    {
        // Load preserves chart order for equal timestamps. Re-evaluate from the time alone
        // so a seek, a playback frame and an exported frame use the same camera pose.
        internal static (Vector3 Position, Vector3 EulerAngles, bool IsReset) Evaluate(
            List<ArcCamera> cameras, int timing, Vector3 position, Vector3 eulerAngles)
        {
            int start = 0, end = 0;
            while (end < cameras.Count && cameras[end].Timing <= timing)
            {
                if (cameras[end].CameraType == CameraEaseType.Reset) start = end;
                ++end;
            }

            // Each reset used to resample the entire prefix. Only the last such sample
            // survives in Percent, and none of those earlier transforms affect the pose.
            if (start > 0)
            {
                int resetTime = cameras[start].Timing;
                for (int i = 0; i < start; ++i) cameras[i].Update(resetTime);
            }

            bool isReset = true;
            for (int i = start; i < end; ++i)
            {
                ArcCamera camera = cameras[i];
                camera.Update(timing);
                // Include the reset's own offsets. A zero non-reset must not stop auto tilt.
                if (camera.CameraType != CameraEaseType.Reset)
                {
                    if (camera.Move.Equals(Vector3.zero) && camera.Rotate.Equals(Vector3.zero)) continue;
                    isReset = false;
                }
                position += new Vector3(-camera.Move.x, camera.Move.y, camera.Move.z) * camera.Percent / 100;
                eulerAngles += new Vector3(-camera.Rotate.y, -camera.Rotate.x, camera.Rotate.z) * camera.Percent;
            }
            return (position, eulerAngles, isReset);
        }
    }
}
