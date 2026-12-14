using UnityEngine;

public class ArcEffectPlane : MonoBehaviour
{
	public Camera ReferenceCamera;
	public Vector3 GetPositionOnPlane(Vector3 worldPos)
	{
		var cameraTransform = ReferenceCamera.transform;
		return GetPositionOnPlane(worldPos, cameraTransform.position, cameraTransform);
	}

	internal Vector3 GetPositionOnPlane(Vector3 worldPos, Vector3 cameraPosition, Transform cameraTransform)
	{
		Vector3 normal = cameraTransform.localToWorldMatrix.MultiplyVector(Vector3.forward);
		Vector3 offset = worldPos - cameraPosition;
		float alongNormal = Vector3.Dot(normal, offset);
		if (offset.sqrMagnitude <= 1e-10f || Mathf.Approximately(alongNormal, 0)) return worldPos;
		// Intersect the same camera ray without inverting a matrix or normalizing the ray twice.
		float fraction = Vector3.Dot(normal, transform.position - cameraPosition) / alongNormal;
		return fraction > 0 ? cameraPosition + offset * fraction : worldPos;
	}

	void OnDrawGizmosSelected()
	{
		if (ReferenceCamera != null)
		{
			Vector3 normal = -ReferenceCamera.transform.worldToLocalMatrix.inverse.MultiplyVector(Vector3.forward);
			Gizmos.color = Color.white;
			Gizmos.DrawLine(transform.position, transform.position + normal * 4);
		}
	}
}
