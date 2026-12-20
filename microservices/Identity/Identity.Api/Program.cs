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
    .Validate(settings => settings.HasAllowedEndpoints(builder.Environment.IsDevelopment()),
        "Google login endpoints other than Google's are allowed only in Development, on localhost or google-test.")
    .Validate(settings => !settings.Enabled || (
        !string.IsNullOrWhiteSpace(settings.ClientId) && !string.IsNullOrWhiteSpace(settings.ClientSecret)
        && Uri.TryCreate(settings.PublicOrigin, UriKind.Absolute, out var origin)
        && (origin.Scheme == Uri.UriSchemeHttps || (builder.Environment.IsDevelopment() && origin.IsLoopback && origin.Scheme == Uri.UriSchemeHttp))
        && origin.AbsolutePath == "/" && string.IsNullOrEmpty(origin.UserInfo + origin.Query + origin.Fragment)),
        "Google login requires OAuth credentials and a valid public origin.")
    .ValidateOnStart();

// D1 (Z4): the delays of the switch-off of two-step verification have floors (72 hours trusted, 7 days otherwise). Checked
// whether or not the feature is on, so a wrong value is found when the service starts, not when the flag is turned on.
builder.Services.AddOptions<TwoFactorDisableConfiguration>()
    .BindConfiguration(nameof(TwoFactorDisableConfiguration))
    .Validate(TwoFactorDisableConfiguration.Validate,
        "TwoFactorDisableConfiguration: TrustedDelay must be at least 72 hours, UntrustedDelay at least 7 days (and not shorter than TrustedDelay).")
    .ValidateOnStart();

builder.Services.AddIdentityDataProtection(builder.Configuration, builder.Environment);

builder.Services.AddHttpClient("GoogleSignIn", client => client.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddScoped<GoogleAccountSignIn>();

var app = builder.Build();

app.UseSharedInfrastructure();
app.MapGrpcService<IdentityGrpcService>();
app.MapGrpcService<SignInCodeIssuerGrpcService>();

app.Run();
