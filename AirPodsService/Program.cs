using System.Globalization;
using System.Security.Principal;
using System.ServiceProcess;
using Mizon.Windows.Integrations.Audio.AirPods;

if (args is ["--check"])
    return await AirPodsServiceChecks.RunAsync();

if (args is ["--check-controller"])
{
    try { using var controller = AirPodsUsbIpController.Open(); controller.EnsureIdle(); return 0; }
    catch (Exception failure) when (failure is IOException or System.ComponentModel.Win32Exception)
    { Console.Error.WriteLine(failure.Message); return 1; }
}

if (args is ["--supports-radio"])
{
#if MIZON_PRIVATE_AIRPODS_RADIO
    return 0;
#else
    return 2;
#endif
}

if (args.Length != 0 && args[0] == AirPodsRadioRecovery.AcquireSwitch)
    return AirPodsRadioRecovery.Run(args);

#if MIZON_PRIVATE_AIRPODS_RADIO
if (args is ["--serve", var owner, var instance, var address] &&
    AirPodsRadioBinding.IsSupportedInstance(instance) && address.Length == 12 &&
    ulong.TryParse(address, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var selected) && selected != 0)
{
    using var identity = WindowsIdentity.GetCurrent();
    if (!identity.IsSystem) return 2;
    SecurityIdentifier sid;
    try { sid = new(owner); }
    catch (ArgumentException) { return 2; }
    if (!sid.IsAccountSid()) return 2;
    using var service = new AirPodsWindowsService(sid, instance, selected);
    ServiceBase.Run(service);
    return service.ExitCode;
}
#endif

return 2;
