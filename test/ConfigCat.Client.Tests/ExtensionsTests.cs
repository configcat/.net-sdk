using System;
using System.Globalization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ConfigCat.Client.Tests;

[TestClass]
public class ExtensionsTests
{
    [DataTestMethod]
    // Zero values
    [DataRow(0.0, "0")] // verifies that positive zero is handled consistently
    [DataRow(-0.0, "0")] // verifies the sign handling of negative zero (formatted to "-0" by .NET's built-in conversion)
    // Regular decimals
    [DataRow(1.0, "1")]
    [DataRow(-1.0, "-1")]
    [DataRow(0.1, "0.1")] // verifies the typical non-binary-exact decimal
    [DataRow(-0.1, "-0.1")]
    [DataRow(0.1 + 0.2, "0.30000000000000004")]
    [DataRow(1.5, "1.5")] // verifies simple decimal with a fractional part
    [DataRow(3.141592653589793, "3.141592653589793")] // verifies a high-precision constant
    [DataRow(0.3000000000000009, "0.3000000000000009")]
    [DataRow(0.87090686143883822, "0.8709068614388382")]
    [DataRow(0.87090686143883822, "0.8709068614388382")]
    // Integers / large numbers
    [DataRow(1e15, "1000000000000000")] // verifies the boundary near the fixed-point / scientific notation switch
    [DataRow(1.0e+100, "1e+100")]
    // Small numbers
    [DataRow(2.2250738585072014e-308, "2.2250738585072014e-308")] // smallest positive normal double
    [DataRow(double.Epsilon, "5e-324")] // smallest positive subnormal double
    [DataRow(-1.4681480238887838e-6, "-0.0000014681480238887838")] // produces the longest string possible
    // Scientific-notation boundaries
    [DataRow(0.999999999999999e-6, "9.99999999999999e-7")]
    [DataRow(-0.999999999999999e-6, "-9.99999999999999e-7")]
    [DataRow(0.9999999999999999e-6, "0.000001")]
    [DataRow(-0.9999999999999999e-6, "-0.000001")]
    [DataRow(0.9999999999999999e21, "999999999999999900000")]
    [DataRow(-0.9999999999999999e21, "-999999999999999900000")]
    [DataRow(1e21, "1e+21")]
    [DataRow(-1e21, "-1e+21")]
    [DataRow(123456789012345680000.0, "123456789012345680000")]
    [DataRow(1e-7, "1e-7")]
    [DataRow(-1.5e-7, "-1.5e-7")]
    [DataRow(-0.000001, "-0.000001")]
    [DataRow(1.2345e25, "1.2345e+25")]
    [DataRow(100.0, "100")]
    [DataRow(0.99999999999999999e21, "1e+21")]
    [DataRow(-0.99999999999999999e21, "-1e+21")]
    // Rounding edge cases
    [DataRow(1.000000000000000056e-01, "0.1")]
    [DataRow(-1.000000000000000056e-01, "-0.1")]
    [DataRow(1.199999999999999956e+00, "1.2")]
    [DataRow(-1.199999999999999956e+00, "-1.2")]
    [DataRow(1.229999999999999982e+00, "1.23")]
    [DataRow(-1.229999999999999982e+00, "-1.23")]
    [DataRow(1.233999999999999986e+00, "1.234")]
    [DataRow(-1.233999999999999986e+00, "-1.234")]
    [DataRow(1.234499999999999931e+00, "1.2345")]
    [DataRow(-1.234499999999999931e+00, "-1.2345")]
    [DataRow(1.002000000000000028e+02, "100.2")]
    [DataRow(-1.002000000000000028e+02, "-100.2")]
    [DataRow(1.030000000000000000e+05, "103000")]
    [DataRow(-1.030000000000000000e+05, "-103000")]
    [DataRow(1.003001000000000005e+02, "100.3001")]
    [DataRow(-1.003001000000000005e+02, "-100.3001")]
    // Extremes
    [DataRow(double.MaxValue, "1.7976931348623157e+308")] // maximum finite value
    [DataRow(double.MinValue, "-1.7976931348623157e+308")] // negative maximum finite value
    // Round-trip sensitive values
    [DataRow(0.6822871999174, "0.6822871999174")] // classic .NET Framework "R" bug value
    [DataRow(2.9802322387695312e-8, "2.9802322387695312e-8")] // 2^-25, .NET 10 regression value
    // Special values
    [DataRow(double.NaN, "NaN")]
    [DataRow(double.PositiveInfinity, "Infinity")]
    [DataRow(double.NegativeInfinity, "-Infinity")]
    public void ToCanonicalString_Works(double value, string expectedResult)
    {
        var actualResult = value.ToCanonicalString();

        Assert.AreEqual(expectedResult, actualResult);

        var parsedValue = double.Parse(actualResult, CultureInfo.InvariantCulture);

        Assert.AreEqual(value, parsedValue);
    }
}
