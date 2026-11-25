using MavLink.Net.Utilities;

namespace UnitTests;

public class PressureConverterTests
{
    [Fact] 
    public void CheckinHgtohPa() 
    {
        float orginal_merc = 29.92f;

        var result = Math.Truncate(orginal_merc.InhgToHpa());

        result.ShouldBe(1013);
    }

    [Fact]
    public void CheckhPatoinHg() 
    {
        float orginal_hPa = 1013.21f;

        var result = Math.Truncate(orginal_hPa.HpaToInhg());

        result.ShouldBe(29);
    }
}
