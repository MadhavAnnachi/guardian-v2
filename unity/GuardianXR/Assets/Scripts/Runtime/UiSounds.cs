using UnityEngine;

namespace Guardian.XR
{
    /// <summary>Short UI tones generated at runtime. The source is non-spatial and lives on the app.</summary>
    [RequireComponent(typeof(AudioSource))]
    public sealed class UiSounds : MonoBehaviour
    {
        public static UiSounds Instance { get; private set; }

        private AudioSource source;
        private AudioClip click;
        private AudioClip alert;

        private void Awake()
        {
            Instance = this;
            source = GetComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.loop = false;
            click = Tone("guardian-click", 0.004f, 2000f, 2000f, 0.25f, 0.0012f);
            alert = TwoTone();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void PlayClick()
        {
            if (source != null && click != null) source.PlayOneShot(click);
        }

        public void PlayAlert()
        {
            if (source != null && alert != null) source.PlayOneShot(alert);
        }

        private static AudioClip Tone(string name, float seconds, float freqA, float freqB, float volume, float decay)
        {
            const int rate = 44100;
            int n = Mathf.Max(1, Mathf.RoundToInt(seconds * rate));
            float[] data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate;
                float freq = t < seconds * 0.5f ? freqA : freqB;
                float env = Mathf.Exp(-t / decay);
                data[i] = Mathf.Sin(2f * Mathf.PI * freq * t) * env * volume;
            }
            AudioClip clip = AudioClip.Create(name, n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip TwoTone()
        {
            const int rate = 44100;
            const float seconds = 0.24f;
            int n = Mathf.RoundToInt(seconds * rate);
            float[] data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate;
                float local = t < 0.12f ? t : t - 0.12f;
                float freq = t < 0.12f ? 660f : 440f;
                float env = Mathf.Exp(-local / 0.05f);
                data[i] = Mathf.Sin(2f * Mathf.PI * freq * t) * env * 0.3f;
            }
            AudioClip clip = AudioClip.Create("guardian-alert", n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
