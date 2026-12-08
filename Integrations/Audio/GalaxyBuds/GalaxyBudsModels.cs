
using System;
namespace Mizon.Windows.Integrations.Audio.GalaxyBuds;

internal enum GalaxyBudsModel
{
    Buds, BudsPlus, BudsLive, BudsPro, Buds2, Buds2Pro, BudsFe, BudsCore,
    Buds3, Buds3Pro, Buds3Fe, Buds4, Buds4Pro
}

internal readonly record struct GalaxyBudsFinish(GalaxyBudsModel Model, string? ImageName);

internal static class GalaxyBudsModels
{
    // Bluetooth SIG Samsung product IDs identify the transport family, not the
    // individual generation. The reported finish ID also identifies its model.
    internal static GalaxyBudsFinish? FindFinish(ushort id) => id switch
    {
        257 or 14336 => new(GalaxyBudsModel.Buds, null),
        258 => new(GalaxyBudsModel.BudsPlus, "BudsPlusBlue"),
        259 => new(GalaxyBudsModel.BudsPlus, "BudsPlusPink"),
        260 => new(GalaxyBudsModel.BudsPlus, "BudsPlusBlack"),
        261 => new(GalaxyBudsModel.BudsPlus, "BudsPlusWhite"),
        262 => new(GalaxyBudsModel.BudsPlus, "BudsPlusThomBrown"),
        263 => new(GalaxyBudsModel.BudsPlus, "BudsPlusRed"),
        264 => new(GalaxyBudsModel.BudsPlus, "BudsPlusDeepBlue"),
        265 => new(GalaxyBudsModel.BudsPlus, null),
        266 => new(GalaxyBudsModel.BudsPlus, "BudsPlusPurple"),
        278 => new(GalaxyBudsModel.BudsLive, "BudsLiveBlack"),
        279 => new(GalaxyBudsModel.BudsLive, "BudsLiveWhite"),
        280 => new(GalaxyBudsModel.BudsLive, "BudsLiveBronze"),
        281 => new(GalaxyBudsModel.BudsLive, "BudsLiveRed"),
        282 => new(GalaxyBudsModel.BudsLive, "BudsLiveBlue"),
        283 => new(GalaxyBudsModel.BudsLive, "BudsLiveThomBrown"),
        284 => new(GalaxyBudsModel.BudsLive, "BudsLiveGrey"),
        298 => new(GalaxyBudsModel.BudsPro, "BudsProBlack"),
        299 => new(GalaxyBudsModel.BudsPro, "BudsProSilver"),
        300 => new(GalaxyBudsModel.BudsPro, "BudsProViolet"),
        301 => new(GalaxyBudsModel.BudsPro, "BudsProWhite"),
        313 => new(GalaxyBudsModel.Buds2, "Buds2White"),
        314 => new(GalaxyBudsModel.Buds2, "Buds2Black"),
        315 or 14337 => new(GalaxyBudsModel.Buds2, null),
        316 => new(GalaxyBudsModel.Buds2, "Buds2Green"),
        317 => new(GalaxyBudsModel.Buds2, "Buds2Violet"),
        318 => new(GalaxyBudsModel.Buds2, "Buds2ThomBrown"),
        319 => new(GalaxyBudsModel.Buds2, "Buds2MaisonKitsune"),
        320 => new(GalaxyBudsModel.Buds2, "Buds2AbsoluteBlack"),
        321 => new(GalaxyBudsModel.Buds2, "Buds2Grey"),
        322 => new(GalaxyBudsModel.BudsCore, "BudsCoreOnyx"),
        323 => new(GalaxyBudsModel.BudsCore, "BudsCoreWhite"),
        325 => new(GalaxyBudsModel.Buds2Pro, null),
        326 => new(GalaxyBudsModel.Buds2Pro, "Buds2ProGrey"),
        327 => new(GalaxyBudsModel.Buds2Pro, "Buds2ProWhite"),
        328 => new(GalaxyBudsModel.Buds2Pro, "Buds2ProViolet"),
        330 => new(GalaxyBudsModel.BudsFe, "BudsFeGraphite"),
        331 => new(GalaxyBudsModel.BudsFe, "BudsFeWhite"),
        333 => new(GalaxyBudsModel.Buds3, "Buds3Silver"),
        334 => new(GalaxyBudsModel.Buds3, "Buds3White"),
        340 => new(GalaxyBudsModel.Buds3Pro, "Buds3ProSilver"),
        341 => new(GalaxyBudsModel.Buds3Pro, "Buds3ProWhite"),
        347 => new(GalaxyBudsModel.Buds3Fe, "Buds3FeSilver"),
        348 => new(GalaxyBudsModel.Buds3Fe, "Buds3FeWhite"),
        355 => new(GalaxyBudsModel.Buds4, "Buds4Black"),
        356 => new(GalaxyBudsModel.Buds4, "Buds4White"),
        359 => new(GalaxyBudsModel.Buds4Pro, "Buds4ProBlack"),
        360 => new(GalaxyBudsModel.Buds4Pro, "Buds4ProWhite"),
        361 => new(GalaxyBudsModel.Buds4Pro, "Buds4ProApricot"),
        _ => null
    };

    private static readonly (string Name, GalaxyBudsModel Model)[] KnownNames =
    [
        ("Buds4 Pro", GalaxyBudsModel.Buds4Pro), ("Buds4", GalaxyBudsModel.Buds4),
        ("Buds3 Pro", GalaxyBudsModel.Buds3Pro), ("Buds3 FE", GalaxyBudsModel.Buds3Fe), ("Buds3", GalaxyBudsModel.Buds3),
        ("Buds2 Pro", GalaxyBudsModel.Buds2Pro), ("Buds2", GalaxyBudsModel.Buds2),
        ("Buds Core", GalaxyBudsModel.BudsCore), ("Buds FE", GalaxyBudsModel.BudsFe),
        ("Buds Pro", GalaxyBudsModel.BudsPro), ("Buds Live", GalaxyBudsModel.BudsLive), ("Buds+", GalaxyBudsModel.BudsPlus)
    ];

    internal static GalaxyBudsModel? FromDeviceName(string name)
    {
        foreach (var (identifier, model) in KnownNames)
            if (name.Contains(identifier, StringComparison.OrdinalIgnoreCase)) return model;
        return null;
    }

    internal static EarbudProductImages? GetImages(GalaxyBudsFinish? finish) => finish switch
    {
        { Model: GalaxyBudsModel.Buds } => new(null, null, "ms-appx:///Assets/Headsets/GalaxyBuds/OriginalGalaxyBuds.png"),
        { ImageName: { } stem } => new($"ms-appx:///Assets/Headsets/GalaxyBuds/{stem}-0.png",
            $"ms-appx:///Assets/Headsets/GalaxyBuds/{stem}-1.png"),
        _ => null
    };
}
