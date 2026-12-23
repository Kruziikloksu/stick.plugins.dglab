using System.Collections.Generic;
using UnityEngine;

namespace StickPluginsDgLab
{
    public sealed partial class Plugin
    {
        private static string[] WaveBurst(int s, int f, int hits)
        {
            List<string> frames = new List<string>();
            for (int i = 0; i < hits; i++)
            {
                int hit = Mathf.Clamp(s - i * 3, 1, 100);
                frames.Add(SolidFrame(f + i * 4, hit));
            }
            return frames.ToArray();
        }

        private static string[] WaveShot(int s)
        {
            return new[]
            {
                SolidFrame(15, s)
            };
        }

        private static string[] WaveSwing(int s)
        {
            return new[]
            {
                FlatFrame(18, Mathf.Max(1, s - 10), s, s, Mathf.Max(1, s - 6))
            };
        }

        private static string[] WaveRise(int s)
        {
            return new[]
            {
                FlatFrame(12, Mathf.Max(1, s - 18), Mathf.Max(1, s - 8), s, Mathf.Max(1, s - 12))
            };
        }

        private static string[] WaveBlockedHeavy(int s)
        {
            List<string> frames = new List<string>();
            for (int i = 0; i < 10; i++)
            {
                int hit = Mathf.Max(1, s - i * 4);
                int f = i % 2 == 0 ? 10 : 15;
                frames.Add(SolidFrame(f, hit));
            }
            return frames.ToArray();
        }

        private static string[] WaveBlockedLight(int s)
        {
            return new[]
            {
                FlatFrame(12, s, Mathf.Max(1, s - 8), Mathf.Max(1, s - 12), Mathf.Max(1, s - 16))
            };
        }

        private static string[] WaveSweep(int s)
        {
            return new[]
            {
                FlatFrame(15, Mathf.Max(1, s - 22), Mathf.Max(1, s - 8), s, Mathf.Max(1, s - 14))
            };
        }

        private static string[] WaveDoubleTap(int s)
        {
            return new[]
            {
                SolidFrame(10, s)
            };
        }

        private static string[] WaveReward(int s)
        {
            return new[]
            {
                FlatFrame(20, Mathf.Max(1, s - 20), s, Mathf.Max(1, s - 8), Mathf.Max(1, s - 14))
            };
        }

        private static string[] WaveDeath(int s)
        {
            List<string> frames = new List<string>();
            for (int i = 0; i < 30; i++)
            {
                int hit = Mathf.Max(1, s - i * 2);
                int f = i % 3 == 0 ? 10 : (i % 3 == 1 ? 15 : 20);
                frames.Add(SolidFrame(f, hit));
            }
            return frames.ToArray();
        }

        private static string SolidFrame(int frequency, int strength)
        {
            return FlatFrame(frequency, strength, strength, strength, strength);
        }

        private static string Frame(int f1, int s1, int f2, int s2, int f3, int s3, int f4, int s4)
        {
            return Hex(f1) + Hex(f2) + Hex(f3) + Hex(f4) + Hex(s1) + Hex(s2) + Hex(s3) + Hex(s4);
        }

        private static string FlatFrame(int frequency, int s1, int s2, int s3, int s4)
        {
            return Frame(frequency, s1, frequency, s2, frequency, s3, frequency, s4);
        }

        private static string Hex(int value)
        {
            value = Mathf.Clamp(value, 0, 255);
            return value.ToString("X2");
        }
    }
}
