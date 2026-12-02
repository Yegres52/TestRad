using SignalServer;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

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

IResult HandleCalculation(SignalRequest request, Func<SignalRequest, object> calculate)
{
    if (!SignalCalculator.IsValid(request))
    {
        return Results.BadRequest(new
        {
            error = "Проверьте параметры: несущая 0,1–3 МГц, модуляция 0,1–20 кГц, " +
                    "амплитуда 0–2, мощность шума 0–2, " +
                    "количество отсчётов — степень 2 от 32768 до 4294967296."
        });
    }

    return Results.Ok(calculate(request));
}

app.MapPost("/api/calculate/modulating", (SignalRequest request) =>
    HandleCalculation(request, SignalCalculator.CalculateModulating));
app.MapPost("/api/calculate/carrier", (SignalRequest request) =>
    HandleCalculation(request, SignalCalculator.CalculateCarrier));
app.MapPost("/api/calculate/result", (SignalRequest request) =>
    HandleCalculation(request, SignalCalculator.CalculateResult));
app.MapPost("/api/calculate/spectrum", (SignalRequest request) =>
    HandleCalculation(request, SignalCalculator.CalculateSpectrum));

app.Run();
