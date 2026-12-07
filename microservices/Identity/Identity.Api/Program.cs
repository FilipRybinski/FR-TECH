using Identity.Application;
using Identity.Infrastructure;
using Identity.Application.Security;
using Identity.Core.Configuration;
using Microsoft.AspNetCore.DataProtection;
using Shared.Infrastructure;
using Shared.Infrastructure.Configuration;

var builder = WebApplication.CreateBuilder(args);

builder.Configuration.AddSharedConfiguration(builder.Environment);

builder.Services
    .AddApplication()
    .AddInfrastructure(builder.Configuration)
    .AddControllers();

builder.Services.AddOptions<GoogleLoginConfiguration>()
    .BindConfiguration(nameof(GoogleLoginConfiguration))
    .Validate(settings => !settings.Enabled || (
        !string.IsNullOrWhiteSpace(settings.ClientId) && !string.IsNullOrWhiteSpace(settings.ClientSecret)
        && Uri.TryCreate(settings.PublicOrigin, UriKind.Absolute, out var origin)
        && (origin.Scheme == Uri.UriSchemeHttps || (builder.Environment.IsDevelopment() && origin.IsLoopback && origin.Scheme == Uri.UriSchemeHttp))
        && origin.AbsolutePath == "/" && string.IsNullOrEmpty(origin.UserInfo + origin.Query + origin.Fragment)),
        "Google login requires OAuth credentials and a valid public origin.")
    .ValidateOnStart();

var dataProtection = builder.Services.AddDataProtection().SetApplicationName("FrTech.Identity");
if (builder.Configuration["GoogleLoginConfiguration:KeyDirectory"] is { Length: > 0 } keyDirectory)
{
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keyDirectory));
}

builder.Services.AddHttpClient("GoogleSignIn", client => client.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddScoped<GoogleAccountSignIn>();

var app = builder.Build();

app.UseSharedInfrastructure();

app.Run();