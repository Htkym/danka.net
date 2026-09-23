using System.Text;
using Danka.NET.Application.Common;

namespace Danka.NET.Application.Security;

public static class LoginNames
{
    public static string Normalize(string loginName)
    {
        if (string.IsNullOrWhiteSpace(loginName) || loginName.Length > 128)
            throw new UseCaseException("LOGIN_INVALID", "利用者名は1文字以上、128文字以下で入力してください。");
        InputValidation.Text(loginName, "利用者名", 128, required: true);
        try { return loginName.Trim().Normalize(NormalizationForm.FormKC).ToUpperInvariant(); }
        catch (ArgumentException) { throw new UseCaseException("LOGIN_INVALID", "利用者名の文字を確認してください。"); }
    }
}
