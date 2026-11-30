using SignalServer;

var parameters = new SignalRequest { NoisePower = 0 };
var first = SignalCalculator.Calculate(parameters);
var second = SignalCalculator.Calculate(parameters);

Check(first.Modulating.Values.Length == 1024, "modulating samples");
Check(first.Result.Minimum.Length == 1024, "envelope samples");
Check(first.Carrier.Values[0] == 1, "carrier at t = 0");
Check(Math.Abs(first.Modulating.XStep * first.Modulating.Values.Length - 3.2768) < 1e-10,
    "duration");
Check(first.Spectrum.Values.SequenceEqual(second.Spectrum.Values), "zero-noise repeatability");

double PeakNear(double frequencyHz)
{
    int bin = (int)Math.Round((frequencyHz / 1000 - first.Spectrum.XStart) /
                              first.Spectrum.XStep);
    return first.Spectrum.Values.Skip(bin - 2).Take(5).Max();
}

Check(PeakNear(1_000_000) > -2, "carrier spectrum peak");
Check(PeakNear(999_000) > -18, "lower sideband");
Check(PeakNear(1_001_000) > -18, "upper sideband");
Check(!SignalCalculator.IsValid(new SignalRequest { CarrierHz = 6_000_000 }),
    "invalid frequency rejected");
Check(!SignalCalculator.IsValid(new SignalRequest { NoisePower = double.NaN }),
    "invalid number rejected");

Console.WriteLine("Signal checks passed");

static void Check(bool condition, string name)
{
    if (!condition) throw new Exception($"Failed: {name}");
}
