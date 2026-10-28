using UnityEngine;

/// <summary>
/// Marks an area as a surface type (dirt, grass, gravel...).
/// Put this on a GameObject with a Collider set to "Is Trigger" that covers the area
/// (make the box tall enough that the bike is inside it while riding).
/// BikeController reads these values while the bike is inside the zone.
/// If zones overlap, the most recently entered zone wins.
/// </summary>
public class SurfaceZone : MonoBehaviour
{
    public string surfaceName = "Dirt";

    [Tooltip("1 = same pedal power as road. Lower = slower off-road.")]
    [Range(0f, 1.5f)] public float pedalMultiplier = 0.7f;

    [Tooltip("Extra rolling resistance added on top of the bike's base drag.")]
    [Range(0f, 5f)] public float extraDrag = 0.4f;

    [Tooltip("Continuous random wobble applied to the lean. 0 = smooth.")]
    [Range(0f, 10f)] public float wobble = 3f;

    [Tooltip("Scales how hard bumps knock the bike's balance on this surface.")]
    [Range(0f, 3f)] public float bumpMultiplier = 1.5f;

    private void Reset()
    {
        // Convenience: when you add the component, make sure the collider is a trigger.
        var col = GetComponent<Collider>();
        if (col != null) col.isTrigger = true;
    }
}
