var builder = WebApplication.CreateBuilder(args);
builder.Logging.ClearProviders();
var app = builder.Build();

app.MapGet("/", Callback);
app.MapGet("/callback", Callback);
app.Run("https://localhost:3000");

static IResult Callback(HttpResponse response)
{
    response.Headers.CacheControl = "no-store";
    return Results.Text(
        """<!doctype html><html lang="es"><title>Callback G1</title><main><h1>Callback G1</h1></main></html>""",
        "text/html");
}
