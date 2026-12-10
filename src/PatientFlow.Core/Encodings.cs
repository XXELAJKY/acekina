using System.Text;

namespace PatientFlow.Core;

/// <summary>Kódovania používané starou ACekarnou a NIS (windows-1250).</summary>
public static class Encodings
{
    private static int _registered;

    public static Encoding Windows1250
    {
        get
        {
            EnsureRegistered();
            return Encoding.GetEncoding(1250);
        }
    }

    public static void EnsureRegistered()
    {
        if (Interlocked.Exchange(ref _registered, 1) == 0)
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }
}
