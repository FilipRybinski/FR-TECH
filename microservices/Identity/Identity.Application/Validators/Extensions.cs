using Identity.Application.Admin;
using Identity.Application.Account;
using Identity.Application.Dashboard;
using Identity.Application.Commands.ForgotPassword;
using Identity.Application.Commands.ResetPassword;
using Identity.Application.Commands.UpdatePreferences;
using Identity.Application.Commands.Unsubscribe;
using Identity.Application.Queries.SignIn;
using Identity.Application.Queries.SignUp;
using Microsoft.Extensions.DependencyInjection;
using Shared.Application;


namespace Identity.Application.Validators;

internal static class Extensions
{
    public static IServiceCollection AddValidators(this IServiceCollection services)
    {
        // Requests are validated by the shared validation filter (Shared.Infrastructure), which answers
        // 400 VALIDATION_FAILED with error codes and messages in the request language.

        services.AddScopedValidator<SignUp, SignUpValidator>();
        services.AddScopedValidator<CompleteSignUp, CompleteSignUpValidator>();
        services.AddScopedValidator<SignIn, SignInValidator>();
        services.AddScopedValidator<RequestEmailCode, RequestEmailCodeValidator>();
        services.AddScopedValidator<SignInWithEmailCode, SignInWithEmailCodeValidator>();
        services.AddScopedValidator<ForgotPassword, ForgotPasswordValidator>();
        services.AddScopedValidator<ResetPassword, ResetPasswordValidator>();
        services.AddScopedValidator<ValidateResetPassword, ValidateResetPasswordValidator>();
        services.AddScopedValidator<UpdatePreferences, UpdatePreferencesValidator>();
        services.AddScopedValidator<Unsubscribe, UnsubscribeValidator>();
        services.AddScopedValidator<ChangeRoleRequest, ChangeRoleRequestValidator>();
        services.AddScopedValidator<SetModulesRequest, SetModulesRequestValidator>();
        services.AddScopedValidator<BlockUserRequest, BlockUserRequestValidator>();
        services.AddScopedValidator<BulkUserRequest, BulkUserRequestValidator>();
        services.AddScopedValidator<InternalUsersRequest, InternalUsersRequestValidator>();
        services.AddScopedValidator<SaveDashboardLayoutRequest, SaveDashboardLayoutRequestValidator>();
        services.AddScopedValidator<ChangePasswordRequest, ChangePasswordRequestValidator>();
        services.AddScopedValidator<RequestEmailChangeRequest, RequestEmailChangeRequestValidator>();
        services.AddScopedValidator<TokenRequest, TokenRequestValidator>();
        services.AddScopedValidator<PasswordRequest, PasswordRequestValidator>();
        services.AddScopedValidator<CodeRequest, CodeRequestValidator>();
        services.AddScopedValidator<DisableTwoFactorRequest, DisableTwoFactorRequestValidator>();
        services.AddScopedValidator<RegenerateRecoveryCodesRequest, RegenerateRecoveryCodesRequestValidator>();
        services.AddScopedValidator<SignInTwoFactor, SignInTwoFactorValidator>();
        services.AddScopedValidator<DeactivateAccountRequest, DeactivateAccountRequestValidator>();
        services.AddScopedValidator<DeleteAccountRequest, DeleteAccountRequestValidator>();
        services.AddScopedValidator<ReactivateAccountRequest, ReactivateAccountRequestValidator>();
        services.AddScopedValidator<ReauthPasswordRequest, ReauthPasswordRequestValidator>();
        services.AddScopedValidator<ReauthCodeRequest, ReauthCodeRequestValidator>();
        services.AddScopedValidator<ReauthTwoFactorRequest, ReauthTwoFactorRequestValidator>();
        return services;
    }
}