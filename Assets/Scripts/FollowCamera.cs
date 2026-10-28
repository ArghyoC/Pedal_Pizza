using UnityEngine;

/// <summary>
/// Simple chase camera for the bike. Attach to the Main Camera and drag the bike into Target.
/// It follows the bike's heading (yaw only), so the picture does not roll when the bike leans
/// and does not jolt up and down on every small bump.
/// </summary>
public class FollowCamera : MonoBehaviour
{
    public Transform target;
    public Vector3 offset = new Vector3(0f, 2.2f, -5f);   // behind and above, in the bike's heading space
    public float lookHeight = 1.2f;                       // aim at a point above the bike's feet
    public float positionSmoothing = 6f;
    public float rotationSmoothing = 4f;
    public float verticalSmoothing = 3f;                  // lower = camera ignores small bumps more

    private float smoothedY;

    private void Start()
    {
        if (target != null) smoothedY = target.position.y;
    }

    private void LateUpdate()
    {
        if (target == null) return;

        smoothedY = Mathf.Lerp(smoothedY, target.position.y, 1f - Mathf.Exp(-verticalSmoothing * Time.deltaTime));
        Vector3 anchor = new Vector3(target.position.x, smoothedY, target.position.z);

        Quaternion heading = Quaternion.Euler(0f, target.eulerAngles.y, 0f);
        Vector3 desired = anchor + heading * offset;
        transform.position = Vector3.Lerp(transform.position, desired, 1f - Mathf.Exp(-positionSmoothing * Time.deltaTime));

        Quaternion look = Quaternion.LookRotation(anchor + Vector3.up * lookHeight - transform.position);
        transform.rotation = Quaternion.Slerp(transform.rotation, look, 1f - Mathf.Exp(-rotationSmoothing * Time.deltaTime));
    }
}
