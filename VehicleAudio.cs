using System;
using UnityEngine;

namespace FreeRoam
{
    /// <summary>
    /// Procedural engine and tyre audio for the driven vehicle. The clips are synthesized once
    /// and looped, with pitch and volume driven by speed and throttle.
    /// </summary>
    public class VehicleAudio
    {
        private const int SampleRate = 44100;
        private static AudioClip engineClip;
        private static AudioClip skidClip;

        private readonly AudioSource engine;
        private readonly AudioSource skid;
        private bool running;

        public VehicleAudio(GameObject host)
        {
            engine = CreateSource(host, "FreeRoamEngineAudio", GetEngineClip());
            skid = CreateSource(host, "FreeRoamSkidAudio", GetSkidClip());
        }

        private static AudioSource CreateSource(GameObject host, string name, AudioClip clip)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(host.transform, false);
            AudioSource source = go.AddComponent<AudioSource>();
            source.clip = clip;
            source.loop = true;
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.volume = 0f;
            return source;
        }

        public void Start()
        {
            if (running) return;
            running = true;
            engine.volume = 0.2f;
            engine.pitch = 0.8f;
            engine.Play();
            skid.volume = 0f;
            skid.Play();
        }

        public void Stop()
        {
            if (!running) return;
            running = false;
            engine.Stop();
            skid.Stop();
        }

        public void Tick(float speed, float maxSpeed, float throttle, bool handbrake, float dt)
        {
            if (!running) return;
            float speedAbs = Mathf.Abs(speed);
            float rpm = Mathf.Clamp01(speedAbs / Mathf.Max(1f, maxSpeed));

            float targetPitch = Mathf.Lerp(0.75f, 2.15f, rpm) + Mathf.Abs(throttle) * 0.1f;
            float targetVolume = Mathf.Lerp(0.16f, 0.42f, rpm) + Mathf.Abs(throttle) * 0.06f;
            if (speedAbs < 0.5f) targetVolume *= 0.75f;
            targetVolume *= Mod.EngineVolume;

            float blend = 1f - Mathf.Exp(-8f * dt);
            engine.pitch = Mathf.Lerp(engine.pitch, targetPitch, blend);
            engine.volume = Mathf.Lerp(engine.volume, Mathf.Clamp01(targetVolume), blend);

            float skidTarget = 0f;
            if (speedAbs > 3f)
            {
                if (handbrake) skidTarget = Mathf.Clamp01(speedAbs / 25f) * 0.4f;
                else skidTarget = Mathf.Clamp01(speedAbs / 60f) * 0.06f;
            }
            skid.volume = Mathf.Lerp(skid.volume, skidTarget, blend);
            skid.pitch = Mathf.Lerp(0.9f, 1.25f, rpm);
        }

        private static AudioClip GetEngineClip()
        {
            if (engineClip != null) return engineClip;

            // 1 second loop. 50 Hz fundamental and all harmonics divide 44100 exactly, so the
            // loop is seamless.
            int samples = SampleRate;
            float[] data = new float[samples];
            const float fundamental = 50f;
            float peak = 0f;
            for (int i = 0; i < samples; i++)
            {
                float t = i / (float)SampleRate;
                float v = 0f;
                for (int n = 1; n <= 10; n++)
                {
                    v += Mathf.Sin(2f * Mathf.PI * n * fundamental * t + n * 0.7f) / (n * 0.7f + 1f);
                }
                // Four-stroke throb, 25 Hz = one pulse every two crank turns.
                float throb = 0.75f + 0.25f * Mathf.Sin(2f * Mathf.PI * 25f * t);
                v *= throb;
                data[i] = v;
                peak = Mathf.Max(peak, Mathf.Abs(v));
            }
            if (peak > 0.0001f)
            {
                for (int i = 0; i < samples; i++) data[i] = data[i] / peak * 0.7f;
            }

            engineClip = AudioClip.Create("FreeRoamEngine", samples, 1, SampleRate, false);
            engineClip.SetData(data, 0);
            return engineClip;
        }

        private static AudioClip GetSkidClip()
        {
            if (skidClip != null) return skidClip;

            // Periodic noise: harmonics at integer frequencies make the 1 second loop seamless.
            int samples = SampleRate;
            float[] data = new float[samples];
            System.Random random = new System.Random(12345);
            const int harmonics = 120;
            for (int h = 0; h < harmonics; h++)
            {
                float freq = random.Next(250, 3500);
                float phase = (float)random.NextDouble() * Mathf.PI * 2f;
                float amp = 0.3f + (float)random.NextDouble() * 0.7f;
                for (int i = 0; i < samples; i++)
                {
                    float t = i / (float)SampleRate;
                    data[i] += Mathf.Sin(2f * Mathf.PI * freq * t + phase) * amp;
                }
            }
            float peak = 0f;
            for (int i = 0; i < samples; i++) peak = Mathf.Max(peak, Mathf.Abs(data[i]));
            if (peak > 0.0001f)
            {
                for (int i = 0; i < samples; i++) data[i] = data[i] / peak * 0.6f;
            }

            skidClip = AudioClip.Create("FreeRoamSkid", samples, 1, SampleRate, false);
            skidClip.SetData(data, 0);
            return skidClip;
        }
    }
}
