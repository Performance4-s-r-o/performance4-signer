using System.Security.Cryptography.X509Certificates;

namespace Performance4Signer;

/// <summary>What the user confirmed. The server reports progress here and the window can take the consent back.</summary>
public sealed class Approval(X509Certificate2 certificate)
{
    private int _signed;
    private int _ended;

    public X509Certificate2 Certificate => certificate;
    public int Signed => Volatile.Read(ref _signed);
    public bool Ended => Volatile.Read(ref _ended) == 1;

    /// <summary>Raised on any thread.</summary>
    public event Action? Changed;

    public void AddSigned()
    {
        Interlocked.Increment(ref _signed);
        Changed?.Invoke();
    }

    /// <summary>No more signatures: all done, closed by the website or cancelled by the user.</summary>
    public void End()
    {
        if (Interlocked.Exchange(ref _ended, 1) == 0) Changed?.Invoke();
    }
}
