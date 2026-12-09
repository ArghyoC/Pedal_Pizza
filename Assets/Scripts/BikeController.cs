using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

/// summary
/// Controlls for the bike (pedaling, movement, stearing, balance, bumps, falling, braking)

[RequireComponent(typeof(Rigidbody))]
public class BikeController : MonoBehaviour
{
    [Header("References")]
    public Transform model; // drag the bike mesh here

    [Header("Pedaling")]
    public float pedalKick = 4f;             
    public float maxPedalPower = 8f;         
    public float pedalDecay = 6f;            
    public float minPedalInterval = 0.12f;   
    public Vector2 sweetSpotInterval = new Vector2(0.22f, 0.6f); 
    public float offBeatPower = 0.6f;        
    public float sameButtonPenalty = 0.5f;   

    [Header("Movement")]
    public float baseDrag = 0.6f;            
    public float brakeDrag = 4f;
    public float lateralGrip = 0.25f;        
    public float fullControlSpeed = 4f;      

    [Header("Steering")]
    public float degreesPerMousePixel = 0.1f;
    public float maxYawRate = 120f;          

    [Header("Balance (lean in degrees)")]
    public float fallAngle = 35f;
    public float gravityFactor = 40f;        
    public float lowSpeedInstability = 2f;   
    public float leanControl = 120f;         
    public float turnLeanFactor = 1.2f;      
    public float leanDamping = 2.5f;
    public float noiseSpeed = 4f;            
    public float roadWobble = 2f;            
    public float zoneBlendTime = 0.4f;       
    public float standstillWobble = 0.15f;   

    [Header("Bumps")]
    public float bumpThreshold = 0.25f;      
    public float bumpKick = 20f;             
    public float bumpCooldown = 0.2f;        
    public float maxBumpSpeed = 10f;         
    public float absorbMultiplier = 0.5f;    

    [Header("Falling")]
    public float getUpTime = 1.5f;
    public float fallenVisualAngle = 80f;

    [Header("Debug")]
    public bool showDebug = true;            

    [Header("Events")]
    public UnityEvent onFall;
    public UnityEvent onGetUp;
    public UnityEvent<float> onBump;         

    public float Speed { get; private set; }
    public float Lean { get; private set; }                       
    public float Lean01 => Mathf.Clamp01(Mathf.Abs(Lean) / fallAngle);
    public bool IsFallen { get; private set; }
    public string CurrentSurface => activeZone != null ? activeZone.surfaceName : "Road";

    private Rigidbody rb;
    private float yaw;
    private float leanVel; 
    private float pedalPower; 
    private float steerAccum; 
    private float yawRate; 
    private float prevVy; 
    private float bumpTimer;
    private float curPedalMult = 1f;
    private float curExtraDrag; 
    private float curWobble; 
    private float curBumpMult = 1f;
    private float leanInput; 
    private bool braking; 
    private bool absorbing;
    private int lastPedalSide; 
    private float lastPedalTime = -10f;
    private float lastGroundedTime = -10f; 
    private Vector3 groundNormal = Vector3.up;
    private float fallTimer; 
    private float fallSide = 1f;
    
    // claude helped me write this list handling part because I kept getting null refs with LINQ
    private readonly List<SurfaceZone> zones = new List<SurfaceZone>();
    private SurfaceZone activeZone => zones.Count > 0 ? zones[zones.Count - 1] : null;
    private bool isGrounded => Time.time - lastGroundedTime < 0.1f;

    private void Start()
    {
        Cursor.lockState = CursorLockMode.Locked;                  
    }

    private void Awake()
    {
        rb = GetComponent<Rigidbody>();
        rb.constraints = RigidbodyConstraints.FreezeRotation;      
        rb.interpolation = RigidbodyInterpolation.Interpolate;     
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        yaw = transform.eulerAngles.y;
        curWobble = roadWobble;
        if (model == null)
            Debug.LogWarning("assign the model in inspector!!", this);
    }

    private void OnTriggerExit(Collider other)
    {
        var z = other.GetComponent<SurfaceZone>();
        if (z != null) zones.Remove(z);
    }

    private void Update()
    {
        var m = Mouse.current; 
        var kb = Keyboard.current;
        if (m == null || kb == null) return;

        if (IsFallen) 
        { 
            steerAccum = 0f; 
            return; 
        }

        if (m.leftButton.wasPressedThisFrame) RegisterPedal(-1);
        if (m.rightButton.wasPressedThisFrame) RegisterPedal(+1);

        steerAccum += m.delta.ReadValue().x;
        leanInput = (kb.dKey.isPressed ? 1f : 0f) - (kb.aKey.isPressed ? 1f : 0f);
        braking = kb.sKey.isPressed;
        absorbing = kb.wKey.isPressed;
    }

    private void RegisterPedal(int side)
    {
        float now = Time.time;
        float dt_press = now - lastPedalTime;

        if (side == lastPedalSide)                       
        {
            pedalPower *= sameButtonPenalty;
        }
        else if (dt_press >= minPedalInterval)           
        {
            bool sweet = dt_press >= sweetSpotInterval.x && dt_press <= sweetSpotInterval.y;
            float k = pedalKick * (sweet ? 1f : offBeatPower);
            pedalPower = Mathf.Min(pedalPower + k, maxPedalPower);
        }
        lastPedalSide = side;
        lastPedalTime = now;
    }

    private void FixedUpdate()
    {
        float dt = Time.fixedDeltaTime;
        Vector3 v = rb.linearVelocity;

        float dvy = v.y - prevVy;

        var z = activeZone;
        float blend = 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, zoneBlendTime));   
        curPedalMult = Mathf.Lerp(curPedalMult, z != null ? z.pedalMultiplier : 1f, blend);
        curExtraDrag = Mathf.Lerp(curExtraDrag, z != null ? z.extraDrag : 0f, blend);
        curWobble = Mathf.Lerp(curWobble, z != null ? z.wobble : roadWobble, blend);
        curBumpMult = Mathf.Lerp(curBumpMult, z != null ? z.bumpMultiplier : 1f, blend);
        float pMult = curPedalMult, xDrag = curExtraDrag, wob = curWobble, bMult = curBumpMult;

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
            float yawDelta = steerAccum * degreesPerMousePixel * speedFactor;   
            yawDelta = Mathf.Clamp(yawDelta, -maxYawRate * dt, maxYawRate * dt);
            steerAccum = 0f;
            yaw += yawDelta;
            yawRate = Mathf.Lerp(yawRate, yawDelta / dt, 0.2f);
            rb.MoveRotation(Quaternion.Euler(0f, yaw, 0f));

            pedalPower = Mathf.MoveTowards(pedalPower, 0f, pedalDecay * dt);
            if (isGrounded)
            {
                Vector3 fwd = Vector3.ProjectOnPlane(Quaternion.Euler(0f, yaw, 0f) * Vector3.forward, groundNormal).normalized;
                rb.AddForce(fwd * (pedalPower * pMult), ForceMode.Acceleration);
            }

            float leanAccel = 0f;
            leanAccel += Mathf.Sin(Lean * Mathf.Deg2Rad) * gravityFactor *
                         Mathf.Lerp(lowSpeedInstability, 1f, speedFactor);         
            leanAccel -= yawRate * Speed * 0.1f * turnLeanFactor * speedFactor; 
            leanAccel += leanInput * leanControl;                                   
            float noise = (Mathf.PerlinNoise(Time.time * noiseSpeed, 0.37f) - 0.5f) * 2f;
            leanAccel += noise * wob * 10f * Mathf.Max(speedFactor, standstillWobble);                        

            bumpTimer -= dt;
            float excess = Mathf.Abs(dvy) - bumpThreshold;
            if (excess > 0f && Speed > 0.5f && bumpTimer <= 0f)
            {
                bumpTimer = bumpCooldown;                                   
                float side = Random.value < 0.5f ? -1f : 1f;
                float speedScale = Mathf.Clamp01(Speed / maxBumpSpeed);
                float k = Mathf.Min(excess, 1.5f) * bumpKick * bMult * speedScale * (absorbing ? absorbMultiplier : 1f);
                leanVel += side * k;
                onBump?.Invoke(excess * bMult);
            }

            leanVel += leanAccel * dt;
            leanVel *= Mathf.Max(0f, 1f - leanDamping * dt);
            Lean += leanVel * dt;

            if (Mathf.Abs(Lean) >= fallAngle) Fall(Mathf.Sign(Lean));
        }

        float drag = baseDrag + xDrag + (braking && !IsFallen ? brakeDrag : 0f);
        if (isGrounded)
        {
            local.z *= 1f / (1f + drag * dt);
            local.x = Mathf.Lerp(local.x, 0f, lateralGrip);
        }
        rb.linearVelocity = Quaternion.Euler(0f, yaw, 0f) * local;
        prevVy = rb.linearVelocity.y;

        if (model != null) model.localRotation = Quaternion.Euler(0f, 0f, -Lean);
    }

    public void Jolt(float lKick, float sMult, float sev)
    {
        if (IsFallen) return;
        leanVel += (Random.value < 0.5f ? -1f : 1f) * lKick * (absorbing ? absorbMultiplier : 1f);
        Vector3 v = rb.linearVelocity;
        rb.linearVelocity = new Vector3(v.x * sMult, v.y, v.z * sMult);
        pedalPower *= sMult;
        onBump?.Invoke(sev);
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
        Lean = Mathf.MoveTowards(Lean, fallSide * fallenVisualAngle, 200f * dt);   
        local.z *= 1f / (1f + 6f * dt);                                           
        fallTimer -= dt;
        if (fallTimer <= 0f)
        {
            IsFallen = false;
            Lean = 0f; leanVel = 0f; pedalPower = 0f;
            onGetUp?.Invoke();
        }
    }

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

    private void OnTriggerEnter(Collider other)
    {
        var z = other.GetComponent<SurfaceZone>();
        if (z != null && !zones.Contains(z)) zones.Add(z);
    }

    private void OnGUI()
    {
        if (!showDebug) return;
        var style = new GUIStyle(GUI.skin.label) { fontSize = 20 };
        style.normal.textColor = Color.white;
        GUI.Label(new Rect(10, 10, 700, 40),
            $"Speed {Speed:F1}   Lean {Lean:F1} / {fallAngle:F0}   Surface {CurrentSurface}   Fallen {IsFallen}", style);
    }
}