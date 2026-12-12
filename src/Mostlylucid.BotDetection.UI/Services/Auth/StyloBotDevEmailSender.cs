using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mostlylucid.BotDetection.UI.Models.Auth;

namespace Mostlylucid.BotDetection.UI.Services.Auth;

[Obsolete("Register Mostlylucid.Notify with AddNotifyEmailLogging() instead. This stays for backward compat with existing DI lookups.")]
public sealed class StyloBotDevEmailSender : IEmailSender<StyloBotUser>
{
    private readonly ILogger<StyloBotDevEmailSender> _logger;
    private readonly bool _isDevelopment;

    public StyloBotDevEmailSender(ILogger<StyloBotDevEmailSender> logger, IWebHostEnvironment? environment = null)
    {
        _logger = logger;
        _isDevelopment = environment?.IsDevelopment() == true;
    }

    public Task SendConfirmationLinkAsync(StyloBotUser user, string email, string confirmationLink)
    {
        if (_isDevelopment)
            _logger.LogWarning("[StyloBot Dev Email] Confirmation link for {Email}: {Link}", email, confirmationLink);
        return Task.CompletedTask;
    }

    public Task SendPasswordResetLinkAsync(StyloBotUser user, string email, string resetLink)
    {
        if (_isDevelopment)
            _logger.LogWarning("[StyloBot Dev Email] Password reset link for {Email}: {Link}", email, resetLink);
        return Task.CompletedTask;
    }

    public Task SendPasswordResetCodeAsync(StyloBotUser user, string email, string resetCode)
    {
        if (_isDevelopment)
            _logger.LogWarning("[StyloBot Dev Email] Password reset code for {Email}: {Code}", email, resetCode);
        return Task.CompletedTask;
    }
}
