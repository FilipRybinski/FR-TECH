using Mailer.Infrastructure;
using Shared.Infrastructure;
using Shared.Infrastructure.Configuration;

var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddSharedConfiguration(builder.Environment);

// No HTTP API: e-mails arrive only as RabbitMQ messages (docs/archive/CLEANUP-AND-SESSION.md § 1).
builder.Services
    .AddMailerInfrastructure(builder.Configuration)
    .AddControllers();

var app = builder.Build();

app.UseSharedInfrastructure();

app.Run();