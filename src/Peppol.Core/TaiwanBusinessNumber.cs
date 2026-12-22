// Taiwan Ministry of Finance UBN rules effective 1 April 2023.
namespace EInvoice.Identifiers;

internal static class TaiwanBusinessNumber
{
    internal static bool IsValid(string value)
    {
        if (value.Length != 8 || !value.All(char.IsAsciiDigit) || value.All(c => c == '0')) return false;
        ReadOnlySpan<int> weights = [1, 2, 1, 2, 1, 2, 4, 1];
        var sum = 0;
        for (int i = 0; i < weights.Length; i++)
        {
            int product = (value[i] - '0') * weights[i];
            sum += product / 10 + product % 10;
        }
        return sum % 5 == 0 || (value[6] == '7' && (sum + 1) % 5 == 0);
    }
}
