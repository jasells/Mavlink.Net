using MavLink.Net.Utilities;

namespace UnitTests;

/// <summary>
/// Checks for the <c>param_id</c> encoding in <see cref="StringHelpers"/>. Parameter traffic is
/// covered in <see cref="MavlinkControllerTests"/>, which owns the parameter API.
/// </summary>
public class StringHelpersTests
{
    [Fact]
    public void EncodingIntoCheck()
    {

        // Arrange
        string name = "SENS_BARO_QNH";            // 13 chars
        var buffer = new byte[Param.MaxIdLength]; // 16-byte slot

        // Act
        name.EncodeAscii(buffer);

        // Assert:
        for (int i = 0; i < name.Length; i++)
            buffer[i].ShouldBe((byte)name[i], $"byte {i} mismatch");

        // Assert:
        for (int i = name.Length; i < Param.MaxIdLength; i++)
            buffer[i].ShouldBe((byte)0, $"byte {i} should be NUL padding (0x00)");

    }

    [Theory]
    [InlineData("SENS_BARO_QNH\0\0\0", "SENS_BARO_QNH")]
    [InlineData("\0\0\0", null)] // null c-string should return null in .Net
    [InlineData("SENS_BARO_QNH_more", "SENS_BARO_QNH_mo")] // proper truncation
    public void DecodingAsciiCheck(string input, string? expected)
    {
        var byt = new byte[Param.MaxIdLength];

        input.EncodeAscii(byt);

        var decoded = StringHelpers.DecodeAscii(byt);

        decoded.ShouldBe(expected);
    }

    [Fact]
    public void EncodeAscii_Throws_On_ShortDestination()
    {
        string name = "SENS_BARO_QNH";
        var dest = new byte[8]; // too short

        Should.Throw<ArgumentException>(() => name.EncodeAscii(dest));
    }
}
