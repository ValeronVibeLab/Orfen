using System.Windows;

namespace Orfen;

public static class UiTypography
{
    public const double Hint=10, Technical=11, Control=12, Label=13, Body=14, SectionTitle=15;
    public const double MetricValue=24;
    public const double AuxiliaryTitle=16, SettingsTitle=17, MainTitle=18, DevelopmentTitle=19;
    public static FontWeight Emphasis => FontWeights.SemiBold;
    public static FontWeight Strong => FontWeights.Bold;
}
