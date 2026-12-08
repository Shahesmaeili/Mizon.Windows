#if MIZON_PRIVATE_AIRPODS_RADIO
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Mizon.Windows.Integrations.Audio.AirPods;

// Owned by the elevated recovery instance until the original radio is back.
internal sealed unsafe partial class AirPodsDriverProvisioning : IDisposable
{
    private const string ResourceName = "Mizon.AirPods.SignedController";
    private const string X64ArchiveDigest = "7BE934771198C17B6CDD656B3864AF5D8974F49941A8068595ABB51B70A19342";
    private const string Arm64ArchiveDigest = "4F781AECA99DA5BA835E0A0B344498E30EB7EA7AC668E60C4EF8FF4A8071C341";
    private static readonly string[] PackageFiles =
        ["usbip2_filter.inf", "usbip2_filter.sys", "usbip2_filter.cat", "usbip2_ude.inf", "usbip2_ude.sys", "usbip2_ude.cat"];
    private readonly List<string> _stagedHere = new(2);
    private IDisposable? _controller;

    internal static bool TryPrepare(out IDisposable? cleanup)
    {
        cleanup = null;
        var architecture = RuntimeInformation.OSArchitecture;
        if (architecture != RuntimeInformation.ProcessArchitecture || architecture is not (Architecture.X64 or Architecture.Arm64))
            return false;

        string archiveDigest = architecture == Architecture.Arm64 ? Arm64ArchiveDigest : X64ArchiveDigest;
        var owner = new AirPodsDriverProvisioning();
        try
        {
            if (AirPodsUsbIpController.HasExistingController())
            {
                using var existing = AirPodsUsbIpController.Open();
                existing.EnsureIdle();
                return true; // The existing controller and its packages retain their original owner.
            }

            // Program Files prevents a standard-user process from swapping a
            // signed payload or placing a reparse point in our staging folder.
            string staging = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                $"Mizon-AirPods-{Guid.NewGuid():N}");
            Directory.CreateDirectory(staging);
            try
            {
                using var resource = typeof(AirPodsDriverProvisioning).Assembly.GetManifestResourceStream(ResourceName)
                    ?? throw new InvalidDataException("The signed driver resource is missing.");
                if (!SHA256.HashData(resource).AsSpan().SequenceEqual(Convert.FromHexString(archiveDigest)))
                    throw new InvalidDataException("The signed driver archive has changed.");
                resource.Position = 0;
                using var archive = new ZipArchive(resource);
                foreach (string file in PackageFiles)
                {
                    var entry = archive.GetEntry(file) ?? throw new InvalidDataException("Incomplete driver archive.");
                    using var target = new FileStream(Path.Combine(staging, file), FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    using var input = entry.Open();
                    input.CopyTo(target);
                }
                // Stage the extension only. Globally updating every USB root hub
                // can interrupt unrelated USB devices and require a restart.
                owner.Stage(Path.Combine(staging, "usbip2_filter.inf"));
                string controllerInf = owner.Stage(Path.Combine(staging, "usbip2_ude.inf"));
                owner._controller = AirPodsRadioBinding.CreateTemporaryController(controllerInf);
            }
            finally
            {
                foreach (string file in PackageFiles) File.Delete(Path.Combine(staging, file));
                Directory.Delete(staging);
            }
            cleanup = owner;
            return true;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or Win32Exception or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceError($"AirPods controller setup failed ({error.GetType().Name}, 0x{error.HResult:X8}).");
            owner.Dispose();
            return false;
        }
    }

    private string Stage(string path)
    {
        const uint noOverwrite = 8;
        Span<char> destination = stackalloc char[260];
        fixed (char* buffer = destination)
        {
            destination.Clear();
            bool added = CopyInf(path, null, 1, noOverwrite, buffer, (uint)destination.Length, out _, 0);
            int error = Marshal.GetLastPInvokeError();
            if (!added && error != 80) throw new Win32Exception(error);
            int end = destination.IndexOf('\0');
            if (end < 1) throw new IOException("Windows returned an invalid staged INF path.");
            var name = Path.GetFileName(new string(destination[..end]));
            if (!name.StartsWith("oem", StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".inf", StringComparison.OrdinalIgnoreCase)
                || name.Length is < 8 or > 16 || name.AsSpan(3, name.Length - 7).ContainsAnyExceptInRange('0', '9'))
                throw new IOException("Windows returned an unexpected staged INF name.");
            if (added) _stagedHere.Add(name);
            return name;
        }
    }

    public void Dispose()
    {
        try { _controller?.Dispose(); }
        finally
        {
            _controller = null;
            int failure = 0;
            for (int i = _stagedHere.Count - 1; i >= 0; i--)
                if (!RemoveInf(_stagedHere[i], 0, 0))
                    failure = Marshal.GetLastPInvokeError();
            _stagedHere.Clear();
            if (failure != 0) throw new Win32Exception(failure, "Windows retained a temporary USB/IP package.");
        }
    }

    [LibraryImport("setupapi.dll", EntryPoint = "SetupCopyOEMInfW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CopyInf(string source, string? sourceDirectory, uint sourceType, uint flags,
        char* destination, uint capacity, out uint required, nint filePart);
    [LibraryImport("setupapi.dll", EntryPoint = "SetupUninstallOEMInfW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RemoveInf(string inf, uint flags, nint reserved);
}
#endif
