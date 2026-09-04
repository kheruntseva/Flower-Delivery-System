using FlowerDelivery.Server;
using FlowerDelivery.Shared;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<FlowerShopService>();

var app = builder.Build();

app.MapGet("/", () => Results.Ok("Flower delivery server is running"));
app.MapPost("/api/flowers", (FlowerRequest request, FlowerShopService service) =>
{
    var response = service.Handle(request);
    return response.Success ? Results.Ok(response) : Results.BadRequest(response);
});

app.Run();
