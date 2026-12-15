using Identity.Application;
using Identity.Api.Grpc;
using Identity.Infrastructure;
using Identity.Application.Security;
using Identity.Core.Configuration;
using Identity.Infrastructure.Security;
using Shared.Infrastructure;
using Shared.Infrastructure.Authorization;
using Shared.Infrastructure.Configuration;

var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddSharedConfiguration(builder.Environment);

builder.Services
    .AddApplication()
    .AddInfrastructure(builder.Configuration)
    .AddControllers();

builder.Services.AddGrpc();
builder.Services.AddSignInCodeIssuerAuthorization(builder.Configuration);

builder.Services.AddOptions<GoogleLoginConfiguration>()
    .BindConfiguration(nameof(GoogleLoginConfiguration))
    .Validate(settings => !settings.Enabled || (
        !string.IsNullOrWhiteSpace(settings.ClientId) && !string.IsNullOrWhiteSpace(settings.ClientSecret)
        && Uri.TryCreate(settings.PublicOrigin, UriKind.Absolute, out var origin)
        && (origin.Scheme == Uri.UriSchemeHttps || (builder.Environment.IsDevelopment() && origin.IsLoopback && origin.Scheme == Uri.UriSchemeHttp))
        && origin.AbsolutePath == "/" && string.IsNullOrEmpty(origin.UserInfo + origin.Query + origin.Fragment)),
        "Google login requires OAuth credentials and a valid public origin.")
    .ValidateOnStart();

builder.Services.AddIdentityDataProtection(builder.Configuration, builder.Environment);

builder.Services.AddHttpClient("GoogleSignIn", client => client.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddScoped<GoogleAccountSignIn>();

var app = builder.Build();

app.UseSharedInfrastructure();
app.MapGrpcService<IdentityGrpcService>();
app.MapGrpcService<SignInCodeIssuerGrpcService>();

app.Run();
