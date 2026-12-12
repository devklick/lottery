using Lottery.Api.Models.Account.SignUp;
using Lottery.DB.Entities.Idt;

namespace Lottery.Api.Mappings;

public static class AccountMappings
{
    public static AppUser ToAppUser(this SignUpRequestBody body) => new()
    {
        Id = Guid.NewGuid(),
        Email = body.Email,
        UserName = body.Username,
    };
}
