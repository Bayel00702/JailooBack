using System.Text.RegularExpressions;

namespace Jailoo.Application.Common;

public static partial class PhoneNormalizer
{
    /// <summary>Приводит номер к E.164. Кыргызстан: 0700123456, 700123456, 996700123456, +996 700 123 456.</summary>
    public static bool TryNormalize(string? input, out string phone)
    {
        phone = "";
        if (string.IsNullOrWhiteSpace(input)) return false;

        var digits = new string(input.Where(c => c is >= '0' and <= '9').ToArray());
        var hasPlus = input.TrimStart().StartsWith('+');

        string e164;
        if (hasPlus) e164 = "+" + digits;
        else if (digits.Length == 10 && digits[0] == '0') e164 = "+996" + digits[1..];
        else if (digits.Length == 9) e164 = "+996" + digits;
        else if (digits.Length == 12 && digits.StartsWith("996")) e164 = "+" + digits;
        else return false;

        if (!E164().IsMatch(e164)) return false;
        if (e164.StartsWith("+996") && e164.Length != 13) return false; // +996 и 9 цифр

        phone = e164;
        return true;
    }

    [GeneratedRegex(@"^\+[1-9]\d{9,14}$")]
    private static partial Regex E164();
}
