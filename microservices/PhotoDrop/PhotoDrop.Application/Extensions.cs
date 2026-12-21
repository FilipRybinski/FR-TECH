using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PhotoDrop.Application.Requests;
using PhotoDrop.Application.Services;
using PhotoDrop.Application.UseCases;
using PhotoDrop.Application.Validators;
using Shared.Application;
using Shared.Application.CQRS;

namespace PhotoDrop.Application;

public static class Extensions
{
    public static IServiceCollection AddPhotoDropApplication(this IServiceCollection services)
    {
        services.AddCQRS(Assembly.GetExecutingAssembly());
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<StorageAccess>();
        services.AddScoped<TokenRevoker>();
        services.AddScoped<ConnectionTester>();
        services.AddScoped<OAuthFlow>();
        services.AddScoped<RateLimiter>();
        services.AddScoped<PinProtection>();
        services.AddScoped<PendingConnections>();
        services.AddScoped<TestSubjects>();
        services.AddScoped<EventServices>();
        services.AddScoped<GuestEvents>();

        // Requests are validated by the shared validation filter (Shared.Infrastructure).
        services.AddScopedValidator<ChooseFolderRequest, ChooseFolderRequestValidator>();
        services.AddScopedValidator<CreatePhotoEventRequest, CreatePhotoEventRequestValidator>();
        services.AddScopedValidator<UpdatePhotoEventRequest, UpdatePhotoEventRequestValidator>();
        services.AddScopedValidator<DeleteUploadsRequest, DeleteUploadsRequestValidator>();
        services.AddScopedValidator<ReopenEventRequest, ReopenEventRequestValidator>();
        services.AddScopedValidator<VerifyPinRequest, VerifyPinRequestValidator>();
        services.AddScopedValidator<BeginUploadRequest, BeginUploadRequestValidator>();
        services.AddScopedValidator<DeviceRequest, DeviceRequestValidator>();
        return services;
    }
}
