using PhotoDrop.Api.Security;
using PhotoDrop.Application;
using PhotoDrop.Infrastructure;
using Shared.Infrastructure;
using Shared.Infrastructure.Configuration;

var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddSharedConfiguration(builder.Environment);

// Chunks of variant B (10 MiB) and the fake cloud's whole-file PUTs; each endpoint sets its own lower limit.
builder.WebHost.ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestBodySize = 600L * 1024 * 1024);

builder.Services
    .AddPhotoDropApplication()
    .AddPhotoDropInfrastructure(builder.Configuration, builder.Environment)
    .AddPhotoDropPolicies()
    .AddTrustedForwardedHeaders()
    .AddControllers();

var app = builder.Build();

app.UseForwardedHeaders();
app.UseSharedInfrastructure();

app.Run();
