using System.Diagnostics;
using MathNet.Numerics;
using MathNet.Numerics.IntegralTransforms;

namespace ImDotNet.Core.Audio;

public sealed class AnalyzerResult
{
    public float[] Waveform { get; init; } = [];
    public float[] Fft { get; init; } = [];
    public int SampleRate { get; init; }
    public int Channels { get; init; }
    public double DurationSeconds { get; init; }
    public float PeakAmplitude { get; init; }
    public float RmsAmplitude { get; init; }
    public float DominantFrequencyHz { get; init; }
    public float FftBinWidth { get; init; }
}

public sealed class Analyzer : IDisposable
{
    public Task<AnalyzerResult> AnalyzeAsync(string filePath, CancellationToken ct = default)
    {
        return Task.Run(() => Analyze(filePath, ct), ct);
    }

    private AnalyzerResult Analyze(string filePath, CancellationToken ct)
    {
        const int sampleRate = 44100;

        var rawSamples = ExtractSamples(filePath, ct);
        rawSamples = rawSamples[..(rawSamples.Length / 2)];

        if (rawSamples.Length == 0)
            throw new InvalidOperationException("No audio samples extracted");

        // Aim for ~1.5s worth of samples, clamped between 8192 and 65536
        int ideal = (int)(sampleRate * 1.5);
        int fftSize = Math.Clamp(NextPowerOfTwo(ideal), 8192, 65536);

        float peak = rawSamples.Max(s => Math.Abs(s));
        float rms = (float)Math.Sqrt(rawSamples.Average(s => s * s));

        var fft = ComputeFft(rawSamples, fftSize, out int dominantBin);
        float binWidth = (float)sampleRate / fftSize;
        float dominantHz = dominantBin * binWidth;

        var (duration, srcChannels) = ProbeFile(filePath);

        return new AnalyzerResult
        {
            Waveform = DownsampleWaveform(rawSamples, 2048),
            Fft = DownsampleWaveform(fft, 1024),
            SampleRate = sampleRate,
            Channels = srcChannels,
            DurationSeconds = duration,
            PeakAmplitude = peak,
            RmsAmplitude = rms,
            DominantFrequencyHz = dominantHz,
            FftBinWidth = binWidth
        };
    }

    private static float[] ExtractSamples(string filePath, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "ffmpeg",
            Arguments = $"-i \"{filePath}\" -f f32le -ac 1 -ar 44100 pipe:1",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("Failed to start ffmpeg");

        using var stdout = process.StandardOutput.BaseStream;
        using var ms = new MemoryStream();

        var buffer = new byte[8192];

        while (true)
        {
            ct.ThrowIfCancellationRequested();

            int read = stdout.Read(buffer, 0, buffer.Length);
            if (read == 0)
                break;

            ms.Write(buffer, 0, read);
        }

        process.WaitForExit();

        if (process.ExitCode != 0)
        {
            var error = process.StandardError.ReadToEnd();
            throw new InvalidOperationException($"FFmpeg failed: {error}");
        }

        var bytes = ms.ToArray();
        var floats = new float[bytes.Length / 4];

        Buffer.BlockCopy(bytes, 0, floats, 0, bytes.Length);

        return floats;
    }

    private static float[] DownsampleWaveform(float[] samples, int targetPoints)
    {
        if (samples.Length <= targetPoints)
            return samples;

        var result = new float[targetPoints];
        int chunkSize = samples.Length / targetPoints;

        for (int i = 0; i < targetPoints; i++)
        {
            float max = 0;
            int start = i * chunkSize;

            for (int j = start; j < start + chunkSize && j < samples.Length; j++)
            {
                float abs = Math.Abs(samples[j]);
                if (abs > max) max = abs;
            }

            result[i] = max;
        }

        return result;
    }

    private static float[] ComputeFft(float[] samples, int fftSize, out int dominantBin)
    {
        int offset = Math.Max(0, samples.Length - fftSize);
        int copyLen = Math.Min(fftSize, samples.Length);

        var complex = new System.Numerics.Complex[fftSize];

        for (int i = 0; i < fftSize; i++)
        {
            float sample = i < copyLen ? samples[offset + i] : 0f;
            double hann = 0.5 * (1 - Math.Cos(2 * Math.PI * i / (fftSize - 1)));
            complex[i] = new System.Numerics.Complex(sample * hann, 0);
        }

        Fourier.Forward(complex, FourierOptions.Matlab);

        int halfSize = fftSize / 2;
        var magnitude = new float[halfSize];
        float maxMag = 0;
        dominantBin = 1; // skip DC

        for (int i = 1; i < halfSize; i++)
        {
            magnitude[i] = (float)complex[i].Magnitude;
            if (magnitude[i] > maxMag)
            {
                maxMag = magnitude[i];
                dominantBin = i;
            }
        }

        if (maxMag > 0)
            for (int i = 0; i < halfSize; i++)
                magnitude[i] /= maxMag;

        return magnitude;
    }

    private static int NextPowerOfTwo(int n)
    {
        int p = 1;
        while (p < n) p <<= 1;
        return p >> 1; // largest power-of-two <= n
    }

    private static (double duration, int channels) ProbeFile(string filePath)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "ffprobe",
            Arguments = $"-v error -select_streams a:0 " +
                        $"-show_entries stream=channels,duration " +
                        $"-of csv=p=0 \"{filePath}\"",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        using var process = Process.Start(psi);
        if (process == null) return (0, 1);

        string output = process.StandardOutput.ReadToEnd().Trim();
        process.WaitForExit();

        var parts = output.Split(',');
        int channels = parts.Length > 0 && int.TryParse(parts[0], out var ch) ? ch : 1;
        double duration = parts.Length > 1 && double.TryParse(parts[1],
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,
            out var dur) ? dur : 0;

        return (duration, channels);
    }

    public void Dispose() { }
}
