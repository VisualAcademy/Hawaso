using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Hawaso.Data;

namespace Hawaso.Endpoints;

public static class StandaloneDemoEndpoints
{
    public static IEndpointRouteBuilder MapStandaloneDemoEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/weatherforecast", async (WeatherForecastService service) =>
        {
            var forecasts = await service.GetForecastAsync(DateTime.Today);
            return forecasts.Select(f => new WeatherForecastResponse(DateOnly.FromDateTime(f.Date), f.TemperatureC, f.Summary)).ToArray();
        }).WithName("GetWeatherForecast");

        // Old Web account links point to the existing Identity Razor Pages, not a second Identity store.
        string[] paths = ["Login", "Register", "AccessDenied", "ConfirmEmail", "ConfirmEmailChange",
            "ExternalLogin", "ForgotPassword", "ForgotPasswordConfirmation", "Lockout", "LoginWith2fa",
            "LoginWithRecoveryCode", "RegisterConfirmation", "ResendEmailConfirmation", "ResetPassword",
            "ResetPasswordConfirmation", "Manage", "Manage/ChangePassword", "Manage/DeletePersonalData",
            "Manage/Disable2fa", "Manage/Email", "Manage/EnableAuthenticator", "Manage/ExternalLogins",
            "Manage/GenerateRecoveryCodes", "Manage/PersonalData", "Manage/ResetAuthenticator",
            "Manage/SetPassword", "Manage/TwoFactorAuthentication"];
        foreach (var path in paths)
        {
            var destination = "/Identity/Account/" + path;
            endpoints.MapGet("/Account/" + path, (HttpContext context) =>
                Results.LocalRedirect(context.Request.PathBase.Value + destination + context.Request.QueryString.Value))
                .ExcludeFromDescription();
        }
        return endpoints;
    }

    public static IEndpointRouteBuilder MapStandaloneDevelopmentHealth(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHealthChecks("/health");
        endpoints.MapHealthChecks("/alive", new HealthCheckOptions { Predicate = check => check.Tags.Contains("live") });
        return endpoints;
    }

    public sealed record WeatherForecastResponse(DateOnly Date, int TemperatureC, string? Summary)
    {
        public int TemperatureF => 32 + (int)(TemperatureC / 0.5556);
    }
}
