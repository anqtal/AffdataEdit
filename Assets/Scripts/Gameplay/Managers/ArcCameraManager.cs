using System.Collections.Generic;
using System.Linq;
using Arcade.Compose;
using UnityEngine;
using Arcade.Gameplay.Chart;

namespace Arcade.Gameplay
{
	public class ArcCameraManager : MonoBehaviour
	{
		public Camera GameplayCamera;
		public Transform SkyInputLabel;
		public static ArcCameraManager Instance { get; private set; }

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
		private static void ResetStaticState() => Instance = null;

		[HideInInspector]
		public float CurrentTilt = 0;

		[HideInInspector]
		public float EnwidenRatio = 0;

		[HideInInspector]
		[System.NonSerialized]
		public List<ArcCamera> Cameras = new List<ArcCamera>();
        public int Revision { get; private set; }

		[HideInInspector]
		public bool IsReset = true;

		public Vector3 ResetPosition => ResetPositionAt(BaseCameraZ(GameplayDesignResolution.y));
		public Vector3 ResetRotation => ResetRotationAt(BaseCameraZ(GameplayDesignResolution.y));

		private Vector3 ResetPositionAt(float z)
			=> new Vector3(0, 9f + 4.5f * EnwidenRatio, z + z * .5f * EnwidenRatio);

		private static Vector3 ResetRotationAt(float z)
			=> Matrix4x4.LookAt(new Vector3(0, 9, z), new Vector3(0, -5.5f, -20), Vector3.up).rotation.eulerAngles;

		private const float DesignWidth = 1280, DesignHeight = 720, DesignHeight4By3 = 960, DesignWidthWide = 1560;

		private Vector2 OutputResolution
		{
			get
			{
				RenderTexture output = GameplayCamera.targetTexture;
				return new Vector2(Mathf.Max(1, output ? output.width : Screen.width),
					Mathf.Max(1, output ? output.height : Screen.height));
			}
		}

		// The editor and its canvas still use the whole output, including the space outside
		// the reference playfield. Gameplay geometry uses the bounded, integral design size.
		public Vector2 DesignResolution
		{
			get
			{
				Vector2 output = OutputResolution;
				return output / Mathf.Min(output.x / DesignWidth, output.y / DesignHeight);
			}
		}

		internal Vector2 GameplayDesignResolution => GameplayDesignSize(OutputResolution);

		internal static Vector2 GameplayDesignSize(Vector2 output)
			=> output.y / output.x > DesignHeight / DesignWidth
				? new Vector2(DesignWidth, (int)Mathf.Min(DesignHeight4By3, output.y * (DesignWidth / output.x)))
				: new Vector2((int)Mathf.Min(DesignWidthWide, output.x * (DesignHeight / output.y)), DesignHeight);

		private static float Blend(float height) => Mathf.Clamp01((height - DesignHeight) / (DesignHeight4By3 - DesignHeight));
		private static float BaseCameraZ(float height) => (int)Mathf.Lerp(900, 800, Blend(height)) / 100f;

		// Keep free-camera navigation's continuous editor framing.
		public float AspectBlend => Blend(DesignResolution.y);

		// Match the central playfield without adding a viewport, render target or mask.
		// The extra space remains visible to the editor on extreme aspect ratios.
		private static float GameplayFieldOfView(Vector2 output, Vector2 design)
		{
			float fov = (int)Mathf.Lerp(50, 65, Blend(design.y));
			float heightFit = design.y * Mathf.Min(output.x / design.x, output.y / design.y) / output.y;
			return heightFit < 1f
				? 2 * Mathf.Atan(Mathf.Tan(fov * Mathf.Deg2Rad * .5f) / heightFit) * Mathf.Rad2Deg
				: fov;
		}

		internal void ResetSkyInputLine()
		{
			var skin = ArcSkinManager.Instance;
			if (!GameplayCamera || !skin || !skin.SkyInputLine || !skin.SkyInputLine.sprite) return;
			var line = skin.SkyInputLine;
			float width = GameplayDesignResolution.x;
			var scale = line.transform.localScale;
			scale.x = 6f * width / 100f * line.sprite.pixelsPerUnit / line.sprite.rect.width;
			line.transform.localScale = scale;
			var position = line.transform.localPosition;
			position.x = width / 100f;
			line.transform.localPosition = position;
		}

		private void Awake()
		{
			Instance = this;
		}
		private void Start()
		{
			ResetCamera();
		}

		public void Clean()
		{
			Cameras.Clear();
            Revision++;
		}
		public void Load(List<ArcCamera> cameras)
		{
			// Note: We replaced the inplace sort by sort to another list and reassign
			// just because we do not have stable inplace sort now in dot net
			Cameras = cameras.OrderBy(camera => camera.Timing).ToList();
			ArcGameplayManager.Instance.Chart.Cameras = Cameras;
            Revision++;
		}

		public void ResetCamera()
		{
			// Canvas resize callbacks can arrive while scene objects are being destroyed.
			if (!GameplayCamera || !SkyInputLabel) return;
			Vector2 output = OutputResolution;
			Vector2 design = GameplayDesignSize(output);
			bool freeCamera = AdeCameraManager.FreeCameraEnabled;
			GameplayCamera.fieldOfView = freeCamera || EditorCamera
				? Mathf.Lerp(50, 65, AspectBlend)
				: GameplayFieldOfView(output, design);
			GameplayCamera.nearClipPlane = 1f / 100f;
			// The editor shares this camera with its distant world-canvas background.
			GameplayCamera.farClipPlane = 10000f;
			SkyInputLabel.localPosition = new Vector3(-(design.x * .5f + (int)Mathf.Lerp(70, -10, Blend(design.y))) / 100f, .13f, 0);
			SkyInputLabel.localScale = new Vector3(.6667f, .6667f, 1);
			ResetSkyInputLine();
			if (freeCamera) return;
			GameplayCamera.transform.position = new Vector3(0, 9, BaseCameraZ(design.y));
			GameplayCamera.transform.LookAt(new Vector3(0, -5.5f, -20), new Vector3(0, 1, 0));
			IsReset = true;
		}

		private void Update()
		{
			if (Arcade.Compose.AdeCameraManager.FreeCameraEnabled) return;
			if (UpdateEditorCamera()) return;
			float z = BaseCameraZ(GameplayDesignResolution.y);
			UpdateCameraPosition(ArcGameplayManager.Instance.ChartTiming, z);
			UpdateCameraTilt(z);
		}

		public bool EditorCamera { get; set; }
		public Vector3 EditorCameraPosition { get; set; }
		public Vector3 EditorCameraRotation { get; set; }
		private bool UpdateEditorCamera()
		{
			if (EditorCamera)
			{
				GameplayCamera.transform.localPosition = EditorCameraPosition;
				GameplayCamera.transform.localRotation = Quaternion.Euler(EditorCameraRotation);
				return true;
			}
			return false;
		}

		private void UpdateCameraPosition(int currentTiming, float baseZ)
		{
			for (int i = 0; i < Cameras.Count; ++i)
			{
				ArcCamera c = Cameras[i];
				if (c.Timing > currentTiming) break;
				c.Update(currentTiming);
				if (c.CameraType == Chart.CameraEaseType.Reset)
				{
					for (int r = 0; r < i; ++r)
					{
						ArcCamera cr = Cameras[r];
						cr.Update(c.Timing);
					}
				}
			}
			Vector3 resetPosition = ResetPositionAt(baseZ);
			Vector3 resetRotation = ResetRotationAt(baseZ);
			Vector3 position = resetPosition;
			Vector3 rotation = resetRotation;
			IsReset = true;
			foreach (var c in Cameras)
			{
				if (c.Timing > currentTiming) break;
				if (c.CameraType == Chart.CameraEaseType.Reset)
				{
					IsReset = true;
					position = resetPosition;
					rotation = resetRotation;
				}
				else
				{
					// A zero movement and zero rotation are a no-op, including for automatic tilt.
					if (c.Move.Equals(Vector3.zero) && c.Rotate.Equals(Vector3.zero)) continue;
					IsReset = false;
				}
				position += new Vector3(-c.Move.x, c.Move.y, c.Move.z) * c.Percent / 100;
				rotation += new Vector3(-c.Rotate.y, -c.Rotate.x, c.Rotate.z) * c.Percent;
			}
			GameplayCamera.transform.localPosition = position;
			GameplayCamera.transform.localRotation = Quaternion.Euler(0, 0, rotation.z) * Quaternion.Euler(rotation.x, rotation.y, 0);
		}
		private void UpdateCameraTilt(float baseZ)
		{
			if (!IsReset)
			{
				CurrentTilt = 0;
				return;
			}
			var arcs = ArcArcManager.Instance;
			float target = ArcGameplayManager.Instance.Auto && ArcGameplayManager.Instance.IsPlaying
				? ArcadeAlphaAppearance.TiltTarget(arcs.ArcJudgePosLeft, arcs.ArcJudgePosRight, 1 + EnwidenRatio * .5f) : 0;
			CurrentTilt = ArcadeAlphaAppearance.StepTilt(CurrentTilt, target);
			GameplayCamera.transform.LookAt(new Vector3(0, -5.5f + 4.5f * EnwidenRatio, -20f + baseZ * .5f * EnwidenRatio), new Vector3(CurrentTilt, 1 - CurrentTilt, 0));
		}
	}
}

