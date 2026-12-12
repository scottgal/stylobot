using Microsoft.AspNetCore.Identity;

namespace Mostlylucid.BotDetection.UI.Models.Auth;

public sealed class StyloBotUser : IdentityUser
{
    internal bool IsBootstrapOperator { get; init; }
    public string? AuthenticatorKey { get; set; }
    public string? RecoveryCodesJson { get; set; }
}
