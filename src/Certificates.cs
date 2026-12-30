using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Performance4Signer;

public enum CertificateState { Usable, Expired, NotYetValid, NoPrivateKey, NotForSigning, UnsupportedKey }

/// <summary>Certificates of the current user: Windows certificate store or macOS login keychain.</summary>
public static class Certificates
{
#if DEBUG
    private static readonly X509Certificate2? TestCertificate =
        Environment.GetEnvironmentVariable("P4SIGNER_TEST_CERTIFICATE") == "1" ? CreateTest() : null;

    private static X509Certificate2 CreateTest()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Test Signer (in memory)", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
    }
#endif

    public static IReadOnlyList<X509Certificate2> List()
    {
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly);
        IEnumerable<X509Certificate2> all = store.Certificates;
#if DEBUG
        if (TestCertificate is not null) all = all.Prepend(TestCertificate);
#endif
        return all.Where(c => !IsForeignAuthority(c)).OrderBy(c => StateOf(c) != CertificateState.Usable)
            .ThenBy(c => c.GetNameInfo(X509NameType.SimpleName, false), StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>The macOS keychain also holds certificates of authorities. Nobody can sign with them, so they are not even shown.</summary>
    internal static bool IsForeignAuthority(X509Certificate2 certificate)
    {
        if (certificate.HasPrivateKey) return false;
        try { return certificate.Extensions.OfType<X509BasicConstraintsExtension>().Any(e => e.CertificateAuthority); }
        catch (CryptographicException) { return false; }
    }

    public static CertificateState StateOf(X509Certificate2 certificate)
    {
        if (!certificate.HasPrivateKey) return CertificateState.NoPrivateKey;
        if (certificate.NotAfter < DateTime.Now) return CertificateState.Expired;
        if (certificate.NotBefore > DateTime.Now) return CertificateState.NotYetValid;
        if (!IsForDocuments(certificate)) return CertificateState.NotForSigning;
        // The server verifies RSA PKCS#1 v1.5 and ECDSA only.
        return certificate.PublicKey.Oid.Value is "1.2.840.113549.1.1.1" or "1.2.840.10045.2.1"
            ? CertificateState.Usable
            : CertificateState.UnsupportedKey;
    }

    private static bool IsForDocuments(X509Certificate2 certificate)
    {
        try
        {
            foreach (var extension in certificate.Extensions)
            {
                switch (extension)
                {
                    case X509KeyUsageExtension usage when (usage.KeyUsages & (X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.NonRepudiation)) == 0:
                    case X509BasicConstraintsExtension { CertificateAuthority: true }:
                    // Developer certificates: code signing (and Apple's own purposes) only.
                    case X509EnhancedKeyUsageExtension purposes when purposes.EnhancedKeyUsages is { Count: > 0 } oids
                        && oids.Cast<Oid>().All(o => o.Value == "1.3.6.1.5.5.7.3.3" || o.Value!.StartsWith("1.2.840.113635.")):
                        return false;
                }
            }
            return true;
        }
        catch (CryptographicException)
        {
            // One damaged certificate must not hide the others.
            return false;
        }
    }

    /// <summary>SHA-256 signature; ECDSA in DER, as CMS and the signing server expect.</summary>
    public static byte[] Sign(X509Certificate2 certificate, byte[] data)
    {
        using (var rsa = certificate.GetRSAPrivateKey())
        {
            if (rsa is not null)
                return PadToKeyLength(rsa.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1), rsa.KeySize);
        }
        using var ecdsa = certificate.GetECDsaPrivateKey()
            ?? throw new CryptographicException("The certificate has no usable private key.");
        return ecdsa.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
    }

    /// <summary>Some drivers drop leading zeros; the server accepts only the full length of the key.</summary>
    internal static byte[] PadToKeyLength(byte[] signature, int keyBits)
    {
        var missing = (keyBits + 7) / 8 - signature.Length;
        return missing > 0 ? [.. new byte[missing], .. signature] : signature;
    }

    /// <summary>Last system error of signing, for support.</summary>
    public static int? LastError { get; private set; }

    /// <summary>Code for the website. Windows gives an HRESULT, macOS an OSStatus.</summary>
    public static string ErrorCode(CryptographicException e)
    {
        LastError = e.HResult;
        return unchecked((uint)e.HResult) switch
        {
            0x8010006E      // SCARD_W_CANCELLED_BY_USER
                or 0x80090036   // NTE_USER_CANCELLED
                or 0x800704C7   // ERROR_CANCELLED
                or 0xFFFFFF80   // errSecUserCanceled (-128)
                => "CANCELLED",
            0x8010006B      // SCARD_W_WRONG_CHV
                or 0x8010006C   // SCARD_W_CHV_BLOCKED
                or 0xFFFF9D33   // errSecAuthFailed (-25293)
                => "PIN_FAILED",
            0x80100069      // SCARD_W_REMOVED_CARD
                or 0x8010000C   // SCARD_E_NO_SMARTCARD
                or 0x80100017   // SCARD_E_READER_UNAVAILABLE
                or 0x8010002E   // SCARD_E_NO_READERS_AVAILABLE
                or 0x8010001D   // SCARD_E_NO_SERVICE
                or 0x8010001E   // SCARD_E_SERVICE_STOPPED
                or 0x80090016   // NTE_BAD_KEYSET
                or 0x8009000D   // NTE_NO_KEY
                or 0x80090011   // NTE_NOT_FOUND
                or 0x80090030   // NTE_DEVICE_NOT_READY
                or 0xFFFF9D2C   // errSecItemNotFound (-25300)
                => "CERT_UNAVAILABLE",
            0x80090008      // NTE_BAD_ALGID
                or 0x80090029   // NTE_NOT_SUPPORTED
                => "ALGORITHM_UNSUPPORTED",
            _ => "SIGN_FAILED",
        };
    }
}
