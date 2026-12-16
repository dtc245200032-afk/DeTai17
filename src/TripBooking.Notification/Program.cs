using TripBooking.Notification;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSignalR();
builder.Services.AddHostedService<TripEventConsumer>();

var app = builder.Build();

app.MapHub<TripHub>("/hubs/trips");

app.Run();
