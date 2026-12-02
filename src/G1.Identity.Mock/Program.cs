using G1.Identity.Mock;
using G1.Identity.Mock.Endpoints;

var builder = WebApplication.CreateBuilder(args);

builder.AddMockServices();

var app = builder.Build();

app.UseMockPipeline();
app.MapOidcEndpoints();
app.MapIdentityEndpoints();
app.MapMockEndpoints();
app.MapContractDocumentation();

app.Run();

/// <summary>Punto de entrada expuesto para las pruebas con <c>WebApplicationFactory</c>.</summary>
public partial class Program;
