using UnityEngine;

namespace FuseFrenzy
{
    /// <summary>Local (non-networked) sound player. Every client plays its own sounds.
    /// Clips are optional: leave a slot empty and nothing plays.</summary>
    public class AudioManager : MonoBehaviour
    {
        public static AudioManager Instance { get; private set; }

        [SerializeField] AudioClip passClip;
        [SerializeField] AudioClip explosionClip;
        [SerializeField] AudioClip pickupClip;
        [SerializeField] AudioClip shieldBreakClip;
        [SerializeField] AudioClip beepClip;
        [SerializeField] AudioClip winClip;
        [SerializeField, Range(0f, 1f)] float volume = 0.8f;

        AudioSource _source;

        void Awake()
        {
            Instance = this;
            _source = gameObject.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.spatialBlend = 0f; // 2D game: no distance falloff
        }

        void OnDestroy() { if (Instance == this) Instance = null; }

        void Play(AudioClip clip)
        {
            if (clip != null) _source.PlayOneShot(clip, volume);
        }

        public void PlayPass() => Play(passClip);
        public void PlayExplosion() => Play(explosionClip);
        public void PlayPickup() => Play(pickupClip);
        public void PlayShieldBreak() => Play(shieldBreakClip);
        public void PlayBeep() => Play(beepClip);
        public void PlayWin() => Play(winClip);
    }
}
