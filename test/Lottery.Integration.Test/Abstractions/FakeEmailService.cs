using Lottery.Api.Services.Email;
using Lottery.DB.Entities.Idt;

namespace Lottery.Integration.Test.Abstractions;

/// <summary>
/// Records emails instead of sending them, so tests never call the real email provider.
/// </summary>
public class FakeEmailService : IEmailService
{
    public List<(string Email, string Type)> Sent { get; } = [];

    public Task SendConfirmationLinkAsync(AppUser user, string email, string confirmationLink)
        => Record(email, nameof(SendConfirmationLinkAsync));

    public Task SendPasswordResetLinkAsync(AppUser user, string email, string resetLink)
        => Record(email, nameof(SendPasswordResetLinkAsync));

    public Task SendPasswordResetCodeAsync(AppUser user, string email, string resetCode)
        => Record(email, nameof(SendPasswordResetCodeAsync));

    public Task SendAccountDeletionConfirmation(string email)
        => Record(email, nameof(SendAccountDeletionConfirmation));

    private Task Record(string email, string type)
    {
        Sent.Add((email, type));
        return Task.CompletedTask;
    }
}
