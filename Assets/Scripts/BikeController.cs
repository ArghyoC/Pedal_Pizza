using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

/// <summary>
/// Pedal Pizza bike controller (Unity 6, new Input System).
///
/// Design: the Rigidbody stays upright (rotation frozen) and rolls over the ground on a
/// round collider, which handles small bumps smoothly. Balance is a separate "lean" value
/// that we simulate ourselves (an inverted pendulum). Bumps, off-road wobble and turning
/// push the lean around; the player pushes back with A/D. If lean passes fallAngle, the
/// rider falls. The visual model child is tilted to show the lean.
///
/// Controls: alternate left/right mouse click = pedal, mouse X = steer,
///           A/D = lean correction, W (held) = stand on pedals to absorb bumps, S = brake.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class BikeController : MonoBehaviour
{
    [Header("References")]
    [Tooltip("Child object holding the bike/rider mesh. Its pivot should be at ground level.")]
    public Transform model;

    [Header("Pedaling")]
    public float pedalKick = 4f;             // power added per good click
    public float maxPedalPower = 8f;         // cap (acceleration in m/s^2)
    public float pedalDecay = 6f;            // power lost per second
    public float minPedalInterval = 0.12f;   // faster clicks than this are ignored (anti-mash)
    public Vector2 sweetSpotInterval = new Vector2(0.22f, 0.6f); // full power inside this window
    public float offBeatPower = 0.6f;        // power multiplier for clicks outside the window
    public float sameButtonPenalty = 0.5f;   // pedalPower multiplier if you click the same button twice

    [Header("Movement")]
    public float baseDrag = 0.6f;            // terminal speed ~ pedalPower / drag
    public float brakeDrag = 4f;
    public float lateralGrip = 0.25f;        // 0..1 per physics step; higher = less sliding
    public float fullControlSpeed = 4f;      // speed at which steering/stability are at 100%

    [Header("Steering")]
    public float degreesPerMousePixel = 0.1f;
    public float maxYawRate = 120f;          // degrees per second

    [Header("Balance (lean in degrees)")]
    public float fallAngle = 35f;
    public float gravityFactor = 40f;        // how fast the bike falls over by itself
    public float lowSpeedInstability = 2f;   // gravity multiplier when nearly stopped
    public float leanControl = 120f;         // push from A/D
    public float turnLeanFactor = 1.2f;      // how much sharp turns at speed throw your balance
    public float leanDamping = 2.5f;
    public float noiseSpeed = 4f;            // wobble frequency
    public float roadWobble = 2f;            // wobble on plain road (no SurfaceZone)
    public float zoneBlendTime = 0.4f;       // seconds to fade in/out of a surface's effects
    public float standstillWobble = 0.15f;   // fraction of wobble that still applies when nearly stopped

    [Header("Bumps")]
    public float bumpThreshold = 0.25f;      // vertical speed change per physics step that counts as a bump
    public float bumpKick = 20f;             // lean velocity (deg/s) added per bump, before scaling
    public float bumpCooldown = 0.2f;        // seconds between bump kicks (one bump = one kick)
    public float maxBumpSpeed = 10f;         // speed at which bumps hit at full strength
    public float absorbMultiplier = 0.5f;    // bump kick multiplier while holding W

    [Header("Falling")]
    public float getUpTime = 1.5f;
    public float fallenVisualAngle = 80f;

    [Header("Debug")]
    public bool showDebug = true;            // on-screen speed / lean readout

    [Header("Events (hook up pizza damage, time penalty, UI here)")]
    public UnityEvent onFall;
    public UnityEvent onGetUp;
    public UnityEvent<float> onBump;         // severity (0+); use for pizza damage

    // ---- read-only values for the HUD ----
    public float Speed { get; private set; }
    public float Lean { get; private set; }                       // signed degrees
    public float Lean01 => Mathf.Clamp01(Mathf.Abs(Lean) / fallAngle);
    public bool IsFallen { get; private set; }
    public string CurrentSurface => ActiveZone != null ? ActiveZone.surfaceName : "Road";

    // ---- internals ----
    private Rigidbody rb;
    private float yaw, leanVel, pedalPower, steerAccum, yawRate, prevVy, bumpTimer;
    private float curPedalMult = 1f, curExtraDrag, curWobble, curBumpMult = 1f;
    private float leanInput; private bool braking, absorbing;
    private int lastPedalSide; private float lastPedalTime = -10f;
    private float lastGroundedTime = -10f; private Vector3 groundNormal = Vector3.up;
    private float fallTimer; private float fallSide = 1f;
    private readonly List<SurfaceZone> zones = new List<SurfaceZone>();
    private SurfaceZone ActiveZone => zones.Count > 0 ? zones[zones.Count - 1] : null;
    private bool Grounded => Time.time - lastGroundedTime < 0.1f;

    private void Awake()
    {
        rb = GetComponent<Rigidbody>();
        rb.constraints = RigidbodyConstraints.FreezeRotation;      // we handle yaw and lean ourselves
        rb.interpolation = RigidbodyInterpolation.Interpolate;     // smooth visuals
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        yaw = transform.eulerAngles.y;
        curWobble = roadWobble;
        if (model == null)
            Debug.LogWarning("BikeController: 'Model' is not assigned, so the bike will not visibly lean. Drag the Model child into the Model field.", this);
    }

    private void Start()
    {
        Cursor.lockState = CursorLockMode.Locked;                  // Esc releases it in the editor
    }

    // Read input every frame; consume it in FixedUpdate.
    private void Update()
    {
        var mouse = Mouse.current; var kb = Keyboard.current;
        if (mouse == null || kb == null) return;

        if (IsFallen) { steerAccum = 0f; return; }

        if (mouse.leftButton.wasPressedThisFrame) RegisterPedal(-1);
        if (mouse.rightButton.wasPressedThisFrame) RegisterPedal(+1);

        steerAccum += mouse.delta.ReadValue().x;
        leanInput = (kb.dKey.isPressed ? 1f : 0f) - (kb.aKey.isPressed ? 1f : 0f);
        braking = kb.sKey.isPressed;
        absorbing = kb.wKey.isPressed;
    }

    private void RegisterPedal(int side)
    {
        float now = Time.time;
        float interval = now - lastPedalTime;

        if (side == lastPedalSide)                       // same button twice: you fumbled
        {
            pedalPower *= sameButtonPenalty;
        }
        else if (interval >= minPedalInterval)           // alternating and not mashing
        {
            bool inSweetSpot = interval >= sweetSpotInterval.x && interval <= sweetSpotInterval.y;
            float kick = pedalKick * (inSweetSpot ? 1f : offBeatPower);
            pedalPower = Mathf.Min(pedalPower + kick, maxPedalPower);
        }
        lastPedalSide = side;
        lastPedalTime = now;
    }

    private void FixedUpdate()
    {
        float dt = Time.fixedDeltaTime;
        Vector3 v = rb.linearVelocity;

        // Vertical speed change over the last physics step = how hard we just hit something.
        float dvy = v.y - prevVy;

        var zone = ActiveZone;
        float blend = 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, zoneBlendTime));   // fade between surfaces
        curPedalMult = Mathf.Lerp(curPedalMult, zone != null ? zone.pedalMultiplier : 1f, blend);
        curExtraDrag = Mathf.Lerp(curExtraDrag, zone != null ? zone.extraDrag : 0f, blend);
        curWobble = Mathf.Lerp(curWobble, zone != null ? zone.wobble : roadWobble, blend);
        curBumpMult = Mathf.Lerp(curBumpMult, zone != null ? zone.bumpMultiplier : 1f, blend);
        float pedalMult = curPedalMult, extraDrag = curExtraDrag, wobble = curWobble, bumpMult = curBumpMult;

        // Speed along our heading.
        Vector3 local = Quaternion.Euler(0f, -yaw, 0f) * v;
        float fwdSpeed = local.z;
        Speed = Mathf.Abs(fwdSpeed);
        float speedFactor = Mathf.Clamp01(Speed / fullControlSpeed);

        if (IsFallen)
        {
            UpdateFallen(dt, ref local);
        }
        else
        {
            // ---- Steering ----
            float yawDelta = steerAccum * degreesPerMousePixel * speedFactor;   // no steering when stopped
            yawDelta = Mathf.Clamp(yawDelta, -maxYawRate * dt, maxYawRate * dt);
            steerAccum = 0f;
            yaw += yawDelta;
            yawRate = Mathf.Lerp(yawRate, yawDelta / dt, 0.2f);
            rb.MoveRotation(Quaternion.Euler(0f, yaw, 0f));

            // ---- Pedal force (along the ground surface) ----
            pedalPower = Mathf.MoveTowards(pedalPower, 0f, pedalDecay * dt);
            if (Grounded)
            {
                Vector3 fwd = Vector3.ProjectOnPlane(Quaternion.Euler(0f, yaw, 0f) * Vector3.forward, groundNormal).normalized;
                rb.AddForce(fwd * (pedalPower * pedalMult), ForceMode.Acceleration);
            }

            // ---- Balance simulation ----
            float leanAccel = 0f;
            leanAccel += Mathf.Sin(Lean * Mathf.Deg2Rad) * gravityFactor *
                         Mathf.Lerp(lowSpeedInstability, 1f, speedFactor);         // falls over by itself
            leanAccel -= yawRate * Speed * 0.1f * turnLeanFactor * speedFactor; // turning throws you outward
            leanAccel += leanInput * leanControl;                                   // player correction
            float noise = (Mathf.PerlinNoise(Time.time * noiseSpeed, 0.37f) - 0.5f) * 2f;
            leanAccel += noise * wobble * 10f * Mathf.Max(speedFactor, standstillWobble);                        // rough ground wobble

            // ---- Bump kick ----
            bumpTimer -= dt;
            float excess = Mathf.Abs(dvy) - bumpThreshold;
            if (excess > 0f && Speed > 0.5f && bumpTimer <= 0f)
            {
                bumpTimer = bumpCooldown;                                   // one bump = one kick
                float side = Random.value < 0.5f ? -1f : 1f;
                float speedScale = Mathf.Clamp01(Speed / maxBumpSpeed);
                float k = Mathf.Min(excess, 1.5f) * bumpKick * bumpMult * speedScale * (absorbing ? absorbMultiplier : 1f);
                leanVel += side * k;
                onBump?.Invoke(excess * bumpMult);
            }

            leanVel += leanAccel * dt;
            leanVel *= Mathf.Max(0f, 1f - leanDamping * dt);
            Lean += leanVel * dt;

            if (Mathf.Abs(Lean) >= fallAngle) Fall(Mathf.Sign(Lean));
        }

        // ---- Drag and sideways grip (horizontal only; vertical is left to gravity) ----
        float drag = baseDrag + extraDrag + (braking && !IsFallen ? brakeDrag : 0f);
        if (Grounded)
        {
            local.z *= 1f / (1f + drag * dt);
            local.x = Mathf.Lerp(local.x, 0f, lateralGrip);
        }
        rb.linearVelocity = Quaternion.Euler(0f, yaw, 0f) * local;
        prevVy = rb.linearVelocity.y;

        // ---- Visual lean ----
        if (model != null) model.localRotation = Quaternion.Euler(0f, 0f, -Lean);
    }

    /// <summary>Called by Pothole (or anything else) for a sudden hit: random lean kick plus speed loss.</summary>
    public void Jolt(float leanKick, float speedMultiplier, float severity)
    {
        if (IsFallen) return;
        leanVel += (Random.value < 0.5f ? -1f : 1f) * leanKick * (absorbing ? absorbMultiplier : 1f);
        Vector3 v = rb.linearVelocity;
        rb.linearVelocity = new Vector3(v.x * speedMultiplier, v.y, v.z * speedMultiplier);
        pedalPower *= speedMultiplier;
        onBump?.Invoke(severity);
    }

    private void Fall(float side)
    {
        IsFallen = true;
        fallTimer = getUpTime;
        fallSide = side;
        pedalPower = 0f;
        leanVel = 0f;
        onFall?.Invoke();
    }

    private void UpdateFallen(float dt, ref Vector3 local)
    {
        Lean = Mathf.MoveTowards(Lean, fallSide * fallenVisualAngle, 200f * dt);   // topple visually
        local.z *= 1f / (1f + 6f * dt);                                           // skid to a stop
        fallTimer -= dt;
        if (fallTimer <= 0f)
        {
            IsFallen = false;
            Lean = 0f; leanVel = 0f; pedalPower = 0f;
            onGetUp?.Invoke();
        }
    }

    private void OnGUI()
    {
        if (!showDebug) return;
        var style = new GUIStyle(GUI.skin.label) { fontSize = 20 };
        style.normal.textColor = Color.white;
        GUI.Label(new Rect(10, 10, 700, 40),
            $"Speed {Speed:F1}   Lean {Lean:F1} / {fallAngle:F0}   Surface {CurrentSurface}   Fallen {IsFallen}", style);
    }

    // ---- Ground contact (works for any ground: terrain, cubes, meshes) ----
    private void OnCollisionStay(Collision col)
    {
        for (int i = 0; i < col.contactCount; i++)
        {
            var c = col.GetContact(i);
            if (c.normal.y > 0.5f)
            {
                lastGroundedTime = Time.time;
                groundNormal = c.normal;
                return;
            }
        }
    }

    // ---- Surface zones (trigger volumes) ----
    private void OnTriggerEnter(Collider other)
    {
        var z = other.GetComponent<SurfaceZone>();
        if (z != null && !zones.Contains(z)) zones.Add(z);
    }

    private void OnTriggerExit(Collider other)
    {
        var z = other.GetComponent<SurfaceZone>();
        if (z != null) zones.Remove(z);
    }
}
