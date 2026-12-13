using System;
using System.Globalization;
using System.Text.RegularExpressions;

/// <summary>
/// Server-side payment validation and simulated gateway authorization service (V13).
/// Enforces Luhn (Mod-10) card verification, future expiry validation, CVV validation,
/// positive transaction amounts, and non-retention of raw PAN/CVV data.
/// </summary>
public static class PaymentService
{
    public static bool AuthorizeSimulatedPayment(
        string cardHolderName,
        string rawCardNumber,
        string rawExpiry,
        string rawCvv,
        decimal amount,
        out string lastFour,
        out string authorizationRef,
        out string failureReason)
    {
        lastFour = null;
        authorizationRef = null;

        if (amount <= 0m)
        {
            failureReason = "Order total must be greater than zero.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(cardHolderName) || cardHolderName.Trim().Length < 2)
        {
            failureReason = "Please enter the cardholder's full name.";
            return false;
        }

        string normalizedPan = (rawCardNumber ?? string.Empty).Replace(" ", string.Empty).Replace("-", string.Empty);
        if (!Regex.IsMatch(normalizedPan, @"^\d{13,19}$") || !PassesLuhnCheck(normalizedPan))
        {
            failureReason = "Invalid card number. Please check your card digits (checksum verification failed).";
            return false;
        }

        if (!IsValidFutureExpiry(rawExpiry))
        {
            failureReason = "The card expiry date is invalid or the card has expired.";
            return false;
        }

        if (!Regex.IsMatch((rawCvv ?? string.Empty).Trim(), @"^\d{3,4}$"))
        {
            failureReason = "CVV must be 3 or 4 digits.";
            return false;
        }

        string extractedLastFour = normalizedPan.Substring(normalizedPan.Length - 4);

        // Simulated payment processor rule: test cards ending in 0002 simulate an issuer decline
        if (extractedLastFour == "0002")
        {
            failureReason = "Payment authorization was declined by the simulated card issuer.";
            return false;
        }

        lastFour = extractedLastFour;
        authorizationRef = "SIM-AUTH-" + Helpers.GenerateSecureHex(6).ToUpperInvariant();
        failureReason = null;
        return true;
    }

    /// <summary>Standard ISO/IEC 7812 Luhn (Mod-10) check-digit verification.</summary>
    public static bool PassesLuhnCheck(string digits)
    {
        if (string.IsNullOrEmpty(digits))
            return false;

        int sum = 0;
        bool alternate = false;

        for (int i = digits.Length - 1; i >= 0; i--)
        {
            char c = digits[i];
            if (c < '0' || c > '9')
                return false;

            int n = c - '0';
            if (alternate)
            {
                n *= 2;
                if (n > 9)
                {
                    n -= 9;
                }
            }

            sum += n;
            alternate = !alternate;
        }

        return sum > 0 && (sum % 10 == 0);
    }

    /// <summary>Validates MM/YY format and confirms the card has not expired as of the current UTC month.</summary>
    public static bool IsValidFutureExpiry(string rawExpiry)
    {
        if (string.IsNullOrWhiteSpace(rawExpiry))
            return false;

        string trimmed = rawExpiry.Trim();
        Match m = Regex.Match(trimmed, @"^(0[1-9]|1[0-2])\/(\d{2})$");
        if (!m.Success)
            return false;

        int month;
        int twoDigitYear;
        if (!int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out month) ||
            !int.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out twoDigitYear))
        {
            return false;
        }

        int fullYear = 2000 + twoDigitYear;
        DateTime nowUtc = DateTime.UtcNow;

        if (fullYear > nowUtc.Year + 15)
            return false;

        int daysInMonth = DateTime.DaysInMonth(fullYear, month);
        DateTime endOfExpiryMonthUtc = new DateTime(fullYear, month, daysInMonth, 23, 59, 59, DateTimeKind.Utc);
        return endOfExpiryMonthUtc >= nowUtc;
    }
}
