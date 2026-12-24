namespace Aurenor.Cards.Domain;

/// <summary>Luhn (mod 10) check digit, as used in every payment card number (ISO/IEC 7812).</summary>
public static class Luhn
{
    public static int CheckDigit(string digitsWithoutCheck)
    {
        ArgumentNullException.ThrowIfNull(digitsWithoutCheck);
        var sum = 0;
        var doubleIt = true;
        for (var i = digitsWithoutCheck.Length - 1; i >= 0; i--)
        {
            var c = digitsWithoutCheck[i];
            if (!char.IsAsciiDigit(c))
            {
                throw new ArgumentException("Digits only", nameof(digitsWithoutCheck));
            }

            var digit = c - '0';
            if (doubleIt)
            {
                digit *= 2;
                if (digit > 9)
                {
                    digit -= 9;
                }
            }

            sum += digit;
            doubleIt = !doubleIt;
        }

        return (10 - sum % 10) % 10;
    }

    public static bool IsValid(string? number)
    {
        if (string.IsNullOrEmpty(number) || number.Length < 2 || !number.All(char.IsAsciiDigit))
        {
            return false;
        }

        return CheckDigit(number[..^1]) == number[^1] - '0';
    }
}

public static class PanFormat
{
    /// <summary>First six and last four digits only (PCI DSS 3.4 display masking).</summary>
    public static string Mask(string pan) =>
        pan.Length < 13 ? "****" : pan[..6] + new string('*', pan.Length - 10) + pan[^4..];
}

public enum CardErrorCode
{
    NotFound,
    InvalidRequest,
    InvalidTransition,
    Conflict,
}

public sealed class CardException(CardErrorCode code, string message) : Exception(message)
{
    public CardErrorCode Code { get; } = code;
}

/// <summary>ISO 8583 field 39 response codes used by the authorisation engine.</summary>
public static class ResponseCodes
{
    public const string Approved = "00";
    public const string DoNotHonour = "05";
    public const string InvalidCard = "14";
    public const string InsufficientFunds = "51";
    public const string ExpiredCard = "54";
    public const string NotPermitted = "57";
    public const string ExceedsWithdrawalLimit = "61";
    public const string RestrictedCard = "62";
}

/// <summary>Weekday arithmetic for regulatory deadlines.</summary>
public static class BusinessDays
{
    /// <summary>Adds business days, skipping Saturdays and Sundays.</summary>
    public static DateOnly Add(DateOnly start, int days)
    {
        var date = start;
        var added = 0;
        while (added < days)
        {
            date = date.AddDays(1);
            if (date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
            {
                added++;
            }
        }

        return date;
    }
}
