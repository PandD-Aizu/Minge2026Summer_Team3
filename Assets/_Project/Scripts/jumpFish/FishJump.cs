using UnityEngine;

public class FishJump : MonoBehaviour
{
    [Header("ジャンプ設定")]
    public float jumpHeight = 1.5f;
    public float jumpDistance = 1.5f;
    public float jumpDuration = 1.2f;

    [Header("次のジャンプまで")]
    public float minWaitTime = 3f;
    public float maxWaitTime = 6f;

    [Header("自然な動き")]
    [Range(0f, 0.45f)]
    public float pauseAtTop = 0.12f; // 頂点付近で止まる割合
    public float rotationAngle = 25f; // ジャンプ中の傾き

    private Vector3 startPosition;
    private Quaternion startRotation;
    private Renderer[] renderers;

    private float jumpTimer;
    private float waitTimer;
    private float nextJumpTime;
    private bool isJumping;

    void Start() {
        startPosition = transform.position;
        startRotation = transform.rotation;

        // MeshRenderer と SpriteRenderer の両方に対応
        renderers = GetComponentsInChildren<Renderer>(true);
        SetFishVisible(false);

        SetNextJumpTime();
    }

    void Update()
    {
        if (isJumping)
        {
            Jump();
            return;
        }

        waitTimer += Time.deltaTime;

        if (waitTimer >= nextJumpTime)
            StartJump();
    }

    void StartJump()
    {
        isJumping = true;
        jumpTimer = 0f;
        waitTimer = 0f;
        transform.position = startPosition;
        transform.rotation = startRotation;
        SetFishVisible(true);
    }

    void Jump()
    {
        jumpTimer += Time.deltaTime;

        float t = Mathf.Clamp01(jumpTimer / jumpDuration);

        // 頂点付近の動きをゆるめて、着水側は速くする
        float easedT = Mathf.SmoothStep(0f, 1f, t);
        float horizontal = easedT * jumpDistance;
        float height = Mathf.Sin(t * Mathf.PI) * jumpHeight;

        transform.position = startPosition +
            new Vector3(horizontal, height, 0f);

        // 上昇中は頭を上げ、下降中は頭を下げる
        float tilt = Mathf.Lerp(rotationAngle, -rotationAngle, t);
        transform.rotation = startRotation * Quaternion.Euler(0f, 0f, tilt);

        if (t >= 1f)
        {
            transform.position = startPosition;
            transform.rotation = startRotation;
            isJumping = false;
            jumpTimer = 0f;

            SetFishVisible(false);
            SetNextJumpTime();
        }
    }

    void SetNextJumpTime()
    {
        nextJumpTime = Random.Range(minWaitTime, maxWaitTime);
    }

    void SetFishVisible(bool visible)
    {
        foreach (Renderer r in renderers)
            r.enabled = visible;
    }
}
