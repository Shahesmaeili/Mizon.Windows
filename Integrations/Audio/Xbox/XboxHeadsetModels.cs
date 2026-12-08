
using System;
namespace Mizon.Windows.Integrations.Audio.Xbox;

internal enum XboxHeadsetModel { Wireless1944, Wireless2065, Stereo1984 }

internal static class XboxHeadsetModels
{
    internal static XboxHeadsetModel? Identify(string? hardwareId, string? name, string? modelNumber)
    {
        var wireless = name?.Contains("Xbox Wireless Headset", StringComparison.OrdinalIgnoreCase) == true;
        if (wireless && (modelNumber == "2065" || name!.Contains("2024", StringComparison.OrdinalIgnoreCase)))
            return XboxHeadsetModel.Wireless2065;
        if ((wireless && modelNumber == "1944") || "0001045E:0B16".Equals(hardwareId, StringComparison.OrdinalIgnoreCase))
            return XboxHeadsetModel.Wireless1944;
        if (name?.Contains("Xbox Stereo Headset", StringComparison.OrdinalIgnoreCase) == true)
            return XboxHeadsetModel.Stereo1984;
        return null;
    }

    internal static string Name(XboxHeadsetModel model) => model switch
    {
        XboxHeadsetModel.Wireless1944 => "Xbox Wireless Headset",
        XboxHeadsetModel.Wireless2065 => "Xbox Wireless Headset (2024)",
        _ => "Xbox Stereo Headset"
    };

    internal static string Photo(XboxHeadsetModel model) => model switch
    {
        XboxHeadsetModel.Wireless1944 => "ms-appx:///Assets/Headsets/Xbox/Wireless1944.png",
        XboxHeadsetModel.Wireless2065 => "ms-appx:///Assets/Headsets/Xbox/Wireless2065.png",
        _ => "ms-appx:///Assets/Headsets/Xbox/Stereo1984.png"
    };
}
