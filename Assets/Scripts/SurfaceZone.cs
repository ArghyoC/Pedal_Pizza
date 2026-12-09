using UnityEngine;

/// summary
/// Marks an area as a surface type (dirt, grass, road... etc)
/// affects the bikes speed, pedal power, wobble, and resistsnce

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
        var col = GetComponent<Collider>();
        if (col != null) col.isTrigger = true;
    }
}
