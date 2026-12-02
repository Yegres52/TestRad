using System.Diagnostics;
using System.Numerics;

namespace SignalServer;

public sealed class SignalRequest
{
    public Guid BatchId { get; set; }
    public double CarrierHz { get; set; } = 1_000_000;
    public double ModulatingHz { get; set; } = 1_000;
    public double ModulationAmplitude { get; set; } = 0.5;
    public double NoisePower { get; set; } = 0.01;
    public ulong SampleCount { get; set; } = 32768;
    public int? NoiseSeed { get; set; }
}

public readonly record struct SignalSample(double Modulating, double Carrier, double Result);

public sealed class SignalBatch(
    SignalRequest request, SignalSample[] window, SignalSample[] timeline, int pointsPerColumn,
    double generationMilliseconds)
{
    private SignalRequest Request { get; } = request;
    public SignalSample[] Window { get; } = window;
    public SignalSample[] Timeline { get; } = timeline;
    public int PointsPerColumn { get; } = pointsPerColumn;
    public double GenerationMilliseconds { get; } = generationMilliseconds;
    public long MemoryBytes { get; } =
        (long)(window.Length + (ReferenceEquals(window, timeline) ? 0 : timeline.Length)) * 24;
    public int CompletedRequests;

    public bool Matches(SignalRequest other) =>
        Request.CarrierHz == other.CarrierHz &&
        Request.ModulatingHz == other.ModulatingHz &&
        Request.ModulationAmplitude == other.ModulationAmplitude &&
        Request.NoisePower == other.NoisePower &&
        Request.SampleCount == other.SampleCount &&
        Request.NoiseSeed == other.NoiseSeed;
}

public sealed record LinePlot(double XStep, double[] Values);
public sealed record EnvelopePlot(double XStep, double[] Minimum, double[] Maximum);
public sealed record SpectrumPlot(double XStart, double XStep, double[] Values);
public sealed record PlotResponse<T>(T Plot, double ComputeMilliseconds, long MemoryBytes);
public sealed record SpectrumResponse(
    SpectrumPlot Plot, double ComputeMilliseconds, long MemoryBytes, int SpectrumSampleCount);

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

    public static SignalBatch GenerateSamples(SignalRequest request)
    {
        var timer = Stopwatch.StartNew();
        int windowCount = (int)Math.Min(request.SampleCount, (ulong)MaxFftSamples);
        var window = new SignalSample[windowCount];
        bool fullRecord = request.SampleCount <= MaxFftSamples;
        var timeline = fullRecord ? window : new SignalSample[PlotCount * EnvelopeSamplesPerColumn];
        int pointsPerColumn = fullRecord
            ? (int)(request.SampleCount / PlotCount)
            : EnvelopeSamplesPerColumn;
        double noiseSigma = Math.Sqrt(request.NoisePower);
        Random random = request.NoiseSeed is int seed ? new Random(seed) : Random.Shared;

        for (int i = 0; i < window.Length; i++)
            window[i] = CreateSample((ulong)i, request, noiseSigma, random);

        if (!fullRecord)
        {
            ulong samplesPerColumn = request.SampleCount / PlotCount;
            for (int column = 0; column < PlotCount; column++)
            {
                ulong columnStart = (ulong)column * samplesPerColumn;
                for (int point = 0; point < EnvelopeSamplesPerColumn; point++)
                {
                    ulong sample = columnStart + (ulong)point * samplesPerColumn / EnvelopeSamplesPerColumn;
                    timeline[column * EnvelopeSamplesPerColumn + point] = sample < (ulong)window.Length
                        ? window[(int)sample]
                        : CreateSample(sample, request, noiseSigma, random);
                }
            }
        }

        timer.Stop();
        return new SignalBatch(request, window, timeline, pointsPerColumn, timer.Elapsed.TotalMilliseconds);
    }

    public static PlotResponse<LinePlot> CalculateModulating(SignalRequest request, SignalBatch batch)
    {
        var timer = Stopwatch.StartNew();
        var values = new double[PlotCount];
        for (int column = 0; column < PlotCount; column++)
            values[column] = batch.Timeline[column * batch.PointsPerColumn].Modulating;

        timer.Stop();
        double durationMs = request.SampleCount * TimeStep * 1000;
        return new PlotResponse<LinePlot>(
            new LinePlot(durationMs / PlotCount, values),
            batch.GenerationMilliseconds + timer.Elapsed.TotalMilliseconds,
            batch.MemoryBytes + (long)values.Length * 8);
    }

    public static PlotResponse<LinePlot> CalculateCarrier(SignalRequest request, SignalBatch batch)
    {
        var timer = Stopwatch.StartNew();
        double carrierViewUs = Math.Clamp(20_000_000.0 / request.CarrierHz, 5, 100);
        int carrierCount = (int)Math.Floor(carrierViewUs / (TimeStep * 1_000_000)) + 1;
        var values = new double[carrierCount];
        for (int i = 0; i < carrierCount; i++)
            values[i] = batch.Window[i].Carrier;

        timer.Stop();
        return new PlotResponse<LinePlot>(
            new LinePlot(TimeStep * 1_000_000, values),
            timer.Elapsed.TotalMilliseconds,
            (long)values.Length * 8);
    }

    public static PlotResponse<EnvelopePlot> CalculateResult(SignalRequest request, SignalBatch batch)
    {
        var timer = Stopwatch.StartNew();
        var minimum = new double[PlotCount];
        var maximum = new double[PlotCount];
        Array.Fill(minimum, double.PositiveInfinity);
        Array.Fill(maximum, double.NegativeInfinity);
        for (int i = 0; i < batch.Timeline.Length; i++)
        {
            int column = i / batch.PointsPerColumn;
            double value = batch.Timeline[i].Result;
            minimum[column] = Math.Min(minimum[column], value);
            maximum[column] = Math.Max(maximum[column], value);
        }

        timer.Stop();
        double durationMs = request.SampleCount * TimeStep * 1000;
        return new PlotResponse<EnvelopePlot>(
            new EnvelopePlot(durationMs / PlotCount, minimum, maximum),
            timer.Elapsed.TotalMilliseconds,
            (long)(minimum.Length + maximum.Length) * 8);
    }

    public static SpectrumResponse CalculateSpectrum(SignalRequest request, SignalBatch batch)
    {
        var timer = Stopwatch.StartNew();
        int fftCount = batch.Window.Length;
        var frequencyData = new Complex[fftCount];
        double windowSum = 0;
        for (int i = 0; i < fftCount; i++)
        {
            double window = 0.5 - 0.5 * Math.Cos(2 * Pi * i / (fftCount - 1));
            frequencyData[i] = new Complex(batch.Window[i].Result * window, 0);
            windowSum += window;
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

        timer.Stop();
        return new SpectrumResponse(
            new SpectrumPlot(firstBin * binHz / 1000, binHz / 1000, spectrum),
            timer.Elapsed.TotalMilliseconds,
            (long)frequencyData.Length * 16 + (long)spectrum.Length * 8,
            fftCount);
    }

    private static SignalSample CreateSample(
        ulong sample, SignalRequest request, double noiseSigma, Random random)
    {
        double time = sample * TimeStep;
        double modulating = request.ModulationAmplitude * Math.Sin(2 * Pi * request.ModulatingHz * time);
        double carrier = Math.Cos(2 * Pi * request.CarrierHz * time);
        double result = (1 + modulating) * carrier +
            (noiseSigma > 0 ? noiseSigma * NormalNoise(random) : 0);
        return new SignalSample(modulating, carrier, result);
    }

    private static double NormalNoise(Random random)
    {
        double u1 = 1 - random.NextDouble();
        double u2 = random.NextDouble();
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
