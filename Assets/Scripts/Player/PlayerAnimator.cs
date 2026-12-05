using UnityEngine;

namespace FuseFrenzy
{
    /// <summary>
    /// Drives the Animator bool "IsMoving" and flips the sprite. Runs on EVERY client and measures
    /// movement from the position delta, so it works for remote players too (their Rigidbody has no velocity).
    /// </summary>
    public class PlayerAnimator : MonoBehaviour
    {
        static readonly int IsMoving = Animator.StringToHash("IsMoving");

        [SerializeField] Animator animator;
        [SerializeField] SpriteRenderer sprite;
        [SerializeField] float moveThreshold = 0.25f; // units per second

        Vector3 _last;
        float _stillTimer;

        void Start() { _last = transform.position; }

        void Update()
        {
            if (animator == null) return;

            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            Vector3 delta = transform.position - _last;
            _last = transform.position;

            bool moving = delta.magnitude / dt > moveThreshold;
            _stillTimer = moving ? 0f : _stillTimer + dt;

            // small delay before going idle so network jitter doesn't flicker the animation
            animator.SetBool(IsMoving, moving || _stillTimer < 0.1f);

            if (sprite != null && Mathf.Abs(delta.x) > 0.0005f) sprite.flipX = delta.x < 0f;
        }
    }
}
