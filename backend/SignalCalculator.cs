using System.Diagnostics;
using System.Numerics;

namespace SignalServer;

public sealed class SignalRequest
{
    public double CarrierHz { get; set; } = 1_000_000;
    public double ModulatingHz { get; set; } = 1_000;
    public double ModulationAmplitude { get; set; } = 0.5;
    public double NoisePower { get; set; } = 0.01;
    public ulong SampleCount { get; set; } = 32768;
}

public sealed record LinePlot(double XStep, double[] Values);
public sealed record EnvelopePlot(double XStep, double[] Minimum, double[] Maximum);
public sealed record SpectrumPlot(double XStart, double XStep, double[] Values);
public sealed record SignalResponse(
    LinePlot Modulating,
    LinePlot Carrier,
    EnvelopePlot Result,
    SpectrumPlot Spectrum,
    double ComputeMilliseconds,
    int SpectrumSampleCount,
    long MemoryBytes);

public static class SignalCalculator
{
    private const int MaxFftSamples = 131072;
    private const int PlotCount = 1024;
    private const int EnvelopeSamplesPerColumn = 32;
    private const double TimeStep = 0.0000001;
    private const double Pi = Math.PI;

    public static bool IsValid(SignalRequest? request) =>
        request is not null &&
        double.IsFinite(request.CarrierHz) && request.CarrierHz is >= 100_000 and <= 3_000_000 &&
        double.IsFinite(request.ModulatingHz) && request.ModulatingHz is >= 100 and <= 20_000 &&
        double.IsFinite(request.ModulationAmplitude) && request.ModulationAmplitude is >= 0 and <= 2 &&
        double.IsFinite(request.NoisePower) && request.NoisePower is >= 0 and <= 2 &&
        request.SampleCount is >= 32768 and <= 4294967296 &&
        (request.SampleCount & (request.SampleCount - 1)) == 0;

    public static SignalResponse Calculate(SignalRequest request)
    {
        var timer = Stopwatch.StartNew();
        ulong sampleCount = request.SampleCount;
        int fftCount = (int)Math.Min(sampleCount, (ulong)MaxFftSamples);
        var modulating = new double[PlotCount];
        var minimum = new double[PlotCount];
        var maximum = new double[PlotCount];
        Array.Fill(minimum, double.PositiveInfinity);
        Array.Fill(maximum, double.NegativeInfinity);

        double carrierViewUs = Math.Clamp(20_000_000.0 / request.CarrierHz, 5, 100);
        int carrierCount = (int)Math.Floor(carrierViewUs / (TimeStep * 1_000_000)) + 1;
        var carrier = new double[carrierCount];
        var frequencyData = new Complex[fftCount];
        double windowSum = 0;
        double noiseSigma = Math.Sqrt(request.NoisePower);

        for (int i = 0; i < fftCount; i++)
        {
            double time = i * TimeStep;
            double mod = request.ModulationAmplitude * Math.Sin(2 * Pi * request.ModulatingHz * time);
            double wave = Math.Cos(2 * Pi * request.CarrierHz * time);
            double value = (1 + mod) * wave +
                (noiseSigma > 0 ? noiseSigma * NormalNoise() : 0);
            if (i < carrierCount) carrier[i] = wave;
            if (sampleCount == (ulong)fftCount)
            {
                int column = i / (fftCount / PlotCount);
                if (i % (fftCount / PlotCount) == 0) modulating[column] = mod;
                minimum[column] = Math.Min(minimum[column], value);
                maximum[column] = Math.Max(maximum[column], value);
            }

            double window = 0.5 - 0.5 * Math.Cos(2 * Pi * i / (fftCount - 1));
            frequencyData[i] = new Complex(value * window, 0);
            windowSum += window;
        }

        if (sampleCount > (ulong)fftCount)
        {
            ulong samplesPerColumn = sampleCount / PlotCount;
            for (int column = 0; column < PlotCount; column++)
            {
                ulong columnStart = (ulong)column * samplesPerColumn;
                double modTime = columnStart * TimeStep;
                modulating[column] = request.ModulationAmplitude *
                    Math.Sin(2 * Pi * request.ModulatingHz * modTime);

                for (int point = 0; point < EnvelopeSamplesPerColumn; point++)
                {
                    ulong sample = columnStart + (ulong)point * samplesPerColumn / EnvelopeSamplesPerColumn;
                    double time = sample * TimeStep;
                    double mod = request.ModulationAmplitude * Math.Sin(2 * Pi * request.ModulatingHz * time);
                    double wave = Math.Cos(2 * Pi * request.CarrierHz * time);
                    double value = (1 + mod) * wave +
                        (noiseSigma > 0 ? noiseSigma * NormalNoise() : 0);
                    minimum[column] = Math.Min(minimum[column], value);
                    maximum[column] = Math.Max(maximum[column], value);
                }
            }
        }

        Fft(frequencyData);
        double binHz = 1.0 / (fftCount * TimeStep);
        double spanHz = Math.Max(10_000, 10 * request.ModulatingHz);
        int firstBin = Math.Max(0, (int)Math.Floor((request.CarrierHz - spanHz) / binHz));
        int lastBin = Math.Min(fftCount / 2,
            (int)Math.Ceiling((request.CarrierHz + spanHz) / binHz));
        var spectrum = new double[lastBin - firstBin + 1];
        for (int i = firstBin; i <= lastBin; i++)
        {
            double amplitude = 2 * frequencyData[i].Magnitude / windowSum;
            spectrum[i - firstBin] = 20 * Math.Log10(Math.Max(amplitude, 1e-6));
        }

        long memoryBytes = (long)frequencyData.Length * 16 +
            (long)(modulating.Length + minimum.Length + maximum.Length + carrier.Length + spectrum.Length) * 8;
        timer.Stop();
        double durationMs = sampleCount * TimeStep * 1000;
        return new SignalResponse(
            new LinePlot(durationMs / PlotCount, modulating),
            new LinePlot(TimeStep * 1_000_000, carrier),
            new EnvelopePlot(durationMs / PlotCount, minimum, maximum),
            new SpectrumPlot(firstBin * binHz / 1000, binHz / 1000, spectrum),
            timer.Elapsed.TotalMilliseconds,
            fftCount,
            memoryBytes);
    }

    private static double NormalNoise()
    {
        double u1 = 1 - Random.Shared.NextDouble();
        double u2 = Random.Shared.NextDouble();
        return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Pi * u2);
    }

    private static void Fft(Complex[] values)
    {
        int count = values.Length;
        for (int i = 1, j = 0; i < count; i++)
        {
            int bit = count >> 1;
            while ((j & bit) != 0)
            {
                j ^= bit;
                bit >>= 1;
            }
            j ^= bit;
            if (i < j) (values[i], values[j]) = (values[j], values[i]);
        }

        for (int length = 2; length <= count; length <<= 1)
        {
            Complex step = Complex.FromPolarCoordinates(1, -2 * Pi / length);
            for (int start = 0; start < count; start += length)
            {
                Complex rotation = Complex.One;
                for (int i = 0; i < length / 2; i++)
                {
                    Complex even = values[start + i];
                    Complex odd = values[start + i + length / 2] * rotation;
                    values[start + i] = even + odd;
                    values[start + i + length / 2] = even - odd;
                    rotation *= step;
                }
            }
        }
    }
}
