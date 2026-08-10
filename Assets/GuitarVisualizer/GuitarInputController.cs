using System;
using UnityEngine;

namespace GuitarVisualizer
{
    /// <summary>
    /// Captures live microphone / interface input (e.g. Apollo / UAD Virtual)
    /// and exposes smooth volume + spectrum data for the reactive visualizer.
    /// Analysis reads the Microphone AudioClip directly so muteMonitoring can
    /// silence Unity output without zeroing Volume01 / Spectrum.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(AudioSource))]
    public class GuitarInputController : MonoBehaviour
    {
        public const int SpectrumSize = 512;
        public const int SampleRate = 48000;
        private const int AnalysisSamples = SpectrumSize;
        private const int MaxChannels = 16;

        [Header("Input")]
        [Tooltip("Exact Microphone.devices name. Leave empty to use the default device.")]
        [SerializeField] private string preferredDeviceName = "";

        [Tooltip("When enabled, the AudioSource is muted so Unity does not play the mic to speakers. Keep ON if you monitor through UAD Console.")]
        [SerializeField] private bool muteMonitoring = true;

        [Header("Analysis")]
        [SerializeField, Range(0.01f, 1f)] private float volumeSmoothing = 0.18f;
        [SerializeField, Range(0.1f, 50f)] private float volumeGain = 8f;

        [Header("Runtime (read-only)")]
        [SerializeField] private string activeDeviceName = "(none)";
        [SerializeField] private bool isLive;
        [Tooltip("Instantaneous RMS from raw microphone samples (pre-gain / pre-smoothing).")]
        public float rawRms;

        private AudioSource _audioSource;
        private AudioClip _micClip;
        private string _resolvedDevice;
        private readonly float[] _spectrum = new float[SpectrumSize];
        private readonly float[] _waveBuffer = new float[AnalysisSamples];
        private readonly float[] _interleaved = new float[AnalysisSamples * MaxChannels];
        private readonly float[] _fftReal = new float[AnalysisSamples];
        private readonly float[] _fftImag = new float[AnalysisSamples];
        private readonly float[] _window = new float[AnalysisSamples];
        private float[] _wrapFirst = Array.Empty<float>();
        private float[] _wrapSecond = Array.Empty<float>();
        private float _smoothedVolume;
        private float _diagTimer;
        private bool _windowReady;
        private bool _ringPrimed;
        private int _clipChannels = 1;

        /// <summary>Smoothed RMS volume mapped roughly into 0-1.</summary>
        public float Volume01 => _smoothedVolume;

        /// <summary>Live 512-bin spectrum (magnitude per bin).</summary>
        public float[] Spectrum => _spectrum;

        public string ActiveDeviceName => activeDeviceName;
        public bool IsLive => isLive;
        public bool MuteMonitoring
        {
            get => muteMonitoring;
            set
            {
                muteMonitoring = value;
                ApplyMonitorMute();
            }
        }

        // -------------------------------------------------------------------------
        // FUTURE EFFECTS HOOKS
        // Pitch detection: analyze _waveBuffer / zero-crossing / YIN / autocorrelation
        //   and publish PitchHz / NoteName for HUD or effect automation.
        // Distortion: insert a custom AudioFilter / DSP chain after the mic clip
        //   (waveshaper, amp sim) — keep muteMonitoring so wet signal stays in UAD
        //   unless you intentionally monitor through Unity.
        // Delay / reverb / modulation: add send/return buses or AudioMixer groups
        //   driven by Volume01 / Spectrum / future PitchHz.
        // -------------------------------------------------------------------------

        private void Awake()
        {
            _audioSource = GetComponent<AudioSource>();
            _audioSource.playOnAwake = false;
            _audioSource.loop = true;
            ApplyMonitorMute();
            BuildWindow();
        }

        private void Start()
        {
            LogAvailableDevices();
            StartMicrophone();
        }

        private void Update()
        {
            if (!isLive || _micClip == null || string.IsNullOrEmpty(_resolvedDevice))
            {
                DecayVolume();
                MaybeLogDiagnostics(-1);
                return;
            }

            int micPos = Microphone.GetPosition(_resolvedDevice);
            if (micPos < 0 || !Microphone.IsRecording(_resolvedDevice))
            {
                isLive = false;
                DecayVolume();
                MaybeLogDiagnostics(micPos);
                return;
            }

            // Optional monitor path only — analysis never uses AudioSource output.
            if (!muteMonitoring)
            {
                if (_audioSource.clip != _micClip)
                    _audioSource.clip = _micClip;
                if (!_audioSource.isPlaying)
                    _audioSource.Play();
            }
            else if (_audioSource.isPlaying)
            {
                _audioSource.Pause();
            }

            if (!_ringPrimed)
            {
                if (micPos >= AnalysisSamples)
                    _ringPrimed = true;
                else
                {
                    MaybeLogDiagnostics(micPos);
                    return;
                }
            }

            if (!TryReadMicSamples(micPos))
            {
                DecayVolume();
                MaybeLogDiagnostics(micPos);
                return;
            }

            AnalyzeRawSamples();
            MaybeLogDiagnostics(micPos);
        }

        private void OnDestroy()
        {
            StopMicrophone();
        }

        private void OnApplicationQuit()
        {
            StopMicrophone();
        }

        private void LogAvailableDevices()
        {
            string[] devices = Microphone.devices;
            Debug.Log($"[GuitarInput] Found {devices.Length} microphone device(s):");
            if (devices.Length == 0)
            {
                Debug.LogWarning("[GuitarInput] No recording devices visible. In Windows Sound settings, ensure Apollo / Apollo Virtual is enabled as a Recording device.");
                return;
            }

            for (int i = 0; i < devices.Length; i++)
                Debug.Log($"[GuitarInput]   [{i}] {devices[i]}");
        }

        private void StartMicrophone()
        {
            StopMicrophone();

            string[] devices = Microphone.devices;
            if (devices.Length == 0)
            {
                activeDeviceName = "(no devices)";
                isLive = false;
                return;
            }

            _resolvedDevice = ResolveDevice(devices);
            activeDeviceName = _resolvedDevice;

            _micClip = Microphone.Start(_resolvedDevice, true, 1, SampleRate);
            if (_micClip == null)
            {
                Debug.LogError($"[GuitarInput] Failed to start microphone '{_resolvedDevice}'.");
                isLive = false;
                return;
            }

            _clipChannels = Mathf.Clamp(_micClip.channels, 1, MaxChannels);
            _ringPrimed = false;

            int safety = 0;
            while (Microphone.GetPosition(_resolvedDevice) <= 0 && safety++ < 1000)
            { }

            // Keep AudioSource available for unmuted monitoring, but analysis reads the clip directly.
            _audioSource.clip = _micClip;
            _audioSource.loop = true;
            ApplyMonitorMute();
            if (!muteMonitoring)
                _audioSource.Play();

            isLive = true;
            rawRms = 0f;
            Debug.Log($"[GuitarInput] Live on '{_resolvedDevice}' @ {SampleRate} Hz (muteMonitoring={muteMonitoring}, clipChannels={_clipChannels}). Analysis uses AudioClip.GetData (not AudioSource output).");
        }

        private string ResolveDevice(string[] devices)
        {
            if (!string.IsNullOrWhiteSpace(preferredDeviceName))
            {
                for (int i = 0; i < devices.Length; i++)
                {
                    if (string.Equals(devices[i], preferredDeviceName, StringComparison.OrdinalIgnoreCase))
                        return devices[i];
                }

                for (int i = 0; i < devices.Length; i++)
                {
                    if (devices[i].IndexOf(preferredDeviceName, StringComparison.OrdinalIgnoreCase) >= 0)
                        return devices[i];
                }

                Debug.LogWarning($"[GuitarInput] Preferred device '{preferredDeviceName}' not found. Falling back to default.");
            }

            return devices[0];
        }

        private void StopMicrophone()
        {
            if (!string.IsNullOrEmpty(_resolvedDevice) && Microphone.IsRecording(_resolvedDevice))
                Microphone.End(_resolvedDevice);

            if (_audioSource != null)
            {
                _audioSource.Stop();
                _audioSource.clip = null;
            }

            _micClip = null;
            isLive = false;
            _ringPrimed = false;
        }

        private void ApplyMonitorMute()
        {
            if (_audioSource == null)
                return;

            _audioSource.mute = muteMonitoring;
            _audioSource.volume = muteMonitoring ? 0f : 1f;
            if (muteMonitoring && _audioSource.isPlaying)
                _audioSource.Pause();
        }

        /// <summary>
        /// Pull the newest AnalysisSamples frames from the looping mic clip.
        /// Does not use AudioSource.GetOutputData / GetSpectrumData.
        /// </summary>
        private bool TryReadMicSamples(int micPos)
        {
            int channels = _clipChannels;
            int clipFrames = _micClip.samples;
            if (clipFrames < AnalysisSamples)
                return false;

            int startFrame = micPos - AnalysisSamples;
            if (startFrame < 0)
                startFrame += clipFrames;

            int interleavedCount = AnalysisSamples * channels;
            if (interleavedCount > _interleaved.Length)
                return false;

            if (startFrame + AnalysisSamples <= clipFrames)
            {
                // Exact-length temp view: GetData fills the entire array length.
                EnsureBuffer(ref _wrapFirst, interleavedCount);
                _micClip.GetData(_wrapFirst, startFrame);
                DownmixToMono(_wrapFirst, channels, AnalysisSamples);
            }
            else
            {
                int firstFrames = clipFrames - startFrame;
                int secondFrames = AnalysisSamples - firstFrames;
                int firstCount = firstFrames * channels;
                int secondCount = secondFrames * channels;

                EnsureBuffer(ref _wrapFirst, firstCount);
                EnsureBuffer(ref _wrapSecond, secondCount);
                _micClip.GetData(_wrapFirst, startFrame);
                _micClip.GetData(_wrapSecond, 0);

                Array.Copy(_wrapFirst, 0, _interleaved, 0, firstCount);
                Array.Copy(_wrapSecond, 0, _interleaved, firstCount, secondCount);
                DownmixToMono(_interleaved, channels, AnalysisSamples);
            }

            return true;
        }

        private void DownmixToMono(float[] interleaved, int channels, int frames)
        {
            if (channels == 1)
            {
                Array.Copy(interleaved, 0, _waveBuffer, 0, frames);
                return;
            }

            for (int i = 0; i < frames; i++)
            {
                float sum = 0f;
                int baseIndex = i * channels;
                for (int c = 0; c < channels; c++)
                    sum += interleaved[baseIndex + c];
                _waveBuffer[i] = sum / channels;
            }
        }

        private static void EnsureBuffer(ref float[] buffer, int length)
        {
            if (buffer == null || buffer.Length != length)
                buffer = new float[length];
        }

        private void AnalyzeRawSamples()
        {
            float sumSq = 0f;
            for (int i = 0; i < _waveBuffer.Length; i++)
            {
                float s = _waveBuffer[i];
                sumSq += s * s;
            }

            rawRms = Mathf.Sqrt(sumSq / _waveBuffer.Length);
            float target = Mathf.Clamp01(rawRms * volumeGain);
            _smoothedVolume = Mathf.Lerp(_smoothedVolume, target, 1f - Mathf.Exp(-volumeSmoothing * 60f * Time.deltaTime));

            ComputeSpectrum(_waveBuffer, _spectrum);
        }

        private void ComputeSpectrum(float[] timeDomain, float[] spectrumOut)
        {
            if (!_windowReady)
                BuildWindow();

            for (int i = 0; i < AnalysisSamples; i++)
            {
                _fftReal[i] = timeDomain[i] * _window[i];
                _fftImag[i] = 0f;
            }

            Radix2Fft(_fftReal, _fftImag);

            float scale = 2f / AnalysisSamples;
            for (int i = 0; i < SpectrumSize; i++)
            {
                float re = _fftReal[i];
                float im = _fftImag[i];
                spectrumOut[i] = Mathf.Sqrt(re * re + im * im) * scale;
            }
        }

        private void BuildWindow()
        {
            const float a0 = 0.35875f;
            const float a1 = 0.48829f;
            const float a2 = 0.14128f;
            const float a3 = 0.01168f;
            int n = AnalysisSamples;
            for (int i = 0; i < n; i++)
            {
                float phase = (2f * Mathf.PI * i) / (n - 1);
                _window[i] = a0 - a1 * Mathf.Cos(phase) + a2 * Mathf.Cos(2f * phase) - a3 * Mathf.Cos(3f * phase);
            }

            _windowReady = true;
        }

        /// <summary>In-place radix-2 Cooley-Tukey FFT. Length must be a power of two.</summary>
        private static void Radix2Fft(float[] real, float[] imag)
        {
            int n = real.Length;
            int j = 0;
            for (int i = 1; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1)
                    j &= ~bit;
                j |= bit;

                if (i < j)
                {
                    float tmpRe = real[i];
                    real[i] = real[j];
                    real[j] = tmpRe;
                    float tmpIm = imag[i];
                    imag[i] = imag[j];
                    imag[j] = tmpIm;
                }
            }

            for (int len = 2; len <= n; len <<= 1)
            {
                float angle = -2f * Mathf.PI / len;
                float wlenRe = Mathf.Cos(angle);
                float wlenIm = Mathf.Sin(angle);

                for (int i = 0; i < n; i += len)
                {
                    float wRe = 1f;
                    float wIm = 0f;
                    int half = len >> 1;
                    for (int k = 0; k < half; k++)
                    {
                        int i0 = i + k;
                        int i1 = i0 + half;
                        float tRe = wRe * real[i1] - wIm * imag[i1];
                        float tIm = wRe * imag[i1] + wIm * real[i1];
                        real[i1] = real[i0] - tRe;
                        imag[i1] = imag[i0] - tIm;
                        real[i0] += tRe;
                        imag[i0] += tIm;

                        float nextWRe = wRe * wlenRe - wIm * wlenIm;
                        wIm = wRe * wlenIm + wIm * wlenRe;
                        wRe = nextWRe;
                    }
                }
            }
        }

        private void MaybeLogDiagnostics(int micPos)
        {
            _diagTimer += Time.unscaledDeltaTime;
            if (_diagTimer < 1f)
                return;

            _diagTimer = 0f;
            Debug.Log($"[GuitarInput] device='{activeDeviceName}' micPos={micPos} rawRms={rawRms:F6} volume01={_smoothedVolume:F4} live={isLive}");
        }

        private void DecayVolume()
        {
            rawRms = Mathf.Lerp(rawRms, 0f, 1f - Mathf.Exp(-4f * Time.deltaTime));
            _smoothedVolume = Mathf.Lerp(_smoothedVolume, 0f, 1f - Mathf.Exp(-4f * Time.deltaTime));
            Array.Clear(_spectrum, 0, _spectrum.Length);
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            ApplyMonitorMute();
        }
#endif
    }
}
