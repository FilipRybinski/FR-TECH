using ActionTokens.Api.Grpc;
using ActionTokens.Application;
using ActionTokens.Infrastructure;
using Shared.Infrastructure;
using Shared.Infrastructure.Configuration;

var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddSharedConfiguration(builder.Environment);

builder.Services
    .AddActionTokensApplication()
    .AddActionTokensInfrastructure(builder.Configuration)
    .AddControllers();
builder.Services.AddGrpc(options => options.MaxReceiveMessageSize = 4 * 1024);

var app = builder.Build();

app.UseSharedInfrastructure();
app.MapGrpcService<ActionTokenGrpcService>();

app.Run();
