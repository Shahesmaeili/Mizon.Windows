using System;
using System.Globalization;

namespace Mizon.Windows.Services;

internal enum AirPodsModel
{
    AirPods1, AirPods2, AirPods3, AirPods4, AirPods4Anc, AirPods5,
    AirPodsPro1, AirPodsPro2Lightning, AirPodsPro2UsbC, AirPodsPro3, AirPodsMax1, AirPodsMax2
}

internal static class AirPodsModels
{
    internal static AirPodsModel? Identify(string? hardwareId, string? modelNumber)
    {
        if (hardwareId is not null && hardwareId.StartsWith("0001004C:", StringComparison.OrdinalIgnoreCase) &&
            ushort.TryParse(hardwareId.AsSpan(9), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var product))
        {
            var model = product switch
            {
                0x2002 => AirPodsModel.AirPods1,
                0x200f => AirPodsModel.AirPods2,
                0x2013 => AirPodsModel.AirPods3,
                0x2019 => AirPodsModel.AirPods4,
                0x201b => AirPodsModel.AirPods4Anc,
                0x2030 or 0x2036 => AirPodsModel.AirPods5,
                0x200e => AirPodsModel.AirPodsPro1,
                0x2014 => AirPodsModel.AirPodsPro2Lightning,
                0x2024 => AirPodsModel.AirPodsPro2UsbC,
                0x2027 => AirPodsModel.AirPodsPro3,
                0x200a or 0x201f => AirPodsModel.AirPodsMax1,
                _ => (AirPodsModel?)null
            };
            if (model.HasValue) return model;
        }

        return modelNumber?.Trim().ToUpperInvariant() switch
        {
            "A1523" or "A1722" => AirPodsModel.AirPods1,
            "A2032" or "A2031" => AirPodsModel.AirPods2,
            "A2565" or "A2564" => AirPodsModel.AirPods3,
            "A3053" or "A3050" or "A3054" => AirPodsModel.AirPods4,
            "A3056" or "A3055" or "A3057" => AirPodsModel.AirPods4Anc,
            "A3531" or "A3532" or "A3533" or "A3439" or "A3440" or "A3441" => AirPodsModel.AirPods5,
            "A2084" or "A2083" => AirPodsModel.AirPodsPro1,
            "A2931" or "A2699" or "A2698" => AirPodsModel.AirPodsPro2Lightning,
            "A3047" or "A3048" or "A3049" => AirPodsModel.AirPodsPro2UsbC,
            "A3063" or "A3064" or "A3065" => AirPodsModel.AirPodsPro3,
            "A2096" or "A3184" => AirPodsModel.AirPodsMax1,
            "A3454" => AirPodsModel.AirPodsMax2,
            _ => null
        };
    }

    internal static bool IsHeadphone(AirPodsModel model) => model is AirPodsModel.AirPodsMax1 or AirPodsModel.AirPodsMax2;

    internal static string Name(AirPodsModel model) => model switch
    {
        AirPodsModel.AirPods1 => "AirPods 1",
        AirPodsModel.AirPods2 => "AirPods 2",
        AirPodsModel.AirPods3 => "AirPods 3",
        AirPodsModel.AirPods4 => "AirPods 4",
        AirPodsModel.AirPods4Anc => "AirPods 4 (ANC)",
        AirPodsModel.AirPods5 => "AirPods 5",
        AirPodsModel.AirPodsPro1 => "AirPods Pro 1",
        AirPodsModel.AirPodsPro2Lightning => "AirPods Pro 2 (Lightning)",
        AirPodsModel.AirPodsPro2UsbC => "AirPods Pro 2 (USB-C)",
        AirPodsModel.AirPodsPro3 => "AirPods Pro 3",
        AirPodsModel.AirPodsMax1 => "AirPods Max 1",
        _ => "AirPods Max 2"
    };

    private const string ImageRoot = "ms-appx:///Assets/Headsets/AirPods/";
    internal static string HeadphonePhoto => ImageRoot + "AirPodsMax.png";
    internal static string? KnownFinish(AirPodsModel model) => IsHeadphone(model) ? null : "white";

    internal static EarbudProductImages Images(AirPodsModel model)
    {
        if (IsHeadphone(model)) return new(null, null, HeadphonePhoto);
        var stem = model is AirPodsModel.AirPodsPro2Lightning or AirPodsModel.AirPodsPro2UsbC
            ? "AirPodsPro2" : model.ToString();
        return new($"{ImageRoot}{stem}-left.png", $"{ImageRoot}{stem}-right.png");
    }

    internal static bool SupportsListeningModes(AirPodsModel model) =>
        model is not (AirPodsModel.AirPods1 or AirPodsModel.AirPods2 or AirPodsModel.AirPods3 or AirPodsModel.AirPods4);

    internal static bool SupportsAdaptive(AirPodsModel model) => model is AirPodsModel.AirPods4Anc or AirPodsModel.AirPods5 or
        AirPodsModel.AirPodsPro2Lightning or AirPodsModel.AirPodsPro2UsbC or AirPodsModel.AirPodsPro3 or AirPodsModel.AirPodsMax2;
}
