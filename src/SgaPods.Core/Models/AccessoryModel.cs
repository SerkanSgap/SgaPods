namespace SgaPods.Core.Models;

public enum AccessoryModel
{
    Unknown = 0,
    AirPods1,
    AirPods2,
    AirPods3,
    AirPods4,
    AirPods4Anc,
    AirPods5,
    AirPodsPro,
    AirPodsPro2,
    AirPodsPro2UsbC,
    AirPodsPro3,
    AirPodsMax,
    AirPodsMaxUsbC,
    PowerbeatsPro2,
    Powerbeats3,
    BeatsX,
    BeatsSolo3,
    BeatsFitPro
}

public enum AccessoryFormFactor
{
    StemBuds,
    ProBuds,
    OverEarHeadphones
}

public static class AccessoryModelExtensions
{
    public static AccessoryModel FromAppleModelId(ushort modelId) => modelId switch
    {
        0x2002 => AccessoryModel.AirPods1,
        0x200F => AccessoryModel.AirPods2,
        0x2013 => AccessoryModel.AirPods3,
        0x2019 => AccessoryModel.AirPods4,
        0x201B => AccessoryModel.AirPods4Anc,
        0x2030 or 0x2036 => AccessoryModel.AirPods5,
        0x200E => AccessoryModel.AirPodsPro,
        0x2014 => AccessoryModel.AirPodsPro2,
        0x2024 => AccessoryModel.AirPodsPro2UsbC,
        0x2027 => AccessoryModel.AirPodsPro3,
        0x200A => AccessoryModel.AirPodsMax,
        0x201F or 0x202D => AccessoryModel.AirPodsMaxUsbC,
        0x201D => AccessoryModel.PowerbeatsPro2,
        0x2003 => AccessoryModel.Powerbeats3,
        0x2005 => AccessoryModel.BeatsX,
        0x2006 => AccessoryModel.BeatsSolo3,
        0x2012 => AccessoryModel.BeatsFitPro,
        _ => AccessoryModel.Unknown
    };

    public static string GetDisplayName(this AccessoryModel model) => model switch
    {
        AccessoryModel.AirPods1 => "AirPods (1st Gen)",
        AccessoryModel.AirPods2 => "AirPods (2nd Gen)",
        AccessoryModel.AirPods3 => "AirPods (3rd Gen)",
        AccessoryModel.AirPods4 => "AirPods 4",
        AccessoryModel.AirPods4Anc => "AirPods 4 (ANC)",
        AccessoryModel.AirPods5 => "AirPods 5",
        AccessoryModel.AirPodsPro => "AirPods Pro",
        AccessoryModel.AirPodsPro2 => "AirPods Pro 2",
        AccessoryModel.AirPodsPro2UsbC => "AirPods Pro 2 (USB-C)",
        AccessoryModel.AirPodsPro3 => "AirPods Pro 3",
        AccessoryModel.AirPodsMax => "AirPods Max",
        AccessoryModel.AirPodsMaxUsbC => "AirPods Max (USB-C)",
        AccessoryModel.PowerbeatsPro2 => "Powerbeats Pro 2",
        AccessoryModel.Powerbeats3 => "Powerbeats3",
        AccessoryModel.BeatsX => "BeatsX",
        AccessoryModel.BeatsSolo3 => "Beats Solo3",
        AccessoryModel.BeatsFitPro => "Beats Fit Pro",
        _ => "AirPods"
    };

    public static bool HasChargingCase(this AccessoryModel model) => model switch
    {
        AccessoryModel.AirPodsMax or
        AccessoryModel.AirPodsMaxUsbC or
        AccessoryModel.Powerbeats3 or
        AccessoryModel.BeatsX or
        AccessoryModel.BeatsSolo3 => false,
        _ => true
    };

    public static bool SupportsAnc(this AccessoryModel model) => model switch
    {
        AccessoryModel.AirPods4Anc or
        AccessoryModel.AirPods5 or
        AccessoryModel.AirPodsPro or
        AccessoryModel.AirPodsPro2 or
        AccessoryModel.AirPodsPro2UsbC or
        AccessoryModel.AirPodsPro3 or
        AccessoryModel.AirPodsMax or
        AccessoryModel.AirPodsMaxUsbC or
        AccessoryModel.PowerbeatsPro2 or
        AccessoryModel.BeatsFitPro => true,
        _ => false
    };

    public static AccessoryFormFactor GetFormFactor(this AccessoryModel model) => model switch
    {
        AccessoryModel.AirPodsMax or
        AccessoryModel.AirPodsMaxUsbC or
        AccessoryModel.BeatsSolo3 => AccessoryFormFactor.OverEarHeadphones,
        AccessoryModel.AirPodsPro or
        AccessoryModel.AirPodsPro2 or
        AccessoryModel.AirPodsPro2UsbC or
        AccessoryModel.AirPodsPro3 or
        AccessoryModel.PowerbeatsPro2 or
        AccessoryModel.BeatsFitPro => AccessoryFormFactor.ProBuds,
        _ => AccessoryFormFactor.StemBuds
    };
}
