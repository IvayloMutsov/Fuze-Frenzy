using System.Collections;
using UnityEngine;

namespace FuseFrenzy
{
    /// <summary>
    /// Local visual effect (NOT a NetworkObject). GameManager calls Spawn() on every client through an Rpc.
    /// Plays the animation, the sound, a short camera shake, then removes itself.
    /// </summary>
    public class ExplosionEffect : MonoBehaviour
    {
        [SerializeField] float lifetime = 0.7f;
        [SerializeField] float shakeDuration = 0.25f;
        [SerializeField] float shakeStrength = 0.25f;

        public static void Spawn(ExplosionEffect prefab, Vector3 position)
        {
            AudioManager.Instance?.PlayExplosion();
            if (prefab == null) return;
            Instantiate(prefab, position, Quaternion.identity);
        }

        void Start()
        {
            StartCoroutine(Shake());
            Destroy(gameObject, lifetime);
        }

        IEnumerator Shake()
        {
            var cam = Camera.main;
            if (cam == null) yield break;

            Transform t = cam.transform;
            Vector3 origin = t.position;
            float elapsed = 0f;
            while (elapsed < shakeDuration)
            {
                elapsed += Time.deltaTime;
                float falloff = 1f - elapsed / shakeDuration;
                Vector2 offset = Random.insideUnitCircle * (shakeStrength * falloff);
                t.position = origin + new Vector3(offset.x, offset.y, 0f);
                yield return null;
            }
            t.position = origin;
        }

        void OnDestroy()
        {
            // The shake coroutine dies with this object, so make sure the camera isn't left offset.
            var cam = Camera.main;
            if (cam != null) cam.transform.position = new Vector3(0f, 0f, cam.transform.position.z);
        }
    }
}
