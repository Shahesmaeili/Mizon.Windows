#if MIZON_PRIVATE_AIRPODS_RADIO
using System.Text;

namespace Mizon.Windows.Integrations.Audio.AirPods;

// Service shutdown can outlive Windows's shutdown budget. Keep the enrollment
// snapshot in the administrator-owned install directory until PnP verifies the
// original driver. At the next service launch, recover before taking the lease.
internal sealed class AirPodsBootRecovery : IDisposable
{
    internal const string FileName = "radio-driver.pending";
    private readonly string _journal;
    private readonly AirPodsRadioBinding _binding;

    internal AirPodsBootRecovery(string radio)
    {
        _journal = Path.Combine(AppContext.BaseDirectory, FileName);
        if (File.Exists(_journal))
        {
            string originalInf;
            using (var pending = new FileStream(_journal, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (pending.Length is < 7 or > 16) throw new IOException("The Bluetooth recovery record is invalid.");
                Span<byte> data = stackalloc byte[(int)pending.Length];
                pending.ReadExactly(data);
                originalInf = Encoding.ASCII.GetString(data);
            }
            AirPodsRadioBinding.RestoreRecordedBinding(radio, originalInf);
            File.Delete(_journal);
        }

        _binding = AirPodsRadioBinding.Capture(radio);
        string temporary = _journal + ".new";
        try
        {
            using (var pending = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                pending.Write(Encoding.ASCII.GetBytes(_binding.OriginalInf));
                pending.Flush(flushToDisk: true);
            }
            File.Move(temporary, _journal, overwrite: false);
        }
        finally { File.Delete(temporary); }
    }

    public void Dispose()
    {
        if (_binding.IsRestored()) File.Delete(_journal);
    }
}
#endif
