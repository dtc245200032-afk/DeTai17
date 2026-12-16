using TripBooking.Worker;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddSingleton(_ => new HttpClient
{
    // BaseAddress phải kết thúc bằng dấu '/'.
    BaseAddress = new Uri(builder.Configuration["Api:BaseUrl"] ?? "http://localhost:5000/")
});
builder.Services.AddHostedService<MatchingWorker>();

builder.Build().Run();
