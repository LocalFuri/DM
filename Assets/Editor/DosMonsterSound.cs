using System.Collections.Generic;
using System.IO;
using DM.Dungeon;
using UnityEngine;

internal static class DosMonsterSound
{
    // ReDMCSB WIP20210206 SOUND.C, Amiga G1028 and F0505.
    private const int TableRadius = 12;
    private static readonly byte[,] AmigaChannelVolume =
    {
        { 1, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 4, 5, 5, 5, 5, 5, 5, 5, 5, 4, 4, 4, 4, 4 },
        { 1, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 5, 6, 6, 6, 6, 5, 5, 5, 5, 5, 5, 4, 4, 4 },
        { 1, 1, 1, 1, 1, 2, 2, 2, 2, 3, 4, 5, 6, 6, 6, 6, 6, 6, 5, 5, 5, 5, 5, 4, 4 },
        { 1, 1, 1, 1, 1, 2, 2, 2, 2, 3, 4, 5, 7, 7, 7, 7, 6, 6, 6, 6, 5, 5, 5, 5, 4 },
        { 1, 1, 1, 1, 1, 2, 2, 2, 2, 3, 4, 5, 8, 8, 7, 7, 7, 7, 6, 6, 6, 5, 5, 5, 4 },
        { 1, 1, 1, 1, 1, 2, 2, 2, 2, 2, 4, 6, 9, 9, 8, 8, 8, 7, 7, 6, 6, 6, 5, 5, 5 },
        { 1, 1, 1, 1, 1, 2, 2, 2, 2, 3, 4, 6, 10, 10, 10, 9, 8, 8, 7, 7, 6, 6, 5, 5, 5 },
        { 1, 1, 1, 1, 1, 2, 2, 2, 2, 3, 4, 7, 12, 12, 11, 10, 9, 9, 8, 7, 7, 6, 6, 5, 5 },
        { 1, 1, 1, 1, 1, 1, 2, 2, 2, 3, 4, 7, 15, 14, 13, 12, 11, 9, 8, 8, 7, 6, 6, 5, 5 },
        { 1, 1, 1, 1, 1, 1, 2, 2, 2, 3, 4, 8, 20, 19, 16, 14, 12, 10, 9, 8, 7, 7, 6, 6, 5 },
        { 1, 1, 1, 1, 1, 1, 2, 2, 2, 3, 4, 8, 29, 26, 21, 16, 13, 11, 10, 8, 7, 7, 6, 6, 5 },
        { 1, 1, 1, 1, 1, 1, 1, 2, 2, 3, 4, 8, 58, 41, 26, 19, 14, 12, 10, 9, 8, 7, 6, 6, 5 },
        { 1, 1, 1, 1, 1, 1, 1, 2, 2, 2, 3, 6, 64, 58, 29, 20, 15, 12, 10, 9, 8, 7, 6, 6, 5 },
        { 0, 0, 1, 1, 1, 1, 1, 1, 2, 2, 3, 6, 41, 29, 19, 13, 10, 8, 7, 6, 6, 5, 5, 4, 4 },
        { 0, 0, 1, 1, 1, 1, 1, 1, 2, 2, 3, 6, 21, 19, 15, 12, 10, 8, 7, 6, 5, 5, 4, 4, 4 },
        { 0, 0, 1, 1, 1, 1, 1, 1, 2, 2, 3, 6, 14, 13, 12, 10, 9, 7, 7, 6, 5, 5, 4, 4, 4 },
        { 0, 1, 1, 1, 1, 1, 1, 1, 2, 2, 3, 5, 11, 10, 10, 9, 8, 7, 6, 6, 5, 5, 4, 4, 4 },
        { 0, 1, 1, 1, 1, 1, 1, 2, 2, 2, 3, 5, 9, 8, 8, 7, 7, 6, 6, 5, 5, 4, 4, 4, 4 },
        { 0, 1, 1, 1, 1, 1, 1, 2, 2, 2, 3, 5, 7, 7, 7, 7, 6, 6, 5, 5, 5, 4, 4, 4, 4 },
        { 0, 1, 1, 1, 1, 1, 1, 2, 2, 1, 3, 4, 6, 6, 6, 6, 6, 5, 5, 5, 4, 4, 4, 4, 3 },
        { 1, 1, 1, 1, 1, 1, 1, 2, 2, 2, 3, 4, 6, 6, 5, 5, 5, 5, 5, 4, 4, 4, 4, 3, 3 },
        { 1, 1, 1, 1, 1, 1, 1, 2, 2, 2, 3, 4, 5, 5, 5, 5, 5, 4, 4, 4, 4, 4, 3, 3, 3 },
        { 1, 1, 1, 1, 1, 1, 1, 2, 2, 2, 3, 3, 5, 5, 4, 4, 4, 4, 4, 4, 4, 3, 3, 3, 3 },
        { 1, 1, 1, 1, 1, 1, 1, 2, 2, 2, 3, 3, 4, 4, 4, 4, 4, 4, 4, 4, 3, 3, 3, 3, 3 },
        { 1, 1, 1, 1, 1, 1, 1, 2, 2, 2, 2, 3, 4, 4, 4, 4, 4, 4, 4, 3, 3, 3, 3, 3, 3 },
    };

    // ReDMCSB DATA.C, DOS I34E/I34M sound descriptors: LoudDistance, SoftDistance.
    private static readonly Dictionary<string, (int loud, int soft)> Distances =
        new Dictionary<string, (int loud, int soft)>(System.StringComparer.OrdinalIgnoreCase)
        {
            { "Attack_Couatl", (0, 4) },
            { "Attack_Giant_Scorpion", (3, 5) },
            { "Attack_Giggler", (2, 4) },
            { "Attack_Magenta_Worm", (3, 5) },
            { "Attack_Mummy_-_Ghost", (3, 5) },
            { "Attack_Pain_Rat_-_Red_Dragon", (3, 5) },
            { "Attack_Rockpile", (0, 4) },
            { "Attack_Screamer_-_Oitu", (3, 5) },
            { "Attack_Water_Elemental", (0, 4) },
            { "Buzz", (1, 4) },
            { "Combat_Attack", (2, 4) },
            { "Move_Mummy_-_Trolin_-_Stone_Golem_-_Giggler_-_Vexirk_-_Demon", (0, 4) },
            { "Spell", (3, 6) },
        };

    public static bool TryGetGains(string path, int dx, int dy, DungeonFacing facing, bool stereo,
        bool enhanced, out Vector2 gains, out bool muffleBehind)
    {
        gains = Vector2.zero;
        muffleBehind = false;
        if (!Distances.TryGetValue(Path.GetFileNameWithoutExtension(path), out var range))
            return false;

        int distance = Mathf.Abs(dx) + Mathf.Abs(dy);
        if (distance > range.soft) return true;
        if (!stereo)
        {
            // Map the DOS distance band to four Unity mono gain steps.
            int band = Mathf.Clamp(3 - Mathf.Max(0, distance - range.loud), 0, 3);
            gains = Vector2.one * ((band + 1) / 4f);
            return true;
        }

        DungeonMap.GetForwardOffset(facing, out int forwardX, out int forwardY);
        DungeonMap.GetRightOffset(facing, out int rightX, out int rightY);
        int right = dx * rightX + dy * rightY;
        int ahead = dx * forwardX + dy * forwardY;
        if (Mathf.Abs(right) <= TableRadius && Mathf.Abs(ahead) <= TableRadius)
        {
            int row = TableRadius - ahead;
            gains = new Vector2(AmigaChannelVolume[row, TableRadius - right],
                AmigaChannelVolume[row, TableRadius + right]) / 64f;
            if (enhanced)
            {
                if (right < 0) gains.y *= 0.35f;
                if (right > 0) gains.x *= 0.35f;
                muffleBehind = ahead < 0;
            }
        }
        return true;
    }

    public static AudioClip CreateStereoClip(AudioClip source, Vector2 gains, bool muffleBehind)
    {
        if (source.channels != 1) return null;
        var mono = new float[source.samples];
        if (!source.GetData(mono, 0)) return null;
        if (muffleBehind) ApplyRearLowPass(mono, source.frequency);

        var stereo = new float[mono.Length * 2];
        for (int i = 0; i < mono.Length; i++)
        {
            stereo[2 * i] = mono[i] * gains.x;
            stereo[2 * i + 1] = mono[i] * gains.y;
        }

        AudioClip clip = AudioClip.Create(source.name + "_StereoPreview", source.samples, 2, source.frequency, false);
        clip.hideFlags = HideFlags.HideAndDontSave;
        if (clip.SetData(stereo, 0)) return clip;
        Object.DestroyImmediate(clip);
        return null;
    }

    private static void ApplyRearLowPass(float[] samples, int sampleRate)
    {
        // Two-pole Butterworth low-pass at 1.5 kHz for a distinct rear cue.
        float cutoff = Mathf.Min(1500f, sampleRate * 0.45f);
        float angle = 2f * Mathf.PI * cutoff / sampleRate;
        float cos = Mathf.Cos(angle);
        float alpha = Mathf.Sin(angle) / Mathf.Sqrt(2f);
        float b0 = (1f - cos) / (2f * (1f + alpha));
        float a1 = -2f * cos / (1f + alpha);
        float a2 = (1f - alpha) / (1f + alpha);
        float x1 = 0f, x2 = 0f, y1 = 0f, y2 = 0f;
        for (int i = 0; i < samples.Length; i++)
        {
            float input = samples[i];
            float output = b0 * (input + 2f * x1 + x2) - a1 * y1 - a2 * y2;
            samples[i] = output;
            x2 = x1;
            x1 = input;
            y2 = y1;
            y1 = output;
        }
    }
}
