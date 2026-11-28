using System.Diagnostics;
using System.Globalization;

#if !NETCOREAPP
using System.Numerics;
#endif

namespace System;

internal static class NumberExtensions
{
    /// <summary>
    /// Converts the <see cref="double"/> to the canonical, platform-invariant string representation specified for
    /// automatic conversions in feature flag evaluation (namely, the format defined by JavaScript's <c>Number.prototype.toString()</c>).
    /// </summary>
    public static string ToCanonicalString(this double value)
    {
        if (value == 0) // handles both 0 and -0
        {
            return "0";
        }

#if NETCOREAPP2_1_OR_GREATER || NETSTANDARD2_1_OR_GREATER
        if (!double.IsFinite(value))
#else
        if (double.IsNaN(value) || double.IsInfinity(value))
#endif
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        // Worst case for "R" / "E16" format:
        // 1 (sign) + 1 (integer part) + 1 (decimal point) + 16 (fractional part) + 1 ('E') + 1 (exponent sign) + 3 (exponent digits) = 24
        Span<char> buffer = stackalloc char[24];

#if NETCOREAPP3_0_OR_GREATER
        // .NET Core 3.0+ implements the "R" format specifier with the shortest digit sequence that round-trips,
        // which is exactly the digit sequence produced by JavaScript's Number.prototype.toString. However, the
        // formatting rules and thresholds for scientific notation differ, so reformatting may be necessary.

        if (value.TryFormat(buffer, out var charsWritten, "R", CultureInfo.InvariantCulture))
        {
            buffer = buffer.Slice(0, charsWritten);
        }
        else
        {
            Debug.Fail("The implementation of the \"R\" format specifier has apparently changed.");
            buffer = value.ToString("R", CultureInfo.InvariantCulture).ToCharArray();
        }

        // Within the range where "R" produces fixed notation, JS does too, and there the two outputs are identical.
        // Only the scientific-notation output needs to be reformatted.
        var exponentIndex = buffer.LastIndexOf('E');
        return exponentIndex < 0 ? buffer.ToString() : Reformat(buffer, exponentIndex);
#else
        // On older frameworks, there's no built-in way to reliably produce the shortest round-trip digit sequence.
        // As a workaround, the portable "E" format can be used to determine it.
        // For normal values, it's enough to start at "E14" (15 significant digits), but subnormal values may
        // round-trip with far fewer digits, so the search starts at "E0" for those.

#if NETCOREAPP2_1_OR_GREATER || NETSTANDARD2_1_OR_GREATER
        Span<char> format = stackalloc char[3];
#endif

        for (var precision = Math.Abs(value) >= 2.2250738585072014e-308 ? 14 : 0; ; precision++)
        {
#if NETCOREAPP2_1_OR_GREATER || NETSTANDARD2_1_OR_GREATER
            format[0] = 'E';
            var success = precision.TryFormat(format.Slice(1), out var charsWritten, provider: CultureInfo.InvariantCulture);
            Debug.Assert(success);
            success = value.TryFormat(buffer, out charsWritten, format.Slice(0, charsWritten + 1), CultureInfo.InvariantCulture);
            Debug.Assert(success);
            var s = buffer.Slice(0, charsWritten);
#else
            var s = value.ToString("E" + precision.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
#endif

            const NumberStyles floatNumberStyles = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;
            // TryParse is necessary because .NET Framework throws OverflowException when the rounded digits exceed the range.
            if (precision == 16 || (double.TryParse(s, floatNumberStyles, CultureInfo.InvariantCulture, out var parsed) && parsed == value))
            {
                var exponentIndex = s.LastIndexOf('E');
                Debug.Assert(exponentIndex >= 0);

#if NETCOREAPP2_1_OR_GREATER || NETSTANDARD2_1_OR_GREATER
                buffer = s;
#else
                s.AsSpan().CopyTo(buffer);
                buffer = buffer.Slice(0, s.Length);
#endif

                return Reformat(buffer, exponentIndex, originalValue: precision >= 15 ? value : double.NaN);
            }
        }
#endif

        // Compacts the significant digits of the round-trip string (e.g. "-1.2345E+25") in place, dropping the
        // sign, the decimal point and the exponent, then reformats the digits using JS notation.
        static string Reformat(Span<char> buffer, int exponentIndex, double originalValue = double.NaN)
        {
            var exponent = int.Parse(buffer.Slice(exponentIndex + 1).ToParsable(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

            var isNegative = buffer[0] == '-';
            buffer = isNegative ? buffer.Slice(1, exponentIndex - 1) : buffer.Slice(0, exponentIndex);

            var index = buffer.IndexOf('.');
            if (index >= 0)
            {
                buffer.Slice(index + 1).CopyTo(buffer.Slice(index));
                buffer = buffer.Slice(0, buffer.Length - 1);
            }

            if (buffer.Length > 17)
            {
                buffer = buffer.Slice(0, 17);
            }

            var leadingZeros = buffer.Length - buffer.TrimStart('0').Length;
            var digits = buffer.Slice(leadingZeros);
            digits = digits.Slice(0, digits.TrimEnd('0').Length);

#if !NETCOREAPP
            // Exact ties are rounded away from zero by some platforms (e.g. .NET Framework), but JS picks the even digit.
            if (!double.IsNaN(originalValue) && (digits[digits.Length - 1] & 1) != 0
                && IsMidpoint(Math.Abs(originalValue), digits, digits.Length - 1 - exponent))
            {
                digits[digits.Length - 1]--;
                digits = digits.Slice(0, digits.TrimEnd('0').Length);
            }

            // Checks whether the absolute value is exactly halfway between the decimal number represented by digits (scaled by 10^-scale) and its predecessor.
            static bool IsMidpoint(double abs, ReadOnlySpan<char> digits, int scale)
            {
                long n = 0;
                foreach (var ch in digits)
                {
                    n = n * 10 + (ch - '0');
                }
                n = 2 * n - 1;

                // Compares abs * 2 * 10^scale == n using exact integer arithmetic, where abs == mantissa * 2^binaryExp.
                var bits = BitConverter.DoubleToInt64Bits(abs);
                var isBiased = (int)(bits >> 52) & 0x7FF;
                var mantissa = bits & 0xFFFFFFFFFFFFFL;
                var binaryExponent = isBiased == 0 ? -1074 : isBiased - 1075;
                if (isBiased != 0)
                {
                    mantissa |= 1L << 52;
                }

                var twos = binaryExponent + 1 + scale;
                var left = new BigInteger(mantissa) * BigInteger.Pow(5, Math.Max(scale, 0)) << Math.Max(twos, 0);
                var right = new BigInteger(n) * BigInteger.Pow(5, Math.Max(-scale, 0)) << Math.Max(-twos, 0);
                return left == right;
            }
#endif

            return BuildString(isNegative, digits, exponent - leadingZeros);
        }

        // Formats the components to the canonical string representation: fixed-point when 1e-6 <= |x| < 1e21,
        // scientific notation (without zero-padding in the exponent) otherwise.
        static string BuildString(bool isNegative, ReadOnlySpan<char> digits, int exponent)
        {
            // Worst case: 1 (sign) + 1 (integer part) + 1 (decimal point) + 5 (leading zeros) + 17 (significant digits) = 25
            Span<char> buffer = stackalloc char[25];

            var index = 0;
            if (isNegative)
            {
                buffer[index++] = '-';
            }

            if (exponent is not (>= -6 and < 21))
            {
                buffer[index++] = digits[0];
                digits = digits.Slice(1);
                if (!digits.IsEmpty)
                {
                    buffer[index++] = '.';
                    digits.CopyTo(buffer.Slice(index));
                    index += digits.Length;
                }
                buffer[index++] = 'e';
                if (exponent > 0)
                {
                    buffer[index++] = '+';
                }
#if NETCOREAPP2_1_OR_GREATER || NETSTANDARD2_1_OR_GREATER
                var success = exponent.TryFormat(buffer.Slice(index), out var charsWritten, provider: CultureInfo.InvariantCulture);
                Debug.Assert(success);
                index += charsWritten;
#else
                var s = exponent.ToString(CultureInfo.InvariantCulture);
                s.AsSpan().CopyTo(buffer.Slice(index));
                index += s.Length;
#endif
            }
            else if (exponent < 0)
            {
                buffer[index++] = '0';
                buffer[index++] = '.';
                buffer.Slice(index, -exponent - 1).Fill('0');
                index += -exponent - 1;
                digits.CopyTo(buffer.Slice(index));
                index += digits.Length;
            }
            else
            {
                var integerLength = Math.Min(digits.Length, exponent + 1);
                digits.Slice(0, integerLength).CopyTo(buffer.Slice(index));
                index += integerLength;
                if (digits.Length > integerLength)
                {
                    buffer[index++] = '.';
                    digits.Slice(integerLength).CopyTo(buffer.Slice(index));
                    index += digits.Length - integerLength;
                }
                else
                {
                    buffer.Slice(index, exponent + 1 - integerLength).Fill('0');
                    index += exponent + 1 - integerLength;
                }
            }

            return buffer.Slice(0, index).ToString();
        }
    }

    /// <summary>
    /// The number of digits in a non-negative number.
    /// </summary>
    /// <remarks>
    /// Returns 1 for negative numbers.
    /// </remarks>
    public static int Digits(this int n)
    {
        // Based on: https://stackoverflow.com/a/51099524/268898

        if (n < 10) return 1;
        if (n < 100) return 2;
        if (n < 1_000) return 3;
        if (n < 10_000) return 4;
        if (n < 100_000) return 5;
        if (n < 1_000_000) return 6;
        if (n < 10_000_000) return 7;
        if (n < 100_000_000) return 8;
        if (n < 1_000_000_000) return 9;
        return 10;
    }
}
