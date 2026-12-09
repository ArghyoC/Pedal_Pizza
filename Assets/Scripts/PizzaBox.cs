using UnityEngine;
using UnityEngine.Events;

/// summary
/// Pizza box that visibly gets more damaged as its condition drops.
/// Condition runs from 1 (perfect) to 0 (ruined). Damage makes the box:
/// squash flatter, tilt crooked, and open its lid
/// shift from a clean color to a greasy brown

public class PizzaBox : MonoBehaviour
{
    [Header("Parts")]
    [Tooltip("Empty object at the lid's hinge edge. The lid mesh is a child of it.")]
    public Transform lidPivot;
    [Tooltip("Every mesh that should change color (box base and lid).")]
    public Renderer[] renderers;

    [Header("Damage amounts (condition is 0 to 1)")]
    [Range(0f, 1f)] public float fallDamage = 0.25f;
    public float bumpDamagePerSeverity = 0.04f;
    public float minBumpSeverity = 0.1f;          // ignore small bumps

    // how the box will look
    [Header("Look")]
    public Color cleanColor = new Color(0.95f, 0.88f, 0.70f);
    public Color damagedColor = new Color(0.40f, 0.26f, 0.14f);
    public float maxLidAngle = 40f;
    public float squishAmount = 0.45f;
    public float maxTilt = 25f;
    public float smoothing = 10f;

    [Header("Debug")]
    public bool showDebug = true;

    public UnityEvent<float> onConditionChanged;

    public float Condition { get; private set; } = 1f;

    private Vector3 baseScale, basePos;
    private Quaternion baseRot;
    private float lidAngle, tiltZ, tiltX, targetTiltZ, targetTiltX, shake;
    private MaterialPropertyBlock block;

    private void Awake()
    {
        baseScale = transform.localScale;
        basePos = transform.localPosition;
        baseRot = transform.localRotation;
        block = new MaterialPropertyBlock();
        ApplyColor(cleanColor);
    }

    // Called by the bike's events
    public void OnFall() { Damage(fallDamage); }

    public void OnBump(float severity)
    {
        if (severity < minBumpSeverity) return;
        Damage(severity * bumpDamagePerSeverity);
    }

    public void Damage(float amount)
    {
        if (amount <= 0f) return;
        Condition = Mathf.Clamp01(Condition - amount);

        // Each hit knocks the box more crooked and in a random direction
        float push = maxTilt * Mathf.Clamp01(amount * 4f);
        targetTiltZ = Mathf.Clamp(targetTiltZ + Random.Range(-1f, 1f) * push, -maxTilt, maxTilt);
        targetTiltX = Mathf.Clamp(targetTiltX + Random.Range(-1f, 1f) * push * 0.5f, -maxTilt, maxTilt);
        shake = Mathf.Min(shake + amount * 0.4f, 0.12f);

        onConditionChanged?.Invoke(Condition);
    }

    [ContextMenu("Test damage (20%)")]
    private void TestDamage() { Damage(0.2f); }

    [ContextMenu("Reset condition")]
    public void ResetCondition()
    {
        Condition = 1f;
        targetTiltZ = targetTiltX = 0f;
        onConditionChanged?.Invoke(Condition);
    }

    // Visuals
    private void Update()
    {
        float damage = 1f - Condition;
        float k = 1f - Mathf.Exp(-smoothing * Time.deltaTime);

        lidAngle = Mathf.Lerp(lidAngle, damage * maxLidAngle, k);
        tiltZ = Mathf.Lerp(tiltZ, targetTiltZ, k);
        tiltX = Mathf.Lerp(tiltX, targetTiltX, k);
        shake = Mathf.MoveTowards(shake, 0f, 0.5f * Time.deltaTime);

        float squish = Mathf.Lerp(1f, 1f - squishAmount, damage);
        float spread = Mathf.Lerp(1f, 1.1f, damage);          // squashed boxes bulge slightly
        transform.localScale = new Vector3(baseScale.x * spread, baseScale.y * squish, baseScale.z * spread);
        transform.localRotation = baseRot * Quaternion.Euler(tiltX, 0f, tiltZ);
        transform.localPosition = basePos + (shake > 0.001f ? Random.insideUnitSphere * shake : Vector3.zero);

        if (lidPivot != null) lidPivot.localRotation = Quaternion.Euler(-lidAngle, 0f, 0f);

        ApplyColor(Color.Lerp(cleanColor, damagedColor, damage));
    }

    private void ApplyColor(Color c)
    {
        if (renderers == null) return;
        block.SetColor("_BaseColor", c);
        block.SetColor("_Color", c);       // fallback for other shaders
        foreach (var r in renderers)
            if (r != null) r.SetPropertyBlock(block);
    }

    private void OnGUI()
    {
        if (!showDebug) return;
        var style = new GUIStyle(GUI.skin.label) { fontSize = 20 };
        style.normal.textColor = Color.white;
        GUI.Label(new Rect(10, 45, 400, 40), $"Pizza {Condition * 100f:F0}%", style);
    }
}
