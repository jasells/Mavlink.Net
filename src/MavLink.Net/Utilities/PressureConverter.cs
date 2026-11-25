namespace MavLink.Net.Utilities;
public static class PressureConverter
{
    private const double HpaPerInHg = 33.8638866667;
    private const double InHgPerHpa = 1.0 / HpaPerInHg;
    public static float HpaToInhg(this float hPa) => (float)(hPa * InHgPerHpa);
    public static float InhgToHpa(this float inHg) => (float)(inHg * HpaPerInHg);
}
