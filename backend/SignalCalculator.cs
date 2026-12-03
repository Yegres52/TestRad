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
    public SignalView SpectrumView { get; set; } = new();
}

public sealed record SignalView(double Start = 0, double End = 1);
public readonly record struct SignalSample(double Modulating, double Carrier, double Result);

public sealed class SignalBatch(
    SignalRequest request, SignalSample[] window, SignalSample[] timeline, int pointsPerColumn,
    LinePlot modulatingPlot, LinePlot carrierPlot, double generationMilliseconds)
{
    private SignalRequest Request { get; } = request;
    public SignalSample[] Window { get; } = window;
    public SignalSample[] Timeline { get; } = timeline;
    public int PointsPerColumn { get; } = pointsPerColumn;
    public LinePlot ModulatingPlot { get; } = modulatingPlot;
    public LinePlot CarrierPlot { get; } = carrierPlot;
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
        Request.NoiseSeed == other.NoiseSeed &&
        Request.SpectrumView == other.SpectrumView;
}

public sealed record LinePlot(double XStep, double[] Values, double XStart = 0, double DomainEnd = 0);
public sealed record EnvelopePlot(double XStep, double[] Minimum, double[] Maximum,
    double XStart = 0, double DomainEnd = 0);
public sealed record SpectrumPlot(double XStart, double XStep, double[] Values,
    double DomainStart = 0, double DomainEnd = 0);
public sealed record PlotResponse<T>(T Plot, double ComputeMilliseconds, long MemoryBytes);
public sealed record SpectrumResponse(
    SpectrumPlot Plot, double ComputeMilliseconds, long MemoryBytes, int SpectrumSampleCount);

public static class SignalCalculator
{
    private const int MaxFftSamples = 131072;
    private const int MaxZoomFftSamples = 524288;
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
        (request.SampleCount & (request.SampleCount - 1)) == 0 &&
        IsValidView(request.SpectrumView);

    private static bool IsValidView(SignalView? view) =>
        view is not null && double.IsFinite(view.Start) && double.IsFinite(view.End) &&
        view.Start >= 0 && view.End <= 1 && view.End - view.Start >= 1.0 / 32 - 1e-9;

    public static SignalBatch GenerateSamples(SignalRequest request)
    {
        var timer = Stopwatch.StartNew();
        int maxFft = MaxFftSamples;
        double spectrumZoom = 1 / (request.SpectrumView.End - request.SpectrumView.Start);
        while (maxFft < MaxZoomFftSamples && maxFft * 2 <= MaxFftSamples * spectrumZoom)
            maxFft *= 2;
        int windowCount = (int)Math.Min(request.SampleCount, (ulong)maxFft);
        var window = new SignalSample[windowCount];
        bool fullRecord = request.SampleCount <= MaxFftSamples;
        var timeline = fullRecord ? window : new SignalSample[PlotCount * EnvelopeSamplesPerColumn];
        int pointsPerColumn = fullRecord
            ? (int)(request.SampleCount / PlotCount)
            : EnvelopeSamplesPerColumn;
        double noiseSigma = Math.Sqrt(request.NoisePower);
        int noiseSeed = request.NoiseSeed ?? Random.Shared.Next();

        for (int i = 0; i < window.Length; i++)
            window[i] = CreateSample((ulong)i, request, noiseSigma, noiseSeed);

        if (!fullRecord)
        {
            ulong samplesPerColumn = request.SampleCount / PlotCount;
            for (int column = 0; column < PlotCount; column++)
            {
                for (int point = 0; point < EnvelopeSamplesPerColumn; point++)
                {
                    ulong sample = (ulong)column * samplesPerColumn +
                        (ulong)point * samplesPerColumn / EnvelopeSamplesPerColumn;
                    timeline[column * EnvelopeSamplesPerColumn + point] = sample < (ulong)window.Length
                        ? window[(int)sample]
                        : CreateSample(sample, request, noiseSigma, noiseSeed);
                }
            }
        }

        double durationMs = request.SampleCount * TimeStep * 1000;
        double modulatingStep = durationMs / PlotCount;
        var modulatingValues = new double[PlotCount];
        for (int i = 0; i < PlotCount; i++)
        {
            double time = i * modulatingStep / 1000;
            modulatingValues[i] = request.ModulationAmplitude * Math.Sin(2 * Pi * request.ModulatingHz * time);
        }
        var modulatingPlot = new LinePlot(modulatingStep, modulatingValues, 0, durationMs);

        double carrierViewUs = Math.Clamp(20_000_000.0 / request.CarrierHz, 5, 100);
        int carrierCount = (int)Math.Floor(carrierViewUs / (TimeStep * 1_000_000)) + 1;
        double carrierDurationUs = (carrierCount - 1) * TimeStep * 1_000_000;
        var carrierValues = new double[carrierCount];
        for (int i = 0; i < carrierCount; i++)
            carrierValues[i] = window[i].Carrier;
        var carrierPlot = new LinePlot(TimeStep * 1_000_000, carrierValues, 0, carrierDurationUs);

        timer.Stop();
        return new SignalBatch(request, window, timeline, pointsPerColumn,
            modulatingPlot, carrierPlot, timer.Elapsed.TotalMilliseconds);
    }

    public static PlotResponse<LinePlot> CalculateModulating(SignalRequest request, SignalBatch batch)
    {
        return new PlotResponse<LinePlot>(
            batch.ModulatingPlot,
            batch.GenerationMilliseconds,
            batch.MemoryBytes + (long)batch.ModulatingPlot.Values.Length * 8);
    }

    public static PlotResponse<LinePlot> CalculateCarrier(SignalRequest request, SignalBatch batch)
    {
        return new PlotResponse<LinePlot>(
            batch.CarrierPlot,
            0,
            (long)batch.CarrierPlot.Values.Length * 8);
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
        double xStep = durationMs / PlotCount;
        return new PlotResponse<EnvelopePlot>(
            new EnvelopePlot(xStep, minimum, maximum, 0, durationMs),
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
        double domainStartHz = Math.Max(0, request.CarrierHz - spanHz);
        double domainEndHz = Math.Min(1 / (2 * TimeStep), request.CarrierHz + spanHz);
        double viewStartHz = domainStartHz +
            (domainEndHz - domainStartHz) * request.SpectrumView.Start;
        double viewEndHz = domainStartHz +
            (domainEndHz - domainStartHz) * request.SpectrumView.End;
        int firstBin = Math.Max(0, (int)Math.Floor(viewStartHz / binHz));
        int lastBin = Math.Min(fftCount / 2,
            (int)Math.Ceiling(viewEndHz / binHz));
        var spectrum = new double[lastBin - firstBin + 1];
        for (int i = firstBin; i <= lastBin; i++)
        {
            double amplitude = 2 * frequencyData[i].Magnitude / windowSum;
            spectrum[i - firstBin] = 20 * Math.Log10(Math.Max(amplitude, 1e-6));
        }

        timer.Stop();
        return new SpectrumResponse(
            new SpectrumPlot(firstBin * binHz / 1000, binHz / 1000, spectrum,
                domainStartHz / 1000, domainEndHz / 1000),
            timer.Elapsed.TotalMilliseconds,
            (long)frequencyData.Length * 16 + (long)spectrum.Length * 8,
            fftCount);
    }

    private static SignalSample CreateSample(
        ulong sample, SignalRequest request, double noiseSigma, int noiseSeed)
    {
        double time = sample * TimeStep;
        double modulating = request.ModulationAmplitude * Math.Sin(2 * Pi * request.ModulatingHz * time);
        double carrier = Math.Cos(2 * Pi * request.CarrierHz * time);
        double result = (1 + modulating) * carrier +
            (noiseSigma > 0 ? noiseSigma * NormalNoise(sample, noiseSeed) : 0);
        return new SignalSample(modulating, carrier, result);
    }

    private static double NormalNoise(ulong sample, int seed)
    {
        ulong value = sample ^ ((ulong)(uint)seed << 32);
        double u1 = ((Hash(value) >> 11) + 1) / (double)(1UL << 53);
        double u2 = (Hash(value ^ 0xD1B54A32D192ED03) >> 11) / (double)(1UL << 53);
        return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Pi * u2);
    }

    private static ulong Hash(ulong value)
    {
        unchecked
        {
            value += 0x9E3779B97F4A7C15;
            value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9;
            value = (value ^ (value >> 27)) * 0x94D049BB133111EB;
            return value ^ (value >> 31);
        }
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
