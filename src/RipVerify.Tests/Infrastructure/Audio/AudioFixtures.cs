using System.Numerics;
using System.Text;
using FftSharp;

namespace RipVerify.Tests.Infrastructure.Audio;

internal static class AudioFixtures
{
    private const int DurationSeconds = 10;
    private const int ChunkSize = 65536;

    public static string CreateGradualRolloff(string directory)
        => Create(directory, "gradual-rolloff-15khz.wav", 44100, lowpassHz: 14000, lowpassOrder: 10);

    public static string CreateMp3LikeBrickwall(string directory)
        => Create(directory, "mp3-like-brickwall-16khz.wav", 44100, brickwallHz: 16000);

    public static string CreateMasteringFilter(string directory)
        => Create(directory, "mastering-filter-19700hz.wav", 44100, brickwallHz: 19700);

    public static string CreateFullSpectrum(string directory)
        => Create(directory, "full-spectrum-22khz.wav", 44100);

    public static string CreateHiResFullSpectrum(string directory)
        => Create(directory, "full-spectrum-48khz.wav", 96000);

    private static string Create(
        string directory,
        string fileName,
        int sampleRate,
        double? brickwallHz = null,
        double? lowpassHz = null,
        int lowpassOrder = 2)
    {
        var outputPath = Path.Combine(directory, fileName);
        if (File.Exists(outputPath))
        {
            return outputPath;
        }

        var samples = GenerateNoise(sampleRate, brickwallHz, lowpassHz, lowpassOrder);
        WriteWave(outputPath, samples, sampleRate);
        return outputPath;
    }

    private static short[] GenerateNoise(
        int sampleRate,
        double? brickwallHz,
        double? lowpassHz,
        int lowpassOrder)
    {
        var totalSamples = sampleRate * DurationSeconds;
        var samples = new short[totalSamples];
        var random = new Random(SeedFor(sampleRate, brickwallHz, lowpassHz));
        var offset = 0;

        while (offset < totalSamples)
        {
            var spectrum = new Complex[ChunkSize];
            var half = ChunkSize / 2;

            for (var bin = 0; bin <= half; bin++)
            {
                var frequency = bin * sampleRate / (double)ChunkSize;
                var amplitude = 1.0;

                if (brickwallHz.HasValue && frequency > brickwallHz.Value)
                {
                    amplitude = 0;
                }

                if (lowpassHz.HasValue)
                {
                    amplitude /= Math.Sqrt(
                        1 + Math.Pow(frequency / lowpassHz.Value, 2 * lowpassOrder));
                }

                if (bin == 0 || bin == half)
                {
                    spectrum[bin] = new Complex(amplitude * NextSigned(random), 0);
                }
                else
                {
                    var phase = random.NextDouble() * 2 * Math.PI;
                    spectrum[bin] = new Complex(
                        amplitude * Math.Cos(phase),
                        amplitude * Math.Sin(phase));
                    spectrum[ChunkSize - bin] = Complex.Conjugate(spectrum[bin]);
                }
            }

            FFT.Inverse(spectrum);

            var peak = 0.0;
            for (var index = 0; index < ChunkSize; index++)
            {
                peak = Math.Max(peak, Math.Abs(spectrum[index].Real));
            }

            var scale = peak > 0 ? 0.5 / peak : 0;
            var count = Math.Min(ChunkSize, totalSamples - offset);
            for (var index = 0; index < count; index++)
            {
                samples[offset + index] = (short)Math.Clamp(
                    spectrum[index].Real * scale * short.MaxValue,
                    short.MinValue,
                    short.MaxValue);
            }

            offset += count;
        }

        return samples;
    }

    private static double NextSigned(Random random) => (random.NextDouble() * 2) - 1;

    private static int SeedFor(int sampleRate, double? brickwallHz, double? lowpassHz)
    {
        var seed = sampleRate;
        if (brickwallHz.HasValue)
        {
            seed = unchecked((seed * 397) ^ (int)Math.Round(brickwallHz.Value));
        }

        if (lowpassHz.HasValue)
        {
            seed = unchecked((seed * 397) ^ (int)Math.Round(lowpassHz.Value));
        }

        return seed;
    }

    private static void WriteWave(string path, short[] samples, int sampleRate)
    {
        var dataLength = samples.Length * sizeof(short);
        var data = new byte[dataLength];
        Buffer.BlockCopy(samples, 0, data, 0, dataLength);

        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: false);
        writer.Write("RIFF"u8.ToArray());
        writer.Write(36 + dataLength);
        writer.Write("WAVE"u8.ToArray());
        writer.Write("fmt "u8.ToArray());
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(sampleRate);
        writer.Write(sampleRate * sizeof(short));
        writer.Write((short)sizeof(short));
        writer.Write((short)16);
        writer.Write("data"u8.ToArray());
        writer.Write(dataLength);
        writer.Write(data);
    }
}
