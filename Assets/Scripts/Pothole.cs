using UnityEngine;

/// <summary>
/// A pothole stand-in: a trigger volume that jolts the bike when it rides in.
/// Put this on an empty GameObject with a Box Collider (Is Trigger ticked).
/// Do NOT also add a SurfaceZone to it. The collider must be a trigger, otherwise it is a solid wall.
/// Add a flat dark disc as a child for the visual (remove that disc's collider).
/// </summary>
public class Pothole : MonoBehaviour
{
    [Tooltip("Sideways lean kick in degrees/second. Higher = harder to stay upright.")]
    public float leanKick = 40f;

    [Tooltip("Speed kept after the hit. 0.5 = lose half your speed.")]
    [Range(0.2f, 1f)] public float speedMultiplier = 0.5f;

    [Tooltip("Passed to the bike's onBump event (use for pizza damage).")]
    public float severity = 1.5f;

    [Tooltip("Seconds before this pothole can jolt again.")]
    public float cooldown = 1f;

    private float lastHitTime = -10f;

    private void Reset()
    {
        var col = GetComponent<Collider>();
        if (col != null) col.isTrigger = true;
    }

    private void OnTriggerEnter(Collider other)
    {
        if (Time.time - lastHitTime < cooldown) return;
        var bike = other.GetComponentInParent<BikeController>();
        if (bike == null) return;
        lastHitTime = Time.time;
        bike.Jolt(leanKick, speedMultiplier, severity);
    }
}
