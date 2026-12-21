using Memorandum.Infrastructure.Email;

namespace Memorandum.Tests.Infrastructure;

public sealed class SmtpEmailSenderTests
{
    [Fact]
    public void Password_reset_email_includes_user_id_needed_by_confirmation_contract()
    {
        var body = SmtpEmailSender.BuildPasswordResetBody(42, "123456", DateTimeOffset.UnixEpoch);
        Assert.Contains("Идентификатор пользователя: 42", body, StringComparison.Ordinal);
        Assert.Contains("Код для смены пароля: 123456", body, StringComparison.Ordinal);
    }
}
