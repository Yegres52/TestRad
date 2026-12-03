using SignalServer;

var parameters = new SignalRequest { NoisePower = 0 };
var batch = SignalCalculator.GenerateSamples(parameters);
var modulating = SignalCalculator.CalculateModulating(parameters, batch);
var carrier = SignalCalculator.CalculateCarrier(parameters, batch);
var result = SignalCalculator.CalculateResult(parameters, batch);
var spectrum = SignalCalculator.CalculateSpectrum(parameters, batch);
var secondSpectrum = SignalCalculator.CalculateSpectrum(parameters, batch);

Check(ReferenceEquals(batch.Window, batch.Timeline), "small recording uses one source array");
Check(result.Plot.Minimum[0] == batch.Window.Take(batch.Window.Length / 1024).Min(sample => sample.Result),
    "envelope uses source samples");
Check(modulating.Plot.Values.Length == 1024, "modulating samples");
Check(result.Plot.Minimum.Length == 1024, "envelope samples");
Check(carrier.Plot.Values[0] == 1, "carrier at t = 0");
Check(Math.Abs(modulating.Plot.XStep * modulating.Plot.Values.Length - 3.2768) < 1e-10,
    "duration");
Check(spectrum.Plot.Values.SequenceEqual(secondSpectrum.Plot.Values), "zero-noise repeatability");
Check(spectrum.SpectrumSampleCount == 32768, "default FFT size");
Check(spectrum.MemoryBytes > 32768 * 16, "FFT array memory reported");

var largeParameters = new SignalRequest { SampleCount = 4294967296, NoisePower = 0 };
var largeBatch = SignalCalculator.GenerateSamples(largeParameters);
var largeResult = SignalCalculator.CalculateResult(largeParameters, largeBatch);
var largeSpectrum = SignalCalculator.CalculateSpectrum(largeParameters, largeBatch);
Check(largeBatch.Window.Length == 131072, "large recording bounded source window");
Check(largeBatch.Timeline.Length == 32768, "large recording sampled timeline");
Check(largeBatch.Timeline[0] == largeBatch.Window[0], "overlapping samples are shared");
Check(largeSpectrum.SpectrumSampleCount == 131072, "large recording uses bounded FFT window");
Check(largeSpectrum.MemoryBytes > spectrum.MemoryBytes, "larger FFT needs more memory");
Check(largeResult.Plot.Minimum.Length == 1024, "large recording envelope size");
Check(Math.Abs(largeResult.Plot.XStep * largeResult.Plot.Minimum.Length - 429496.7296) < 1e-6,
    "large recording duration");

var zoomParameters = new SignalRequest
{
    SampleCount = 4294967296,
    NoisePower = 0,
    SpectrumView = new SignalView(0.4, 0.6)
};
var zoomBatch = SignalCalculator.GenerateSamples(zoomParameters);
var zoomModulating = SignalCalculator.CalculateModulating(zoomParameters, zoomBatch);
var zoomCarrier = SignalCalculator.CalculateCarrier(zoomParameters, zoomBatch);
var zoomResult = SignalCalculator.CalculateResult(zoomParameters, zoomBatch);
var zoomSpectrum = SignalCalculator.CalculateSpectrum(zoomParameters, zoomBatch);
Check(zoomSpectrum.SpectrumSampleCount == 524288, "zoom increases FFT resolution");
Check(zoomSpectrum.Plot.XStep < largeSpectrum.Plot.XStep, "spectrum bins become narrower");
Check(zoomBatch.Timeline.Length == largeBatch.Timeline.Length,
    "spectrum zoom leaves time samples unchanged");
Check(zoomModulating.Plot.Values.SequenceEqual(
    SignalCalculator.CalculateModulating(largeParameters, largeBatch).Plot.Values),
    "modulating graph is unchanged by spectrum zoom");
Check(zoomCarrier.Plot.Values.SequenceEqual(
    SignalCalculator.CalculateCarrier(largeParameters, largeBatch).Plot.Values),
    "carrier graph is unchanged by spectrum zoom");
Check(zoomResult.Plot.Minimum.SequenceEqual(largeResult.Plot.Minimum) &&
      zoomResult.Plot.Maximum.SequenceEqual(largeResult.Plot.Maximum),
    "result graph is unchanged by spectrum zoom");

double PeakNear(double frequencyHz)
{
    int bin = (int)Math.Round((frequencyHz / 1000 - spectrum.Plot.XStart) /
                              spectrum.Plot.XStep);
    return spectrum.Plot.Values.Skip(bin - 2).Take(5).Max();
}

Check(PeakNear(1_000_000) > -2, "carrier spectrum peak");
Check(PeakNear(999_000) > -18, "lower sideband");
Check(PeakNear(1_001_000) > -18, "upper sideband");
Check(!SignalCalculator.IsValid(new SignalRequest { CarrierHz = 6_000_000 }),
    "invalid frequency rejected");
Check(!SignalCalculator.IsValid(new SignalRequest { NoisePower = double.NaN }),
    "invalid number rejected");
Check(SignalCalculator.IsValid(new SignalRequest { SampleCount = 4294967296 }),
    "maximum sample count accepted");
Check(!SignalCalculator.IsValid(new SignalRequest { SampleCount = 32769 }),
    "sample count must be a power of two");
Check(!SignalCalculator.IsValid(new SignalRequest { SampleCount = 8192 }),
    "sample count minimum enforced");
Check(!SignalCalculator.IsValid(new SignalRequest { SampleCount = 8589934592 }),
    "sample count maximum enforced");

Console.WriteLine("Signal checks passed");

static void Check(bool condition, string name)
{
    if (!condition) throw new Exception($"Failed: {name}");
}
