using SignalServer;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddMemoryCache();
var app = builder.Build();
var batchLock = new object();

var webRoot = new[]
{
    Path.Combine(AppContext.BaseDirectory, "wwwroot"),
    Path.Combine(app.Environment.ContentRootPath, "wwwroot"),
    Path.Combine(app.Environment.ContentRootPath, "backend", "wwwroot")
}.FirstOrDefault(Directory.Exists);

if (webRoot is not null)
{
    var files = new PhysicalFileProvider(webRoot);
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
    app.UseStaticFiles(new StaticFileOptions { FileProvider = files });
}

app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));

IResult HandleCalculation(
    SignalRequest request, IMemoryCache cache, Func<SignalRequest, SignalBatch, object> calculate)
{
    if (!SignalCalculator.IsValid(request) || request.BatchId == Guid.Empty)
    {
        return Results.BadRequest(new
        {
            error = "Проверьте параметры: несущая 0,1–3 МГц, модуляция 0,1–20 кГц, " +
                    "амплитуда 0–2, мощность шума 0–2, " +
                    "количество отсчётов — степень 2 от 32768 до 4294967296, масштаб 1–32; " +
                    "укажите batchId."
        });
    }

    SignalBatch batch;
    lock (batchLock)
    {
        if (!cache.TryGetValue(request.BatchId, out SignalBatch? cached))
        {
            cached = SignalCalculator.GenerateSamples(request);
            cache.Set(request.BatchId, cached, TimeSpan.FromSeconds(30));
        }
        batch = cached!;
    }

    if (!batch.Matches(request))
        return Results.BadRequest(new { error = "Для этого batchId уже заданы другие параметры." });

    object response = calculate(request, batch);
    if (Interlocked.Increment(ref batch.CompletedRequests) == 4)
        cache.Remove(request.BatchId);
    return Results.Ok(response);
}

app.MapPost("/api/calculate/modulating", (SignalRequest request, IMemoryCache cache) =>
    HandleCalculation(request, cache, SignalCalculator.CalculateModulating));
app.MapPost("/api/calculate/carrier", (SignalRequest request, IMemoryCache cache) =>
    HandleCalculation(request, cache, SignalCalculator.CalculateCarrier));
app.MapPost("/api/calculate/result", (SignalRequest request, IMemoryCache cache) =>
    HandleCalculation(request, cache, SignalCalculator.CalculateResult));
app.MapPost("/api/calculate/spectrum", (SignalRequest request, IMemoryCache cache) =>
    HandleCalculation(request, cache, SignalCalculator.CalculateSpectrum));

app.Run();
